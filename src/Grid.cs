using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;

namespace Madobe {
    internal sealed partial class EditorGrid : Control {
        struct Cell { public string Text; public int Style; }
        enum UnderlineStyle { None, Single, Curl, Double, Dotted, Dashed }
        sealed class Style {
            public Color Fore, Back, Special;
            public bool Reverse, Strikethrough;
            public UnderlineStyle Underline;
            public FontStyle FontStyle;
        }
        readonly RowCache paintedRows = new RowCache();
        readonly WindowPresenter presenter = new WindowPresenter();
        internal void EnableFlipPresentation() {
            presenter.EnableFlip();
            Invalidate();
        }
        Cell[,] cells = new Cell[1,1];
        // Only cell text, highlight IDs and grid width determine the ASCII spans.
        List<string>[] asciiRuns = new List<string>[1];
        readonly StringBuilder runText = new StringBuilder();
        readonly Dictionary<int,Style> styles = new Dictionary<int,Style>();
        readonly GridFontSet fonts = new GridFontSet();
        string nvimFont = "", fontOverride;
        internal string NvimFont { get { return nvimFont; } }
        internal event Action NvimFontChanged;
        readonly Dictionary<FontStyle,bool> fixedPitchStyles = new Dictionary<FontStyle,bool>();
        readonly Dictionary<KeyValuePair<UnderlineStyle,Color>,TextureBrush> underlineBrushes =
            new Dictionary<KeyValuePair<UnderlineStyle,Color>,TextureBrush>();
        struct Damage {
            public int First, End;
            public void Include(Damage other) {
                First = Math.Min(First,other.First);
                End = Math.Max(End,other.End);
            }
        }
        readonly Dictionary<int,Damage> dirtyRows = new Dictionary<int,Damage>();
        Color fore = Color.FromArgb(219,227,237), back = Color.FromArgb(20,22,26);
        internal Color DefaultForeground { get { return fore; } }
        internal static readonly Color DefaultFullWidthCursor = Color.FromArgb(255,180,84);
        Color halfWidthCursor = Color.Empty, fullWidthCursor = DefaultFullWidthCursor;
        bool fullWidthInput;
        Color ImeCursorColor { get { return fullWidthInput ? fullWidthCursor : halfWidthCursor; } }
        int row, col, cw = 9, ch = 21;
        int lineThickness = 1, underlineY;
        int lineSpace;
        bool dirtyAll = true, nativeMouse, busy;
        int wheelRemainder;
        Keys wheelModifiers;
        bool mouseHide = true;
        bool ligatures = true;
        Point? hiddenPointerAt;
        string cursorShape = "block";
        int cursorMode, cursorPercentage;
        readonly Timer blinkTimer = new Timer();
        int blinkWait, blinkOn, blinkOff;
        bool blinkHidden;
        object[] cursorStyles = new object[0];
        public Nvim Engine;
        internal VerticalScrollbars Scrollbars;
        bool receivedGridLine;
        readonly TaskCompletionSource<bool> firstFrame = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task FirstFrame { get { return firstFrame.Task; } }
        public event Action GeometryChanged;
        public event Action<string> TitleChanged;
        internal Size CellSize { get { return new Size(cw,ch); } }
        public int Columns { get { return Math.Max(12,ClientSize.Width / cw); } }
        public int Rows { get { return Math.Max(3,ClientSize.Height / ch); } }
        public EditorGrid() {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.Opaque |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.Selectable,true);
            BackColor = back; TabStop = true; Cursor = Cursors.IBeam;
            ImeMode = ImeMode.Disable;
            blinkTimer.Tick += (o,e) => {
                blinkHidden = !blinkHidden;
                blinkTimer.Interval = blinkHidden ? blinkOff : blinkOn;
                InvalidateCursor();
            };
        }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); MeasureGrid(); }
        protected override void OnHandleDestroyed(EventArgs e) {
            presenter.Dispose();
            base.OnHandleDestroyed(e);
        }
        internal void SetFontOverride(string value) {
            fontOverride = value;
            ApplyFont();
        }
        void ApplyFont() {
            if (fonts.Configure(fontOverride ?? nvimFont)) MeasureGrid();
        }
        public void MeasureGrid() {
            if (!IsHandleCreated) return;
            using (var g = CreateGraphics()) {
                fonts.Rebuild(g.DpiY);
                var normal = fonts.Primary.Faces[FontStyle.Regular];
                var size = TextRenderer.MeasureText(g,"M",normal,Size.Empty,TextFormatFlags.NoPadding);
                cw = Math.Max(1,size.Width);
                ch = Math.Max(1,size.Height + (int)Math.Round(lineSpace*g.DpiY/96));
                lineThickness = Math.Max(1,Math.Min(ch/4,(int)Math.Round(normal.Size / 16f)));
                // TextRenderer centers the font vertically within the row, including extra linespace.
                underlineY = Math.Max(0,Math.Min(ch-lineThickness,(ch+size.Height)/2-2*lineThickness));
                ClearUnderlineBrushes();
                fixedPitchStyles.Clear();
            }
            paintedRows.Clear();
            pageRows = 0;
            Invalidate(); PositionIme();
            if (GeometryChanged != null) GeometryChanged();
        }
        protected override void OnSizeChanged(EventArgs e) {
            base.OnSizeChanged(e);
            PositionIme();
            if (GeometryChanged != null) GeometryChanged();
        }
        static int I(object x) { return Convert.ToInt32(x); }
        static Color Rgb(object value) {
            int n = I(value);
            return n < 0 ? Color.Empty : Color.FromArgb((n>>16)&255,(n>>8)&255,n&255);
        }
        static Color Attr(Dictionary<string,object> map,string key) { return map.ContainsKey(key) ? Rgb(map[key]) : Color.Empty; }
        static bool Flag(Dictionary<string,object> map,string key) { return map.ContainsKey(key) && Object.Equals(map[key],true); }
        static UnderlineStyle ReadUnderline(Dictionary<string,object> map) {
            if (Flag(map,"undercurl")) return UnderlineStyle.Curl;
            if (Flag(map,"underdouble")) return UnderlineStyle.Double;
            if (Flag(map,"underdotted")) return UnderlineStyle.Dotted;
            if (Flag(map,"underdashed")) return UnderlineStyle.Dashed;
            return Flag(map,"underline") ? UnderlineStyle.Single : UnderlineStyle.None;
        }
        void SetCell(int r,int c,Cell value) {
            if (asciiRuns[r] != null && (cells[r,c].Style != value.Style || cells[r,c].Text != value.Text))
                asciiRuns[r] = null;
            cells[r,c] = value;
        }
        void Mark(int r,int first = 0,int end = Int32.MaxValue) {
            if (r < 0 || r >= cells.GetLength(0)) return;
            var area = new Damage { First=first, End=end };
            Damage old;
            if (dirtyRows.TryGetValue(r,out old)) area.Include(old);
            dirtyRows[r] = area;
        }
        int DamageStart(int r,int x) {
            if (x <= 0 || x >= cells.GetLength(1)) return 0;
            // A continuation cell can turn the preceding glyph into a wide
            // one. An edit can also reshape the entire preceding ASCII run.
            if (cells[r,x-1].Text == "") return x;
            int first = x-1;
            if (ligatures && SingleAscii(cells[r,first].Text))
                while (first > 0 && cells[r,first-1].Style == cells[r,first].Style &&
                    SingleAscii(cells[r,first-1].Text)) first--;
            return first;
        }
        int DamageEnd(int r,int x) {
            // The untouched suffix may join or split an ASCII ligature, or
            // contain the second half of the last updated cell.
            int width = cells.GetLength(1);
            if (x >= width) return width;
            if (cells[r,x].Text == "") return x+1;
            if (!ligatures || !SingleAscii(cells[r,x].Text)) return x;
            int end = x+1;
            while (end < width && cells[r,end].Style == cells[r,x].Style &&
                SingleAscii(cells[r,end].Text)) end++;
            return end;
        }
        void InvalidateCursor() {
            // Preedit can shift horizontally at the window edge, but stays on one grid row.
            Invalidate(new Rectangle(0,PreeditOrigin().Y,Width,ch));
        }
        internal static Color ParseColor(object value,Color fallback) {
            string hex = value as string;
            int rgb;
            if (hex == null || hex.Length != 7 || hex[0] != '#' ||
                !Int32.TryParse(hex.Substring(1),NumberStyles.AllowHexSpecifier,CultureInfo.InvariantCulture,out rgb))
                return fallback;
            return Rgb(rgb);
        }
        public void SetCursorColors(object halfWidth,object fullWidth) {
            halfWidthCursor = ParseColor(halfWidth,Color.Empty);
            fullWidthCursor = ParseColor(fullWidth,DefaultFullWidthCursor);
            InvalidateCursor();
        }
        public void Redraw(object[] batch) {
            foreach (object[] group in batch) {
                string name = (string)group[0];
                for (int j=1; j<group.Length; j++) UpdateGrid(name,(object[])group[j]);
            }
        }
        void UpdateGrid(string name,object[] p) {
            switch (name) {
                case "set_title":
                    if (TitleChanged != null) TitleChanged((string)p[0]);
                    break;
                case "option_set":
                    if ((string)p[0] == "mousehide") {
                        mouseHide = (bool)p[1];
                        if (!mouseHide) ShowMousePointer();
                    }
                    if ((string)p[0] == "ambiwidth" || (string)p[0] == "emoji") RemeasurePreedit();
                    if ((string)p[0] == "guifont" && nvimFont != (string)p[1]) {
                        nvimFont = (string)p[1];
                        ApplyFont();
                        if (NvimFontChanged != null) NvimFontChanged();
                    }
                    if ((string)p[0] == "linespace" && I(p[1]) != lineSpace) {
                        lineSpace = Math.Max(-20,Math.Min(100,I(p[1])));
                        MeasureGrid();
                    }
                    break;
                case "grid_resize":
                    int w = I(p[1]), h = I(p[2]);
                    if (h != cells.GetLength(0) || w != cells.GetLength(1)) {
                        var next = new Cell[h,w];
                        for (int r=0; r<Math.Min(h,cells.GetLength(0)); r++)
                            for (int c=0; c<Math.Min(w,cells.GetLength(1)); c++) next[r,c] = cells[r,c];
                        if (w == cells.GetLength(1)) Array.Resize(ref asciiRuns,h);
                        else asciiRuns = new List<string>[h];
                        cells = next;
                    }
                    dirtyAll = true; break;
                case "grid_clear":
                    Array.Clear(cells,0,cells.Length);
                    Array.Clear(asciiRuns,0,asciiRuns.Length);
                    dirtyAll = true; break;
                case "grid_cursor_goto":
                    if (row != I(p[1]) || col != I(p[2])) {
                        Mark(row,col,col+2);
                        row = I(p[1]); col = I(p[2]);
                        Mark(row,col,col+2);
                        RestartCursorBlink();
                        RemeasurePreedit();
                    }
                    break;
                case "grid_line":
                    int y = I(p[1]), x = I(p[2]), hl = 0;
                    if (y < 0 || y >= cells.GetLength(0)) break;
                    int from = DamageStart(y,x);
                    foreach (object[] cell in (object[])p[3]) {
                        if (cell.Length >= 2) hl = I(cell[1]);
                        int repeat = cell.Length > 2 ? I(cell[2]) : 1;
                        var value = new Cell { Text = (string)cell[0], Style = hl };
                        for (int i=0; i<repeat && x<cells.GetLength(1); i++,x++) SetCell(y,x,value);
                    }
                    Mark(y,from,DamageEnd(y,x));
                    receivedGridLine = true;
                    break;
                case "grid_scroll":
                    int top = I(p[1]), bot = I(p[2]), left = I(p[3]), right = I(p[4]), dy = I(p[5]), dx = I(p[6]);
                    bool wholeRows = left == 0 && right == cells.GetLength(1) && dx == 0;
                    paintedRows.ScrollHint = wholeRows ? dy : 0;
                    for (int ri=top; ri<bot; ri++) {
                        int r = dy < 0 ? bot-1-(ri-top) : ri;
                        int source = r+dy;
                        if (wholeRows && source>=top && source<bot) {
                            Array.Copy(cells,source*right,cells,r*right,right);
                            asciiRuns[r] = asciiRuns[source];
                        } else {
                            for (int ci=left; ci<right; ci++) {
                                int c = dx < 0 ? right-1-(ci-left) : ci;
                                SetCell(r,c,source>=top && source<bot && c+dx>=left && c+dx<right ? cells[source,c+dx] : new Cell());
                            }
                        }
                        Mark(r);
                    }
                    break;
                case "default_colors_set":
                    var fg = Rgb(p[0]); var bg = Rgb(p[1]);
                    if (!fg.IsEmpty) fore = fg;
                    if (!bg.IsEmpty) back = BackColor = bg;
                    paintedRows.Clear();
                    dirtyAll = true; break;
                case "hl_attr_define":
                    if (styles.ContainsKey(I(p[0]))) { paintedRows.Clear(); dirtyAll = true; }
                    var map = (Dictionary<string,object>)p[1];
                    styles[I(p[0])] = new Style { Fore = Attr(map,"foreground"), Back = Attr(map,"background"),
                        Special = Attr(map,"special"), Reverse = Flag(map,"reverse") || Flag(map,"standout"),
                        FontStyle = (Flag(map,"bold") ? FontStyle.Bold : 0) | (Flag(map,"italic") ? FontStyle.Italic : 0),
                        Underline = ReadUnderline(map), Strikethrough = Flag(map,"strikethrough") };
                    break;
                case "mode_info_set":
                    cursorStyles = (bool)p[0] ? (object[])p[1] : Array.Empty<object>();
                    ApplyCursorStyle(cursorMode); break;
                case "mode_change":
                    SetEditorImeMode((string)p[0]);
                    ApplyCursorStyle(I(p[1])); break;
                case "mouse_on": nativeMouse = true; break;
                case "mouse_off": nativeMouse = false; wheelRemainder = 0; break;
                case "busy_start": busy = true; RestartCursorBlink(); Mark(row); break;
                case "busy_stop": busy = false; RestartCursorBlink(); Mark(row); break;
                case "flush":
                    if (dirtyAll || ImeActive) Invalidate();
                    else foreach (var dirty in dirtyRows) {
                        int r = dirty.Key;
                        if (dirtyRows.ContainsKey(r-1)) continue;
                        int end = r+1;
                        Damage area = dirty.Value, next;
                        while (dirtyRows.TryGetValue(end,out next)) {
                            area.Include(next);
                            end++;
                        }
                        int start = area.First*cw;
                        int limit = area.End >= cells.GetLength(1) ? Width : Math.Min(Width,area.End*cw);
                        if (start < limit) Invalidate(new Rectangle(start,r*ch,limit-start,(end-r)*ch));
                    }
                    dirtyAll = false; dirtyRows.Clear();
                    PositionIme();
                    // A bootstrap flush may only set options and allocate an empty grid.
                    if (receivedGridLine && !FirstFrame.IsCompleted) firstFrame.SetResult(true);
                    break;
            }
        }
        static int CursorNumber(Dictionary<string,object> info,string key) {
            object value;
            return info != null && info.TryGetValue(key,out value) ? I(value) : 0;
        }
        void ApplyCursorStyle(int mode) {
            var info = mode >= 0 && mode < cursorStyles.Length ? cursorStyles[mode] as Dictionary<string,object> : null;
            cursorShape = info != null && info.ContainsKey("cursor_shape") ? (string)info["cursor_shape"] : "block";
            cursorPercentage = Math.Max(0,Math.Min(100,CursorNumber(info,"cell_percentage")));
            Mark(row);
            int wait = CursorNumber(info,"blinkwait"), on = CursorNumber(info,"blinkon"), off = CursorNumber(info,"blinkoff");
            if (mode == cursorMode && wait == blinkWait && on == blinkOn && off == blinkOff) return;
            cursorMode = mode;
            blinkWait = wait; blinkOn = on; blinkOff = off;
            RestartCursorBlink();
        }
        void RestartCursorBlink() {
            blinkTimer.Stop();
            if (blinkHidden) {
                blinkHidden = false;
                InvalidateCursor();
            }
            if (blinkWait > 0 && blinkOn > 0 && blinkOff > 0 && !busy && Focused && !Disposing) {
                blinkTimer.Interval = blinkWait;
                blinkTimer.Start();
            }
        }
        int CursorThickness(int extent) { return Math.Max(1,(extent*cursorPercentage+50)/100); }
        public void SetLigatures(bool enabled) {
            if (ligatures == enabled) return;
            ligatures = enabled;
            paintedRows.Clear();
            Invalidate();
        }
        const TextFormatFlags TextFlags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.PreserveGraphicsClipping;
        bool FitsAsciiCells(Graphics g,FontStyle style) {
            // Only the unshaped GDI path needs this check. The bootstrap
            // font may be replaced by 'guifont' before it draws any text.
            bool fits;
            if (fixedPitchStyles.TryGetValue(style,out fits)) return fits;
            var font = fonts.Primary.Faces[style];
            for (char c=' '; c<127; c++) {
                if (TextRenderer.MeasureText(g,c.ToString(),font,Size.Empty,TextFlags).Width != cw)
                    return fixedPitchStyles[style] = false;
            }
            return fixedPitchStyles[style] = true;
        }
        static bool SingleAscii(string text) { return text==null || (text.Length==1 && text[0]>=' ' && text[0]<127); }
        string GetAsciiRun(int r,int start,int index) {
            // Paint visits runs from the first column, including when only part of a row is exposed.
            var runs = asciiRuns[r];
            if (runs == null) asciiRuns[r] = runs = new List<string>();
            if (index < runs.Count) return runs[index];

            int width = cells.GetLength(1);
            var first = cells[r,start];
            string text = first.Text ?? " ";
            runText.Clear().Append(text);
            for (int c=start+1; c<width; c++) {
                var next = cells[r,c];
                if (next.Style != first.Style || !SingleAscii(next.Text)) break;
                if (c+1<width && cells[r,c+1].Text == "") break;
                runText.Append(next.Text ?? " ");
            }
            if (runText.Length > 1) text = runText.ToString();
            runs.Add(text);
            return text;
        }
        void ClearUnderlineBrushes() {
            foreach (var brush in underlineBrushes.Values) brush.Dispose();
            underlineBrushes.Clear();
        }
        TextureBrush UnderlineBrush(UnderlineStyle style,Color color) {
            var key = new KeyValuePair<UnderlineStyle,Color>(style,color);
            TextureBrush brush;
            if (underlineBrushes.TryGetValue(key,out brush)) return brush;
            if (underlineBrushes.Count >= 32) ClearUnderlineBrushes();
            // Anchor each repeating pattern at the grid origin across glyph runs and cursor redraws.
            int markWidth = style == UnderlineStyle.Dotted ? lineThickness : 3*lineThickness;
            int period = style == UnderlineStyle.Curl ? 8*lineThickness : markWidth+lineThickness;
            using (var tile = new Bitmap(period,ch)) {
                using (var canvas = Graphics.FromImage(tile)) {
                    if (style == UnderlineStyle.Curl) {
                        int halfWave = period/2;
                        float low = underlineY+(lineThickness-1)/2f, high = Math.Max(0,low-2*lineThickness);
                        canvas.SmoothingMode = SmoothingMode.AntiAlias;
                        using (var pen = new Pen(color,lineThickness))
                            canvas.DrawCurve(pen,new[]{new PointF(-halfWave,low),new PointF(0,high),new PointF(halfWave,low),
                                new PointF(2*halfWave,high),new PointF(3*halfWave,low)});
                    } else using (var ink = new SolidBrush(color))
                        canvas.FillRectangle(ink,0,underlineY,markWidth,lineThickness);
                }
                brush = new TextureBrush(tile,WrapMode.Tile);
            }
            underlineBrushes.Add(key,brush);
            return brush;
        }
        void DrawDecorations(Graphics g,Rectangle rect,Style style,Color foreground) {
            Color ink = style.Special.IsEmpty ? foreground : style.Special;
            if (style.Underline == UnderlineStyle.Curl || style.Underline == UnderlineStyle.Dotted || style.Underline == UnderlineStyle.Dashed) {
                int top = Math.Max(0,underlineY-2*lineThickness-1);
                int bottom = Math.Min(ch,underlineY+lineThickness+1);
                g.FillRectangle(UnderlineBrush(style.Underline,ink),rect.Left,rect.Top+top,rect.Width,bottom-top);
                if (!style.Strikethrough) return;
            }
            using (var brush = new SolidBrush(ink)) {
                if (style.Strikethrough)
                    g.FillRectangle(brush,rect.Left,rect.Top+(ch-lineThickness)/2,rect.Width,lineThickness);
                if (style.Underline == UnderlineStyle.Single || style.Underline == UnderlineStyle.Double)
                    g.FillRectangle(brush,rect.Left,rect.Top+underlineY,rect.Width,lineThickness);
                if (style.Underline == UnderlineStyle.Double && underlineY >= 2*lineThickness)
                    g.FillRectangle(brush,rect.Left,rect.Top+underlineY-2*lineThickness,rect.Width,lineThickness);
            }
        }
        void DrawCellText(Graphics g,string text,FontStyle style,Rectangle rect,Color ink,bool asciiRun = false) {
            if (String.IsNullOrWhiteSpace(text)) return;
            TextRenderer.DrawText(g,text,fonts.FontFor(style,text,asciiRun),rect,ink,TextFlags);
        }
        void DrawBlockCursor(Graphics g,Rectangle runRect,LigatureFont.Run shaped,bool wide,Style style,Color fg,Color bg) {
            var caret = new Rectangle(col*cw,runRect.Top,wide ? 2*cw : cw,ch);
            Color cursorColor = ImeCursorColor;
            Color fill = cursorColor.IsEmpty ? fg : cursorColor;
            Color ink = cursorColor.IsEmpty ? bg :
                (299*fill.R + 587*fill.G + 114*fill.B >= 128000 ? Color.Black : Color.White);
            using (var b = new SolidBrush(fill)) g.FillRectangle(b,caret);
            // Clip the original glyphs so moving into a ligature only recolors one cell.
            if (shaped == null || !shaped.Draw(g,runRect,caret,ink))
                DrawCellText(g,cells[row,col].Text,style == null ? FontStyle.Regular : style.FontStyle,caret,ink);
            if (style != null && (style.Underline != UnderlineStyle.None || style.Strikethrough))
                DrawDecorations(g,caret,style,ink);
        }
        void PaintCursor(Graphics g,int clipLeft) {
            if (cursorShape == "block") {
                PaintRow(g,row,row*ch,clipLeft,true);
                return;
            }
            // Bar cursors only need the cell geometry, even inside a shaped ASCII run.
            int width = cells.GetLength(1);
            if (col < 0 || col >= width || (col > 0 && IsWideCell(row,col-1))) return;
            var caret = new Rectangle(col*cw,row*ch,CursorThickness(cw),ch);
            if (cursorShape == "horizontal") {
                caret.Width = IsWideCell(row,col) ? 2*cw : cw;
                caret.Height = CursorThickness(ch);
                caret.Y += ch-caret.Height;
            }
            using (var b = new SolidBrush(ImeCursorColor.IsEmpty ? fore : ImeCursorColor))
                g.FillRectangle(b,caret);
        }
        bool IsWideCell(int r,int c) {
            return c+1 < cells.GetLength(1) && cells[r,c+1].Text == "" && !String.IsNullOrEmpty(cells[r,c].Text);
        }

        protected override void OnPaint(PaintEventArgs e) {
            base.OnPaint(e);
            if (fonts.Primary.Faces.Count == 0) { base.OnPaintBackground(e); return; }
            var g = e.Graphics;
            var clip = Rectangle.Intersect(e.ClipRectangle,ClientRectangle);
            if (clip.Width <= 0 || clip.Height <= 0) return;
            int first = clip.Top/ch;
            int last = Math.Min(cells.GetLength(0),(clip.Bottom-1)/ch+1);
            if (last-first <= 1 || !paintedRows.Paint(this,g,clip,first,last)) {
                paintedRows.Forget(first,last);
                base.OnPaintBackground(e);
                for (int r=first; r<last; r++) PaintRow(g,r,r*ch,clip.Left,false,clipRight:clip.Right);
            } else if (clip.Bottom > last*ch) {
                // Cached rows already include their entire background. Clear
                // only the strip below the last row, including during resize.
                using (var brush = new SolidBrush(back))
                    g.FillRectangle(brush,clip.Left,last*ch,clip.Width,clip.Bottom-last*ch);
            }
            if (row >= first && row < last && !blinkHidden && Focused && !busy && !ImeActive)
                PaintCursor(g,clip.Left);
            if (Scrollbars != null) Scrollbars.Paint(g,e.ClipRectangle);
            PaintIme(g);
        }
        void PaintRow(Graphics g,int r,int top,int clipLeft,bool cursorOnly,RowCache cache = null,int clipRight = Int32.MaxValue) {
            int width = cells.GetLength(1);
            int asciiIndex = 0;
            for (int c=0; c<width && c*cw<clipRight;) {
                Cell cell = cells[r,c];
                Style s; styles.TryGetValue(cell.Style,out s);
                Color fg = s == null || s.Fore.IsEmpty ? fore : s.Fore;
                Color bg = s == null || s.Back.IsEmpty ? back : s.Back;
                if (s != null && s.Reverse) { var tmp=fg; fg=bg; bg=tmp; }
                bool wide = IsWideCell(r,c);
                int span = wide ? 2 : 1;
                string displayed=cell.Text;
                var fontStyle = s == null ? FontStyle.Regular : s.FontStyle;
                // TextRenderer itself can substitute glyphs in an ASCII run. Draw separate cells when disabled.
                if (ligatures && !wide && SingleAscii(displayed)) {
                    displayed = GetAsciiRun(r,c,asciiIndex++);
                    span = displayed.Length;
                }
                var rect = new Rectangle(c*cw,top,span*cw,ch);
                // A moving thumb can invalidate just a few pixels at the right edge.
                if (rect.Right <= clipLeft && c+span < width) { c += span; continue; }
                if (cursorOnly && !(col >= c && col < c+span)) { c += span; continue; }
                bool asciiRun = !wide && span>1 && fonts.CanBatchAscii(fontStyle);
                LigatureFont.Run shaped = asciiRun && !String.IsNullOrWhiteSpace(displayed)
                    ? fonts.Primary.Ligatures(fontStyle).Shape(g,displayed,cw) : null;
                if (cursorOnly) {
                    if (!wide || col==c) DrawBlockCursor(g,rect,shaped,wide,s,fg,bg);
                    return;
                }
                if (bg != back) {
                    // The last cell's background covers any remaining client pixels.
                    int right = c+span == width ? Math.Max(rect.Right,ClientSize.Width) : rect.Right;
                    using (var b = new SolidBrush(bg)) g.FillRectangle(b,rect.Left,rect.Top,right-rect.Left,ch);
                }
                // Patterned underlines depend on the destination coordinates.
                if (wide && cache != null && (s == null || (s.Underline == UnderlineStyle.None && !s.Strikethrough)) &&
                    cache.CopyWideCell(cell,c,rect)) {
                    c += span;
                    continue;
                }
                if (!String.IsNullOrWhiteSpace(displayed)) {
                    if (shaped != null && !shaped.Draw(g,rect,rect,fg)) shaped = null;
                    if (shaped == null) {
                        if (wide || span == 1 || (asciiRun && FitsAsciiCells(g,fontStyle))) DrawCellText(g,displayed,fontStyle,rect,fg,asciiRun);
                        else for (int i=0; i<span; i++)
                            DrawCellText(g,cells[r,c+i].Text,fontStyle,new Rectangle((c+i)*cw,rect.Top,cw,ch),fg);
                    }
                }
                if (s != null && (s.Underline != UnderlineStyle.None || s.Strikethrough)) DrawDecorations(g,rect,s,fg);
                c += span;
            }
        }

        [DllImport("user32")] static extern IntPtr WindowFromPoint(Point point);
        void HideMousePointer() {
            if (!mouseHide || hiddenPointerAt.HasValue || !Focused) return;
            var point = MousePosition;
            if (WindowFromPoint(point) != Handle) return;
            hiddenPointerAt = point;
            Cursor.Current = null;
        }
        void ShowMousePointer() {
            if (!hiddenPointerAt.HasValue) return;
            hiddenPointerAt = null;
            if (IsHandleCreated && WindowFromPoint(MousePosition) == Handle) Cursor.Current = Cursor;
        }
        void MouseInput(string button,string action,MouseEventArgs e) {
            if (button == null || Engine == null || !nativeMouse || ImeActive) return;
            Keys modifiers = ModifierKeys;
            int count = 1;
            if (button == "wheel") {
                if (modifiers != wheelModifiers) wheelRemainder = 0;
                wheelModifiers = modifiers;
                int unit = SystemInformation.MouseWheelScrollDelta;
                int delta = wheelRemainder + e.Delta;
                int steps = delta / unit;
                wheelRemainder = delta % unit;
                if (steps == 0) return;
                action = steps > 0 ? "up" : "down";
                count = Math.Abs(steps);
            }
            string mod = ((modifiers & Keys.Control) != 0 ? "C-" : "") + ((modifiers & Keys.Shift) != 0 ? "S-" : "") + ((modifiers & Keys.Alt) != 0 ? "A-" : "");
            int r = Math.Max(0,Math.Min(cells.GetLength(0)-1,e.Y/ch));
            int c = Math.Max(0,Math.Min(cells.GetLength(1)-1,e.X/cw));
            for (int i=0; i<count; i++) Engine.Notify("nvim_input_mouse",button,action,mod,0,r,c);
        }
        static string ButtonName(MouseButtons button) {
            switch (button) {
                case MouseButtons.Left: return "left";
                case MouseButtons.Middle: return "middle";
                case MouseButtons.Right: return "right";
                case MouseButtons.XButton1: return "x1";
                case MouseButtons.XButton2: return "x2";
                default: return null;
            }
        }
        bool imeMouseDown, scrollbarMouseDown;
        protected override void OnMouseDown(MouseEventArgs e) {
            ShowMousePointer();
            base.OnMouseDown(e);
            Focus();
            imeMouseDown = ImeActive;
            scrollbarMouseDown = !imeMouseDown && Scrollbars != null && Scrollbars.Press(e);
            if (scrollbarMouseDown) return;
            if (imeMouseDown) {
                if (e.Button == MouseButtons.Left) SelectCandidate(e.Location);
            } else MouseInput(ButtonName(e.Button),"press",e);
        }
        protected override void OnMouseUp(MouseEventArgs e) {
            base.OnMouseUp(e);
            if (scrollbarMouseDown && e.Button == MouseButtons.Left) {
                scrollbarMouseDown = false;
                if (Scrollbars != null) Scrollbars.Release(e);
                return;
            }
            if (!imeMouseDown) MouseInput(ButtonName(e.Button),"release",e);
            imeMouseDown = false;
        }
        protected override void OnMouseMove(MouseEventArgs e) {
            // Windows can send WM_MOUSEMOVE again at the same screen position.
            if (hiddenPointerAt.HasValue && hiddenPointerAt.Value != PointToScreen(e.Location)) ShowMousePointer();
            base.OnMouseMove(e);
            if (!imeMouseDown && !ImeActive && Scrollbars != null && Scrollbars.Move(e)) return;
            if (scrollbarMouseDown) return;
            if (!imeMouseDown && e.Button != MouseButtons.None) MouseInput(ButtonName(e.Button),"drag",e);
        }
        protected override void OnMouseCaptureChanged(EventArgs e) {
            base.OnMouseCaptureChanged(e);
            if (!Capture && Scrollbars != null) Scrollbars.EndCapture();
        }
        protected override void OnMouseLeave(EventArgs e) {
            ShowMousePointer();
            if (Scrollbars != null) Scrollbars.Leave();
            base.OnMouseLeave(e);
        }
        protected override void OnMouseWheel(MouseEventArgs e) {
            ShowMousePointer();
            base.OnMouseWheel(e);
            MouseInput("wheel",null,e);
        }
        protected override bool IsInputKey(Keys keyData) { return true; }
        protected override bool IsInputChar(char c) { return true; }
        internal void PrepareInput() {
            RuntimeHelpers.PrepareDelegate(new Action<KeyEventArgs>(OnKeyDown));
            RuntimeHelpers.PrepareDelegate(new Action<KeyPressEventArgs>(OnKeyPress));
        }
        internal void PrepareWideText() {
            // Warm GDI font fallback on the UI thread after the first frame.
            // Measuring alone leaves the first CJK keystroke to initialize drawing.
            if (fonts.Primary.Faces.Count == 0) return;
            using (var image = new Bitmap(2*cw,ch))
            using (var g = Graphics.FromImage(image))
                DrawCellText(g,"漢",FontStyle.Regular,new Rectangle(0,0,2*cw,ch),fore);
        }
        [DllImport("user32")] static extern uint MapVirtualKeyW(uint code,uint mapType);
        protected override void OnKeyDown(KeyEventArgs e) {
            base.OnKeyDown(e);
            // Windows marks keystrokes claimed by the IME as VK_PROCESSKEY. Candidate
            // visibility is independent of whether this particular key was consumed.
            if (Engine == null || e.KeyData == (Keys.Alt|Keys.F4)) return;
            if (e.KeyCode == Keys.ProcessKey) {
                if (AcceptsIme) HideMousePointer();
                return;
            }
            string key;
            switch (e.KeyCode) {
                case Keys.Escape: key="Esc"; break; case Keys.Return: key="CR"; break;
                case Keys.Back: key="BS"; break; case Keys.Tab: key="Tab"; break;
                case Keys.Left: key="Left"; break; case Keys.Right: key="Right"; break;
                case Keys.Up: key="Up"; break; case Keys.Down: key="Down"; break;
                case Keys.Home: key="Home"; break; case Keys.End: key="End"; break;
                case Keys.PageUp: key="PageUp"; break; case Keys.PageDown: key="PageDown"; break;
                case Keys.Insert: key="Insert"; break; case Keys.Delete: key="Del"; break;
                default:
                    if (e.KeyCode>=Keys.F1 && e.KeyCode<=Keys.F24) key="F"+(e.KeyValue-(int)Keys.F1+1).ToString(CultureInfo.InvariantCulture);
                    else if ((e.Control || e.Alt) && !(e.Control && e.Alt) && e.KeyCode>=Keys.A && e.KeyCode<=Keys.Z) key=Char.ToLowerInvariant((char)e.KeyCode).ToString();
                    else if (e.Control && e.KeyCode==Keys.Space) key="Space";
                    else if (e.Control && !e.Alt && e.KeyCode>=Keys.D0 && e.KeyCode<=Keys.D9) key=((char)e.KeyCode).ToString();
                    else if ((e.Control || e.Alt) && !(e.Control && e.Alt) &&
                        e.KeyValue >= (int)Keys.OemSemicolon && e.KeyValue <= (int)Keys.OemBackslash) {
                        // VK_OEM_* depends on the keyboard layout (including the Japanese JIS layout).
                        uint mapped = MapVirtualKeyW((uint)e.KeyValue,2);
                        if (mapped < 33 || mapped > 126) return;
                        key = ((char)mapped).ToString();
                    }
                    else return;
                    break;
            }
            Engine.Input("<"+(e.Control?"C-":"")+(e.Alt?"A-":"")+(e.Shift?"S-":"")+key+">");
            e.SuppressKeyPress=true;
            HideMousePointer();
            RestartCursorBlink();
        }
        char high;
        protected override void OnKeyPress(KeyPressEventArgs e) {
            base.OnKeyPress(e);
            if (Engine == null) return;
            e.Handled=true;
            if (Char.IsHighSurrogate(e.KeyChar)) { high=e.KeyChar; HideMousePointer(); return; }
            string value = Char.IsLowSurrogate(e.KeyChar) && high!=0 ? new string(new[]{high,e.KeyChar}) : e.KeyChar.ToString();
            high='\0';
            Engine.CommitText(value);
            HideMousePointer();
            RestartCursorBlink();
        }
        protected override void Dispose(bool disposing) {
            if (disposing) {
                ShowMousePointer();
                blinkTimer.Dispose();
                paintedRows.Dispose();
                firstFrame.TrySetCanceled();
                ClearUnderlineBrushes();
                fonts.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
