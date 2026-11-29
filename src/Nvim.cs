using System;
using System.ComponentModel;
using System.IO;
using System.IO.Pipes;
using System.Diagnostics;
using System.Globalization;
using System.Net.Sockets;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
using System.Text;

namespace Madobe {
    internal sealed class Nvim : IDisposable {
        readonly BlockingCollection<object> outgoing = new BlockingCollection<object>();
        readonly ConcurrentDictionary<int,TaskCompletionSource<object>> pending = new ConcurrentDictionary<int,TaskCompletionSource<object>>();
        Process process;
        IDisposable connection;
        int sequence, ended;
        public event Action<string,object[]> Notification;
        public event Action<string> Stopped;
        string lastError = "";
        const string RequiredVersion = "Neovim 0.11 以降";
        static void AppendArgument(StringBuilder commandLine,string argument) {
            // ProcessStartInfo on .NET Framework takes one Windows command-line string.
            commandLine.Append(" \"");
            int backslashes = 0;
            foreach (char c in argument) {
                if (c == '\\') {
                    backslashes++;
                } else {
                    commandLine.Append('\\',c == '"' ? 2*backslashes+1 : backslashes);
                    commandLine.Append(c);
                    backslashes = 0;
                }
            }
            commandLine.Append('\\',2*backslashes).Append('"');
        }
        public void Start(string directory, params string[] arguments) {
            var args = new StringBuilder("--embed");
            foreach (string argument in arguments) AppendArgument(args,argument);
            string configured = Environment.GetEnvironmentVariable("MADOBE_NVIM");
            string executable = configured ?? "nvim.exe";
            if (String.IsNullOrWhiteSpace(executable))
                throw new IOException("MADOBE_NVIM に "+RequiredVersion+" の nvim.exe のフルパスを指定するか、設定を解除してください。");
            process = new Process();
            process.StartInfo = new ProcessStartInfo(executable,args.ToString()) {
                WorkingDirectory = directory, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardInput = true, RedirectStandardError = true
            };
            process.ErrorDataReceived += (o,e) => { if (!String.IsNullOrWhiteSpace(e.Data)) lastError = e.Data; };
            try { process.Start(); }
            catch (Win32Exception ex) {
                bool missing = ex.NativeErrorCode == 2 || ex.NativeErrorCode == 3; // File or path not found.
                string heading = missing ? "Neovim の実行ファイルが見つかりません。" : "Neovim を起動できませんでした。";
                string guide = configured == null
                    ? "PowerShell で where.exe nvim.exe を実行し、"+RequiredVersion+" の bin フォルダーが PATH にあるか確認してください。"
                    : "MADOBE_NVIM に "+RequiredVersion+" の nvim.exe のフルパスを指定するか、設定を解除して PATH を使用してください。";
                string source = configured == null ? "起動対象: nvim.exe" : "MADOBE_NVIM = "+configured;
                throw new IOException(heading+Environment.NewLine+source+Environment.NewLine+guide+Environment.NewLine+ex.Message,ex);
            }
            process.BeginErrorReadLine();
            StartRpc(process.StandardOutput.BaseStream,process.StandardInput.BaseStream);
        }

