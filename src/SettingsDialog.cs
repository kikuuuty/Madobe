using System;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Madobe {
    internal sealed class SettingsDialog : Form {
        readonly Preferences edited;
        readonly Func<Preferences,Preferences> savePreferences;
        readonly TableLayoutPanel fields = new TableLayoutPanel();
        readonly Panel viewport = new Panel();
        readonly FlowLayoutPanel actions = new FlowLayoutPanel();

        internal event Action<Preferences> Preview;
        internal Task PendingSave { get; private set; }
        internal Preferences SavedPreferences { get; private set; }

        internal SettingsDialog(Preferences preferences,Color editorBackground,Func<Preferences,Preferences> savePreferences) {
            this.savePreferences = savePreferences;
            edited = preferences.Copy();
            Text = "Madobe の設定";
            Name = "MadobeSettings";
            ShowInTaskbar = false;
            MinimizeBox = MaximizeBox = false;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.Manual;
            AutoScaleDimensions = new SizeF(96,96);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = SystemFonts.MessageBoxFont;
            ImeMode = ImeMode.Disable;
            ClientSize = new Size(498,406);

            fields.AutoSize = true;
            fields.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            fields.Dock = DockStyle.Top;
            fields.Padding = new Padding(16,12,16,8);
            fields.ColumnCount = 2;
            fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            fields.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            AddHeading("表示");
            AddChoice("縦スクロールバー",edited.VerticalScrollbar,value => edited.VerticalScrollbar = value,true);
            AddChoice("フォントの合字",edited.Ligatures,value => edited.Ligatures = value,true);
            AddColor("タイトルバーの背景色","エディターに合わせる","固定色",edited.TitleBackground,editorBackground,
                value => edited.TitleBackground = value);
            AddHeading("日本語入力");
            AddChoice("挿入・置換モードに戻ったときに IME 状態を復元",edited.RestoreInsertIme,
                value => edited.RestoreInsertIme = value,false);
            AddChoice("コマンドラインと検索で IME を許可",edited.CommandLineIme,
                value => edited.CommandLineIme = value,false);
            AddColor("半角・直接入力のカーソル色","Neovim の設定色","指定色",edited.HalfWidthCursor,
                SystemColors.Highlight,value => edited.HalfWidthCursor = value);
            AddColor("全角入力のカーソル色","既定（オレンジ）","指定色",edited.FullWidthCursor,
                EditorGrid.DefaultFullWidthCursor,value => edited.FullWidthCursor = value);

            var save = new Button { Name="SaveSettings",Text="保存",AutoSize=true,MinimumSize=new Size(82,27) };
            var cancel = new Button { Name="CancelSettings",Text="キャンセル",AutoSize=true,
                MinimumSize=new Size(82,27),DialogResult=DialogResult.Cancel };
            save.Click += (sender,e) => PendingSave = SaveAsync();
            AcceptButton = save;
            CancelButton = cancel;
            actions.AutoSize = true;
            actions.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            actions.Dock = DockStyle.Bottom;
            actions.FlowDirection = FlowDirection.RightToLeft;
            actions.Padding = new Padding(12,6,12,10);
            actions.WrapContents = false;
            actions.Controls.Add(save);
            actions.Controls.Add(cancel);
            viewport.Dock = DockStyle.Fill;
            viewport.AutoScroll = true;
            viewport.Controls.Add(fields);
            Controls.Add(viewport);
            Controls.Add(actions);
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
            ClientSize = new Size(Math.Min(Math.Max(ClientSize.Width,510 * DeviceDpi / 96),Math.Max(1,area.Width-margin.Width)),ClientSize.Height);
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
            var heading = new Label { Text=text,AutoSize=true,Margin=new Padding(0,12,0,4),
                ForeColor=SystemColors.WindowText };
            int row = fields.RowCount++;
            fields.Controls.Add(heading,0,row);
            fields.SetColumnSpan(heading,2);
        }

        void AddRow(string label,Control control) {
            int row = fields.RowCount++;
            fields.Controls.Add(new Label { Text=label,AutoSize=true,Anchor=AnchorStyles.Left,
                MaximumSize=new Size(270,0),Margin=new Padding(0,5,8,5) },0,row);
            control.Anchor = AnchorStyles.Right;
            fields.Controls.Add(control,1,row);
        }

        void AddChoice(string label,bool value,Action<bool> change,bool preview) {
            var check = new CheckBox { AccessibleName=label,AutoSize=true,Checked=value };
            check.CheckedChanged += (sender,e) => {
                change(check.Checked);
                if (preview && Preview != null) Preview(edited);
            };
            AddRow(label,check);
        }

        void AddColor(string label,string automatic,string custom,string value,Color fallback,Action<string> change) {
            Color color = EditorGrid.ParseColor(value,fallback);
            var mode = new ComboBox { AccessibleName=label,DropDownStyle=ComboBoxStyle.DropDownList,Font=Font };
            mode.Width = TextRenderer.MeasureText(automatic,Font).Width+SystemInformation.VerticalScrollBarWidth+12;
            mode.Items.AddRange(new object[]{automatic,custom});
            mode.SelectedIndex = EditorGrid.ParseColor(value,Color.Empty).IsEmpty ? 0 : 1;
            var picker = new Button { AccessibleName=label+"を選択",AutoSize=true,MinimumSize=new Size(76,0),
                Visible=mode.SelectedIndex == 1 };
            SetColorSample(picker,color);
            var controls = new FlowLayoutPanel { AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,
                FlowDirection=FlowDirection.RightToLeft,WrapContents=false,Margin=Padding.Empty };
            controls.Controls.Add(picker);
            controls.Controls.Add(mode);
            mode.SelectedIndexChanged += (sender,e) => {
                picker.Visible = mode.SelectedIndex == 1;
                change(mode.SelectedIndex == 1 ? HexColor(color) : null);
                if (Preview != null) Preview(edited);
            };
            picker.Click += (sender,e) => {
                using (var dialog = new ColorDialog { Color=color,FullOpen=true }) {
                    if (dialog.ShowDialog(this) != DialogResult.OK) return;
                    color = dialog.Color;
                    SetColorSample(picker,color);
                    change(picker.Text);
                    if (Preview != null) Preview(edited);
                }
            };
            AddRow(label,controls);
        }

        static string HexColor(Color color) { return String.Format("#{0:X2}{1:X2}{2:X2}",color.R,color.G,color.B); }

        static void SetColorSample(Button sample,Color color) {
            sample.Text = HexColor(color);
            if (SystemInformation.HighContrast) return;
            sample.UseVisualStyleBackColor = false;
            sample.BackColor = color;
            sample.ForeColor = EditorWindow.IsDark(color) ? Color.White : Color.Black;
        }
    }
}
