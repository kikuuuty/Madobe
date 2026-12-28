using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

internal sealed partial class Performance {
    const int TimeoutMs = 10000;
    // Include Neovim's actual dimensions so a different TUI viewport can't
    // silently pass as a comparison at the same grid size.
    const string SetMarker = "call setline(1,'READY'.&columns.'x'.&lines)";
    const string Options = "--clean -i NONE -n -c \""+SetMarker+"\" -c \"autocmd VimResized * "+SetMarker+"\" " +
        "-c \"inoremap q <Cmd>qa!<CR>\" -c startinsert!";

    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct InputRecord {
        public ushort Type;
        public int Down;
        public ushort Repeat, Key, Scan;
        public char Character;
        public uint State;
    }
    [DllImport("kernel32")] static extern IntPtr GetStdHandle(int id);
    [DllImport("kernel32",SetLastError=true)] static extern bool WriteConsoleInputW(
        IntPtr handle,InputRecord[] events,int count,out int written);
    [DllImport("kernel32",SetLastError=true,CharSet=CharSet.Unicode)] static extern bool ReadConsoleOutputCharacterW(
        IntPtr handle,[Out] char[] text,int count,int origin,out int read);
    [DllImport("user32",SetLastError=true)] static extern bool PostMessageW(
        IntPtr window,int message,IntPtr wParam,IntPtr lParam);

    readonly IntPtr input = GetStdHandle(-10), output = GetStdHandle(-11);
    readonly StreamWriter results;
    char[] buffer;
    int columns, rows, cellWidth, cellHeight;
    IntPtr grid;
    string Marker { get { return "READY"+columns+"x"+rows; } }

    Performance(StreamWriter results) { this.results = results; }

    long Send(bool gui,char c) {
        if (gui) {
            long start = Stopwatch.GetTimestamp();
            if (!PostMessageW(grid,0x102,(IntPtr)c,(IntPtr)1)) throw new Win32Exception(); // WM_CHAR
            return start;
        }
        var key = new InputRecord { Type=1, Down=1, Repeat=1, Character=c,
            Key=(ushort)(c < 128 ? Char.ToUpperInvariant(c) : 0xe7) }; // VK_PACKET
        var events = new[] {key,key};
        events[1].Down = 0;
        int written;
        long ticks = Stopwatch.GetTimestamp();
        if (!WriteConsoleInputW(input,events,events.Length,out written) || written != events.Length)
            throw new Win32Exception();
        return ticks;
    }

    long WaitForLine(Process process,bool gui,string expected,bool editing=false) {
        while (gui) {
            var pending = process.StandardOutput.ReadLineAsync();
            if (!pending.Wait(TimeoutMs)) throw new TimeoutException("Madobe: "+expected);
            string line = pending.Result;
            if (line == null) throw new IOException("Madobe closed before "+expected);
            string[] fields = line.Split(' ');
            string actual = Encoding.UTF8.GetString(Convert.FromBase64String(fields[4]));
            grid = new IntPtr(Int64.Parse(fields[1]));
            int width = Int32.Parse(fields[2]), height = Int32.Parse(fields[3]);
            cellWidth = Int32.Parse(fields[5]);
            cellHeight = Int32.Parse(fields[6]);
            if (columns != 0 && (columns != width || rows != height))
                throw new IOException("Madobe grid changed size during the benchmark.");
            columns = width;
            rows = height;
            if (expected == null) expected = Marker; // first warm-up discovers the grid size
            if (editing && !actual.EndsWith("z",StringComparison.Ordinal)) continue;
            if (actual != expected) throw new IOException("Madobe: "+actual+" instead of "+expected);
            return Int64.Parse(fields[0]);
        }

        var timer = Stopwatch.StartNew();
        int read;
        do {
            if (!ReadConsoleOutputCharacterW(output,buffer,buffer.Length,0,out read)) throw new Win32Exception();
            long ticks = Stopwatch.GetTimestamp();
            if (new string(buffer,0,read).TrimEnd() == expected) return ticks;
            if (process.HasExited) throw new IOException("Console exited early: "+process.ExitCode);
            Thread.Yield();
        } while (timer.ElapsedMilliseconds < TimeoutMs);
        throw new TimeoutException("Console expected "+expected+", read ["+new string(buffer,0,read)+"]");
    }

