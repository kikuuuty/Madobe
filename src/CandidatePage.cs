using System;
using System.Drawing;
using System.Text;
using System.Windows.Forms;

namespace Madobe {
    // Only the visible slice of the variable-length Win32 CANDIDATELIST is decoded.
    internal sealed class CandidatePage {
        public readonly string[] Items;
        public readonly int Start, Selected;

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

        public int MeasureWidth(Font font,int padding) {
            int width = 0;
            foreach (string item in Items) {
                var size = TextRenderer.MeasureText(item,font,Size.Empty,TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
                width = Math.Max(width,size.Width);
            }
            return width + 2*padding + 2;
        }

        public void Draw(Graphics g,Rectangle bounds,Font font,int rowHeight,int padding) {
            if (bounds.IsEmpty || bounds.Width < 2 || bounds.Height < 2) return;
            g.FillRectangle(SystemBrushes.Window,bounds);
            for (int i=0; i<Items.Length; i++) {
                var row = new Rectangle(bounds.X+1,bounds.Y+1+i*rowHeight,bounds.Width-2,rowHeight);
                bool active = Start+i == Selected;
                if (active) g.FillRectangle(SystemBrushes.Highlight,row);
                row.Inflate(-padding,0);
                if (row.Width > 0) TextRenderer.DrawText(g,Items[i],font,row,
                    active ? SystemColors.HighlightText : SystemColors.WindowText,
                    TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix |
                    TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.PreserveGraphicsClipping);
            }
            g.DrawRectangle(SystemPens.WindowFrame,bounds.X,bounds.Y,bounds.Width-1,bounds.Height-1);
        }
    }
}
