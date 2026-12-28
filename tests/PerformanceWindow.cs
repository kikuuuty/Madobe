using System;
using System.Diagnostics;
using System.Text;
using System.Windows.Forms;

namespace Madobe {
    internal sealed partial class EditorGrid {
        internal string FirstLine() {
            var text = new StringBuilder();
            for (int x=0; x<cells.GetLength(1); x++) text.Append(cells[0,x].Text);
            return text.ToString().TrimEnd();
        }
    }

    // Compiled only for the benchmark. Use the real startup, input and paint
    // paths, but keep settings and window placement in the test directory.
    internal sealed partial class EditorWindow {
        [STAThread] static void Main(string[] args) {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            string scroll = Environment.GetEnvironmentVariable("MADOBE_TEST_SCROLL");
            var window = new EditorWindow(args,scroll == null ? "settings.json" : scroll+".json");
            window.numbered = scroll != null && scroll.StartsWith("file-");
            if (!window.ShowWithoutActivation) {
                window.TopMost = true;
                // The desktop can show the GDI frame before the paint callback
                // runs. Give the probe the grid handle before Neovim attaches.
                if (scroll == null) window.Shown += (o,e) => Console.WriteLine(window.grid.Handle);
            }
            if (scroll != null) {
                window.StartPosition = FormStartPosition.Manual;
                window.FormBorderStyle = FormBorderStyle.None;
                window.Bounds = Screen.PrimaryScreen.Bounds;
            }
            window.grid.Paint += window.ObservePaint;
            Application.Run(window);
        }

        protected override bool ShowWithoutActivation {
            get { return Environment.GetEnvironmentVariable("MADOBE_TEST_DESKTOP") == null; }
        }

        bool numbered;
        string reported;
        void ObservePaint(object sender,PaintEventArgs e) {
            if (e.ClipRectangle.Top >= grid.CellSize.Height) return;
            // Paint fires before drawing. Snapshot this frame's text now, but
            // timestamp after WM_PAINT returns and the initial cloak is removed.
            string line = grid.FirstLine();
            if (numbered) {
                int top;
                if (line.Length<6 || !Int32.TryParse(line.Substring(0,6),out top)) return;
                line = "SCROLL"+top.ToString("D6");
            }
            bool scroll = line.StartsWith("SCROLL",StringComparison.Ordinal);
            if (scroll && line.Length >= 12) line = line.Substring(0,12);
            if (line == reported || (!scroll && !line.StartsWith("READY",StringComparison.Ordinal))) return;
            grid.BeginInvoke((Action)(() => {
                if (waitingForFrame || line == reported) return;
                // The initial font measurement may trigger a resize RPC.
                if (reported == null && line != (scroll ? "SCROLL000001" : "READY"+grid.Columns+"x"+grid.Rows)) return;
                long ticks = Stopwatch.GetTimestamp();
                reported = line;
                Console.WriteLine("{0} {1} {2} {3} {4} {5} {6}",ticks,grid.Handle,grid.Columns,grid.Rows,
                    Convert.ToBase64String(Encoding.UTF8.GetBytes(line)),grid.CellSize.Width,grid.CellSize.Height);
            }));
        }
    }
}
