using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]
namespace Madobe {
    internal sealed partial class EditorWindow : Form {
        readonly Nvim nvim = new Nvim();
        readonly EditorGrid grid = new EditorGrid();
        readonly Timer resize = new Timer { Interval = 20 };
        // A startup script can wait for a key without ever drawing a prompt.
        readonly Timer startupFallback = new Timer { Interval = 2000 };
        bool waitingForFrame = true;
        readonly string directory;
        readonly string[] nvimArguments;
        readonly string serverAddress;
        readonly SettingsStore settingsStore;
        readonly string legacyPlacementFile, previousPlacementFile;
        WindowPlacement? startupPlacement;
        Preferences currentPreferences;
        SettingsDialog settingsDialog;
        internal UpdateInstaller PendingUpdate { get; private set; }
        int channel, scrollbarGeneration;
        WindowPlacement? placementBeforeFullscreen;
        bool lastMaximized;
        bool attached, stopped, confirming;
        string editorTitle = "Madobe";
        Color titleBackground = Color.Empty;
        internal int? AppliedCaptionColor { get; private set; }
        Size sentSize;

        public EditorWindow(string[] arguments,string settingsFile = null) {
            if (settingsFile == null) {
                var appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                settingsFile = Path.Combine(appData,"Madobe","settings.json");
                legacyPlacementFile = Path.Combine(appData,"Madobe","window-state.txt");
                previousPlacementFile = Path.Combine(appData,"gnvim","window-state.txt");
            }
            settingsStore = new SettingsStore(settingsFile);
            serverAddress = GetServerAddress(arguments);
            directory = StartupDirectory(ref arguments);
            nvimArguments = arguments;
            // Deserialize settings while the UI thread builds the controls.
            var loadingSettings = Task.Run(() => settingsStore.Load());
            Text = "Madobe";
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            AutoScaleDimensions = new SizeF(96,96);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(1000,650);
            MinimumSize = new Size(280,180);
            StartPosition = FormStartPosition.CenterScreen;
            grid.AccessibleName = "Neovim エディター";
            grid.Dock = DockStyle.Fill;
            Controls.Add(grid);
            InitializeCaptionButtons();

            grid.DragEnter += DragFilesOver;
            grid.DragOver += DragFilesOver;
            grid.DragDrop += DropFiles;
            BackColor = grid.BackColor;
            grid.BackColorChanged += (o,e) => {
                BackColor = grid.BackColor;
                if (titleBackground.IsEmpty) UpdateTitleBar();
            };
            grid.TitleChanged += title => {
                editorTitle = String.IsNullOrEmpty(title) ? "Madobe" : title;
                if (!confirming) Text = editorTitle;
            };
            grid.GeometryChanged += () => { if (attached && !waitingForFrame && !resize.Enabled) resize.Start(); };
            resize.Tick += (o,e) => { resize.Stop(); ResizeGrid(); };
            nvim.Notification += OnNvimNotification;
            nvim.Stopped += reason => Post(() => Finish(serverAddress != null && !attached && String.IsNullOrEmpty(reason)
                ? "初期化中に Neovim との接続が終了しました: "+serverAddress : reason));
            Activated += (o,e) => SetFocus(true);
            Deactivate += (o,e) => SetFocus(false);
            LocationChanged += (o,e) => grid.PositionIme();
            startupFallback.Tick += (o,e) => RevealWindow();
            var startupSettings = loadingSettings.GetAwaiter().GetResult();
            startupPlacement = startupSettings.Window;
            ApplyPreferences(startupSettings.Preferences);
        }

        static string GetServerAddress(string[] arguments) {
            if (arguments.Length == 0) return null;
            string arg = arguments[0];
            if (arg != "--server" && !arg.StartsWith("--server=",StringComparison.Ordinal)) return null;
            int count = arg == "--server" ? 2 : 1;
            // Mixed Neovim commands such as --server ADDR --remote FILE retain their argv.
            if (arguments.Length > count && arguments[count].StartsWith("--remote",StringComparison.Ordinal) &&
                arguments[count] != "--remote-ui") return null;
            string address = arg == "--server" ? (arguments.Length >= 2 ? arguments[1] : "") : arg.Substring(9);
            if (String.IsNullOrWhiteSpace(address) || (arguments.Length != count &&
                !(arguments.Length == count+1 && arguments[count] == "--remote-ui")))
                throw new ArgumentException("接続先を madobe --server <アドレス> の形式で指定してください。");
            return address;
        }

