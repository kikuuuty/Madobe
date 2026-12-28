using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

internal sealed partial class Performance {
    const int BlockSteps = 32;
    const int PacedSteps = 120;
    int workloadRound;
    string workload;

    void RunWorkloads(int rounds) {
        results.WriteLine("Round,File,Target,Pid,Columns,Rows,Phase,Metric,Index,Value,Unit");
        var files = new[]{"Mixed.cs","Runtime.lua","Large.lua","Long.lua","Japanese.txt"};
        bool timer = timeBeginPeriod(1)==0;
        try {
            for (int round=1; round<=rounds; round++) {
                workloadRound = round;
                for (int i=0; i<files.Length; i++) {
                    workload = files[(i+2*(round-1))%files.Length];
                    try { MeasureFile(); }
                    catch (Exception e) { throw new IOException(workload+" round "+round,e); }
                    results.Flush();
                }
            }
        } finally { if (timer) timeEndPeriod(1); }
    }

    void Sample(Process target,string phase,string metric,int index,double value,string unit) {
        results.WriteLine("{0},{1},{2},{3},{4},{5},{6},{7},{8},{9:F6},{10}",
            workloadRound,workload,target.Id==guiPid ? "Madobe" : "Neovim",target.Id,
            columns,rows,phase,metric,index,value,unit);
    }

    int guiPid;
    void Duration(Process process,string phase,string metric,int index,long start,long end) {
        if (end<=start) throw new IOException("Invalid "+metric+" time");
        Sample(process,phase,metric,index,1000.0*(end-start)/Stopwatch.Frequency,"ms");
    }

    void MeasureResources(Process gui,Process child,string phase,Action action) {
        var targets = new[]{gui,child};
        var before = new[]{gui.TotalProcessorTime,child.TotalProcessorTime};
        long start = Stopwatch.GetTimestamp();
        action();
        double wall = (Stopwatch.GetTimestamp()-start)/(double)Stopwatch.Frequency;
        for (int i=0; i<targets.Length; i++) {
            var p = targets[i];
            p.Refresh();
            double cpu = (p.TotalProcessorTime-before[i]).TotalSeconds;
            Sample(p,phase,"Cpu",1,100*cpu/wall,"%core");
            Sample(p,phase,"Private",1,p.PrivateMemorySize64/1048576.0,"MiB");
        }
    }

    long AtLine(Process p,int top) {
        return WaitForLine(p,true,"SCROLL"+top.ToString("D6"));
    }

    void ScrollBlock(Process p,string phase,int top,int direction) {
        for (int i=1; i<=BlockSteps; i++) {
            long start = Send(true,direction>0 ? 's' : 'r');
            Duration(p,phase,"Scroll",i,start,AtLine(p,top+direction*3*i));
        }
    }

    void Jump(Process p,char key,int top,int index) {
        long start = Send(true,key);
        Duration(p,"Jump","Seek",index,start,AtLine(p,top));
    }

    void PacedFile(Process p,int span) {
        // Wait for the final requested position without posting an extra key
        // that could coalesce with the last paint. Short files reverse direction.
        int offset = PacedSteps%(2*span);
        int finalTop = 1+3*Math.Min(offset,2*span-offset);
        string finalMarker = "SCROLL"+finalTop.ToString("D6");
        long lastSent = 0;
        long start = Stopwatch.GetTimestamp();
        var sender = Task.Run(() => {
            for (int i=0; i<PacedSteps; i++) {
                long due = start+i*Stopwatch.Frequency/60;
                while (Stopwatch.GetTimestamp()<due) Thread.Sleep(1);
                if (i==PacedSteps-1) Interlocked.Exchange(ref lastSent,Stopwatch.GetTimestamp());
                Send(true,(i/span)%2==0 ? 's' : 'r');
            }
        });
        long previous = 0;
        int seen = 0;
        try {
            while (true) {
                var read = p.StandardOutput.ReadLineAsync();
                if (!read.Wait(TimeoutMs) || read.Result==null) throw new IOException("Missing final row "+finalMarker);
                var fields = read.Result.Split(' ');
                var marker = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(fields[4]));
                long ticks = long.Parse(fields[0]);
                if (++seen>PacedSteps || !marker.StartsWith("SCROLL")) throw new IOException("Unexpected paced row");
                if (previous!=0) Duration(p,"Paced","PaintGap",seen,previous,ticks);
                previous = ticks;
                long sent = Interlocked.Read(ref lastSent);
                if (marker==finalMarker && sent!=0 && ticks>sent) {
                    Duration(p,"Paced","LastScroll",1,sent,ticks);
                    break;
                }
            }
        } finally { sender.GetAwaiter().GetResult(); }
        Sample(p,"Paced","Unobserved",1,100.0*(PacedSteps-seen)/PacedSteps,"%");
    }

    void MeasureFile() {
        columns = rows = 0;
        int lines = System.Linq.Enumerable.Count(File.ReadLines(workload));
        var info = new ProcessStartInfo(Path.GetFullPath("madobe.exe"),"--clean -i NONE -n -S workload.vim") {
            UseShellExecute=false, RedirectStandardOutput=true
        };
        info.EnvironmentVariables["MADOBE_TEST_SCROLL"] = "file-"+workloadRound+"-"+workload;
        info.EnvironmentVariables["MADOBE_WORKLOAD"] = workload;
        int middle = Math.Max(3,lines/2-48);
        info.EnvironmentVariables["MADOBE_MIDDLE"] = middle.ToString();
        File.Delete("child.txt");
        long start = Stopwatch.GetTimestamp();
        using (var p = Process.Start(info)) {
            try {
                guiPid = p.Id;
                Duration(p,"Open","Startup",1,start,AtLine(p,1));
                int bottom = lines-rows+2;
                if (bottom<=middle+3*BlockSteps) throw new IOException("Too many visible rows for "+workload);
                var metadata = File.ReadAllLines("child.txt");
                if (int.Parse(metadata[1])!=lines) throw new IOException("Unexpected file length");
                using (var child = Process.GetProcessById(int.Parse(metadata[0]))) {
                    Thread.Sleep(350);
                    MeasureResources(p,child,"Idle",() => Thread.Sleep(1500));
                    MeasureResources(p,child,"Start",() => ScrollBlock(p,"Start",1,1));
                    Jump(p,'m',middle,1);
                    MeasureResources(p,child,"Middle",() => ScrollBlock(p,"Middle",middle,1));
                    Jump(p,'b',bottom,2);
                    MeasureResources(p,child,"End",() => ScrollBlock(p,"End",bottom,-1));
                    Jump(p,'a',1,3);
                    MeasureResources(p,child,"Paced",() => PacedFile(p,Math.Min(PacedSteps,(lines-rows-1)/3)));
                }
                Send(true,'q');
                if (!p.WaitForExit(TimeoutMs) || p.ExitCode!=0) throw new IOException("Workload exit failed");
            } finally {
                if (!p.HasExited) { p.Kill(); p.WaitForExit(TimeoutMs); }
            }
        }
    }
}
