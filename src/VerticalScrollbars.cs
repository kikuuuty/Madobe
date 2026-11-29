using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace Madobe {
    internal sealed partial class EditorGrid {
        protected override AccessibleObject CreateAccessibilityInstance() { return new GridAccessibility(this); }

        sealed class GridAccessibility : ControlAccessibleObject {
            readonly EditorGrid grid;
            internal GridAccessibility(EditorGrid grid) : base(grid) { this.grid = grid; }
            public override int GetChildCount() {
                return grid.Scrollbars == null ? base.GetChildCount() : grid.Scrollbars.Bars.Count(b => !b.Bounds.IsEmpty);
            }
            public override AccessibleObject GetChild(int index) {
                if (grid.Scrollbars == null) return base.GetChild(index);
                var bar = grid.Scrollbars.Bars.Where(b => !b.Bounds.IsEmpty).ElementAtOrDefault(index);
                return bar == null ? null : bar.Accessibility;
            }
            public override AccessibleObject HitTest(int x,int y) {
                var point = grid.PointToClient(new Point(x,y));
                if (grid.Scrollbars == null || !grid.ClientRectangle.Contains(point)) return base.HitTest(x,y);
                var bar = grid.Scrollbars.HitTest(point);
                return bar == null ? this : bar.Accessibility;
            }
        }
    }

    internal sealed class VerticalScrollbars {
        readonly EditorGrid grid;
        readonly Nvim engine;
        readonly int channel;
        readonly Dictionary<int,EditorScrollBar> bars = new Dictionary<int,EditorScrollBar>();
        Rectangle[] covers = new Rectangle[0];

        EditorScrollBar hovered, captured;
        internal IEnumerable<EditorScrollBar> Bars { get { return bars.Values; } }

        internal VerticalScrollbars(EditorGrid grid,Nvim engine,int channel) {
            this.grid = grid;
            this.engine = engine;
            this.channel = channel;
            grid.GeometryChanged += Layout;
        }

        internal void SetViews(object[] panes,object[] occlusions) {
            var removed = new HashSet<int>(bars.Keys);
            foreach (object[] pane in panes) {
                // Window, buffer, offset, page, extent, drag acknowledgement, text row, right column, text height, outer edge.
                int win = Convert.ToInt32(pane[0]);
                EditorScrollBar bar;
                if (!bars.TryGetValue(win,out bar)) {
                    bar = new EditorScrollBar(grid,engine,channel,win);
                    bars.Add(win,bar);
                }
                removed.Remove(win);
                bar.TrackCells = new Rectangle(Convert.ToInt32(pane[7]),Convert.ToInt32(pane[6]),1,Convert.ToInt32(pane[8]));
                bar.AtRightEdge = (bool)pane[9];
                bar.SetView(Convert.ToInt32(pane[1]),Convert.ToInt32(pane[2]),Convert.ToInt32(pane[3]),
                    Convert.ToInt32(pane[4]),Convert.ToInt32(pane[5]));
            }
            foreach (int win in removed) {
                bars[win].Remove();
                bars.Remove(win);
            }
            var nextCovers = Array.ConvertAll(occlusions,item => {
                var rect = (object[])item;
                return new Rectangle(Convert.ToInt32(rect[1]),Convert.ToInt32(rect[0]),Convert.ToInt32(rect[3]),Convert.ToInt32(rect[2]));
            });
            bool coversChanged = covers.Length != nextCovers.Length;
            for (int i=0; !coversChanged && i<covers.Length; i++) coversChanged = covers[i] != nextCovers[i];
            covers = nextCovers;
            Layout();
            if (coversChanged)
                foreach (var bar in bars.Values)
                    if (!bar.Bounds.IsEmpty) grid.Invalidate(bar.Bounds);
            if (hovered != null && (hovered.Removed || !hovered.NeedsScroll)) SetHover(null);
        }

        void Layout() {
            if (grid.Disposing) return;
            Size cell = grid.CellSize;
            int railWidth = Math.Max(1,(int)Math.Round(12 * grid.DeviceDpi / 96.0));
            foreach (var bar in bars.Values) {
                if (!bar.NeedsScroll) { bar.SetBounds(Rectangle.Empty); continue; }
                Rectangle track = bar.TrackCells;
                int x = track.X*cell.Width;
                // Leave part of the separator available for resizing adjacent splits.
                int width = Math.Max(1,cell.Width - Math.Max(2,cell.Width/3));
                if (bar.AtRightEdge) {
                    // Use leftover pixels first and keep the center of the last text cell clickable.
                    int right = track.X >= grid.Columns ? grid.ClientSize.Width : Math.Min(grid.ClientSize.Width,x+railWidth);
                    width = Math.Max(1,Math.Min(railWidth,right-x+(cell.Width-1)/2));
                    x = right-width;
                }
                var bounds = new Rectangle(x,track.Y*cell.Height,width,track.Height*cell.Height);
                bar.SetBounds(Rectangle.Intersect(grid.ClientRectangle,bounds));
            }
        }

        bool Covered(int col,int row) {
            foreach (var cover in covers)
                if (cover.Contains(col,row)) return true;
            return false;
        }

        // Only the last run's background can extend into an outer rail. Its ink still
        // uses the original cell bounds, including the second cell of a wide glyph.
        internal Rectangle OuterRail(int row,int columns) {
            foreach (var bar in bars.Values) {
                var track = bar.TrackCells;
                if (bar.AtRightEdge && !bar.Bounds.IsEmpty && track.X == columns &&
                    row >= track.Top && row < track.Bottom && !Covered(columns-1,row))
                    return bar.Bounds;
            }
            return Rectangle.Empty;
        }

        internal void Paint(Graphics g,Rectangle dirty) {
            Size cell = grid.CellSize;
            foreach (var bar in bars.Values) {
                var area = Rectangle.Intersect(dirty,bar.Bounds);
                if (area.Width <= 0 || area.Height <= 0) continue;
                var state = g.Save();
                try {
                    g.IntersectClip(area);
                    foreach (var cover in covers)
                        g.ExcludeClip(new Rectangle(cover.X*cell.Width,cover.Y*cell.Height,cover.Width*cell.Width,cover.Height*cell.Height));
                    int textRight = bar.TrackCells.X*cell.Width;
                    if (bar.AtRightEdge && textRight > area.Left) {
                        int end = Math.Min(area.Right,textRight);
                        for (int r=area.Top/cell.Height; r<=(area.Bottom-1)/cell.Height; r++)
                            if (grid.OccupiedEdgeCell(r,bar.TrackCells.X-1))
                                g.ExcludeClip(new Rectangle(area.Left,r*cell.Height,end-area.Left,cell.Height));
                    }
                    using (var brush = new SolidBrush(grid.BackColor)) g.FillRectangle(brush,area);
                    bar.DrawThumb(g);
                } finally { g.Restore(state); }
            }
        }

        internal EditorScrollBar HitTest(Point point) {
            Size cell = grid.CellSize;
            foreach (var bar in bars.Values) {
                if (!bar.Bounds.Contains(point)) continue;
                int col = point.X/cell.Width, row = point.Y/cell.Height;
                if (Covered(col,row) || (bar.AtRightEdge && col < bar.TrackCells.X && grid.OccupiedEdgeCell(row,col)))
                    return null;
                return bar;
            }
            return null;
        }

        void SetHover(EditorScrollBar next) {
            if (hovered == next) return;
            if (hovered != null) hovered.Hover(false);
            hovered = next;
            if (next != null) next.Hover(true);
            grid.Cursor = next == null ? Cursors.IBeam : Cursors.Default;
        }
        internal bool Press(MouseEventArgs e) {
            if (e.Button != MouseButtons.Left) return false;
            var bar = HitTest(e.Location);
            if (bar == null) return false;
            SetHover(bar);
            captured = bar;
            bar.BeginDrag(e.Y-bar.Bounds.Top);
            return true;
        }
        internal bool Move(MouseEventArgs e) {
            if (captured != null && captured.Dragging) {
                captured.DragTo(e.Y-captured.Bounds.Top);
                return true;
            }
            if (e.Button == MouseButtons.None) SetHover(HitTest(e.Location));
            return false;
        }
        internal void Release(MouseEventArgs e) {
            if (captured == null || !captured.Dragging) return;
            captured.DragTo(e.Y-captured.Bounds.Top);
            EndCapture();
            SetHover(HitTest(e.Location));
        }
        internal void EndCapture() {
            var bar = captured;
            captured = null;
            if (bar != null) bar.CancelDrag();
        }
        internal void Leave() { SetHover(null); }
    }
}