        static string StartupDirectory(ref string[] arguments) {
            // Keep file-only launches rooted at the first file. Options and their
            // operands belong to Neovim and resolve relative to the caller.
            if (arguments.Length > 0 && Array.TrueForAll(arguments,a => a.Length > 0 && a[0] != '-' && a[0] != '+')) {
                try {
                    var files = Array.ConvertAll(arguments,Path.GetFullPath);
                    string dir = Directory.Exists(files[0]) ? files[0] : Path.GetDirectoryName(files[0]);
                    if (Directory.Exists(dir)) {
                        arguments = files;
                        return dir;
                    }
                } catch (ArgumentException) { } // A Neovim argument need not be a Windows path.
                  catch (NotSupportedException) { }
                  catch (PathTooLongException) { }
            }
            return Environment.CurrentDirectory;
        }

        internal void OnNvimNotification(string name,object[] args) {
            if (name == "redraw") Post(() => grid.Redraw(args));
            else if (name == "madobe_vertical_scrollbar_view" && args.Length == 3 && args[1] is object[] && args[2] is object[])
                Post(() => {
                    if (grid.Scrollbars != null && Convert.ToInt32(args[0]) == scrollbarGeneration)
                        grid.Scrollbars.SetViews((object[])args[1],(object[])args[2]);
                });
        }

        void SetVerticalScrollbar(bool enabled) {
            if (!attached || (grid.Scrollbars != null) == enabled) return;
            if (enabled) grid.Scrollbars = new VerticalScrollbars(grid,nvim,channel);
            else {
                grid.Scrollbars.Dispose();
                grid.Scrollbars = null;
            }
            using (var reader = new StreamReader(typeof(EditorWindow).Assembly.GetManifestResourceStream("Madobe.vertical_scrollbar.lua")))
                nvim.Notify("nvim_exec_lua",reader.ReadToEnd(),new object[]{channel,enabled,++scrollbarGeneration});
        }

        void PreviewAppearance(Preferences preferences) {
            SetTitleBackground(preferences.TitleBackground);
            grid.SetFontOverride(preferences.GuiFont);
            grid.SetLigatures(preferences.Ligatures);
            grid.SetCursorColors(preferences.HalfWidthCursor,preferences.FullWidthCursor);
            SetVerticalScrollbar(preferences.VerticalScrollbar);
        }

        internal void ApplyPreferences(Preferences preferences) {
            currentPreferences = preferences.Copy();
            PreviewAppearance(preferences);
            grid.RestoreImeInInsert = preferences.RestoreInsertIme;
            grid.SetImeInCommandLine(preferences.CommandLineIme);
        }

        void OpenSettings() {
            if (!attached || stopped || confirming || settingsDialog != null) return;
            // Other windows may have saved since this one opened. Only preview the
            // appearance until Save succeeds, so Cancel also preserves IME history.
            var baseline = settingsStore.Load().Preferences;
            var bounds = (placementBeforeFullscreen ?? WindowPlacement.Capture(this,lastMaximized)).Bounds;
            using (var dialog = new SettingsDialog(baseline,grid,bounds,NormalFrameSize(),
                edited => settingsStore.SavePreferences(baseline,edited))) {
                settingsDialog = dialog;
                dialog.Preview += PreviewAppearance;
                grid.NvimFontChanged += dialog.RefreshNvimFont;
                try {
                    PreviewAppearance(baseline);
                    dialog.ShowDialog(this);
                } finally {
                    grid.NvimFontChanged -= dialog.RefreshNvimFont;
                    settingsDialog = null;
                }
                if (stopped || IsDisposed) {
                    if (dialog.PendingUpdate != null) dialog.PendingUpdate.Dispose();
                    return;
                }
                if (dialog.SavedPreferences != null) ApplyPreferences(dialog.SavedPreferences);
                else PreviewAppearance(currentPreferences);
                grid.Focus();
                if (dialog.PendingUpdate != null) CloseForUpdate(dialog.PendingUpdate);
            }
        }

