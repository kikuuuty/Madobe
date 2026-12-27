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

        // Anchor within the space left after fitting the normal window to the work area.
        // Positive offsets from the right and bottom edges point inward.
        static int AnchorDistance(int space,int alignment,int offset) {
            long distance = alignment == 2 ? space-(long)offset : (alignment == 1 ? space/2 : 0)+(long)offset;
            return (int)Math.Max(0,Math.Min(space,distance));
        }

        internal static Point AnchoredLocation(Rectangle area,Size size,WindowAnchor anchor,Point offset) {
            int index = (int)anchor;
            return new Point(area.Left+AnchorDistance(area.Width-size.Width,index%3,offset.X),
                area.Top+AnchorDistance(area.Height-size.Height,index/3,offset.Y));
        }

        internal static void RestoreStartup(Form window,WindowPlacement? previous,Preferences options,
            Size cell=default(Size),Size frame=default(Size)) {
            bool hasPrevious = previous.HasValue && previous.Value.IsValid;
            if (!hasPrevious && options.Position == StartupPosition.Last && options.Width.Unit == SizeUnit.Last &&
                options.Height.Unit == SizeUnit.Last && options.State == StartupState.Last) return;
            var last = previous.GetValueOrDefault();
            // The first frame may refine a cell-based dimension after the window was maximized.
            var size = hasPrevious ? last.Bounds.Size :
                window.WindowState == FormWindowState.Normal ? window.Size : window.RestoreBounds.Size;

            Point? location = null;
            if (options.Position == StartupPosition.Fixed) location = options.FixedPosition;
            else if (options.Position == StartupPosition.Last && hasPrevious) location = new Point(last.x,last.y);
            bool maximize = options.State == StartupState.Maximized ||
                (options.State == StartupState.Last && hasPrevious && last.maximized);

            // Use the nearest remaining monitor if the old monitor was disconnected.
            var area = options.Position == StartupPosition.Last && hasPrevious ? Screen.FromRectangle(last.Bounds).WorkingArea :
                location.HasValue ? Screen.FromPoint(location.Value).WorkingArea : Screen.FromControl(window).WorkingArea;
            int width = options.Width.Resolve(size.Width,area.Width,cell.Width,frame.Width);
            int height = options.Height.Resolve(size.Height,area.Height,cell.Height,frame.Height);
            int w = Math.Min(area.Width,Math.Max(window.MinimumSize.Width,width));
            int h = Math.Min(area.Height,Math.Max(window.MinimumSize.Height,height));
            var fitted = new Size(w,h);
            Point origin;
            if (location.HasValue)
                origin = new Point(Math.Max(area.Left,Math.Min(area.Right-w,location.Value.X)),
                    Math.Max(area.Top,Math.Min(area.Bottom-h,location.Value.Y)));
            else if (options.Position == StartupPosition.Anchor)
                origin = AnchoredLocation(area,fitted,options.Anchor,options.AnchorOffset);
            else origin = AnchoredLocation(area,fitted,WindowAnchor.Center,Point.Empty);
            window.StartPosition = FormStartPosition.Manual;
            new WindowPlacement(new Rectangle(origin,fitted),maximize).Apply(window);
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
