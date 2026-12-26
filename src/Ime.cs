using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace Madobe {
    internal sealed partial class EditorGrid {
        const int WmImeStart = 0x10D, WmImeEnd = 0x10E, WmImeComposition = 0x10F;
        const int WmImeSetContext = 0x281, WmImeNotify = 0x282, WmImeRequest = 0x288;
        const int WmImeChar = 0x286;
        const int OpenCandidate = 5, ChangeCandidate = 3, CloseCandidate = 4;
        const int SetConversionMode = 6, SetOpenStatus = 8, FullShape = 0x0008;
        const int GcsString = 8, GcsAttributes = 16, GcsCursor = 128, GcsResult = 0x800;
        [StructLayout(LayoutKind.Sequential)] struct RECT { public int left,top,right,bottom; }
        [StructLayout(LayoutKind.Sequential)] struct CandidateForm { public int index,style; public Point pos; public RECT area; }
        [StructLayout(LayoutKind.Sequential)] struct CompositionForm { public int style; public Point pos; public RECT area; }
        [StructLayout(LayoutKind.Sequential)] struct CharPosition { public uint size,index; public Point pos; public uint height; public RECT document; }
        [DllImport("imm32")] static extern IntPtr ImmGetContext(IntPtr hwnd);
        [DllImport("imm32")] static extern bool ImmReleaseContext(IntPtr hwnd,IntPtr context);
        [DllImport("imm32")] static extern bool ImmGetOpenStatus(IntPtr context);
        [DllImport("imm32")] static extern bool ImmGetConversionStatus(IntPtr context,out uint conversion,out uint sentence);
        [DllImport("imm32")] static extern int ImmGetCompositionStringW(IntPtr context,int kind,[Out] byte[] data,int length);
        [DllImport("imm32")] static extern int ImmGetCandidateListW(IntPtr context,int index,[Out] byte[] data,int length);
        [DllImport("imm32")] static extern bool ImmSetCandidateWindow(IntPtr context,ref CandidateForm form);
        [DllImport("imm32")] static extern bool ImmSetCompositionWindow(IntPtr context,ref CompositionForm form);
        [DllImport("imm32")] static extern bool ImmNotifyIME(IntPtr context,int action,int index,int value);
        [DllImport("imm32")] static extern uint ImmGetProperty(IntPtr layout,int property);
        [DllImport("user32")] static extern IntPtr GetKeyboardLayout(uint thread);
        [DllImport("user32")] static extern bool CreateCaret(IntPtr hwnd,IntPtr bitmap,int width,int height);
        [DllImport("user32")] static extern bool DestroyCaret();
        [DllImport("user32")] static extern bool SetCaretPos(int x,int y);

        string preedit = "";
        byte[] attributes = new byte[0];
        static readonly int[] EmptyOffsets = {0};
        string[] glyphs = Array.Empty<string>();
        int[] offsets = EmptyOffsets, cellOffsets = EmptyOffsets;
        int measuredCount, preeditRevision;
        bool measuringPreedit;
        int imeCursor;
        bool Composing;
        enum InputMode { Commands, Insert, CommandLine, Terminal }
        InputMode inputMode;
        ImeMode savedInsertImeMode = ImeMode.Off;
        bool restoreImeInInsert;
        internal bool RestoreImeInInsert {
            get { return restoreImeInInsert; }
            set {
                restoreImeInInsert = value;
                if (!value) savedInsertImeMode = ImeMode.Off;
            }
        }
        bool imeInCommandLine = true, switchingIme;
        internal bool AcceptsIme { get { return !switchingIme && inputMode != InputMode.Commands
            && (inputMode != InputMode.CommandLine || imeInCommandLine); } }
        CandidatePage page;
        byte[] candidateData;
        int inlineIndex = -1, nativeMask, pageWidth, pageRows;
        bool ImeActive { get { return Composing || page != null; } }
        bool positioning;
        Point? lastCaret;
        Point lastScreenAnchor, lastCompositionPoint;
        Rectangle lastArea;
        int lastMask;
        int CandidateRowHeight { get { return Math.Max(ch,fonts.MaxTextHeight) + 4; } }

        void SetEditorImeMode(string mode) {
            InputMode next;
            switch (mode) {
                case "insert": case "replace": case "showmatch": next = InputMode.Insert; break;
                case "cmdline_normal": case "cmdline_insert": case "cmdline_replace": next = InputMode.CommandLine; break;
                case "terminal": next = InputMode.Terminal; break;
                default: next = InputMode.Commands; break;
            }
            if (inputMode == next) return;
            var preferred = ImeMode.Off;
            if (RestoreImeInInsert) {
                if (inputMode == InputMode.Insert) {
                    // Read before WinForms closes the IME. An unfocused grid has only its cached mode.
                    var current = Focused ? ImeContext.GetImeMode(Handle) : ImeMode;
                    savedInsertImeMode = current == ImeMode.Inherit || current == ImeMode.NoControl || current == ImeMode.Disable
                        ? ImeMode.Off : current;
                } else if (next == InputMode.Insert) preferred = savedInsertImeMode;
            }
            inputMode = next;
            ApplyEditorImeMode(preferred);
        }

        public void SetImeInCommandLine(bool enabled) {
            if (imeInCommandLine == enabled) return;
            imeInCommandLine = enabled;
            if (inputMode == InputMode.CommandLine) ApplyEditorImeMode();
        }

        void ApplyEditorImeMode(ImeMode preferred = ImeMode.Off) {
            var next = AcceptsIme ? preferred : ImeMode.Disable;
            // Changing the Windows IME context can synchronously send a final composition.
            switchingIme = true;
            try {
                ResetIme();
                ImeMode = next;
            } finally { switchingIme = false; }
            if (Focused) RefreshImeWidth();
            else UpdateImeWidth(false,0);
        }

        void RefreshImeWidth() {
            uint conversion = 0, sentence;
            IntPtr ctx = ImmGetContext(Handle);
            bool open = false;
            if (ctx != IntPtr.Zero) {
                try { open = ImmGetOpenStatus(ctx) && ImmGetConversionStatus(ctx,out conversion,out sentence); }
                finally { ImmReleaseContext(Handle,ctx); }
            }
            UpdateImeWidth(open,conversion);
        }

        internal void UpdateImeWidth(bool open,uint conversion) {
            bool fullWidth = AcceptsIme && open && (conversion & FullShape) != 0;
            if (fullWidthInput == fullWidth) return;
            fullWidthInput = fullWidth;
            InvalidateCursor();
        }

        static byte[] ReadStringData(IntPtr ctx,int kind) {
            int size = ImmGetCompositionStringW(ctx,kind,null,0);
            if (size <= 0) return new byte[0];
            var bytes = new byte[size];
            int read = ImmGetCompositionStringW(ctx,kind,bytes,size);
            if (read < size) Array.Resize(ref bytes,Math.Max(0,read));
            return bytes;
        }

        void ResetIme() {
            imeCursor = 0;
            high = '\0';
            attributes = new byte[0];
            nativeMask = 0;
            lastMask = 0;
            ClearPage();
            SetPreedit("");
            Invalidate();
        }

        internal void SetPreedit(string value) {
            Composing = value.Length != 0;
            if (value == preedit) return;
            // Keep the measured prefix while Neovim handles the changed suffix. Its last
            // glyph can join the following input (for example, a combining mark).
            int keep = 0;
            while (keep < measuredCount && offsets[keep+1] <= value.Length &&
                String.CompareOrdinal(value,offsets[keep],glyphs[keep],0,glyphs[keep].Length) == 0) keep++;
            measuredCount = keep > 0 && offsets[keep] < value.Length ? keep-1 : keep;
            preedit = value;
            preeditRevision++;
            if (value.Length == 0) {
                glyphs = Array.Empty<string>();
                offsets = cellOffsets = EmptyOffsets;
            } else ReadPreeditLayout();
        }

        void RemeasurePreedit() {
            if (preedit.Length == 0) return;
            measuredCount = 0;
            preeditRevision++;
            ReadPreeditLayout();
        }

        // At most one RPC in flight. IMM must always be able to finish its window message,
        // even when a completion plugin or a Neovim prompt delays the response.
        async void ReadPreeditLayout() {
            if (Engine == null || measuringPreedit) return;
            measuringPreedit = true;
            const string layout = @"local text, col = ...
                if vim.fn.getcmdtype() == '' then col = vim.fn.virtcol('.', true)[1] - 1 end
                local glyphs = vim.fn.split(text, [[\zs]])
                for i, glyph in ipairs(glyphs) do
                    local width = vim.fn.strdisplaywidth(glyph, col)
                    glyphs[i] = {glyph, width}
                    col = col + width
                end
                return glyphs";
            try {
                while (!IsDisposed && !Disposing && preedit.Length != 0) {
                    int revision = preeditRevision;
                    var result = (object[])await Engine.Call("nvim_exec_lua",layout,new object[]{preedit,col});
                    if (IsDisposed || Disposing) return;
                    if (revision != preeditRevision) continue;
                    glyphs = new string[result.Length];
                    offsets = new int[result.Length+1];
                    cellOffsets = new int[result.Length+1];
                    for (int i=0; i<result.Length; i++) {
                        var cell = (object[])result[i];
                        glyphs[i] = (string)cell[0];
                        offsets[i+1] = offsets[i]+glyphs[i].Length;
                        cellOffsets[i+1] = cellOffsets[i]+I(cell[1]);
                    }
                    measuredCount = result.Length;
                    PositionIme();
                    InvalidateCursor();
                    if (revision == preeditRevision) return;
                }
            } catch (IOException) { } // The editor can quit with a conversion still open.
            finally { measuringPreedit = false; }
        }

        int Advance(int charIndex) {
            int i = Array.BinarySearch(offsets,0,measuredCount+1,Math.Max(0,charIndex));
            return cw*cellOffsets[i >= 0 ? i : ~i-1];
        }

        Point PreeditOrigin() {
            int start = Math.Min(col*cw,Math.Max(0,Width-1));
            int total = cellOffsets[measuredCount]*cw;
            // Shift the run left at the right edge. For a wider-than-window run keep its caret visible.
            start = Math.Min(start,Math.Max(0,Width-total-1));
            start = Math.Min(start,Math.Max(0,Width-1)-Advance(imeCursor));
            return new Point(start,Math.Max(0,Math.Min(row*ch,Height-ch)));
        }

        Point CharPoint(int charIndex) {
            var p = PreeditOrigin();
            p.X = Math.Max(0,Math.Min(Math.Max(0,Width-1),p.X+Advance(charIndex)));
            return p;
        }

        bool TargetAt(int i) { return i < attributes.Length && (attributes[i] == 1 || attributes[i] == 3); }
        Point CandidateAnchor() {
            for (int i=0; i<measuredCount; i++) if (TargetAt(offsets[i])) return CharPoint(offsets[i]);
            return CharPoint(imeCursor);
        }

        void PaintIme(Graphics g) {
            if (!Focused || !ImeActive) return;
            var origin = PreeditOrigin();
            for (int i=0; i<measuredCount; i++) {
                var box = new Rectangle(origin.X+cellOffsets[i]*cw,origin.Y,(cellOffsets[i+1]-cellOffsets[i])*cw,ch);
                if (box.Right <= 0 || box.Left >= Width) continue;
                bool target = TargetAt(offsets[i]);
                using (var b = new SolidBrush(target ? SystemColors.Highlight : back)) g.FillRectangle(b,box);
                Color ink = target ? SystemColors.HighlightText : fore;
                string glyph = glyphs[i];
                DrawCellText(g,glyph,FontStyle.Regular,box,ink);
                using (var pen = new Pen(ink,target ? 2 : 1)) g.DrawLine(pen,box.Left,box.Bottom-2,box.Right-1,box.Bottom-2);
            }
            if (Composing && !blinkHidden) {
                var caret = CharPoint(imeCursor);
                Color color = ImeCursorColor;
                using (var pen = new Pen(color.IsEmpty ? fore : color)) g.DrawLine(pen,caret.X,caret.Y,caret.X,caret.Y+ch-1);
            }
            if (page != null) page.Draw(g,PageBounds(),CandidateRowHeight,cw);
        }

        int AvailableRows() {
            int y = CandidateAnchor().Y;
            return Math.Max(1,(Math.Max(y,Height-y-ch)-2)/CandidateRowHeight);
        }

        Rectangle PageBounds() { return page.Bounds(ClientSize,CandidateAnchor(),ch,CandidateRowHeight,pageWidth); }

        void ClearPage() {
            page = null;
            candidateData = null;
            inlineIndex = -1;
            pageRows = 0;
        }

        void LayoutPage() {
            if (candidateData == null || fonts.Primary.Faces.Count == 0) return;
            int rows = AvailableRows();
            if (rows == pageRows) return;
            pageRows = rows;
            page = CandidatePage.Decode(candidateData,candidateData.Length,rows);
            if (page != null) pageWidth = page.Layout(fonts,cw);
        }

        bool ReadPage(int index) {
            IntPtr ctx = ImmGetContext(Handle);
            if (ctx == IntPtr.Zero) return false;
            try { return ReadPage(ctx,index); }
            finally { ImmReleaseContext(Handle,ctx); }
        }

        bool ReadPage(IntPtr ctx,int index) {
            int size = ImmGetCandidateListW(ctx,index,null,0);
            if (size <= 0 || size > 16*1024*1024) return false;
            var bytes = new byte[size];
            int read = ImmGetCandidateListW(ctx,index,bytes,size);
            if (read <= 0 || read > size) return false;
            if (read < size) Array.Resize(ref bytes,read);
            candidateData = bytes;
            pageRows = 0;
            LayoutPage();
            if (page == null) { ClearPage(); return false; }
            inlineIndex = index;
            return true;
        }

        void SelectCandidate(Point mouse) {
            if (page == null) return;
            Rectangle box = PageBounds();
            box.Inflate(-1,-1);
            if (!box.Contains(mouse)) return;
            int item = page.Start+(mouse.Y-box.Top)/CandidateRowHeight;
            IntPtr ctx = ImmGetContext(Handle);
            if (ctx == IntPtr.Zero) return;
            try { ImmNotifyIME(ctx,0x12,inlineIndex,item); } // NI_SELECTCANDIDATESTR
            finally { ImmReleaseContext(Handle,ctx); }
        }

        void NativeCandidateMessage(int action,int mask) {
            var msg = Message.Create(Handle,WmImeNotify,new IntPtr(action),new IntPtr(mask));
            DefWndProc(ref msg);
        }

        void UpdateCandidates(int action,int mask) {
            // Default IME windows can call back into this control. Release the input context
            // and update ownership before forwarding any notification.
            bool canDraw = Composing && Focused && fonts.Primary.Faces.Count > 0 && (ImmGetProperty(GetKeyboardLayout(0),4) & 0x20000) == 0;
            for (int i=0; i<32; i++) {
                int bit = 1<<i;
                if ((mask & bit) == 0) continue;
                bool wasNative = (nativeMask & bit) != 0;
                if (action == CloseCandidate) {
                    nativeMask &= ~bit;
                    if (i == inlineIndex) ClearPage();
                    else NativeCandidateMessage(action,bit);
                } else if (canDraw && (inlineIndex < 0 || inlineIndex == i) && ReadPage(i)) {
                    nativeMask &= ~bit;
                    if (wasNative) NativeCandidateMessage(CloseCandidate,bit);
                } else {
                    if (inlineIndex == i) ClearPage();
                    nativeMask |= bit;
                    NativeCandidateMessage(!wasNative ? OpenCandidate : action,bit);
                }
            }
            PositionIme();
            Invalidate();
        }

        public void PositionIme() {
            if (!IsHandleCreated || !Focused) return;
            var caret = CharPoint(imeCursor);
            if (caret != lastCaret) {
                lastCaret = caret;
                SetCaretPos(caret.X,caret.Y);
            }
            if (!ImeActive && nativeMask == 0) return;
            LayoutPage();
            var anchor = CandidateAnchor();
            var screenAnchor = PointToScreen(anchor);
            var box = new Rectangle(anchor.X,anchor.Y,cw,ch);
            int mask = nativeMask | 1;
            // A completion menu may flush repeatedly with the same cursor. IMM setters notify
            // the window synchronously, so only place it when the geometry actually changed.
            if (positioning || (lastArea == box && lastScreenAnchor == screenAnchor && lastMask == mask && lastCompositionPoint == caret)) return;
            IntPtr ctx = ImmGetContext(Handle);
            if (ctx == IntPtr.Zero) return;
            try {
                positioning = true;
                lastArea = box;
                lastScreenAnchor = screenAnchor;
                lastCompositionPoint = caret;
                lastMask = mask;
                var area = new RECT { left=box.Left, top=box.Top, right=box.Right, bottom=box.Bottom };
                var composition = new CompositionForm { style=2, pos=caret }; // CFS_POINT
                ImmSetCompositionWindow(ctx,ref composition);
                for (int i=0; i<32; i++) if ((mask & (1<<i)) != 0) {
                    var cf = new CandidateForm { index=i, style=0x80, pos=anchor, area=area }; // CFS_EXCLUDE
                    ImmSetCandidateWindow(ctx,ref cf);
                }
            } finally { ImmReleaseContext(Handle,ctx); positioning = false; }
        }

        protected override void OnGotFocus(EventArgs e) {
            base.OnGotFocus(e);
            RestartCursorBlink();
            RefreshImeWidth();
            CreateCaret(Handle,IntPtr.Zero,1,ch);
            lastCaret = null;
            PositionIme();
            Invalidate();
        }

        protected override void OnLostFocus(EventArgs e) {
            wheelRemainder = 0;
            ShowMousePointer();
            base.OnLostFocus(e);
            blinkTimer.Stop();
            DestroyCaret();
            ResetIme();
        }

        protected override void WndProc(ref Message m) {
            switch (m.Msg) {
                case 0x0f: // WM_PAINT; printing uses the caller's DC through WinForms.
                    if (m.WParam == IntPtr.Zero && presenter.PaintWindow(this,PaintWindowFrame)) return;
                    break;
                case 0x20: // WM_SETCURSOR for the editor's client area (HTCLIENT)
                    if (hiddenPointerAt.HasValue && m.WParam == Handle && (m.LParam.ToInt64() & 0xffff) == 1) {
                        Cursor.Current = null;
                        m.Result = new IntPtr(1);
                        return;
                    }
                    break;
                case WmImeSetContext:
                    // Keep default candidate UI available until the IME supplies a readable list.
                    m.LParam = new IntPtr(m.LParam.ToInt64() & ~0x80000000L);
                    break;
                case WmImeStart:
                    if (!AcceptsIme) return;
                    wheelRemainder = 0;
                    HideMousePointer();
                    Composing = true;
                    RestartCursorBlink();
                    RefreshImeWidth();
                    PositionIme();
                    Invalidate();
                    return;
                case WmImeEnd:
                    ResetIme();
                    RestartCursorBlink();
                    PositionIme();
                    return;
                case WmImeComposition:
                    if (!AcceptsIme) return;
                    if (!imeMouseDown && (m.LParam.ToInt64() & (GcsString | GcsResult)) != 0) HideMousePointer();
                    IntPtr ctx = ImmGetContext(Handle);
                    if (ctx == IntPtr.Zero) break;
                    try {
                        int flags = unchecked((int)m.LParam.ToInt64());
                        if ((flags & GcsResult) != 0 || flags == 0) {
                            if (Engine != null && (flags & GcsResult) != 0)
                                Engine.CommitText(Encoding.Unicode.GetString(ReadStringData(ctx,GcsResult)));
                            nativeMask = 0;
                            lastMask = 0;
                            ClearPage();
                            if ((flags & GcsString) == 0) SetPreedit("");
                            imeCursor = 0;
                            attributes = new byte[0];
                        }
                        if ((flags & GcsString) != 0) {
                            SetPreedit(Encoding.Unicode.GetString(ReadStringData(ctx,GcsString)));
                        }
                        if ((flags & GcsAttributes) != 0) attributes = ReadStringData(ctx,GcsAttributes);
                        if ((flags & GcsCursor) != 0) imeCursor = Math.Max(0,ImmGetCompositionStringW(ctx,GcsCursor,null,0));
                    } finally { ImmReleaseContext(Handle,ctx); }
                    RestartCursorBlink();
                    PositionIme();
                    Invalidate();
                    return; // Do not translate GCS_RESULTSTR into a second WM_CHAR.
                case WmImeChar:
                    if (!AcceptsIme) return;
                    break;
                case WmImeNotify:
                    int action = m.WParam.ToInt32();
                    if (!AcceptsIme && (action == OpenCandidate || action == ChangeCandidate)) return;
                    if (action == SetOpenStatus || action == SetConversionMode) {
                        base.WndProc(ref m);
                        RefreshImeWidth();
                        return;
                    }
                    // Out-of-composition notifications can belong to TSF prediction, or to the
                    // previous list. Forward them unchanged without starting a new conversion.
                    if ((action == OpenCandidate || Composing || inlineIndex >= 0 || nativeMask != 0) &&
                        (action == OpenCandidate || action == ChangeCandidate || action == CloseCandidate)) {
                        UpdateCandidates(action,unchecked((int)m.LParam.ToInt64()));
                        return;
                    }
                    break;
                case WmImeRequest: // IMR_QUERYCHARPOSITION expects screen pixels and a UTF-16 offset.
                    if (m.WParam.ToInt32() == 6 && m.LParam != IntPtr.Zero) {
                        var cp = (CharPosition)Marshal.PtrToStructure(m.LParam,typeof(CharPosition));
                        if (cp.size < Marshal.SizeOf(typeof(CharPosition)) || cp.index > preedit.Length) break;
                        if (cp.index > offsets[measuredCount]) { m.Result = IntPtr.Zero; return; }
                        cp.pos = PointToScreen(CharPoint((int)cp.index));
                        cp.height = (uint)ch;
                        var r = RectangleToScreen(ClientRectangle);
                        cp.document = new RECT { left=r.Left, top=r.Top, right=r.Right, bottom=r.Bottom };
                        Marshal.StructureToPtr(cp,m.LParam,false);
                        m.Result = new IntPtr(1);
                        return;
                    }
                    break;
                case 0x51: // WM_INPUTLANGCHANGE
                    if (RestoreImeInInsert) savedInsertImeMode = ImeMode.Off;
                    ResetIme();
                    base.WndProc(ref m);
                    RefreshImeWidth();
                    return;
                case 0x02E3: // WM_DPICHANGED_AFTERPARENT
                    base.WndProc(ref m);
                    MeasureGrid();
                    return;
            }
            base.WndProc(ref m);
        }
    }
}