        internal void CloseForUpdate(UpdateInstaller update) {
            PendingUpdate = update;
            Close();
        }

        void Post(Action action) {
            if (!IsHandleCreated || IsDisposed) return;
            try { BeginInvoke((Action)(() => { if (!stopped && !Disposing) action(); })); }
            catch (InvalidOperationException) { } // Window closed while an RPC was in flight.
        }

        async Task<int> PrepareNvim() {
            if (serverAddress == null) nvim.Start(directory,nvimArguments);
            else await nvim.Connect(serverAddress).ConfigureAwait(false);
            return await nvim.InitializeClient().ConfigureAwait(false);
        }

        async void Start(Task<int> client) {
            if (stopped) return;
            startupFallback.Start();
            grid.Focus();
            try {
                channel = await client;
                if (stopped) return;
                sentSize = new Size(grid.Columns,grid.Rows);
                grid.Engine = nvim;
                await nvim.AttachUi(sentSize.Width,sentSize.Height);
                if (stopped) return;
                attached = true;
                settingsButton.Enabled = true;
                SetVerticalScrollbar(currentPreferences.VerticalScrollbar);
                grid.AllowDrop = true;
                SetFocus(ContainsFocus);
                if (!waitingForFrame) {
                    ResizeGrid();
                    return;
                }
                await grid.FirstFrame;
                if (waitingForFrame && !stopped && WindowState != FormWindowState.Minimized &&
                    (currentPreferences.Width.Unit == SizeUnit.Cells || currentPreferences.Height.Unit == SizeUnit.Cells))
                    WindowPlacement.RestoreStartup(this,startupPlacement,currentPreferences,grid.CellSize,NormalFrameSize());
                // Font options can change the cell size in the same batch as the first text.
                // Wait for the resize RPC, not a particular grid size: another UI may constrain it.
                while (waitingForFrame && !stopped && WindowState != FormWindowState.Minimized) {
                    var size = new Size(grid.Columns,grid.Rows);
                    if (sentSize == size) break;
                    sentSize = size;
                    await nvim.Call("nvim_ui_try_resize",size.Width,size.Height);
                }
                RevealWindow();
            } catch (Exception ex) { if (!stopped) Finish(ex.Message); }
        }

        void RevealWindow() {
            if (!waitingForFrame || stopped) return;
            startupFallback.Stop();
            Refresh(); // Complete the double-buffered paint before making the window visible.
            waitingForFrame = false;
            SetCloak(false);
            if (attached) ResizeGrid();
            // Show the first GDI frame before preparing the presentation surface.
            Post(() => {
                grid.EnableFlipPresentation();
                grid.PrepareWideText();
            });
        }
        void DragFilesOver(object sender,DragEventArgs e) {
            e.Effect = attached && !stopped && !confirming && e.Data.GetDataPresent(DataFormats.FileDrop,false)
                ? e.AllowedEffect & DragDropEffects.Copy : DragDropEffects.None;
        }

        async void DropFiles(object sender,DragEventArgs e) {
            DragFilesOver(sender,e);
            if (e.Effect == DragDropEffects.None) return;
            var files = e.Data.GetData(DataFormats.FileDrop,false) as string[];
            if (files == null || files.Length == 0) return;
            try {
                grid.Focus();
                await nvim.OpenDroppedFiles(files);
            } catch (IOException ex) {
                if (!stopped && !IsDisposed && ex.Message.Length != 0)
                    MessageBox.Show(this,ex.Message,"ファイルを開く",MessageBoxButtons.OK,MessageBoxIcon.Information);
            }
        }

