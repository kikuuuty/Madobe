using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Text;
using System.Windows.Forms;

namespace Madobe {
    // Only the visible slice of the variable-length Win32 CANDIDATELIST is decoded.
    internal sealed class CandidatePage {
        public readonly string[] Items;
        public readonly int Start, Selected;
        const TextFormatFlags TextFlags = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
        struct TextRun {
            public string Text;
            public Font Font;
            public int Width;
        }
        TextRun[][] itemRuns;

        CandidatePage(string[] items,int start,int selected) {
            Items = items;
            Start = start;
            Selected = selected;
        }

        public static CandidatePage Decode(byte[] data,int length,int maxRows) {
            const int header = 24;
            if (length < header || length > data.Length || maxRows < 1) return null;
            int size = BitConverter.ToInt32(data,0);
            int count = BitConverter.ToInt32(data,8);
            int selected = BitConverter.ToInt32(data,12);
            int start = BitConverter.ToInt32(data,16);
            int pageSize = BitConverter.ToInt32(data,20);
            if (size < header || size > length || count < 1 || count > (size-header)/4 ||
                start < 0 || start >= count || pageSize < 0) return null;
            if (selected < 0 || selected >= count) selected = -1;

            if (pageSize == 0) pageSize = Math.Min(9,count);
            if (selected >= 0 && selected < count && (selected < start || selected-start >= pageSize))
                start = selected - selected % pageSize;
            int end = start + Math.Min(pageSize,count-start);
            if (end-start > maxRows) {
                start = Math.Min(end-maxRows,Math.Max(start,selected-maxRows+1));
                end = start + maxRows;
            }
            var items = new string[end-start];
            for (int i = 0; i < items.Length; i++) {
                int offset = BitConverter.ToInt32(data,header+(start+i)*4);
                if ((offset & 1) != 0 || offset < header+count*4 || offset > size-2) return null;
                int last = offset;
                while (last <= size-2 && (data[last] != 0 || data[last+1] != 0)) last += 2;
                if (last > size-2) return null;
                items[i] = Encoding.Unicode.GetString(data,offset,last-offset);
            }
            return new CandidatePage(items,start,selected);
        }

        public Rectangle Bounds(Size client,Point anchor,int cellHeight,int rowHeight,int width) {
            int height = Math.Min(client.Height,Items.Length*rowHeight+2);
            width = Math.Min(client.Width,width);
            int x = Math.Max(0,Math.Min(client.Width-width,anchor.X));
            int below = anchor.Y+cellHeight;
            int y = below+height <= client.Height ? below : Math.Max(0,anchor.Y-height);
            return new Rectangle(x,y,width,height);
        }

        public int Layout(GridFontSet fonts,int padding) {
            itemRuns = new TextRun[Items.Length][];
            int width = 0;
            for (int i=0; i<Items.Length; i++) {
                string item = Items[i];
                var runs = new List<TextRun>();
                var elements = StringInfo.GetTextElementEnumerator(item);
                Font font = null;
                int start = 0, advance = 0;
                while (elements.MoveNext()) {
                    var next = fonts.FontFor(FontStyle.Regular,elements.GetTextElement());
                    if (next == font) continue;
                    int index = elements.ElementIndex;
                    if (font != null) advance += AddRun(runs,item.Substring(start,index-start),font);
                    font = next;
                    start = index;
                }
                if (font != null) advance += AddRun(runs,item.Substring(start),font);
                itemRuns[i] = runs.ToArray();
                width = Math.Max(width,advance);
            }
            return width + 2*padding + 2;
        }

        static int AddRun(List<TextRun> runs,string text,Font font) {
            int width = TextRenderer.MeasureText(text,font,Size.Empty,TextFlags).Width;
            runs.Add(new TextRun { Text = text, Font = font, Width = width });
            return width;
        }

        public void Draw(Graphics g,Rectangle bounds,int rowHeight,int padding) {
            if (bounds.IsEmpty || bounds.Width < 2 || bounds.Height < 2) return;
            g.FillRectangle(SystemBrushes.Window,bounds);
            for (int i=0; i<Items.Length; i++) {
                var row = new Rectangle(bounds.X+1,bounds.Y+1+i*rowHeight,bounds.Width-2,rowHeight);
                bool active = Start+i == Selected;
                if (active) g.FillRectangle(SystemBrushes.Highlight,row);
                row.Inflate(-padding,0);
                var ink = active ? SystemColors.HighlightText : SystemColors.WindowText;
                foreach (var run in itemRuns[i]) {
                    if (row.Width <= 0) break;
                    TextRenderer.DrawText(g,run.Text,run.Font,row,ink,TextFlags | TextFormatFlags.VerticalCenter |
                        TextFormatFlags.EndEllipsis | TextFormatFlags.PreserveGraphicsClipping);
                    row.X += run.Width;
                    row.Width -= run.Width;
                }
            }
            g.DrawRectangle(SystemPens.WindowFrame,bounds.X,bounds.Y,bounds.Width-1,bounds.Height-1);
        }
    }
}