    void Record(int round,bool gui,string metric,long start,long end) {
        if (end <= start) throw new IOException("Unexpected timestamp for "+metric);
        if (round > 0) WriteSample(round,gui,metric,1000.0*(end-start)/Stopwatch.Frequency,"ms");
    }

    void WriteSample(int round,bool gui,string metric,double value,string unit) {
        results.WriteLine("{0},{1},{2},{3},{4},{5},{6:F6},{7}",round,gui ? "Madobe" : "Console",
            metric,unit=="ms" ? value.ToString("F6") : "",columns,rows,value,unit);
    }

    void Run(int round,bool gui,int samples) {
        if (!gui) {
            Console.SetWindowSize(columns,rows);
            Console.Clear();
            buffer = new char[columns];
        }
        var info = new ProcessStartInfo(gui ? Path.GetFullPath("madobe.exe") :
            Environment.GetEnvironmentVariable("MADOBE_NVIM"),Options + (desktop ? " -S input.vim" : "")) {
            UseShellExecute=false, RedirectStandardOutput=gui
        };
        using (var process = new Process { StartInfo=info }) {
            long start = Stopwatch.GetTimestamp();
            process.Start();
            try {
                long visible = desktop ? FirstFrame(process,start) : 0;
                long end = WaitForLine(process,gui,columns == 0 ? null : Marker);
                if (desktop) end = visible;
                Record(round,gui,"Startup",start,end);
                string expected = Marker;
                if (expected.Length+1+3*samples+(desktop ? 14 : 0) >= columns)
                    throw new IOException("Input would wrap. Reduce -Samples for this grid size.");
                // Keep first-key costs separate from steady-state typing.
                Thread.Sleep(desktop ? 320 : 100);
                int cells = expected.Length;
                var jitter = new Random(334+round);
                string ascii = new string('a',samples), japanese = new string('あ',samples);
                string keys = "x"+(round%2 == 1 ? ascii+japanese : japanese+ascii);
                foreach (char c in keys) {
                    expected += c;
                    if (desktop) Thread.Sleep(jitter.Next(37,59));
                    start = desktop ? KeyDown(c) : Send(gui,c);
                    end = WaitForLine(process,gui,expected);
                    if (desktop) {
                        cells += c == 'あ' ? 2 : 1;
                        end = Visible(start,cells,false);
                        KeyUp(c);
                    }
                    Record(round,gui,c == 'x' ? "FirstKey" : c == 'a' ? "ASCII" : "Japanese",start,end);
                    if (!desktop) Thread.Sleep(30);
                }
                if (desktop) EditBurst(process,round,expected);
                start = desktop ? KeyDown('q') : Send(gui,'q');
                if (!process.WaitForExit(TimeoutMs)) throw new TimeoutException("Exit");
                end = Stopwatch.GetTimestamp();
                if (process.ExitCode != 0) throw new IOException("Exit code "+process.ExitCode);
                Record(round,gui,"Exit",start,end);
            } finally {
                if (!process.HasExited) {
                    process.Kill();
                    process.WaitForExit(TimeoutMs);
                }
            }
        }
    }

    static int Main(string[] args) {
        Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture;
        try {
            int rounds = Int32.Parse(args[0]), samples = Int32.Parse(args[1]);
            using (var results = new StreamWriter("samples.csv")) {
                if (args.Length > 2 && args[2] == "workloads") {
                    new Performance(results).RunWorkloads(rounds);
                    return 0;
                }
                results.WriteLine("Round,Target,Metric,Milliseconds,Columns,Rows,Value,Unit");
                var benchmark = new Performance(results);
                if (args.Length > 2 && args[2] == "desktop") {
                    benchmark.RunDesktop(rounds,samples);
                } else for (int i=0; i<=rounds; i++) {
                    benchmark.Run(i,i%2 == 0,samples);
                    benchmark.Run(i,i%2 != 0,samples);
                    results.Flush();
                }
            }
            return 0;
        } catch (Exception ex) {
            File.WriteAllText("failure.txt",ex.ToString());
            return 1;
        }
    }
}