        protected override void OnLoad(EventArgs e) {
            base.OnLoad(e);
            // Overlap process startup and RPC negotiation with placement.
            // Only attach once Shown gives us the restored grid dimensions.
            var client = PrepareNvim();
            grid.PrepareInput();
            // Compile the normal shutdown path while Neovim is still starting.
            RuntimeHelpers.PrepareDelegate(new Action<string>(Finish));
            RuntimeHelpers.PrepareDelegate(new Action<string>(CloseEditor));
            RuntimeHelpers.PrepareDelegate(new CommandKeyHandler(ProcessCmdKey));
            Shown += (o,args) => Start(client);
            if (!startupPlacement.HasValue || !startupPlacement.Value.IsValid)
                startupPlacement = WindowPlacement.ReadLegacy(legacyPlacementFile) ?? WindowPlacement.ReadLegacy(previousPlacementFile);
            WindowPlacement.RestoreStartup(this,startupPlacement,currentPreferences,grid.CellSize,NormalFrameSize());
        }

        delegate bool CommandKeyHandler(ref Message msg,Keys keyData);
        protected override bool ProcessCmdKey(ref Message msg,Keys keyData) {
            if (HasCaption && keyData == (Keys.Alt | Keys.Space)) {
                OpenCaptionMenu(PointToScreen(new Point(IconBounds.Left,Padding.Top)));
                return true;
            }
            if (keyData != Keys.F11) return base.ProcessCmdKey(ref msg,keyData);
            // WM_KEYDOWN bit 30 is set for repeats while the key is held.
            if ((msg.LParam.ToInt64() & (1L << 30)) == 0) ToggleFullscreen();
            return true;
        }

        void ToggleFullscreen() {
            if (placementBeforeFullscreen.HasValue) {
                FormBorderStyle = FormBorderStyle.Sizable;
                LayoutCaption();
                placementBeforeFullscreen.Value.Apply(this);
                placementBeforeFullscreen = null;
            } else {
                var monitor = Screen.FromControl(this);
                placementBeforeFullscreen = WindowPlacement.Capture(this,lastMaximized);
                WindowState = FormWindowState.Normal;
                FormBorderStyle = FormBorderStyle.None;
                LayoutCaption();
                Bounds = monitor.Bounds;
            }
        }

        protected override void OnResize(EventArgs e) {
            base.OnResize(e);
            if (WindowState != FormWindowState.Minimized) lastMaximized = WindowState == FormWindowState.Maximized;
            LayoutCaption();
        }

        void SetFocus(bool gained) {
            if (attached && !stopped) nvim.Notify("nvim_ui_set_focus",gained);
        }

        void ResizeGrid() {
            var size = new Size(grid.Columns,grid.Rows);
            if (WindowState == FormWindowState.Minimized || sentSize == size) return;
            sentSize = size;
            nvim.Notify("nvim_ui_try_resize",size.Width,size.Height);
        }

        void Finish(string error) {
            if (stopped) return;
            stopped = true;
            startupFallback.Stop();
            resize.Stop();
            if (settingsDialog != null && settingsDialog.PendingSave != null)
                FinishAfterSave(settingsDialog.PendingSave,error);
            else CloseEditor(error);
        }

        async void FinishAfterSave(Task pending,string error) {
            await pending;
            CloseEditor(error);
        }

