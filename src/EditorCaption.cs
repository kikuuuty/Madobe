using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Madobe {
    internal sealed partial class EditorWindow {
        const int WmNcHitTest = 0x0084, WmNcMouseMove = 0x00a0, WmNcLeftDown = 0x00a1, WmNcMouseLeave = 0x02a2;
        const int WmSettingChange = 0x001a, WmWindowPosChanged = 0x0047, WmNcCalcSize = 0x0083;
        const int WmNcPaint = 0x0085, WmNcActivate = 0x0086, WmSysCommand = 0x0112;
        const int WmMouseMove = 0x0200, WmLeftDown = 0x0201, WmLeftUp = 0x0202, WmCaptureChanged = 0x0215;
        const int HtTransparent = -1, HtClient = 1, HtCaption = 2, HtSysMenu = 3, HtMaxButton = 9, HtTop = 12;
        const int WsCaption = 0x00c00000, SmCyCaption = 4;
        const uint MfByPosition = 0x400, TpmRightButton = 0x02, TpmReturnCmd = 0x100;
        const int TmeLeave = 0x02, TmeNonClient = 0x10, SysCommandMask = 0xfff0;
        const int SettingsCommand = 0x1a00, ScMinimize = 0xf020, ScMaximize = 0xf030, ScClose = 0xf060, ScRestore = 0xf120;
        [DllImport("user32")] static extern bool IsZoomed(IntPtr hwnd);
        [StructLayout(LayoutKind.Sequential)]
        struct MouseTracking { public int Size, Flags; public IntPtr Window; public uint Time; }
        [StructLayout(LayoutKind.Sequential)]
        struct FrameRect { public int Left, Top, Right, Bottom; }
        [DllImport("user32")] static extern int GetSystemMetricsForDpi(int index,int dpi);
        [DllImport("user32")] static extern bool AdjustWindowRectExForDpi(ref FrameRect rect,int style,bool menu,int extendedStyle,int dpi);
        [DllImport("user32")] static extern bool TrackMouseEvent(ref MouseTracking request);
        [DllImport("user32")] static extern IntPtr GetSystemMenu(IntPtr hwnd,bool revert);
        [DllImport("user32",CharSet=CharSet.Unicode)]
        static extern bool InsertMenu(IntPtr menu,uint position,uint flags,UIntPtr id,string text);
        [DllImport("user32")] static extern int TrackPopupMenuEx(IntPtr menu,uint flags,int x,int y,IntPtr hwnd,IntPtr parameters);
        [DllImport("user32")] static extern IntPtr SendMessage(IntPtr hwnd,int message,IntPtr wparam,IntPtr lparam);

        CaptionButton settingsButton, minimizeButton, maximizeButton, closeButton;
        CaptionButton[] captionButtons;
        ToolTip captionTip;
        Font captionFont;
        Color captionForeground, captionBackground;
        bool maximizePressed;
        int topResizeHeight;
        Rectangle IconBounds { get { return new Rectangle(ScaleCaption(7),(Padding.Top-ScaleCaption(16))/2,
            ScaleCaption(16),ScaleCaption(16)); } }
        Rectangle CaptionBounds { get { return new Rectangle(0,0,ClientSize.Width,Padding.Top); } }
        int ScaleCaption(int pixels) { return (pixels * DeviceDpi + 48) / 96; }
        internal static bool IsDark(Color color) { return 299*color.R + 587*color.G + 114*color.B < 128000; }
        bool HasCaption { get { return FormBorderStyle == FormBorderStyle.Sizable; } }

        protected override CreateParams CreateParams {
            get {
                var parameters = base.CreateParams;
                if (HasCaption) parameters.Style &= ~WsCaption; // Keep WS_THICKFRAME and the system commands.
                return parameters;
            }
        }

        void InitializeCaptionButtons() {
            settingsButton = new CaptionButton(CaptionGlyph.Settings,"CaptionSettings","Madobe の設定") { Enabled=false };
            minimizeButton = new CaptionButton(CaptionGlyph.Minimize,"CaptionMinimize","最小化");
            maximizeButton = new CaptionButton(CaptionGlyph.Maximize,"CaptionMaximize","最大化");
            closeButton = new CaptionButton(CaptionGlyph.Close,"CaptionClose","閉じる");
            settingsButton.Click += (sender,e) => OpenSettings();
            // WinForms releases mouse capture after Click returns. Send these commands after that release.
            minimizeButton.Click += (sender,e) => Post(() => WindowCommand(ScMinimize));
            maximizeButton.Click += (sender,e) => ToggleMaximize();
            closeButton.Click += (sender,e) => Post(() => WindowCommand(ScClose));
            captionButtons = new[]{settingsButton,minimizeButton,maximizeButton,closeButton};
            captionTip = new ToolTip();
            foreach (var button in captionButtons) {
                Controls.Add(button);
                button.BringToFront();
                // The maximize button receives its hover messages in the non-client area for Snap Layouts.
                if (button != maximizeButton) captionTip.SetToolTip(button,button.AccessibleName);
            }
        }

        void WindowCommand(int command) { SendMessage(Handle,WmSysCommand,(IntPtr)command,IntPtr.Zero); }
        void ToggleMaximize() { WindowCommand(WindowState == FormWindowState.Maximized ? ScRestore : ScMaximize); }

        void SetUpCaption() {
            var menu = GetSystemMenu(Handle,false);
            if (menu != IntPtr.Zero)
                InsertMenu(menu,0,MfByPosition,(UIntPtr)SettingsCommand,"Madobe の設定(&O)…");
            LayoutCaption();
        }

        void OpenCaptionMenu(Point origin) {
            var menu = GetSystemMenu(Handle,false);
            if (menu == IntPtr.Zero) return;
            int command = TrackPopupMenuEx(menu,TpmReturnCmd | TpmRightButton,origin.X,origin.Y,Handle,IntPtr.Zero);
            if (command != 0) WindowCommand(command);
        }

        // Our custom caption plus the thin top border occupies the standard caption and frame.
        Size NormalFrameSize() {
            var parameters = CreateParams;
            var rect = new FrameRect();
            if (AdjustWindowRectExForDpi(ref rect,parameters.Style | WsCaption,false,parameters.ExStyle,DeviceDpi))
                return new Size(rect.Right-rect.Left,rect.Bottom-rect.Top);
            return Size-grid.ClientSize;
        }

        int CaptionHeight(bool maximized) {
            int dpi = DeviceDpi;
            if (!maximized) {
                // WM_NCCALCSIZE leaves only the visible border above the buttons.
                var parameters = CreateParams;
                var standard = new FrameRect();
                if (AdjustWindowRectExForDpi(ref standard,parameters.Style | WsCaption,false,parameters.ExStyle,dpi))
                    return -standard.Top-ScaleCaption(1);
            }
            return GetSystemMetricsForDpi(SmCyCaption,dpi);
        }

        void LayoutCaption() {
            if (captionButtons == null || !IsHandleCreated || WindowState == FormWindowState.Minimized) return;
            bool visible = HasCaption;
            bool maximized = WindowState == FormWindowState.Maximized;
            int height = visible ? CaptionHeight(maximized) : 0;
            if (Padding.Top != height) Padding = new Padding(0,height,0,0);
            int width = Math.Min(ScaleCaption(46),Math.Max(1,(ClientSize.Width-ScaleCaption(54))/captionButtons.Length));
            int left = ClientSize.Width-width*captionButtons.Length;
            foreach (var button in captionButtons) {
                button.Visible = visible;
                if (!visible) continue;
                button.SetBounds(left,0,width,height);
                left += width;
            }
            maximizeButton.AccessibleName = maximized ? "元に戻す" : "最大化";
            maximizeButton.Restoring = maximized;
            maximizeButton.Invalidate();
            if (visible) Invalidate(CaptionBounds);
        }

        protected override void OnDpiChanged(DpiChangedEventArgs e) {
            base.OnDpiChanged(e);
            ReleaseCaptionFont();
            LayoutCaption();
        }

        void ReleaseCaptionFont() {
            if (captionFont == null) return;
            captionFont.Dispose();
            captionFont = null;
        }

        void UpdateCaptionColors(Color background,Color foreground) {
            captionBackground = background;
            captionForeground = foreground;
            foreach (var button in captionButtons) {
                button.BackColor = background;
                button.ForeColor = foreground;
            }
            Invalidate(CaptionBounds);
        }

        protected override void OnPaintBackground(PaintEventArgs e) {
            base.OnPaintBackground(e);
            if (!HasCaption || captionBackground.IsEmpty || !e.ClipRectangle.IntersectsWith(CaptionBounds)) return;
            using (var brush = new SolidBrush(captionBackground)) e.Graphics.FillRectangle(brush,CaptionBounds);
        }

        protected override void OnPaint(PaintEventArgs e) {
            base.OnPaint(e);
            if (!HasCaption || !e.ClipRectangle.IntersectsWith(CaptionBounds)) return;
            Rectangle icon = IconBounds;
            if (Icon != null) e.Graphics.DrawIcon(Icon,icon);
            int left = icon.Right+ScaleCaption(6);
            var title = new Rectangle(left,0,Math.Max(0,settingsButton.Left-left-ScaleCaption(6)),Padding.Top);
            if (captionFont == null) captionFont = SystemFonts.CaptionFont;
            TextRenderer.DrawText(e.Graphics,Text,captionFont,title,captionForeground,
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        }

        protected override void OnTextChanged(EventArgs e) {
            base.OnTextChanged(e);
            Invalidate(CaptionBounds);
        }

        bool processingWindowPosition;
        protected override void SetBoundsCore(int x,int y,int width,int height,BoundsSpecified specified) {
            // WinForms reconstructs the outer height from the client size using the full resize frame.
            if (processingWindowPosition && width == Width && height == Height+topResizeHeight) height = Height;
            base.SetBoundsCore(x,y,width,height,specified);
        }

        protected override void WndProc(ref Message m) {
            if (m.Msg == WmSysCommand && (m.WParam.ToInt64() & SysCommandMask) == SettingsCommand) {
                Post(OpenSettings);
                return;
            }
            if (m.Msg == WmSettingChange) ReleaseCaptionFont();
            if (!HasCaption) { base.WndProc(ref m); return; }
            if (maximizeButton != null && HandleMaximizeMouse(ref m)) return;

            switch (m.Msg) {
                case WmWindowPosChanged:
                    if (processingWindowPosition || IsZoomed(m.HWnd)) break;
                    HandleWindowPositionChanged(ref m);
                    return;
                case WmNcCalcSize:
                    if (IsZoomed(m.HWnd)) break;
                    HandleNcCalcSize(ref m);
                    return;
                case WmNcHitTest:
                    HandleCaptionHitTest(ref m);
                    return;
                case WmNcActivate:
                    // Suppress the native frame flash when activation changes.
                    if (WindowState == FormWindowState.Normal) m.LParam = new IntPtr(-1);
                    break;
            }
            base.WndProc(ref m);
            if (m.Msg == WmSettingChange) LayoutCaption();
            // Only repair the strip after actual frame painting. Repainting on activation
            // can briefly expose the editor background when the caption has its own color.
            if (m.Msg == WmNcPaint && topResizeHeight > 0 && WindowState == FormWindowState.Normal)
                Invalidate(new Rectangle(0,0,ClientSize.Width,topResizeHeight),true);
        }

        void HandleWindowPositionChanged(ref Message m) {
            processingWindowPosition = true;
            try { base.WndProc(ref m); }
            finally { processingWindowPosition = false; }
        }

        void HandleNcCalcSize(ref Message m) {
            // Both RECT and NCCALCSIZE_PARAMS start with the proposed window rectangle.
            int top = Marshal.ReadInt32(m.LParam,sizeof(int))+ScaleCaption(1);
            base.WndProc(ref m);
            topResizeHeight = Marshal.ReadInt32(m.LParam,sizeof(int))-top;
            Marshal.WriteInt32(m.LParam,sizeof(int),top);
            m.Result = IntPtr.Zero;
        }

        void HandleCaptionHitTest(ref Message m) {
            base.WndProc(ref m);
            if (captionButtons == null || m.Result.ToInt64() != HtClient) return;
            var point = PointToClient(MessagePoint(m.LParam));
            if (!CaptionBounds.Contains(point)) return;
            if (point.X < settingsButton.Left && point.Y < topResizeHeight && WindowState == FormWindowState.Normal)
                m.Result = (IntPtr)HtTop;
            else if (maximizeButton.Bounds.Contains(point)) m.Result = (IntPtr)HtMaxButton;
            else if (point.X < settingsButton.Left)
                m.Result = (IntPtr)(IconBounds.Contains(point) ? HtSysMenu : HtCaption);
        }

        static Point MessagePoint(IntPtr position) {
            long packed = position.ToInt64();
            return new Point(unchecked((short)packed),unchecked((short)(packed >> 16)));
        }

        bool HandleMaximizeMouse(ref Message m) {
            // Returning HTMAXBUTTON lets Windows offer Snap Layouts for a custom maximize button.
            if (m.Msg == WmNcMouseMove) {
                bool overButton = m.WParam.ToInt64() == HtMaxButton;
                if (overButton && !maximizeButton.Hot) {
                    var request = new MouseTracking { Size=Marshal.SizeOf(typeof(MouseTracking)),Flags=TmeNonClient | TmeLeave,Window=Handle };
                    TrackMouseEvent(ref request);
                }
                maximizeButton.SetMouseState(overButton,false);
            } else if (m.Msg == WmNcMouseLeave) maximizeButton.SetMouseState(false,false);
            else if (m.Msg == WmNcLeftDown && m.WParam.ToInt64() == HtMaxButton) {
                maximizePressed = true;
                maximizeButton.SetMouseState(true,true);
                Capture = true;
                return true;
            } else if (m.Msg == WmMouseMove && maximizePressed) {
                bool overButton = maximizeButton.Bounds.Contains(MessagePoint(m.LParam));
                maximizeButton.SetMouseState(overButton,overButton);
            } else if (m.Msg == WmLeftUp && maximizePressed) {
                bool clicked = maximizeButton.Bounds.Contains(MessagePoint(m.LParam));
                Capture = false;
                if (clicked) ToggleMaximize();
                return true;
            } else if (m.Msg == WmCaptureChanged && maximizePressed) {
                maximizePressed = false;
                maximizeButton.SetMouseState(false,false);
            }
            return false;
        }

        protected override void Dispose(bool disposing) {
            if (disposing) {
                ReleaseCaptionFont();
                if (captionTip != null) captionTip.Dispose();
            }
            base.Dispose(disposing);
        }

        enum CaptionGlyph { Settings, Minimize, Maximize, Close }

        sealed class CaptionButton : Button {
            readonly CaptionGlyph glyph;
            bool pressed;
            internal bool Hot { get; private set; }
            internal bool Restoring { get; set; }

            internal CaptionButton(CaptionGlyph glyph,string name,string label) {
                this.glyph = glyph;
                Name = name;
                AccessibleName = label;
                TabStop = false;
                SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer,true);
                FlatStyle = FlatStyle.Flat;
                FlatAppearance.BorderSize = 0;
            }

            internal void SetMouseState(bool hot,bool down) {
                if (Hot == hot && pressed == down) return;
                Hot = hot;
                pressed = down;
                Invalidate();
            }
            protected override void WndProc(ref Message m) {
                if (glyph == CaptionGlyph.Maximize && m.Msg == WmNcHitTest) { m.Result = (IntPtr)HtTransparent; return; }
                // Keep keyboard focus in the grid on mouse-down, but allow PerformClick for accessibility.
                if (m.Msg == WmLeftDown) {
                    SetStyle(ControlStyles.Selectable,false);
                    try { base.WndProc(ref m); }
                    finally { SetStyle(ControlStyles.Selectable,true); }
                    return;
                }
                base.WndProc(ref m);
            }
            protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); SetMouseState(true,pressed); }
            protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); SetMouseState(false,false); }
            protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); SetMouseState(true,true); }
            protected override void OnMouseUp(MouseEventArgs e) {
                // Click can run the modal settings dialog. Keep any MouseLeave received while it is open.
                SetMouseState(ClientRectangle.Contains(e.Location),false);
                base.OnMouseUp(e);
            }
            protected override void OnMouseCaptureChanged(EventArgs e) {
                base.OnMouseCaptureChanged(e);
                if (!Capture) SetMouseState(Hot,false);
            }

            protected override void OnPaint(PaintEventArgs e) {
                bool red = glyph == CaptionGlyph.Close && Hot && !SystemInformation.HighContrast;
                e.Graphics.Clear(red ? Color.FromArgb(pressed ? 180 : 196,43,28) : BackColor);
                if (!red && (Hot || pressed))
                    using (var brush = new SolidBrush(Color.FromArgb(pressed ? 46 : 24,ForeColor)))
                        e.Graphics.FillRectangle(brush,ClientRectangle);
                var g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TranslateTransform(Width/2f,Height/2f);
                float scale = DeviceDpi/96f;
                g.ScaleTransform(scale,scale);
                using (var pen = new Pen(red ? Color.White : ForeColor,1.1f)) {
                    switch (glyph) {
                        case CaptionGlyph.Settings:
                            g.DrawEllipse(pen,-5,-5,10,10);
                            g.DrawEllipse(pen,-2,-2,4,4);
                            for (int i=0;i<8;i++) { g.DrawLine(pen,0,-5,0,-7); g.RotateTransform(45); }
                            break;
                        case CaptionGlyph.Minimize: g.DrawLine(pen,-5,0,5,0); break;
                        case CaptionGlyph.Maximize:
                            if (Restoring) {
                                g.DrawRectangle(pen,-5,-2,8,8);
                                g.DrawLines(pen,new[]{new Point(-2,-2),new Point(-2,-5),new Point(6,-5),new Point(6,3),new Point(3,3)});
                            } else g.DrawRectangle(pen,-5,-5,10,10);
                            break;
                        case CaptionGlyph.Close:
                            g.DrawLine(pen,-5,-5,5,5);
                            g.DrawLine(pen,5,-5,-5,5);
                            break;
                    }
                }
            }
        }
    }
}
