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

        void ApplyTheme() {
            BackColor = theme.Background;
            ForeColor = theme.Text;
            actions.BackColor = theme.Surface;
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
            int index = fields.Controls.GetChildIndex(row);
            bool first = fields.Controls[index-1] is Label;
            bool last = index == fields.Controls.Count-1 || fields.Controls[index+1] is Label;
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
                owner.DrawRow(g,this,icon,note,track.Left);
                Box(g,track,(h-1)/2,Checked ? p.Accent : p.Control,Checked ? p.Accent : p.Secondary);
                int size = owner.Px(Hot(this) ? 14 : 12), inset = (h-size)/2;
                using (var brush = new SolidBrush(Checked ? p.OnAccent : p.Secondary))
                    g.FillEllipse(brush,Checked ? track.Right-inset-size : track.Left+inset,track.Top+inset,size,size);
                if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(track,3,3),p.Text,p.Surface);
            }
        }

        sealed class ColorRow : Button {
            readonly SettingsDialog owner;
            readonly string icon;
            internal Color Sample;
            internal string Value;
            internal Rectangle Selector {
                get {
                    int w = owner.Px(204), h = owner.Px(34);
                    return new Rectangle(Width-owner.Px(16)-w,(Height-h)/2,w,h);
                }
            }
            internal ColorRow(SettingsDialog owner,string icon) {
                this.owner = owner;
                this.icon = icon;
                AccessibleRole = AccessibleRole.ButtonDropDown;
            }

            protected override void OnPaint(PaintEventArgs e) {
                var g = e.Graphics;
                var p = owner.theme;
                var box = Selector;
                owner.DrawRow(g,this,icon,null,box.Left);
                Box(g,box,owner.Px(4),p.Control,p.Outline);
                int size = owner.Px(14);
                Box(g,new Rectangle(box.Left+owner.Px(11),(Height-size)/2,size,size),owner.Px(3),Sample,Color.FromArgb(55,p.Text));
                TextRenderer.DrawText(g,Value,Font,new Rectangle(box.Left+owner.Px(33),0,box.Width-owner.Px(58),Height),
                    p.Text,LeftText | TextFormatFlags.SingleLine);
                int x = box.Right-owner.Px(16), y = Height/2, d = owner.Px(4);
                using (var pen = new Pen(p.Text,1.2f*DeviceDpi/96))
                    g.DrawLines(pen,new[]{new Point(x-d,y-d/2),new Point(x,y+d/2),new Point(x+d,y-d/2)});
                if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(box,2,2),p.Text,p.Surface);
            }
        }

        sealed class UpdateRow : Button {
            readonly SettingsDialog owner;
            string note,action;

            internal UpdateRow(SettingsDialog owner) {
                this.owner = owner;
                Name = "CheckForUpdates";
                Text = "Madobe "+UpdateRelease.Current;
                SetStatus("GitHub で最新版を確認します","更新を確認");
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
                owner.DrawRow(g,this,"\uE895",note,box.Left);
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
                TextRenderer.DrawText(g,Text,Font,ClientRectangle,ink,Center);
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
            protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e) {
                TextRenderer.DrawText(e.Graphics,"✓",e.Item.Font,e.ImageRectangle,e.Item.Selected ? theme.OnAccent : theme.Text,Center);
            }
        }
    }
}