        void CloseEditor(string error) {
            if (settingsDialog != null) settingsDialog.Close();
            if (!String.IsNullOrWhiteSpace(error))
                MessageBox.Show(waitingForFrame ? null : this,error,"Madobe",MessageBoxButtons.OK,MessageBoxIcon.Error);
            Task save = null;
            if (attached) {
                var placement = placementBeforeFullscreen ?? WindowPlacement.Capture(this,lastMaximized);
                attached = false;
                save = Task.Run(() => settingsStore.SaveWindow(placement));
            }
            // The worker only uses the captured bounds and the settings file.
            // Let it run during window teardown, then join before the message loop exits.
            try {
                if (!IsDisposed) Close();
            } finally {
                if (save != null) save.GetAwaiter().GetResult();
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e) {
            base.OnFormClosing(e);
            if (!attached) return;
            e.Cancel = true;
            if (stopped) return; // Wait for any pending preferences save.
            grid.Focus();
            if (confirming) return;
            confirming = true;
            ConfirmClose();
        }

        async void ConfirmClose() {
            if (serverAddress != null) {
                // Queue the detach after any pending input. Closing the transport also detaches a busy server.
                try { await nvim.DetachUi(); }
                catch (IOException) { }
                catch (TimeoutException) { }
                Post(() => Finish(""));
                return;
            }
            try {
                var quit = nvim.Call("nvim_command","confirm qall");
                // Slow exit hooks can also keep :qall pending. Only r? means a
                // confirmation prompt is actually waiting for input.
                while (await Task.WhenAny(quit,Task.Delay(100)) != quit) {
                    if (quit.IsCompleted || stopped || IsDisposed) break;
                    Dictionary<string,object> mode;
                    try { mode = (Dictionary<string,object>)await nvim.Call("nvim_get_mode"); }
                    catch (IOException) { break; } // The transport can close during the probe.
                    if (quit.IsCompleted || stopped || IsDisposed) break;
                    if ((string)mode["mode"] == "r?") {
                        Text = "終了の確認 — 画面下部で選択してください  ·  Esc で編集に戻る";
                        break;
                    }
                }
                await quit;
            }
            catch (IOException ex) {
                if (!stopped && ex.Message.Length > 0)
                    MessageBox.Show(this,ex.Message,"Madobe",MessageBoxButtons.OK,MessageBoxIcon.Information);
            } finally {
                confirming = false;
                // A cancelled :confirm qall returns to editing. On exit the RPC
                // ends with the transport, before the Stopped callback reaches us.
                if (PendingUpdate != null && !nvim.HasEnded) {
                    PendingUpdate.Dispose();
                    PendingUpdate = null;
                }
                if (!stopped && !IsDisposed) Text = editorTitle;
            }
        }

        protected override void OnFormClosed(FormClosedEventArgs e) {
            stopped = true;
            startupFallback.Dispose();
            resize.Dispose();
            nvim.Dispose();
            base.OnFormClosed(e);
        }

        [DllImport("dwmapi")] static extern int DwmSetWindowAttribute(IntPtr hwnd,int attribute,ref int value,int size);
        void SetCloak(bool cloak) {
            int value = cloak ? 1 : 0;
            DwmSetWindowAttribute(Handle,13,ref value,sizeof(int)); // DWMWA_CLOAK
        }
        const int DwmImmersiveDarkMode = 20, DwmCaptionColor = 35, DwmTextColor = 36;
        void SetTitleBackground(object value) {
            var color = EditorGrid.ParseColor(value,Color.Empty);
            if (color == titleBackground) return;
            titleBackground = color;
            UpdateTitleBar();
        }
        void UpdateTitleBar() {
            if (!IsHandleCreated) return;
            Color bg = titleBackground.IsEmpty ? grid.BackColor : titleBackground;
            int caption = ColorTranslator.ToWin32(bg);
            if (AppliedCaptionColor == caption) return;
            int dark = IsDark(bg) ? 1 : 0;
            int text = dark != 0 ? 0xffffff : 0;
            UpdateCaptionColors(bg,dark != 0 ? Color.White : Color.Black);
            DwmSetWindowAttribute(Handle,DwmImmersiveDarkMode,ref dark,sizeof(int));
            DwmSetWindowAttribute(Handle,DwmTextColor,ref text,sizeof(int));
            if (DwmSetWindowAttribute(Handle,DwmCaptionColor,ref caption,sizeof(int)) == 0)
                AppliedCaptionColor = caption;
        }
        protected override void OnHandleCreated(EventArgs e) {
            base.OnHandleCreated(e);
            if (waitingForFrame) SetCloak(true);
            AppliedCaptionColor = null;
            SetUpCaption();
            UpdateTitleBar();
        }
    }

    internal static class Program {
        [STAThread] static void Main(string[] args) {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            try {
                EditorWindow window;
                using (var running = new System.Threading.Mutex(false,"kikuuuty.Madobe.Running")) {
                    window = new EditorWindow(args);
                    Application.Run(window);
                }
                using (var update = window.PendingUpdate) {
                    if (update != null) update.Launch();
                }
            }
            catch (Exception ex) { MessageBox.Show(ex.Message,"Madobe",MessageBoxButtons.OK,MessageBoxIcon.Error); }
        }
    }
}
