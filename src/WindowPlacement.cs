using System;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Madobe {
    internal struct WindowPlacement {
        readonly Rectangle bounds;
        readonly bool maximized;

        WindowPlacement(Rectangle bounds,bool maximized) {
            this.bounds = bounds;
            this.maximized = maximized;
        }

        public static WindowPlacement Capture(Form window,bool lastMaximized) {
            var state = window.WindowState;
            return new WindowPlacement(state == FormWindowState.Normal ? window.Bounds : window.RestoreBounds,
                state == FormWindowState.Maximized || (state == FormWindowState.Minimized && lastMaximized));
        }

        public void Apply(Form window) {
            window.WindowState = FormWindowState.Normal;
            window.Bounds = bounds;
            if (maximized) window.WindowState = FormWindowState.Maximized;
        }

        public static void Restore(Form window,string path) {
            string line;
            try {
                using (var file = new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite | FileShare.Delete))
                using (var reader = new StreamReader(file)) {
                    if (file.Length > 256) return;
                    line = reader.ReadLine();
                }
            } catch (IOException) { return; }
              catch (UnauthorizedAccessException) { return; }
            if (line == null) return;
            var fields = line.Split(' ');
            if (fields.Length != 5 || (fields[4] != "0" && fields[4] != "1")) return;
            int x,y,w,h;
            if (!Number(fields[0],out x) || !Number(fields[1],out y) || !Number(fields[2],out w) || !Number(fields[3],out h)
                || w <= 0 || h <= 0 || (long)x+w > Int32.MaxValue || (long)y+h > Int32.MaxValue) return;

            // Use the nearest remaining monitor if the old monitor was disconnected.
            var area = Screen.FromRectangle(new Rectangle(x,y,w,h)).WorkingArea;
            w = Math.Min(area.Width,Math.Max(window.MinimumSize.Width,w));
            h = Math.Min(area.Height,Math.Max(window.MinimumSize.Height,h));
            x = Math.Max(area.Left,Math.Min(area.Right-w,x));
            y = Math.Max(area.Top,Math.Min(area.Bottom-h,y));
            window.StartPosition = FormStartPosition.Manual;
            new WindowPlacement(new Rectangle(x,y,w,h),fields[4] == "1").Apply(window);
        }

        static bool Number(string field,out int value) {
            return Int32.TryParse(field,NumberStyles.Integer,CultureInfo.InvariantCulture,out value);
        }

        [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]
        static extern bool MoveFileEx(string existing,string destination,int flags);

        public void Save(string path) {
            if (bounds.Width <= 0 || bounds.Height <= 0) return;
            string line = String.Format(CultureInfo.InvariantCulture,"{0} {1} {2} {3} {4}",
                bounds.X,bounds.Y,bounds.Width,bounds.Height,maximized ? 1 : 0);
            string temp = path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                try {
                    File.WriteAllText(temp,line);
                    // A single rename publishes a complete record even when two windows close together.
                    MoveFileEx(temp,path,1); // MOVEFILE_REPLACE_EXISTING
                } finally { File.Delete(temp); }
            } catch (IOException) { }
              catch (UnauthorizedAccessException) { }
        }
    }
}
