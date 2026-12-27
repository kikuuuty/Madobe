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

        internal Rectangle Bounds { get { return new Rectangle(x,y,width,height); } }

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

        internal static void RestoreStartup(Form window,WindowPlacement? previous,Preferences options) {
            bool hasPrevious = previous.HasValue && previous.Value.IsValid;
            if (!hasPrevious && options.Position == StartupPosition.Last && options.SizeMode == StartupSize.Last &&
                options.State == StartupState.Last) return;
            var last = previous.GetValueOrDefault();
            var size = window.Size;
            if (options.SizeMode == StartupSize.Fixed && options.FixedSize.HasValue)
                size = options.FixedSize.Value;
            else if (options.SizeMode == StartupSize.Last && hasPrevious)
                size = new Size(last.width,last.height);

            Point? location = null;
            if (options.Position == StartupPosition.Fixed) location = options.FixedPosition;
            else if (options.Position == StartupPosition.Last && hasPrevious) location = new Point(last.x,last.y);
            bool maximize = options.State == StartupState.Maximized ||
                (options.State == StartupState.Last && hasPrevious && last.maximized);

            // Use the nearest remaining monitor if the old monitor was disconnected.
            var target = new WindowPlacement(new Rectangle(location.GetValueOrDefault(),size),maximize);
            var area = location.HasValue && target.IsValid
                ? Screen.FromRectangle(target.Bounds).WorkingArea
                : Screen.FromControl(window).WorkingArea;
            int w = Math.Min(area.Width,Math.Max(window.MinimumSize.Width,size.Width));
            int h = Math.Min(area.Height,Math.Max(window.MinimumSize.Height,size.Height));
            int left = location.HasValue ? Math.Max(area.Left,Math.Min(area.Right-w,location.Value.X)) : area.Left+(area.Width-w)/2;
            int top = location.HasValue ? Math.Max(area.Top,Math.Min(area.Bottom-h,location.Value.Y)) : area.Top+(area.Height-h)/2;
            window.StartPosition = FormStartPosition.Manual;
            new WindowPlacement(new Rectangle(left,top,w,h),maximize).Apply(window);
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
