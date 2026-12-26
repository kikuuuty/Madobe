using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

internal sealed partial class Performance {
    [DllImport("frames.dll")] static extern int InitializeCapture(out int width,out int height,out int hz);
    [DllImport("frames.dll")] static extern void EndCapture();
    [DllImport("frames.dll")] static extern int NextFrame(IntPtr hwnd,int width,int height,bool startup,out long ticks);
    [DllImport("user32")] static extern int GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32")] static extern uint MapVirtualKeyW(uint key,uint mode);
    [DllImport("winmm")] static extern uint timeBeginPeriod(uint period);
    [DllImport("winmm")] static extern uint timeEndPeriod(uint period);

    bool desktop;
    void RunDesktop(int rounds,int samples) {
        desktop = true;
        int width,height,hz;
        Marshal.ThrowExceptionForHR(InitializeCapture(out width,out height,out hz));
        // Preserve the randomized key intervals on systems where Sleep would
        // otherwise round them to multiples of the default 15.6 ms timer tick.
        bool timer = timeBeginPeriod(1) == 0;
        try {
            for (int i=0; i<=rounds; i++) {
                Run(i,true,samples);
                results.Flush();
            }
        } finally {
            if (timer) timeEndPeriod(1);
            EndCapture();
        }
        File.WriteAllText("display.txt",String.Format("{0}x{1}@{2}Hz {3}dpi {4}x{5}px/cell",
            width,height,hz,dpi,cellWidth,cellHeight));
        foreach (var kind in new[]{"ASCII","Japanese"}) Scroll(kind);
    }

    int dpi;
    long FirstFrame(Process process,long start) {
        var handle = process.StandardOutput.ReadLineAsync();
        if (!handle.Wait(TimeoutMs)) throw new TimeoutException("Waiting for the test window.");
        grid = new IntPtr(Int64.Parse(handle.Result));
        dpi = GetDpiForWindow(grid);
        return Visible(start,Marker.Length,true);
    }

    long Visible(long start,int cells,bool startup) {
        int width = startup ? 90*dpi/96 : cells*cellWidth;
        int height = startup ? 18*dpi/96 : cellHeight;
        while (Stopwatch.GetTimestamp()-start < 3*Stopwatch.Frequency) {
            long ticks;
            Marshal.ThrowExceptionForHR(NextFrame(grid,width,height,startup,out ticks));
            if (ticks > start) return ticks;
        }
        throw new TimeoutException("No visible marker at column "+cells+
            ". Keep the editor unobstructed on the primary desktop.");
    }

    // Exercise the normal keydown -> WM_CHAR path. Only target our own test grid.
    long PostKey(char c,bool down) {
        uint key = c == 'あ' ? 'J' : Char.ToUpperInvariant(c);
        uint bits = 1 | (MapVirtualKeyW(key,0)<<16);
        if (!down) bits |= 0xc0000000;
        long ticks = Stopwatch.GetTimestamp();
        if (!PostMessageW(grid,down ? 0x100 : 0x101,(IntPtr)key,(IntPtr)bits)) throw new Win32Exception();
        return ticks;
    }
    long KeyDown(char c) { return PostKey(c,true); }
    void KeyUp(char c) { PostKey(c,false); }

    // Feed the next scroll only after the preceding top line was painted.
    // Use the in-process completion timestamp, so the monitor cannot cap throughput.
    void Scroll(string kind) {
        columns = rows = 0;
        var info = new ProcessStartInfo(Path.GetFullPath("madobe.exe"),"--clean -i NONE -n -S scroll.vim") {
            UseShellExecute=false, RedirectStandardOutput=true
        };
        info.EnvironmentVariables["MADOBE_TEST_SCROLL"] = kind;
        using (var process = Process.Start(info)) {
            try {
                WaitForLine(process,true,"SCROLL000001");
                Thread.Sleep(350);
                const int warmup = 16;
                for (int step=1; step<=warmup+96; step++) {
                    long start = Send(true,'s');
                    long end = WaitForLine(process,true,"SCROLL"+(1+step*3).ToString("D6"));
                    Record(step-warmup,true,"Scroll"+kind,start,end);
                }
                Send(true,'q');
                if (!process.WaitForExit(TimeoutMs) || process.ExitCode != 0)
                    throw new IOException("Scroll test failed to exit.");
            } finally {
                if (!process.HasExited) {
                    process.Kill();
                    process.WaitForExit(TimeoutMs);
                }
            }
        }
    }
}
