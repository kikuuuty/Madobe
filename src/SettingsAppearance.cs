using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Madobe {
    internal sealed partial class SettingsDialog {
        sealed class Palette {
            internal readonly bool Dark;
            internal readonly Color Background,Surface,Border,Text,Secondary,Control,Outline,Hover,Accent,OnAccent;

            internal Palette() {
                if (SystemInformation.HighContrast) {
                    Background = Surface = Control = Hover = SystemColors.Window;
                    Border = Text = Secondary = Outline = SystemColors.WindowText;
                    Accent = SystemColors.Highlight;
                    OnAccent = SystemColors.HighlightText;
                    return;
                }
                byte[] colors = null;
                try {
                    const string path = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\";
                    Dark = Object.Equals(Registry.GetValue(path+@"Themes\Personalize","AppsUseLightTheme",1),0);
                    colors = Registry.GetValue(path+@"Explorer\Accent","AccentPalette",null) as byte[];
                } catch (System.Security.SecurityException) { }
                  catch (UnauthorizedAccessException) { }
                  catch (System.IO.IOException) { }
                Background = Dark ? Gray(32) : Color.FromArgb(243,244,247);
                Surface = Dark ? Gray(43) : Gray(255);
                Border = Dark ? Gray(55) : Gray(229);
                Text = Dark ? Gray(248) : Gray(26);
                Secondary = Dark ? Gray(195) : Gray(95);
                Control = Dark ? Gray(56) : Gray(253);
                Outline = Dark ? Gray(76) : Gray(210);
                Hover = Dark ? Gray(51) : Gray(248);
                Accent = Dark ? Color.FromArgb(96,205,255) : Color.FromArgb(0,103,192);
                // Windows stores lighter and darker accent variants as RGBX entries.
                int i = Dark ? 4 : 16;
                if (colors != null && colors.Length >= i+4)
                    Accent = Color.FromArgb(colors[i],colors[i+1],colors[i+2]);
                OnAccent = EditorWindow.IsDark(Accent) ? Color.White : Color.Black;
            }

            static Color Gray(int value) { return Color.FromArgb(value,value,value); }
        }

        Palette theme = new Palette();
        [DllImport("dwmapi")] static extern int DwmSetWindowAttribute(IntPtr hwnd,int attribute,ref int value,int size);
        [DllImport("uxtheme",CharSet=CharSet.Unicode,ExactSpelling=true)]
        static extern int SetWindowTheme(IntPtr hwnd,string subAppName,string subIdList);

        void ApplyScrollBarTheme(Control control) {
            // Native scrollbars ignore BackColor. Keep the system theme in light and high-contrast modes.
            SetWindowTheme(control.Handle,theme.Dark ? "DarkMode_Explorer" : null,null);
        }

        void ApplyTheme() {
            BackColor = theme.Background;
            ForeColor = theme.Text;
            actions.BackColor = theme.Surface;
            foreach (var input in new[]{windowX,windowY,windowWidth,windowHeight,offsetX,offsetY}) {
                input.BackColor = theme.Control;
                input.ForeColor = theme.Text;
                input.Parent.BackColor = theme.Surface;
            }
            foreach (Control page in Controls)
                if (page.AccessibleRole == AccessibleRole.PropertyPage && page.IsHandleCreated) ApplyScrollBarTheme(page);
            if (fontEditor != null) fontEditor.ApplyTheme();
            int dark = theme.Dark ? 1 : 0;
            int caption = SystemInformation.HighContrast ? -1 : ColorTranslator.ToWin32(BackColor);
            DwmSetWindowAttribute(Handle,20,ref dark,sizeof(int));
            DwmSetWindowAttribute(Handle,35,ref caption,sizeof(int));
            Invalidate(true);
        }

        protected override void OnHandleCreated(EventArgs e) {
            base.OnHandleCreated(e);
            ApplyTheme();
        }

        protected override void WndProc(ref Message m) {
            base.WndProc(ref m);
            if ((m.Msg == 0x1a || m.Msg == 0x320) && IsHandleCreated) { // Settings or DWM color changed
                theme = new Palette();
                ApplyTheme();
            }
        }

        int Px(int value) { return (value*DeviceDpi+48)/96; }

        static void Box(Graphics g,Rectangle bounds,int radius,Color fill,Color line) {
            int d = radius*2;
            bounds.Width--;
            bounds.Height--;
            using (var path = new GraphicsPath())
            using (var brush = new SolidBrush(fill))
            using (var pen = new Pen(line)) {
                path.AddArc(bounds.Left,bounds.Top,d,d,180,90);
                path.AddArc(bounds.Right-d,bounds.Top,d,d,270,90);
                path.AddArc(bounds.Right-d,bounds.Bottom-d,d,d,0,90);
                path.AddArc(bounds.Left,bounds.Bottom-d,d,d,90,90);
                path.CloseFigure();
                g.FillPath(brush,path);
                g.DrawPath(pen,path);
            }
        }

        const TextFormatFlags Center = TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter |
            TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
        const TextFormatFlags LeftText = TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak |
            TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;

        static bool Hot(Control control) {
            return control.Enabled && control.ClientRectangle.Contains(control.PointToClient(Cursor.Position));
        }

        void DrawRow(Graphics g,ButtonBase row,string icon,string note,int right) {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(theme.Background);
            var rows = row.Parent.Controls;
            int index = rows.GetChildIndex(row);
            bool first = index == 0 || rows[index-1] is Label;
            bool last = index == rows.Count-1 || rows[index+1] is Label;
            // Clip the rounded corners at interior seams so adjacent rows form one card.
            int top = first ? 0 : -Px(10);
            Box(g,new Rectangle(0,top,row.Width,row.Height-top+(last ? 0 : Px(10))),Px(8),
                Hot(row) ? theme.Hover : theme.Surface,theme.Border);
            if (!first) using (var pen = new Pen(theme.Border)) g.DrawLine(pen,0,0,row.Width,0);
            TextRenderer.DrawText(g,icon,icons,new Rectangle(Px(13),0,Px(24),row.Height),theme.Text,Center);
            var text = new Rectangle(Px(48),0,right-Px(56),row.Height);
            if (note != null) {
                text.Height = row.Height/2;
                TextRenderer.DrawText(g,note,detail,new Rectangle(text.Left,text.Bottom,text.Width,text.Height),
                    theme.Secondary,TextFormatFlags.Top | TextFormatFlags.NoPadding);
            }
            TextRenderer.DrawText(g,row.Text,Font,text,theme.Text,note == null ? LeftText :
                TextFormatFlags.Bottom | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
        }

        sealed class SettingsTab : RadioButton {
            readonly SettingsDialog owner;

            internal SettingsTab(SettingsDialog owner) {
                this.owner = owner;
                Appearance = Appearance.Button;
                AccessibleRole = AccessibleRole.PageTab;
                FlatStyle = FlatStyle.Flat;
                DoubleBuffered = true;
                Margin = Padding.Empty;
                Dock = DockStyle.Fill;
            }

            protected override void OnPaint(PaintEventArgs e) {
                var g = e.Graphics;
                var p = owner.theme;
                g.Clear(Hot(this) ? p.Hover : p.Background);
                var text = ClientRectangle;
                text.Height -= owner.Px(4);
                TextRenderer.DrawText(g,Text,owner.heading,text,Checked ? p.Text : p.Secondary,Center);
                if (Checked) {
                    int width = TextRenderer.MeasureText(g,Text,owner.heading,Size.Empty,Center).Width;
                    int height = owner.Px(3);
                    using (var brush = new SolidBrush(p.Accent))
                        g.FillRectangle(brush,(Width-width)/2,Height-height,width,height);
                }
                if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(text,-3,-3),p.Text,p.Background);
            }
        }

        sealed class AnchorButton : RadioButton {
            readonly SettingsDialog owner;

            internal AnchorButton(SettingsDialog owner) {
                this.owner = owner;
                Appearance = Appearance.Button;
                FlatStyle = FlatStyle.Flat;
                DoubleBuffered = true;
                Dock = DockStyle.Fill;
                Margin = new Padding(2);
            }

            protected override bool ProcessDialogKey(Keys keyData) {
                int x = TabIndex%3, y = TabIndex/3;
                switch (keyData) {
                    case Keys.Left: x--; break;
                    case Keys.Right: x++; break;
                    case Keys.Up: y--; break;
                    case Keys.Down: y++; break;
                    default: return base.ProcessDialogKey(keyData);
                }
                if (x >= 0 && x < 3 && y >= 0 && y < 3) {
                    var next = (AnchorButton)((TableLayoutPanel)Parent).GetControlFromPosition(x,y);
                    next.Focus();
                    next.Checked = true;
                }
                return true;
            }

            protected override void OnPaint(PaintEventArgs e) {
                var g = e.Graphics;
                var p = owner.theme;
                g.Clear(p.Surface);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                var ink = Checked ? p.OnAccent : p.Text;
                var fill = Checked ? p.Accent : Hot(this) ? p.Hover : p.Control;
                Box(g,ClientRectangle,owner.Px(4),fill,Checked ? p.Accent : p.Outline);
                TextRenderer.DrawText(g,Text,owner.heading,ClientRectangle,ink,Center);
                if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(ClientRectangle,-3,-3),ink,fill);
            }
        }

        sealed class SwitchRow : CheckBox {
            readonly SettingsDialog owner;
            readonly string icon,note;
            internal SwitchRow(SettingsDialog owner,string icon,string note) {
                this.owner = owner;
                this.icon = icon;
                this.note = note;
            }

            protected override void OnPaint(PaintEventArgs e) {
                var g = e.Graphics;
                var p = owner.theme;
                int h = owner.Px(20), w = owner.Px(40);
                var track = new Rectangle(Width-owner.Px(16)-w,(Height-h)/2,w,h);
                if (icon == null) {
                    g.Clear(p.Background);
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    TextRenderer.DrawText(g,Text,Font,new Rectangle(0,0,track.Left-owner.Px(10),Height),p.Text,
                        TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                } else owner.DrawRow(g,this,icon,note,track.Left);
                Box(g,track,(h-1)/2,Checked ? p.Accent : p.Control,Checked ? p.Accent : p.Secondary);
                int size = owner.Px(Hot(this) ? 14 : 12), inset = (h-size)/2;
                using (var brush = new SolidBrush(Checked ? p.OnAccent : p.Secondary))
                    g.FillEllipse(brush,Checked ? track.Right-inset-size : track.Left+inset,track.Top+inset,size,size);
                if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(track,3,3),p.Text,p.Surface);
            }
        }

        void DrawChevron(Graphics g,int x,int y,bool up,Color color) {
            int d = Px(4), dy = up ? -d/2 : d/2;
            using (var pen = new Pen(color,1.2f*DeviceDpi/96))
                g.DrawLines(pen,new[]{new Point(x-d,y-dy),new Point(x,y+dy),new Point(x+d,y-dy)});
        }

        sealed class FontSizeField : Panel {
            readonly SettingsDialog owner;
            internal readonly TextBox Input = new TextBox { BorderStyle=BorderStyle.None };
            readonly Timer repeat = new Timer();
            int hot, pressed, points;

            internal FontSizeField(SettingsDialog owner,string name,string label,Action<int> change) {
                this.owner = owner;
                Dock = DockStyle.Fill;
                DoubleBuffered = true;
                Input.Name = name;
                Input.AccessibleName = label;
                Input.Enter += (sender,e) => Invalidate();
                Input.Leave += (sender,e) => {
                    Input.Text = points.ToString();
                    Invalidate();
                };
                Input.KeyPress += (sender,e) => {
                    if (!Char.IsControl(e.KeyChar) && (e.KeyChar < '0' || e.KeyChar > '9')) e.Handled = true;
                };
                Input.PreviewKeyDown += (sender,e) => {
                    if (e.KeyCode == Keys.Up || e.KeyCode == Keys.Down) e.IsInputKey = true;
                };
                Input.KeyDown += (sender,e) => {
                    if (e.KeyCode != Keys.Up && e.KeyCode != Keys.Down) return;
                    Step(e.KeyCode == Keys.Up ? 1 : -1);
                    e.SuppressKeyPress = true;
                };
                Input.TextChanged += (sender,e) => {
                    if (Input.TextLength == 0) return;
                    int value;
                    if (!Int32.TryParse(Input.Text,System.Globalization.NumberStyles.None,
                        System.Globalization.CultureInfo.InvariantCulture,out value) || value > FontChoice.MaxPoints) {
                        Input.Text = points.ToString();
                        Input.SelectAll();
                        return;
                    }
                    // Allow the first digit of a two-digit size while typing.
                    if (value < FontChoice.MinPoints || value == points) return;
                    points = value;
                    change(value);
                };
                repeat.Tick += (sender,e) => {
                    repeat.Interval = 80;
                    if (pressed != 0 && hot == pressed) Step(pressed);
                };
                Controls.Add(Input);
            }

            internal void SetPoints(int value) {
                points = value;
                Input.Text = value.ToString();
            }

            void Step(int direction) {
                Input.Text = Math.Max(FontChoice.MinPoints,Math.Min(FontChoice.MaxPoints,points+direction)).ToString();
                Input.SelectAll();
            }

            protected override void OnLayout(LayoutEventArgs e) {
                base.OnLayout(e);
                if (owner == null) return;
                Input.SetBounds(owner.Px(9),(Height-Input.Height)/2,Math.Max(1,Width-owner.Px(35)),Input.Height);
            }

            int ArrowAt(Point point) {
                if (!ClientRectangle.Contains(point) || point.X < Width-owner.Px(25)) return 0;
                return point.Y < Height/2 ? 1 : -1;
            }

            void SetHot(int direction) {
                if (hot == direction) return;
                hot = direction;
                Invalidate();
            }

            protected override void OnMouseMove(MouseEventArgs e) {
                base.OnMouseMove(e);
                SetHot(ArrowAt(e.Location));
            }

            protected override void OnMouseLeave(EventArgs e) {
                base.OnMouseLeave(e);
                SetHot(0);
            }

            protected override void OnMouseDown(MouseEventArgs e) {
                base.OnMouseDown(e);
                if (e.Button != MouseButtons.Left) return;
                Input.Focus();
                pressed = ArrowAt(e.Location);
                if (pressed == 0) return;
                hot = pressed;
                Capture = true;
                Step(pressed);
                repeat.Interval = 400;
                repeat.Start();
                Invalidate();
            }

            protected override void OnMouseCaptureChanged(EventArgs e) {
                base.OnMouseCaptureChanged(e);
                if (Capture || pressed == 0) return;
                repeat.Stop();
                pressed = 0;
                Invalidate();
            }

            protected override void Dispose(bool disposing) {
                if (disposing) repeat.Dispose();
                base.Dispose(disposing);
            }

            protected override void OnPaintBackground(PaintEventArgs e) {
                var p = owner.theme;
                var g = e.Graphics;
                g.Clear(p.Surface);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                Box(g,ClientRectangle,owner.Px(4),p.Control,ContainsFocus ? p.Accent : p.Outline);
                int half = Height/2, x = Width-owner.Px(14);
                if (hot != 0 && Enabled) {
                    var bounds = new Rectangle(x-owner.Px(10),hot > 0 ? owner.Px(2) : half,owner.Px(20),half-owner.Px(2));
                    Box(g,bounds,owner.Px(3),pressed == hot ? p.Outline : p.Hover,Color.Transparent);
                }
                var ink = Enabled ? p.Text : p.Secondary;
                owner.DrawChevron(g,x,half/2+1,true,ink);
                owner.DrawChevron(g,x,half+half/2-1,false,ink);
            }
        }

        sealed class SelectorButton : Button {
            readonly SettingsDialog owner;
            readonly string icon;
            internal Color Sample;
            internal string Value;
            internal Rectangle Selector {
                get {
                    if (icon == null) return ClientRectangle;
                    int w = owner.Px(204), h = owner.Px(34);
                    return new Rectangle(Width-owner.Px(16)-w,(Height-h)/2,w,h);
                }
            }
            internal SelectorButton(SettingsDialog owner,string icon=null) {
                this.owner = owner;
                this.icon = icon;
                FlatStyle = FlatStyle.Flat;
                DoubleBuffered = true;
                AccessibleRole = AccessibleRole.ButtonDropDown;
            }

            protected override bool ProcessCmdKey(ref Message msg,Keys keyData) {
                if (keyData == Keys.F4 || keyData == (Keys.Alt | Keys.Down)) {
                    PerformClick();
                    return true;
                }
                return base.ProcessCmdKey(ref msg,keyData);
            }

            protected override void OnPaint(PaintEventArgs e) {
                var g = e.Graphics;
                var p = owner.theme;
                var box = Selector;
                if (icon != null) owner.DrawRow(g,this,icon,null,box.Left);
                else {
                    g.Clear(p.Surface);
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                }
                Box(g,box,owner.Px(4),icon == null && Hot(this) ? p.Hover : p.Control,p.Outline);
                int left = box.Left+owner.Px(11);
                if (!Sample.IsEmpty) {
                    int size = owner.Px(14);
                    Box(g,new Rectangle(left,(Height-size)/2,size,size),owner.Px(3),Sample,Color.FromArgb(55,p.Text));
                    left += owner.Px(22);
                }
                TextRenderer.DrawText(g,Value ?? Text,Font,new Rectangle(left,0,box.Right-owner.Px(25)-left,Height),
                    p.Text,TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis |
                    TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
                owner.DrawChevron(g,box.Right-owner.Px(16),Height/2,false,p.Text);
                int focus = icon == null ? -3 : 2;
                if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(box,focus,focus),p.Text,p.Surface);
            }
        }

        sealed class ActionRow : Button {
            readonly SettingsDialog owner;
            readonly string icon;
            string note,action;

            internal ActionRow(SettingsDialog owner,string name,string icon,string title,string status,string button) {
                this.owner = owner;
                this.icon = icon;
                Name = name;
                Text = title;
                SetStatus(status,button);
            }

            internal void SetStatus(string status,string button) {
                note = status;
                action = button;
                AccessibleName = Text+"、"+note+"、"+action;
                Invalidate();
            }

            protected override void OnPaint(PaintEventArgs e) {
                var g = e.Graphics;
                var p = owner.theme;
                int w = owner.Px(160), h = owner.Px(34);
                var box = new Rectangle(Width-owner.Px(16)-w,(Height-h)/2,w,h);
                owner.DrawRow(g,this,icon,note,box.Left);
                Box(g,box,owner.Px(4),p.Control,p.Outline);
                TextRenderer.DrawText(g,action,Font,box,Enabled ? p.Text : p.Secondary,Center);
                if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(box,2,2),p.Text,p.Surface);
            }
        }

        sealed class ActionButton : Button {
            readonly SettingsDialog owner;
            readonly bool primary;
            internal ActionButton(SettingsDialog owner,bool primary) {
                this.owner = owner;
                this.primary = primary;
                FlatStyle = FlatStyle.Flat;
                Dock = DockStyle.Fill;
                Margin = new Padding(4,0,4,0);
            }

            protected override void OnPaint(PaintEventArgs e) {
                var g = e.Graphics;
                var p = owner.theme;
                g.Clear(p.Surface);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                Color fill = primary ? p.Accent : p.Control, ink = primary ? p.OnAccent : p.Text;
                Box(g,ClientRectangle,owner.Px(4),fill,primary ? fill : p.Outline);
                if (Hot(this)) Box(g,ClientRectangle,owner.Px(4),Color.FromArgb(Capture ? 38 : 18,ink),Color.Transparent);
                TextRenderer.DrawText(g,Text,Font,ClientRectangle,Enabled ? ink : p.Secondary,Center);
                if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(ClientRectangle,-3,-3),ink,fill);
            }
        }

        sealed class MenuRenderer : ToolStripSystemRenderer {
            readonly Palette theme;
            internal MenuRenderer(Palette theme) { this.theme = theme; }
            protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) { e.Graphics.Clear(theme.Control); }
            protected override void OnRenderImageMargin(ToolStripRenderEventArgs e) { }
            protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e) {
                if (e.Item.Selected) using (var brush = new SolidBrush(theme.Accent))
                    e.Graphics.FillRectangle(brush,new Rectangle(Point.Empty,e.Item.Size));
            }
            protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e) {
                e.TextColor = e.Item.Selected ? theme.OnAccent : theme.Text;
                base.OnRenderItemText(e);
            }
            static void DrawCheck(Graphics g,Font font,Rectangle bounds,Color color) {
                TextRenderer.DrawText(g,"✓",font,bounds,color,Center);
            }
            internal void DrawFontItem(DrawItemEventArgs e,string name,bool current,int checkWidth) {
                bool selected = (e.State & DrawItemState.Selected) != 0;
                var ink = selected ? theme.OnAccent : theme.Text;
                var bounds = e.Bounds;
                if (selected) using (var brush = new SolidBrush(theme.Accent)) e.Graphics.FillRectangle(brush,bounds);
                if (current) DrawCheck(e.Graphics,e.Font,new Rectangle(bounds.X,bounds.Y,checkWidth,bounds.Height),ink);
                TextRenderer.DrawText(e.Graphics,name,e.Font,new Rectangle(bounds.X+checkWidth,bounds.Y,bounds.Width-checkWidth,bounds.Height),
                    ink,TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
            protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e) {
                DrawCheck(e.Graphics,e.Item.Font,e.ImageRectangle,e.Item.Selected ? theme.OnAccent : theme.Text);
            }
        }
    }
}
