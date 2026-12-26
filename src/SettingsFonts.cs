using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Madobe {
    internal sealed partial class SettingsDialog {
        readonly FontEditor fontEditor;

        internal void RefreshNvimFont() {
            if (edited.GuiFont == null) fontEditor.LoadChoices();
        }

        // Keep ListBox's keyboard search, selection and scrollbar. Between whole rows
        // draw the visible slice ourselves, including the two partially visible items.
        internal sealed class FontListBox : ListBox {
            [DllImport("user32")]
            static extern bool RedrawWindow(IntPtr hwnd,IntPtr rect,IntPtr region,uint flags);
            const uint RdwInvalidate = 0x1, RdwFrame = 0x400;

            readonly Timer frames = new Timer { Interval=10 };
            readonly Stopwatch clock = new Stopwatch();
            double start, target, startTime, lastFrame, duration;
            int inset;

            internal FontListBox() {
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                    ControlStyles.OptimizedDoubleBuffer | ControlStyles.Opaque,true);
                frames.Tick += (sender,e) => Advance();
            }

            internal int ScrollPosition { get { return TopIndex*ItemHeight+inset; } }
            internal bool Scrolling { get { return frames.Enabled; } }

            void Wheel(int delta) {
                int lines = SystemInformation.MouseWheelScrollLines;
                if (lines == 0 || delta == 0) return;
                int page = ClientSize.Height/ItemHeight;
                double step = (lines < 0 ? page : Math.Min(page,lines))*ItemHeight;
                double distance = -delta*step/SystemInformation.MouseWheelScrollDelta;
                int limit = Math.Max(0,(Items.Count-page)*ItemHeight);
                double current = ScrollPosition;
                // Accumulate fast ticks without queuing animations. Reverse immediately.
                double origin = Scrolling && (target-current)*distance > 0 ? target : current;
                double next = Math.Max(0,Math.Min(limit,origin+distance));
                if (Scrolling && next == target) return;
                start = current;
                target = next;
                if (!SystemInformation.IsComboBoxAnimationEnabled) {
                    Stop();
                    MoveTo((int)Math.Round(target));
                    return;
                }
                if (!Scrolling) {
                    if (target == start) return;
                    clock.Restart();
                    lastFrame = 0;
                    frames.Start();
                }
                // Retarget from the last displayed frame, even when wheel messages
                // arrive faster than timer ticks. Give long jumps a few extra frames.
                startTime = lastFrame;
                duration = 130+Math.Min(80,Math.Abs(target-start)*4/ItemHeight);
            }

            void Advance() {
                lastFrame = clock.Elapsed.TotalMilliseconds;
                double remaining = Math.Max(0,1-(lastFrame-startTime)/duration);
                int position = (int)Math.Round(target+(start-target)*remaining*remaining);
                MoveTo(position);
                if (position == (int)Math.Round(target)) Stop();
            }

            void MoveTo(int position) {
                if (position == ScrollPosition) return;
                int first = TopIndex;
                // Suppress the native scroll blit. Paint the entire new frame together.
                BeginUpdate();
                try {
                    inset = position%ItemHeight;
                    TopIndex = position/ItemHeight;
                    Highlight(PointToClient(Cursor.Position));
                } finally { EndUpdate(); }
                // BeginUpdate also suppresses the non-client scrollbar repaint.
                // Its position is current, but Invalidate alone only paints the list.
                if (TopIndex != first) RedrawWindow(Handle,IntPtr.Zero,IntPtr.Zero,RdwInvalidate | RdwFrame);
                else Invalidate();
            }

            void Highlight(Point point) {
                if (!ClientRectangle.Contains(point)) return;
                int first = TopIndex;
                int index = first+(point.Y+inset)/ItemHeight;
                if (index >= Items.Count || index == SelectedIndex) return;
                // Don't let native selection scroll a partially visible item into view.
                SelectedIndex = index;
                if (TopIndex != first) TopIndex = first;
            }

            void Stop() {
                frames.Stop();
                clock.Stop();
            }

            protected override void OnMouseMove(MouseEventArgs e) {
                base.OnMouseMove(e);
                Highlight(e.Location);
            }

            protected override void WndProc(ref Message m) {
                const int WheelMessage=0x20a, LeftDown=0x201, KeyDownMessage=0x100, VerticalScroll=0x115;
                if (m.Msg == WheelMessage) {
                    Wheel((short)(m.WParam.ToInt64() >> 16));
                    return;
                }
                if (m.Msg == LeftDown || m.Msg == KeyDownMessage || m.Msg == VerticalScroll) {
                    Stop();
                    // Align the item under the pointer before native click hit testing.
                    if (inset != 0) {
                        int y = (short)(m.LParam.ToInt64() >> 16);
                        if (m.Msg == LeftDown && y%ItemHeight+inset >= ItemHeight) TopIndex++;
                        inset = 0;
                        Invalidate();
                    }
                }
                base.WndProc(ref m);
            }

            // ListBox can also request individual item paints synchronously on selection
            // changes. Their native coordinates do not include the fractional row.
            protected override void OnDrawItem(DrawItemEventArgs e) {
                Invalidate();
            }

            protected override void OnPaint(PaintEventArgs e) {
                e.Graphics.Clear(BackColor);
                int i = TopIndex, selected = SelectedIndex;
                for (int y=-inset; y<ClientSize.Height && i<Items.Count; y+=ItemHeight,i++) {
                    var bounds = new Rectangle(0,y,ClientSize.Width,ItemHeight);
                    if (bounds.IntersectsWith(e.ClipRectangle))
                        base.OnDrawItem(new DrawItemEventArgs(e.Graphics,Font,bounds,i,
                            i == selected ? DrawItemState.Selected : DrawItemState.None));
                }
            }

            internal void ResetScroll() {
                Stop();
                inset = 0;
            }

            protected override void Dispose(bool disposing) {
                if (disposing) frames.Dispose();
                base.Dispose(disposing);
            }
        }

        sealed class FontEditor : TableLayoutPanel {
            readonly SettingsDialog owner;
            readonly EditorGrid grid;
            readonly string[] families;
            readonly List<FontChoice> choices = new List<FontChoice>();
            readonly SelectorButton add;
            readonly Button reset;

            internal FontEditor(SettingsDialog owner,EditorGrid grid) {
                this.owner = owner;
                this.grid = grid;
                DoubleBuffered = true;
                AutoSize = true;
                AutoSizeMode = AutoSizeMode.GrowAndShrink;
                Anchor = AnchorStyles.Left | AnchorStyles.Right;
                Margin = Padding.Empty;
                Padding = new Padding(12,8,12,8);
                ColumnCount = 6;
                ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
                foreach (int width in new[]{78,26,36,36,36}) ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,width));

                var installed = FontFamily.Families;
                try { families = installed.Select(f => f.Name).Distinct().OrderBy(name => name).ToArray(); }
                finally { foreach (var family in installed) family.Dispose(); }

                add = FamilyPicker("AddFont","フォントを追加",name => {
                    choices.Add(new FontChoice { Name=name,Points=PrimarySize });
                    Rebuild();
                    Preview();
                });
                add.Text = "＋ フォントを追加";
                reset = new ActionButton(owner,false) { Name="ResetFonts",Margin=new Padding(2,3,2,3) };
                Controls.Add(add,0,0);
                Controls.Add(reset,1,0);
                SetColumnSpan(reset,5);
                reset.Click += (sender,e) => {
                    owner.edited.GuiFont = null;
                    LoadChoices();
                    if (owner.Preview != null) owner.Preview(owner.edited);
                };
                LoadChoices();
            }

            float PrimarySize {
                get { return choices.First(c => !c.Missing).Points ?? FontChoice.DefaultPoints; }
            }

            internal void LoadChoices() {
                choices.Clear();
                choices.AddRange(FontChoice.Parse(owner.edited.GuiFont ?? grid.NvimFont));
                if (choices.All(c => c.Missing)) choices.Add(new FontChoice { Name=FontChoice.DefaultFamily });
                // Keep each displayed size with its family when the order changes.
                float size = PrimarySize;
                foreach (var choice in choices)
                    choice.Points = (int)Math.Round(choice.Points ?? size,MidpointRounding.AwayFromZero);
                Rebuild();
            }

            void Preview() {
                owner.edited.GuiFont = String.Join(",",choices.Select(c => c.ToOption()));
                UpdateReset();
                if (owner.Preview != null) owner.Preview(owner.edited);
            }

            void UpdateReset() {
                reset.Enabled = owner.edited.GuiFont != null;
                reset.Text = reset.Enabled ? "Neovim の設定に戻す" : "Neovim の設定を使用中";
                reset.AccessibleName = reset.Text;
            }

            SelectorButton FamilyPicker(string name,string label,Action<string> choose) {
                var picker = new SelectorButton(owner) { Name=name,AccessibleName=label,Dock=DockStyle.Fill };
                var menu = owner.SelectorMenu(picker);
                // Host a scrollable list so even large font collections fit in the menu.
                menu.ShowCheckMargin = false;
                menu.AutoSize = false;
                var list = new FontListBox { Font=owner.body,AccessibleName=label,BorderStyle=BorderStyle.None,
                    DrawMode=DrawMode.OwnerDrawFixed,IntegralHeight=false };
                list.Items.AddRange(families);
                var host = new ToolStripControlHost(list) { AutoSize=false,Margin=Padding.Empty,Padding=Padding.Empty };
                menu.Items.Add(host);
                int current = -1;
                menu.Opening += (sender,e) => {
                    current = Array.IndexOf(families,picker.Text);
                    list.BackColor = owner.theme.Control;
                    list.ForeColor = owner.theme.Text;
                    owner.ApplyScrollBarTheme(list);
                    list.ItemHeight = Math.Max(owner.Px(24),list.Font.Height+owner.Px(4));
                    host.Size = new Size(picker.Width-menu.Padding.Horizontal,list.ItemHeight*Math.Min(12,families.Length));
                    menu.Size = host.Size+menu.Padding.Size;
                    list.SelectedIndex = current;
                };
                menu.Opened += (sender,e) => {
                    list.TopIndex = Math.Max(0,current-5);
                    list.Focus();
                };
                menu.Closed += (sender,e) => list.ResetScroll();
                list.DrawItem += (sender,e) => {
                    if (e.Index >= 0)
                        ((MenuRenderer)menu.Renderer).DrawFontItem(e,families[e.Index],e.Index == current,owner.Px(24));
                };
                Action<int> commit = index => {
                    if (index < 0) return;
                    menu.Close();
                    if (index != current) choose(families[index]);
                };
                list.MouseClick += (sender,e) => {
                    if (e.Button == MouseButtons.Left) commit(list.IndexFromPoint(e.Location));
                };
                list.KeyDown += (sender,e) => {
                    if (e.KeyCode == Keys.Enter) commit(list.SelectedIndex);
                    else if (e.KeyCode == Keys.Escape) menu.Close();
                    else return;
                    e.SuppressKeyPress = true;
                };
                return picker;
            }

            Button MakeButton(string name,string text,string label) {
                return new ActionButton(owner,false) { Name=name,Text=text,AccessibleName=label,Margin=new Padding(2,3,2,3) };
            }

            void MoveChoice(int from,int to) {
                var choice = choices[from];
                choices.RemoveAt(from);
                choices.Insert(to,choice);
                Rebuild();
                GetControlFromPosition(0,to).Focus();
                Preview();
            }

            void AddChoiceRow(int index) {
                string label = (index+1)+" 番目のフォント";
                var family = FamilyPicker("FontFamily"+index,label,name => {
                    choices[index].Name = name;
                    choices[index].Missing = false;
                    Rebuild();
                    Preview();
                });
                var size = new FontSizeField(owner,"FontSize"+index,label+"のサイズ（pt）",value => {
                    choices[index].Points = value;
                    Preview();
                });
                var up = MakeButton("FontUp"+index,"↑",label+"を上へ");
                var down = MakeButton("FontDown"+index,"↓",label+"を下へ");
                var remove = MakeButton("RemoveFont"+index,"×",label+"を削除");
                up.Enabled = index > 0;
                up.Click += (sender,e) => MoveChoice(index,index-1);
                down.Click += (sender,e) => MoveChoice(index,index+1);
                remove.Click += (sender,e) => {
                    choices.RemoveAt(index);
                    Rebuild();
                    Preview();
                };
                var unit = new Label { Text="pt",Font=owner.detail,AutoSize=true,Anchor=AnchorStyles.Left,Margin=Padding.Empty };
                var row = new Control[]{family,size,unit,up,down,remove};
                for (int column=0; column<row.Length; column++) {
                    row[column].TabIndex = index*ColumnCount+column;
                    Controls.Add(row[column],column,index);
                }
            }

            void UpdateRemoveButtons() {
                int installed = choices.Count(c => !c.Missing);
                for (int i=0; i<choices.Count; i++)
                    GetControlFromPosition(5,i).Enabled = choices[i].Missing || installed > 1;
            }

            void Rebuild() {
                SuspendLayout();
                // Reuse the populated Windows font lists when reordering or editing.
                int previous = GetRow(add);
                for (int i=previous-1; i>=choices.Count; i--)
                    for (int col=0; col<ColumnCount; col++) GetControlFromPosition(col,i).Dispose();
                RowCount = choices.Count+1;
                while (RowStyles.Count > RowCount) RowStyles.RemoveAt(RowStyles.Count-1);
                while (RowStyles.Count < RowCount)
                    RowStyles.Add(new RowStyle(SizeType.Absolute,RowStyles.Count == 0 ? 39 : RowStyles[0].Height));
                SetRow(add,choices.Count);
                SetRow(reset,choices.Count);
                add.TabIndex = choices.Count*ColumnCount;
                reset.TabIndex = add.TabIndex+1;
                for (int i=previous; i<choices.Count; i++) AddChoiceRow(i);
                for (int i=0; i<choices.Count; i++) {
                    var choice = choices[i];
                    var picker = GetControlFromPosition(0,i);
                    picker.Text = choice.Name+(choice.Missing ? "（未インストール）" : "");
                    picker.AccessibleName = (i+1)+" 番目のフォント、"+picker.Text;
                    ((FontSizeField)GetControlFromPosition(1,i)).SetPoints((int)choice.Points.Value);
                    GetControlFromPosition(4,i).Enabled = i+1 < choices.Count;
                }
                UpdateRemoveButtons();
                UpdateReset();
                ApplyTheme();
                ResumeLayout(true);
            }

            internal void ApplyTheme() {
                foreach (Control control in Controls) {
                    var size = control as FontSizeField;
                    if (size != null) {
                        size.Input.BackColor = owner.theme.Control;
                        size.Input.ForeColor = owner.theme.Text;
                    }
                    control.BackColor = owner.theme.Surface;
                    control.ForeColor = owner.theme.Text;
                }
            }

            protected override void OnPaintBackground(PaintEventArgs e) {
                e.Graphics.Clear(owner.theme.Background);
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                Box(e.Graphics,ClientRectangle,owner.Px(8),owner.theme.Surface,owner.theme.Border);
            }
        }
    }
}
