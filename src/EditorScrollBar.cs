using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Madobe {
    internal sealed class EditorScrollBar {
        readonly Nvim engine;
        readonly int channel;
        internal int WindowId { get; private set; }
        internal Rectangle TrackCells { get; set; }
        internal bool AtRightEdge { get; set; }
        internal bool NeedsScroll { get { return page > 0 && total > page; } }
        int buffer, position, page, total;
        bool hovered, dragging, sending, awaitingView;
        bool alignBottom;
        int requestId;
        int grabOffset, dragLength, dragMaximum, dragStart, dragPage, dragOrigin, lastRequest, pending = -1;

        internal readonly EditorGrid Grid;
        internal Rectangle Bounds { get; private set; }
        AccessibleObject accessibility;
        internal AccessibleObject Accessibility { get { return accessibility ?? (accessibility = new ScrollbarAccessibility(this)); } }

        sealed class ScrollbarAccessibility : AccessibleObject {
            readonly EditorScrollBar bar;
            internal ScrollbarAccessibility(EditorScrollBar bar) { this.bar = bar; }
            public override AccessibleRole Role { get { return AccessibleRole.ScrollBar; } }
            public override string Name { get { return "縦スクロールバー"; } }
            public override AccessibleObject Parent { get { return bar.Grid.AccessibilityObject; } }
            public override Rectangle Bounds { get { return bar.Grid.RectangleToScreen(bar.Bounds); } }
        }
        internal bool Removed { get; private set; }
        internal bool Dragging { get { return dragging; } }

        internal EditorScrollBar(EditorGrid grid,Nvim engine,int channel,int window) {
            Grid = grid;
            this.engine = engine;
            this.channel = channel;
            WindowId = window;
        }

        internal void SetBounds(Rectangle bounds) {
            if (Bounds == bounds) return;
            Invalidate();
            Bounds = bounds;
            Invalidate();
        }
        void Invalidate() { if (!Bounds.IsEmpty) Grid.Invalidate(Bounds); }
        void InvalidateThumb(Rectangle thumb) {
            if (Bounds.IsEmpty || thumb.IsEmpty) return;
            thumb.Inflate(1,1); // Include the antialiased edge of the previous thumb.
            thumb.Offset(Bounds.Location);
            Grid.Invalidate(Rectangle.Intersect(thumb,Bounds));
        }
        internal void Remove() {
            Removed = true;
            pending = -1;
            SetBounds(Rectangle.Empty);
            CancelDrag();
        }
        int Pixels(int logical) { return Math.Max(1,(int)Math.Round(logical * Grid.DeviceDpi / 96.0)); }
        int Inset { get { return Pixels(2); } }
        int TrackLength { get { return Math.Max(0,Bounds.Height - 2*Inset); } }

        internal void SetView(int buf,int offset,int visible,int extent,int applied) {
            bool needed = visible > 0 && extent > visible;
            bool changed = buffer != buf;
            bool settled = awaitingView && applied == requestId;
            if (!changed && !settled && position == offset && page == visible && total == extent) return;
            var before = ThumbBounds;
            if (changed || !needed) {
                pending = -1;
                awaitingView = false;
                CancelDrag();
            } else if (applied == requestId) awaitingView = false;
            buffer = buf;
            position = offset; page = visible; total = extent;
            var after = ThumbBounds;
            if (before != after) {
                InvalidateThumb(before);
                InvalidateThumb(after);
            }
        }

        internal Rectangle ThumbBounds {
            get {
                int track = TrackLength, maximum = total-page;
                if (page <= 0 || maximum <= 0 || track <= 0) return Rectangle.Empty;
                bool trackPointer = dragging || awaitingView;
                int length = trackPointer ? dragLength : Math.Max(Pixels(22),(int)Math.Round(track * (double)page/total));
                length = Math.Min(length,track);
                int travel = track-length;
                int start = trackPointer ? Math.Min(travel,dragStart) : (int)Math.Round(travel * (double)position/maximum);
                int thickness = Math.Min(Bounds.Width,Pixels(hovered || dragging ? 7 : 3));
                return new Rectangle((Bounds.Width-thickness)/2,Inset+start,thickness,length);
            }
        }
        internal void DrawThumb(Graphics g) {
            var thumb = ThumbBounds;
            if (thumb.Width <= 0 || thumb.Height <= 0) return;
            thumb.Offset(Bounds.Location);
            Color background = Grid.BackColor;
            bool dark = 299*background.R + 587*background.G + 114*background.B < 128000;
            Color ink = SystemInformation.HighContrast ? SystemColors.WindowText :
                Color.FromArgb(dragging ? 184 : hovered ? 145 : 83,dark ? Color.White : Color.Black);
            int d = Math.Min(thumb.Width,thumb.Height);
            using (var shape = new GraphicsPath())
            using (var brush = new SolidBrush(ink)) {
                shape.AddArc(thumb.X,thumb.Y,d,d,180,180);
                shape.AddArc(thumb.X,thumb.Bottom-d,d,d,0,180);
                shape.CloseFigure();
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.FillPath(brush,shape);
            }
        }
        internal void Hover(bool value) {
            if (hovered == value) return;
            var before = ThumbBounds;
            hovered = value;
            InvalidateThumb(before);
            InvalidateThumb(ThumbBounds);
        }
        internal void BeginDrag(int y) {
            var thumb = ThumbBounds;
            dragLength = thumb.Height;
            dragMaximum = total-page;
            dragPage = page;
            dragOrigin = awaitingView ? lastRequest : position;
            dragStart = thumb.Y-Inset;
            int offset = y-thumb.Y;
            bool onThumb = offset >= 0 && offset < dragLength;
            grabOffset = onThumb ? offset : dragLength/2;
            lastRequest = dragOrigin;
            dragging = true;
            Grid.Capture = true;
            if (!onThumb) DragTo(y);
            Invalidate();
        }
        internal void CancelDrag() {
            if (!dragging) return;
            dragging = false;
            if (Grid.Capture) Grid.Capture = false;
            Invalidate();
        }
        internal void DragTo(int coordinate) {
            int travel = TrackLength-dragLength;
            if (travel <= 0) return;
            int start = Math.Max(0,Math.Min(travel,coordinate-Inset-grabOffset));
            if (start == dragStart) return;
            InvalidateThumb(ThumbBounds);
            dragStart = start;
            InvalidateThumb(ThumbBounds);
            Grid.Update();
            int value = (int)Math.Round(dragMaximum * (double)start/travel);
            if (value == lastRequest) return;
            lastRequest = value;
            awaitingView = true;
            requestId++;
            // A downward drag advances the bottom of the starting viewport.
            // Its logical line count can change abruptly when a large fold leaves view.
            alignBottom = value > dragOrigin;
            pending = alignBottom ? value + dragPage - 1 : value;
            if (!sending) SendPositions();
        }
        async void SendPositions() {
            // A busy editor need only receive the latest outstanding pointer position.
            const string seek = @"local chan, win, buf, pos, align_bottom, request = ...
                local observer = package.loaded['madobe.vertical_scrollbar.'..chan]
                if observer then observer.scroll(win,buf,pos,align_bottom,request) end";
            sending = true;
            try {
                while (pending >= 0 && !Removed && !Grid.IsDisposed) {
                    int target = pending;
                    pending = -1;
                    var reply = engine.Call("nvim_exec_lua",seek,new object[]{channel,WindowId,buffer,target,alignBottom,requestId});
                    if (dragging) await Task.WhenAll(reply,Task.Delay(16));
                    else await reply;
                }
            } catch (IOException) {
                pending = -1;
                awaitingView = false;
                if (!Removed && !Grid.IsDisposed) Invalidate();
            }
            finally { sending = false; }
        }
    }
}
