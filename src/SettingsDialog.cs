using System;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Madobe {
    internal sealed partial class SettingsDialog : Form {
        const int DialogWidth = 540, DialogHeight = 452;
        readonly Preferences edited;
        readonly Func<Preferences,Preferences> savePreferences;
        readonly TableLayoutPanel tabs = new TableLayoutPanel();
        TableLayoutPanel fields;
        readonly TableLayoutPanel actions = new TableLayoutPanel();
        readonly Font body = new Font("Yu Gothic UI",10.5f);
        readonly Font heading = new Font("Yu Gothic UI Semibold",11.25f);
        readonly Font icons = new Font("Segoe Fluent Icons",13.5f);
        readonly Font detail = new Font("Yu Gothic UI",9);

        internal event Action<Preferences> Preview;
        internal Task PendingSave { get; private set; }
        internal Preferences SavedPreferences { get; private set; }
        internal UpdateInstaller PendingUpdate { get; private set; }
        readonly CancellationTokenSource updateCancellation = new CancellationTokenSource();
        UpdateRelease available;

        internal SettingsDialog(Preferences preferences,EditorGrid grid,Rectangle bounds,Size frame,Func<Preferences,Preferences> savePreferences) {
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
            ClientSize = new Size(DialogWidth,DialogHeight);
            tabs.Dock = DockStyle.Top;
            tabs.Height = 48;
            tabs.Padding = new Padding(16,4,16,0);
            tabs.AccessibleRole = AccessibleRole.PageTabList;
            tabs.TabIndex = 0;
            actions.TabIndex = 2;
            AddTab("General","一般");
            AddHeading("表示");
            AddChoice("\uE8CB","縦スクロールバー",edited.VerticalScrollbar,value => edited.VerticalScrollbar = value,true);
            AddColor("\uE737","タイトルバーの背景色","エディターに合わせる","固定色",edited.TitleBackground,grid.BackColor,
                value => edited.TitleBackground = value);
            AddHeading("アプリ");
            var defaults = new ActionRow(this,"DefaultApps","\uE8A5","既定のアプリ",
                "Madobe で開くファイルの種類を選びます","Windows の設定を開く");
            defaults.Click += (sender,e) => OpenDefaultApps();
            AddRow(defaults);
            var update = new ActionRow(this,"CheckForUpdates","\uE895","Madobe "+UpdateRelease.Current,
                "GitHub で最新版を確認します","更新を確認");
            update.Click += async (sender,e) => await UpdateAsync(update,updateCancellation.Token);
            AddRow(update);

            AddTab("Window","ウィンドウ");
            AddWindowOptions(bounds,grid,frame);

            AddTab("Fonts","フォント");
            AddFontHeading();
            fontEditor = new FontEditor(this,grid);
            fields.Controls.Add(fontEditor);

            AddTab("Input","日本語入力");
            AddHeading("IME");
            AddChoice("\uE81C","前回の IME 状態を復元",edited.RestoreInsertIme,
                value => edited.RestoreInsertIme = value,false,"挿入・置換モードに戻ったとき");
            AddChoice("\uE756","コマンドラインと検索で IME を許可",edited.CommandLineIme,
                value => edited.CommandLineIme = value,false);
            AddHeading("カーソル色");
            AddColor("\uE943","半角・直接入力のカーソル色","Neovim の設定色","指定色",edited.HalfWidthCursor,
                grid.DefaultForeground,value => edited.HalfWidthCursor = value);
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
            Controls.Add(tabs);
            Controls.Add(actions);
            ResumeLayout(true);
        }

        void AddTab(string name,string title) {
            var page = new Panel { Name=name+"Page",AccessibleName=title,AccessibleRole=AccessibleRole.PropertyPage,
                Dock=DockStyle.Fill,AutoScroll=true,TabIndex=1,Visible=false };
            page.HandleCreated += (sender,e) => ApplyScrollBarTheme(page);
            fields = new TableLayoutPanel { AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,
                Dock=DockStyle.Top,Padding=new Padding(22,0,22,16),ColumnCount=1 };
            fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            page.Controls.Add(fields);
            Controls.Add(page);
            var tab = new SettingsTab(this) { Name=name+"Tab",Text=title,TabIndex=tabs.ColumnCount };
            tabs.ColumnCount++;
            tabs.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,1));
            tabs.Controls.Add(tab);
            tab.CheckedChanged += (sender,e) => page.Visible = tab.Checked;
            tab.Checked = tab.TabIndex == 0;
        }

        protected override bool ProcessCmdKey(ref Message msg,Keys keyData) {
            if (keyData == (Keys.Control | Keys.Tab) || keyData == (Keys.Control | Keys.Shift | Keys.Tab)) {
                int step = (keyData & Keys.Shift) == 0 ? 1 : -1;
                int count = tabs.Controls.Count;
                foreach (SettingsTab tab in tabs.Controls) {
                    if (!tab.Checked) continue;
                    var next = (SettingsTab)tabs.Controls[(tab.TabIndex+step+count)%count];
                    next.Focus();
                    next.Checked = true;
                    return true;
                }
            }
            return base.ProcessCmdKey(ref msg,keyData);
        }

        protected override void Dispose(bool disposing) {
            base.Dispose(disposing);
            if (disposing) {
                updateCancellation.Dispose();
                body.Dispose();
                heading.Dispose();
                icons.Dispose();
                detail.Dispose();
            }
        }

        void OpenDefaultApps() {
            const string page = "ms-settings:defaultapps";
            try {
                string registration = Microsoft.Win32.Registry.GetValue(
                    @"HKEY_LOCAL_MACHINE\Software\RegisteredApplications","Madobe",null) as string;
                if (!String.IsNullOrEmpty(registration)) {
                    using (System.Diagnostics.Process.Start(page+"?registeredAppMachine=Madobe")) { }
                    return;
                }
            } catch (System.ComponentModel.Win32Exception) {
                // Try the general page if the shell rejects the app-specific URI.
            } catch (UnauthorizedAccessException) {
            } catch (System.Security.SecurityException) {
            }
            try {
                using (System.Diagnostics.Process.Start(page)) { }
            } catch (System.ComponentModel.Win32Exception ex) {
                MessageBox.Show(this,"Windows の「既定のアプリ」を開けませんでした。\n"+ex.Message,
                    "Madobe",MessageBoxButtons.OK,MessageBoxIcon.Error);
            }
        }

        async Task UpdateAsync(ActionRow row,CancellationToken token) {
            row.Enabled = false;
            var save = (Button)AcceptButton;
            UpdateInstaller installer = null;
            try {
                if (available == null) {
                    row.SetStatus("GitHub Releases に接続しています","確認中…");
                    available = await UpdateRelease.CheckAsync(token);
                    if (token.IsCancellationRequested) return;
                    if (available == null) row.SetStatus("最新バージョンです","再確認");
                    else row.SetStatus("バージョン "+available.Version+" が利用できます","更新して再起動");
                    return;
                }
                if (MessageBox.Show(this,"Madobe "+available.Version+" に更新しますか？\n\n"+
                    "設定を保存して Madobe を終了し、管理者権限で新版をインストールします。再起動後にファイルや接続は復元されません。\n\n"+
                    "他の Madobe ウィンドウは先に閉じてください。","Madobe のアップデート",
                    MessageBoxButtons.OKCancel,MessageBoxIcon.Information,MessageBoxDefaultButton.Button2) != DialogResult.OK) return;
                save.Enabled = false;
                row.SetStatus("バージョン "+available.Version+" を取得しています","ダウンロード中…");
                string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                installer = await available.DownloadAsync(Path.Combine(local,"Madobe","Updates"),token);
                if (token.IsCancellationRequested) return;
                PendingSave = SaveAsync(installer);
                await PendingSave;
                if (PendingUpdate == null) row.SetStatus("設定を保存できませんでした","更新して再起動");
            } catch (Exception ex) {
                if (token.IsCancellationRequested) return;
                string message = available == null ? "更新を確認できませんでした" : "アップデートに失敗しました";
                available = null;
                row.SetStatus(message,"再確認");
                string reason = ex is OperationCanceledException ? "接続がタイムアウトしました。" : ex.Message;
                MessageBox.Show(this,message+"。\n"+reason,"Madobe",MessageBoxButtons.OK,MessageBoxIcon.Error);
            } finally {
                if (installer != null && PendingUpdate == null) installer.Dispose();
                if (!token.IsCancellationRequested) row.Enabled = save.Enabled = true;
            }
        }

        async Task SaveAsync(UpdateInstaller installer=null) {
            var snapshot = edited.Copy();
            if (!ReadWindowOptions(snapshot)) return;
            Enabled = false;
            try {
                SavedPreferences = await Task.Run(() => savePreferences(snapshot));
                PendingUpdate = installer;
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
            if (!e.Cancel) updateCancellation.Cancel();
        }

        protected override void OnLoad(EventArgs e) {
            base.OnLoad(e);
            var area = Screen.FromControl(Owner).WorkingArea;
            var margin = SizeFromClientSize(new Size(0,0));
            int availableHeight = Math.Max(1,area.Height-margin.Height);
            int inset = Px(18);
            int belowCaption = Owner.PointToScreen(new Point(0,Owner.Padding.Top)).Y+inset;
            int belowHeight = area.Bottom-belowCaption-margin.Height;
            if (belowHeight >= Px(DialogHeight)) availableHeight = Math.Min(availableHeight,belowHeight);
            ClientSize = new Size(Math.Min(Px(DialogWidth),Math.Max(1,area.Width-margin.Width)),
                Math.Min(Px(DialogHeight),availableHeight));
            int left = Owner.Right-Width-inset;
            if (Width+inset > Owner.Width) left = Owner.Left+(Owner.Width-Width)/2;
            int top = Owner.Top+(Owner.Height-Height)/2;
            if (belowCaption+Height <= area.Bottom) top = Math.Max(top,belowCaption);
            Location = new Point(Math.Max(area.Left,Math.Min(area.Right-Width,left)),
                Math.Max(area.Top,Math.Min(area.Bottom-Height,top)));
        }

        void AddHeading(string text) {
            fields.Controls.Add(new Label { Text=text,Font=heading,AutoSize=true,Margin=new Padding(0,15,0,8) });
        }

        void AddRow(ButtonBase row,int height=55) {
            row.FlatStyle = FlatStyle.Flat;
            row.Margin = Padding.Empty;
            row.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            row.Height = height;
            fields.Controls.Add(row);
        }

        void AddFontHeading() {
            var header = new TableLayoutPanel { ColumnCount=2,Height=50,Margin=Padding.Empty,
                Anchor=AnchorStyles.Left | AnchorStyles.Right };
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,184));
            header.Controls.Add(new Label { Text="フォント（上から順に使用）",Font=heading,
                AutoSize=true,Anchor=AnchorStyles.Left,Margin=Padding.Empty });
            var toggle = Choice(null,"フォントの合字",edited.Ligatures,value => edited.Ligatures = value,true);
            toggle.Name = "Ligatures";
            toggle.FlatStyle = FlatStyle.Flat;
            toggle.Dock = DockStyle.Fill;
            toggle.Margin = Padding.Empty;
            header.Controls.Add(toggle);
            fields.Controls.Add(header);
        }

        void AddChoice(string icon,string label,bool value,Action<bool> change,bool preview,string note=null) {
            AddRow(Choice(icon,label,value,change,preview,note));
        }

        SwitchRow Choice(string icon,string label,bool value,Action<bool> change,bool preview,string note=null) {
            var check = new SwitchRow(this,icon,note) { Text=label,Checked=value,
                AccessibleName=note == null ? label : note+"に IME 状態を復元" };
            check.CheckedChanged += (sender,e) => {
                change(check.Checked);
                if (preview && Preview != null) Preview(edited);
            };
            return check;
        }

        void AddColor(string icon,string label,string automatic,string custom,string value,Color fallback,Action<string> change) {
            Color color = EditorGrid.ParseColor(value,fallback);
            var row = new SelectorButton(this,icon) { Text=label };
            var menu = SelectorMenu(row);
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
            AddRow(row);
        }

        ContextMenuStrip SelectorMenu(SelectorButton row) {
            var menu = new ContextMenuStrip { ShowImageMargin=false,ShowCheckMargin=true,Font=body };
            row.Disposed += (sender,e) => menu.Dispose();
            row.ContextMenuStrip = menu;
            menu.Opening += (sender,e) => {
                menu.Renderer = new MenuRenderer(theme);
                menu.ForeColor = theme.Text;
                menu.MinimumSize = new Size(row.Selector.Width,0);
            };
            // Let the row toggle the menu on click. Auto-closing on mouse-down would reopen it on release.
            menu.Closing += (sender,e) => {
                if (e.CloseReason == ToolStripDropDownCloseReason.AppClicked && Hot(row) && MouseButtons == MouseButtons.Left)
                    e.Cancel = true;
            };
            row.Click += (sender,e) => {
                if (menu.Visible) menu.Close();
                else menu.Show(row,row.Selector.Left,row.Selector.Bottom);
            };
            return menu;
        }

        static string HexColor(Color color) { return String.Format("#{0:X2}{1:X2}{2:X2}",color.R,color.G,color.B); }
    }
}
