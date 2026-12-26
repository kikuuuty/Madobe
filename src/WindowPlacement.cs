using System;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Runtime.Serialization;
using System.Windows.Forms;

namespace Madobe {
    [DataContract]
    internal struct WindowPlacement {
        [DataMember(Name="x")] int x;
        [DataMember(Name="y")] int y;
        [DataMember(Name="width")] int width;
        [DataMember(Name="height")] int height;
        [DataMember(Name="maximized")] bool maximized;

        internal bool IsValid { get {
            return width > 0 && height > 0 && (long)x+width <= Int32.MaxValue && (long)y+height <= Int32.MaxValue;
        } }

        internal bool SameAs(WindowPlacement other) {
            return x == other.x && y == other.y && width == other.width && height == other.height &&
                maximized == other.maximized;
        }

        WindowPlacement(Rectangle bounds,bool maximized) {
            x = bounds.X;
            y = bounds.Y;
            width = bounds.Width;
            height = bounds.Height;
            this.maximized = maximized;
        }

        public static WindowPlacement Capture(Form window,bool lastMaximized) {
            var state = window.WindowState;
            return new WindowPlacement(state == FormWindowState.Normal ? window.Bounds : window.RestoreBounds,
                state == FormWindowState.Maximized || (state == FormWindowState.Minimized && lastMaximized));
        }

        public void Apply(Form window) {
            window.WindowState = FormWindowState.Normal;
            window.Bounds = new Rectangle(x,y,width,height);
            if (maximized) window.WindowState = FormWindowState.Maximized;
        }

        public void Restore(Form window) {
            if (!IsValid) return;
            // Use the nearest remaining monitor if the old monitor was disconnected.
            var area = Screen.FromRectangle(new Rectangle(x,y,width,height)).WorkingArea;
            int w = Math.Min(area.Width,Math.Max(window.MinimumSize.Width,width));
            int h = Math.Min(area.Height,Math.Max(window.MinimumSize.Height,height));
            int left = Math.Max(area.Left,Math.Min(area.Right-w,x));
            int top = Math.Max(area.Top,Math.Min(area.Bottom-h,y));
            window.StartPosition = FormStartPosition.Manual;
            new WindowPlacement(new Rectangle(left,top,w,h),maximized).Apply(window);
        }

        internal static WindowPlacement? ReadLegacy(string path) {
            if (path == null) return null;
            string line;
            try {
                using (var file = new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite | FileShare.Delete))
                using (var reader = new StreamReader(file)) {
                    if (file.Length > 256) return null;
                    line = reader.ReadLine();
                }
            } catch (IOException) { return null; }
              catch (UnauthorizedAccessException) { return null; }
            if (line == null) return null;
            var fields = line.Split(' ');
            if (fields.Length != 5 || (fields[4] != "0" && fields[4] != "1")) return null;
            int x,y,w,h;
            if (!Number(fields[0],out x) || !Number(fields[1],out y) || !Number(fields[2],out w) || !Number(fields[3],out h)) return null;
            var placement = new WindowPlacement(new Rectangle(x,y,w,h),fields[4] == "1");
            return placement.IsValid ? placement : (WindowPlacement?)null;
        }

        static bool Number(string field,out int value) {
            return Int32.TryParse(field,NumberStyles.Integer,CultureInfo.InvariantCulture,out value);
        }

    }
}