        public async Task Connect(string address) {
            const string pipePrefix = @"\\.\pipe\";
            const int timeout = 5000;
            Stream stream;
            try {
                if (address.StartsWith(pipePrefix,StringComparison.OrdinalIgnoreCase) || address.IndexOf(':') < 0) {
                    string name = address.StartsWith(pipePrefix,StringComparison.OrdinalIgnoreCase) ? address.Substring(pipePrefix.Length) : address;
                    if (String.IsNullOrWhiteSpace(name) || name.StartsWith(@"\",StringComparison.Ordinal))
                        throw new ArgumentException("ローカルの名前付きパイプ名を指定してください。");
                    var pipe = new NamedPipeClientStream(".",name,PipeDirection.InOut,PipeOptions.Asynchronous);
                    connection = pipe;
                    await pipe.ConnectAsync(timeout).ConfigureAwait(false);
                    stream = pipe;
                } else {
                    // Neovim may return an IPv6 literal with or without brackets.
                    int colon = address.LastIndexOf(':'), port;
                    string host = address.Substring(0,colon);
                    if (host.StartsWith("[") && host.EndsWith("]")) host = host.Substring(1,host.Length-2);
                    if (Uri.CheckHostName(host) == UriHostNameType.Unknown ||
                        !Int32.TryParse(address.Substring(colon+1),NumberStyles.None,CultureInfo.InvariantCulture,out port) || port < 1 || port > 65535)
                        throw new ArgumentException("TCP の接続先は ホスト:ポート で指定してください。");
                    var tcp = new TcpClient(Socket.OSSupportsIPv6 ? AddressFamily.InterNetworkV6 : AddressFamily.InterNetwork);
                    connection = tcp;
                    if (Socket.OSSupportsIPv6) tcp.Client.DualMode = true;
                    var connect = tcp.ConnectAsync(host,port);
                    await WithTimeout(connect,timeout).ConfigureAwait(false);
                    tcp.NoDelay = true;
                    stream = tcp.GetStream();
                }
                StartRpc(stream,stream);
            } catch (Exception ex) {
                if (connection != null) connection.Dispose();
                throw new IOException("Neovim に接続できません: "+address+Environment.NewLine+ex.Message,ex);
            }
        }

        static async Task WithTimeout(Task task,int milliseconds) {
            if (await Task.WhenAny(task,Task.Delay(milliseconds)).ConfigureAwait(false) != task)
                throw new TimeoutException("Neovim の応答がタイムアウトしました。");
            await task.ConfigureAwait(false);
        }

        void StartRpc(Stream fromNvim,Stream toNvim) {
            Task.Factory.StartNew(() => ReadLoop(fromNvim),TaskCreationOptions.LongRunning);
            Task.Factory.StartNew(() => WriteLoop(toNvim),TaskCreationOptions.LongRunning);
        }
        void End(string error) {
            if (Interlocked.Exchange(ref ended,1) != 0) return;
            outgoing.CompleteAdding();
            foreach (var item in pending) {
                TaskCompletionSource<object> waiter;
                if (pending.TryRemove(item.Key,out waiter)) waiter.TrySetException(new IOException(error));
            }
            if (Stopped != null) Stopped(error);
        }
        void ReadLoop(Stream fromNvim) {
            try {
                var stream = new BufferedStream(fromNvim,65536);
                for (;;) {
                    var msg = (object[])MsgPack.Read(stream);
                    int kind = Convert.ToInt32(msg[0]);
                    if (kind == 2 && Notification != null) Notification((string)msg[1],(object[])msg[2]);
                    if (kind == 1) {
                        TaskCompletionSource<object> waiter;
                        if (!pending.TryRemove(Convert.ToInt32(msg[1]),out waiter)) continue;
                        var error = msg[2] as object[];
                        if (error != null) waiter.TrySetException(new IOException(Convert.ToString(error[error.Length-1])));
                        else waiter.TrySetResult(msg[3]);
                    }
                }
            } catch (EndOfStreamException) { End(lastError); }
              catch (Exception ex) { End(ex.Message); }
        }
        void WriteLoop(Stream toNvim) {
            try {
                var stream = new BufferedStream(toNvim,16384);
                foreach (var msg in outgoing.GetConsumingEnumerable()) {
                    if (msg is string) WriteInput(stream,(string)msg);
                    else { MsgPack.Write(stream,msg); stream.Flush(); }
                }
            } catch (Exception ex) { End(ex.Message); }
        }
        object[] Request(string method,object[] args,out TaskCompletionSource<object> waiter) {
            int id = Interlocked.Increment(ref sequence);
            waiter = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
            pending[id] = waiter;
            if (Volatile.Read(ref ended) != 0) Reject(id);
            return new object[]{0,id,method,args};
        }
        void Reject(int id) {
            TaskCompletionSource<object> waiter;
            if (pending.TryRemove(id,out waiter)) waiter.TrySetException(new IOException("Neovim は終了しました"));
        }
        void WriteInput(Stream stream,string keys) {
            // nvim_input returns the number of UTF-8 bytes accepted. Keep a partially consumed
            // conversion ahead of the next key, even if a later key is Escape or Enter.
            byte[] bytes = Encoding.UTF8.GetBytes(keys);
            for (int offset=0; offset<bytes.Length;) {
                TaskCompletionSource<object> waiter;
                var msg = Request("nvim_input",new object[]{new ArraySegment<byte>(bytes,offset,bytes.Length-offset)},out waiter);
                MsgPack.Write(stream,msg);
                stream.Flush();
                int accepted = Convert.ToInt32(waiter.Task.GetAwaiter().GetResult());
                if (accepted < 0 || accepted > bytes.Length-offset) throw new IOException("Neovim の入力応答が不正です。");
                offset += accepted;
                if (accepted == 0) Thread.Sleep(1);
            }
        }
        public Task<object> Call(string method, params object[] args) {
            TaskCompletionSource<object> waiter;
            var msg = Request(method,args,out waiter);
            try { outgoing.Add(msg); }
            catch (InvalidOperationException) { Reject((int)msg[1]); }
            return waiter.Task;
        }
        internal static void CheckVersion(Dictionary<string,object> version,bool embedded) {
            if (Convert.ToInt32(version["major"]) != 0 || Convert.ToInt32(version["minor"]) >= 11) return;
            string detected = String.Format(CultureInfo.InvariantCulture,"{0}.{1}.{2}",version["major"],version["minor"],version["patch"]);
            string guide = embedded
                ? "Neovim を更新し、MADOBE_NVIM または PATH が更新した nvim.exe を指すことを確認してください。"
                : "接続先の Neovim を更新してサーバーを再起動し、もう一度接続してください。";
            throw new IOException("検出した Neovim は "+detected+" です。Madobe には "+RequiredVersion+" が必要です。"+Environment.NewLine+guide);
        }
        public async Task AttachUi(int columns,int rows) {
            bool embedded = process != null;
            var info = Call("nvim_get_api_info");
            if (!embedded) await WithTimeout(info,5000).ConfigureAwait(false);
            var api = (object[])await info.ConfigureAwait(false);
            var version = (Dictionary<string,object>)((Dictionary<string,object>)api[1])["version"];
            CheckVersion(version,embedded);
            var empty = new Dictionary<string,object>();
            await Call("nvim_set_client_info","madobe",new Dictionary<string,object>{{"major",2}},"ui",empty,empty).ConfigureAwait(false);

            // Only a new embedded session needs startup globals and default mappings before init.lua.
            const string startup = @"vim.g.madobe = true
                vim.keymap.set('n', '<X1Mouse>', '<C-o>', {desc='Jump back'})
                vim.keymap.set('n', '<X2Mouse>', '<C-i>', {desc='Jump forward'})
                -- Neovim reports rapid clicks on the same cell as separate keycodes.
                -- Resolve each through the single-click mapping, including user overrides.
                for _, button in ipairs({'X1Mouse', 'X2Mouse'}) do
                    for count = 2, 4 do
                        vim.keymap.set('n', '<'..count..'-'..button..'>', '<'..button..'>', {remap=true})
                    end
                end";
            const string readConfig = @"local channel, embedded = ...
              local function configure()
                vim.rpcnotify(channel, 'madobe_ime_in_cmdline', vim.g.madobe_ime_in_cmdline ~= false)
                if vim.g.madobe_restore_ime_in_insert == true then
                    vim.rpcnotify(channel, 'madobe_restore_ime_in_insert', true)
                end
                if vim.g.madobe_vertical_scrollbar == true then
                    vim.rpcnotify(channel, 'madobe_vertical_scrollbar', channel)
                end
                local keys = {'madobe_title_background_color', 'madobe_nerd_font', 'madobe_ligatures'}
                local watcher = 'MadobeConfigChanged'..channel
                vim.cmd(string.format([[
                    function! %s(dict, key, change) abort
                        let value = get(a:change, 'new', '')
                        if a:key ==# 'madobe_ligatures'
                            let value = value is v:false ? v:false : v:true
                        elseif type(value) != v:t_string
                            let value = ''
                        endif
                        call rpcnotify(%d, a:key, value)
                    endfunction
                ]], watcher, channel))
                for _, key in ipairs(keys) do
                    local value = vim.g[key]
                    if key == 'madobe_ligatures' then
                        vim.rpcnotify(channel, key, value ~= false)
                    else
                        vim.rpcnotify(channel, key, type(value) == 'string' and value or '')
                    end
                    vim.cmd(string.format([[call dictwatcheradd(g:, '%s', '%s')]], key, watcher))
                end
                vim.api.nvim_create_autocmd('UILeave', {callback=function()
                    if vim.v.event.chan ~= channel then return end
                    for _, key in ipairs(keys) do
                        vim.cmd(string.format([[call dictwatcherdel(g:, '%s', '%s')]], key, watcher))
                    end
                    vim.cmd('delfunction '..watcher)
                    return true
                end})
                local colors = vim.g.madobe_ime_cursor_colors
                if type(colors) == 'table' then
                    vim.rpcnotify(channel, 'madobe_ime_cursor_colors',
                        type(colors.halfwidth) == 'string' and colors.halfwidth or '',
                        type(colors.fullwidth) == 'string' and colors.fullwidth or '')
                end
              end
              if embedded then
                vim.api.nvim_create_autocmd('UIEnter', {callback=function()
                    if vim.v.event.chan ~= channel then return end
                    configure()
                    return true
                end})
              else
                configure()
              end";
            var configArgs = new object[]{api[0],embedded};
            if (embedded) await Call("nvim_exec_lua",startup+"\n"+readConfig,configArgs).ConfigureAwait(false);
            await Call("nvim_ui_attach",columns,rows,new Dictionary<string,object>{{"rgb",true},{"ext_linegrid",true}}).ConfigureAwait(false);
            if (!embedded) await Call("nvim_exec_lua",readConfig,configArgs).ConfigureAwait(false);
        }
        public Task DetachUi() { return WithTimeout(Call("nvim_ui_detach"),2000); }
        public void Notify(string method, params object[] args) {
            try { outgoing.Add(new object[]{2,method,args}); } catch (InvalidOperationException) { }
        }
        public void Input(string keys) {
            try { outgoing.Add(keys); } catch (InvalidOperationException) { }
        }
        public void CommitText(string text) {
            if (text.Length > 0) Input(text.Replace("<","<LT>"));
        }
        public Task OpenDroppedFiles(string[] paths) {
            // Pass paths as RPC data. Even :drop expands wildcards inside file names.
            const string open = @"local paths = ...
                local first
                for _, path in ipairs(paths) do
                    local buf = vim.fn.bufadd(path)
                    assert(buf > 0, 'Cannot open ' .. path)
                    vim.bo[buf].buflisted = true
                    first = first or buf
                end
                if not first or first == vim.api.nvim_get_current_buf() then return end
                local windows = vim.fn.win_findbuf(first)
                if #windows > 0 then
                    vim.api.nvim_set_current_win(windows[1])
                elseif vim.bo.modified then
                    vim.cmd.sbuffer(first)
                else
                    vim.cmd.buffer(first)
                end";
            return Call("nvim_exec_lua",open,new object[]{paths});
        }
        public void Dispose() {
            End("");
            if (connection != null) connection.Dispose();
            if (process != null) {
                try { if (!process.HasExited) process.Kill(); } catch (InvalidOperationException) { }
                process.Dispose();
            }
        }
    }
}
