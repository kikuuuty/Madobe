using System;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Madobe {
    internal sealed partial class SettingsDialog : Form {
        readonly Preferences edited;
        readonly Func<Preferences,Preferences> savePreferences;
        readonly TableLayoutPanel fields = new TableLayoutPanel();
        readonly Panel viewport = new Panel();
        readonly TableLayoutPanel actions = new TableLayoutPanel();
        readonly Font body = new Font("Yu Gothic UI",10.5f);
        readonly Font heading = new Font("Yu Gothic UI Semibold",11.25f);
        readonly Font icons = new Font("Segoe Fluent Icons",13.5f);
        readonly Font detail = new Font("Yu Gothic UI",9);

        internal event Action<Preferences> Preview;
        internal Task PendingSave { get; private set; }
        internal Preferences SavedPreferences { get; private set; }

        internal SettingsDialog(Preferences preferences,Color editorBackground,Color editorForeground,Func<Preferences,Preferences> savePreferences) {
            this.savePreferences = savePreferences;
            edited = preferences.Copy();
            Text = "Madobe の設定";
            Name = "MadobeSettings";
            ShowInTaskbar = false;
            MinimizeBox = MaximizeBox = false;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.Manual;
            SuspendLayout();
            AutoScaleDimensions = new SizeF(96,96);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = body;
            ImeMode = ImeMode.Disable;
            ClientSize = new Size(540,540);

            fields.AutoSize = true;
            fields.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            fields.Dock = DockStyle.Top;
            fields.Padding = new Padding(22,0,22,20);
            fields.ColumnCount = 1;
            fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            AddHeading("表示");
            AddChoice("\uE8CB","縦スクロールバー",edited.VerticalScrollbar,value => edited.VerticalScrollbar = value,true);
            AddChoice("\uE8D2","フォントの合字",edited.Ligatures,value => edited.Ligatures = value,true);
            AddColor("\uE737","タイトルバーの背景色","エディターに合わせる","固定色",edited.TitleBackground,editorBackground,
                value => edited.TitleBackground = value);
            AddHeading("日本語入力");
            AddChoice("\uE81C","前回の IME 状態を復元",edited.RestoreInsertIme,
                value => edited.RestoreInsertIme = value,false,"挿入・置換モードに戻ったとき");
            AddChoice("\uE756","コマンドラインと検索で IME を許可",edited.CommandLineIme,
                value => edited.CommandLineIme = value,false);
            AddColor("\uE943","半角・直接入力のカーソル色","Neovim の設定色","指定色",edited.HalfWidthCursor,
                editorForeground,value => edited.HalfWidthCursor = value);
            AddColor("\uE8AC","全角入力のカーソル色","既定のオレンジ","指定色",edited.FullWidthCursor,
                EditorGrid.DefaultFullWidthCursor,value => edited.FullWidthCursor = value);

            var save = new ActionButton(this,true) { Name="SaveSettings",Text="保存" };
            var cancel = new ActionButton(this,false) { Name="CancelSettings",Text="キャンセル",DialogResult=DialogResult.Cancel };
            save.Click += (sender,e) => PendingSave = SaveAsync();
            AcceptButton = save;
            CancelButton = cancel;
            actions.Dock = DockStyle.Bottom;
            actions.Height = 64;
            actions.ColumnCount = 2;
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));
            actions.Padding = new Padding(18,15,18,15);
            actions.Paint += (sender,e) => {
                using (var pen = new Pen(theme.Border)) e.Graphics.DrawLine(pen,0,0,actions.Width,0);
            };
            actions.Controls.Add(cancel);
            actions.Controls.Add(save);
            viewport.Dock = DockStyle.Fill;
            viewport.AutoScroll = true;
            viewport.Controls.Add(fields);
            Controls.Add(viewport);
            Controls.Add(actions);
            ResumeLayout(true);
        }

        protected override void Dispose(bool disposing) {
            base.Dispose(disposing);
            if (disposing) {
                body.Dispose();
                heading.Dispose();
                icons.Dispose();
                detail.Dispose();
            }
        }

        async Task SaveAsync() {
            var snapshot = edited.Copy();
            Enabled = false;
            try {
                SavedPreferences = await Task.Run(() => savePreferences(snapshot));
                DialogResult = DialogResult.OK;
            } catch (IOException ex) { ShowSaveError(ex); }
              catch (UnauthorizedAccessException ex) { ShowSaveError(ex); }
            finally { Enabled = true; }
        }

        void ShowSaveError(Exception ex) {
            MessageBox.Show(this,"設定を保存できませんでした。\n"+ex.Message,"Madobe",MessageBoxButtons.OK,MessageBoxIcon.Error);
        }

        protected override void OnFormClosing(FormClosingEventArgs e) {
            base.OnFormClosing(e);
            // Once the write starts, Cancel must not report that the edits were discarded.
            if (PendingSave != null && !PendingSave.IsCompleted) e.Cancel = true;
        }

        protected override void OnLoad(EventArgs e) {
            base.OnLoad(e);
            var area = Screen.FromControl(Owner).WorkingArea;
            var margin = SizeFromClientSize(new Size(0,0));
            viewport.AutoScroll = false;
            ClientSize = new Size(Math.Min(540 * DeviceDpi / 96,Math.Max(1,area.Width-margin.Width)),ClientSize.Height);
            PerformLayout();
            viewport.PerformLayout();
            int height = fields.GetPreferredSize(new Size(viewport.ClientSize.Width,0)).Height + actions.Height;
            int availableHeight = Math.Max(1,area.Height-margin.Height);
            viewport.AutoScroll = height > availableHeight;
            ClientSize = new Size(ClientSize.Width,Math.Min(height,availableHeight));
            int inset = 18 * DeviceDpi / 96;
            int left = Owner.Right-Width-inset;
            if (Width+inset > Owner.Width) left = Owner.Left+(Owner.Width-Width)/2;
            Location = new Point(Math.Max(area.Left,Math.Min(area.Right-Width,left)),
                Math.Max(area.Top,Math.Min(area.Bottom-Height,Owner.Top+(Owner.Height-Height)/2)));
        }

        void AddHeading(string text) {
            fields.Controls.Add(new Label { Text=text,Font=heading,AutoSize=true,Margin=new Padding(0,15,0,8) });
        }

        void AddRow(ButtonBase row) {
            row.FlatStyle = FlatStyle.Flat;
            row.Margin = Padding.Empty;
            row.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            row.Height = 55;
            fields.Controls.Add(row);
        }

        void AddChoice(string icon,string label,bool value,Action<bool> change,bool preview,string note=null) {
            var check = new SwitchRow(this,icon,note) { Text=label,Checked=value,
                AccessibleName=note == null ? label : note+"に IME 状態を復元" };
            check.CheckedChanged += (sender,e) => {
                change(check.Checked);
                if (preview && Preview != null) Preview(edited);
            };
            AddRow(check);
        }

        void AddColor(string icon,string label,string automatic,string custom,string value,Color fallback,Action<string> change) {
            Color color = EditorGrid.ParseColor(value,fallback);
            var row = new ColorRow(this,icon) { Text=label };
            var menu = new ContextMenuStrip { ShowImageMargin=false,ShowCheckMargin=true,Font=body };
            row.Disposed += (sender,e) => menu.Dispose();
            var reset = new ToolStripMenuItem(automatic);
            var pick = new ToolStripMenuItem(custom+"を選択…");
            menu.Items.AddRange(new ToolStripItem[]{reset,pick});
            Action<bool> select = specified => {
                reset.Checked = !specified;
                pick.Checked = specified;
                row.Sample = specified ? color : fallback;
                row.Value = specified ? custom+"  "+HexColor(color) : automatic;
                row.AccessibleName = label+"、"+row.Value;
                row.Invalidate();
            };
            select(!EditorGrid.ParseColor(value,Color.Empty).IsEmpty);
            reset.Click += (sender,e) => {
                select(false);
                change(null);
                if (Preview != null) Preview(edited);
            };
            pick.Click += (sender,e) => {
                using (var dialog = new ColorDialog { Color=color,FullOpen=true }) {
                    if (dialog.ShowDialog(this) != DialogResult.OK) return;
                    color = dialog.Color;
                    select(true);
                    change(HexColor(color));
                    if (Preview != null) Preview(edited);
                }
            };
            row.ContextMenuStrip = menu;
            menu.Opening += (sender,e) => {
                menu.Renderer = new MenuRenderer(theme);
                menu.ForeColor = theme.Text;
                menu.MinimumSize = new Size(row.Selector.Width,0);
            };
            row.Click += (sender,e) => menu.Show(row,row.Selector.Left,row.Selector.Bottom);
            AddRow(row);
        }

        static string HexColor(Color color) { return String.Format("#{0:X2}{1:X2}{2:X2}",color.R,color.G,color.B); }
    }
}
