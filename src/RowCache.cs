using System;
using System.Drawing;
using System.Runtime.InteropServices;

namespace Madobe {
    internal sealed partial class EditorGrid {
        // The bitmap contains only complete text rows. The caret, preedit, candidates
        // and scrollbar thumbs are painted on the destination and never move with it.
        sealed class RowCache : IDisposable {
            sealed class Slot {
                public Cell[] Cells;
                public int Hash;
                public long Used;
            }
            BufferedGraphicsContext context;
            BufferedGraphics surface;
            Slot[] slots;
            int[] sourceRows;
            Point[] wideCells;
            Size size;
            int rowHeight;
            long clock;

            bool Prepare(Graphics target,int width,int height,int visibleRows) {
                var next = new Size(width,visibleRows*height);
                if (surface != null && size == next && rowHeight == height) return true;
                Dispose();
                context = new BufferedGraphicsContext { MaximumBuffer = next };
                try { surface = context.Allocate(target,new Rectangle(Point.Empty,next)); }
                catch (OutOfMemoryException) { Dispose(); return false; }
                size = next;
                rowHeight = height;
                slots = new Slot[visibleRows];
                sourceRows = new int[visibleRows];
                for (int i=0; i<slots.Length; i++) slots[i] = new Slot();
                return true;
            }

            public void Clear() {
                if (slots != null) foreach (var slot in slots) slot.Used = 0;
                wideCells = null;
            }
            public void Dispose() {
                if (surface != null) surface.Dispose();
                if (context != null) context.Dispose();
                surface = null;
                context = null;
                slots = null;
                sourceRows = null;
                wideCells = null;
            }

            static int Hash(Cell[,] cells,int row) {
                unchecked {
                    int hash = 0;
                    for (int c=0; c<cells.GetLength(1); c++) {
                        var cell = cells[row,c];
                        hash = (hash*31+cell.Style)*31 + (cell.Text == null ? 0 : cell.Text.GetHashCode());
                    }
                    return hash;
                }
            }
            static bool Matches(Cell[] saved,Cell[,] cells,int row) {
                if (saved.Length != cells.GetLength(1)) return false;
                for (int c=0; c<saved.Length; c++)
                    if (saved[c].Style != cells[row,c].Style || saved[c].Text != cells[row,c].Text) return false;
                return true;
            }

            int GetSlot(EditorGrid grid,int row,bool drawMissing) {
                int width = grid.cells.GetLength(1);
                int hash = Hash(grid.cells,row);
                int index = 0;
                bool found = false;
                for (int i=0; i<slots.Length; i++) {
                    var slot = slots[i];
                    if (slot.Used != 0 && slot.Hash == hash && Matches(slot.Cells,grid.cells,row)) {
                        index = i;
                        found = true;
                        break;
                    }
                    if (slot.Used < slots[index].Used) index = i;
                }
                if (!found && !drawMissing) return -1;
                var entry = slots[index];
                int y = index*rowHeight;
                if (!found) {
                    entry.Used = 0;
                    var canvas = surface.Graphics;
                    using (var brush = new SolidBrush(grid.back)) canvas.FillRectangle(brush,0,y,size.Width,rowHeight);
                    grid.PaintRow(canvas,row,y,0,false,this);
                    if (entry.Cells == null || entry.Cells.Length != width) entry.Cells = new Cell[width];
                    for (int c=0; c<width; c++) entry.Cells[c] = grid.cells[row,c];
                    entry.Hash = hash;
                }
                entry.Used = ++clock;
                return index;
            }

            // A wide character is drawn in isolation. Reuse its pixels from
            // another complete row, without allocating a second bitmap.
            public bool CopyWideCell(Cell cell,int column,Rectangle rect) {
                if (rect.Right > size.Width) return false;
                if (wideCells == null) wideCells = new Point[2048];
                int index = (cell.Text.GetHashCode() ^ cell.Style) & (wideCells.Length-1);
                Point source = wideCells[index];
                var slot = slots[source.Y];
                int x = source.X;
                // Locations are hints: collisions and recycled slots are fine.
                // GetSlot leaves the row being drawn marked unused.
                if (slot.Used != 0 && x+1 < slot.Cells.Length && slot.Cells[x].Text == cell.Text &&
                    slot.Cells[x].Style == cell.Style && slot.Cells[x+1].Text == "") {
                    var canvas = surface.Graphics;
                    IntPtr dc = canvas.GetHdc();
                    try {
                        return BitBlt(dc,rect.X,rect.Y,rect.Width,rect.Height,dc,
                            x*(rect.Width/2),source.Y*rowHeight,0x00cc0020);
                    } finally { canvas.ReleaseHdc(dc); }
                }
                wideCells[index] = new Point(column,rect.Top/rowHeight);
                return false;
            }

            public bool Paint(EditorGrid grid,Graphics target,Rectangle clip,int first,int last) {
                int visibleRows = Math.Min(grid.cells.GetLength(0),(grid.Height-1)/grid.ch+1);
                if (!Prepare(target,grid.ClientSize.Width,grid.ch,visibleRows)) return false;
                // Touch existing rows before replacing any slots. Otherwise
                // several new rows at the top evict the rows just below them.
                for (int r=first; r<last; r++) sourceRows[r] = GetSlot(grid,r,false);
                for (int r=first; r<last; r++)
                    if (sourceRows[r] < 0) sourceRows[r] = GetSlot(grid,r,true);

                // Scrolls usually move a contiguous band. Copy it with one GDI call,
                // splitting only where the cached rows are physically separated.
                IntPtr src = surface.Graphics.GetHdc();
                try {
                    IntPtr dst = target.GetHdc();
                    try {
                        for (int r=first; r<last;) {
                            int end = r+1;
                            while (end<last && sourceRows[end] == sourceRows[end-1]+1) end++;
                            int top = Math.Max(clip.Top,r*rowHeight);
                            int bottom = Math.Min(clip.Bottom,end*rowHeight);
                            int sourceY = sourceRows[r]*rowHeight + top-r*rowHeight;
                            if (!BitBlt(dst,clip.Left,top,clip.Width,bottom-top,src,clip.Left,sourceY,0x00cc0020)) return false;
                            r = end;
                        }
                    } finally { target.ReleaseHdc(dst); }
                } finally { surface.Graphics.ReleaseHdc(src); }
                return true;
            }
            [DllImport("gdi32")]
            static extern bool BitBlt(IntPtr dst,int x,int y,int width,int height,IntPtr src,int sx,int sy,int operation);
        }
    }
}
