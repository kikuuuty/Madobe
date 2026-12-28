using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyFileVersion("2.9.9.0")]
namespace Madobe {
    internal sealed partial class WindowPresenter {
        internal int[] ReadFrame(Size expected) {
            if (bits == IntPtr.Zero || size != expected || !GdiFlush()) throw new Exception("Missing retained grid frame");
            int[] pixels = new int[size.Width*size.Height];
            Marshal.Copy(bits,pixels,0,pixels.Length);
            return pixels;
        }
    }

    internal sealed partial class EditorGrid {
        internal void CheckFrame(string name) {
            Update();
            var actual = presenter.ReadFrame(ClientSize);
            paintedRows.Clear();
            Refresh();
            var expected = presenter.ReadFrame(ClientSize);
            for (int i=0; i<actual.Length; i++)
                if (((actual[i]^expected[i]) & 0xffffff) != 0)
                    throw new Exception(name+" differs from a fresh paint at "+i%Width+","+i/Width);
            Console.WriteLine("PASS "+name);
        }

        internal void ShowTestCandidates(byte[] data) {
            candidateData = data;
            pageRows = 0;
            LayoutPage();
            if (page == null || !Focused || measuredCount == 0) throw new Exception("Missing inline IME overlay");
            Invalidate();
        }
    }

    internal static class Smoke {
        static void Check(bool ok,string name) {
            if (!ok) throw new Exception(name);
            Console.WriteLine("PASS " + name);
        }

        static object Rpc(Nvim n,string method,params object[] args) {
            var call = n.Call(method,args);
            if (!call.Wait(5000)) throw new TimeoutException(method);
            return call.Result;
        }

        static object Eval(Nvim n,string code) {
            return Rpc(n,"nvim_exec_lua",code,new object[0]);
        }

        static void Until(Func<bool> condition,string name) {
            var timer = Stopwatch.StartNew();
            while (!condition()) {
                if (timer.ElapsedMilliseconds > 5000) throw new TimeoutException(name);
                Thread.Sleep(10);
            }
            Console.WriteLine("PASS " + name);
        }

        static byte[] CandidateData(string[] words,int selection,int start,int pageSize) {
            using (var mem = new MemoryStream())
            using (var w = new BinaryWriter(mem)) {
                int offset = 24+4*words.Length;
                w.Write(0); w.Write(1); w.Write(words.Length); w.Write(selection); w.Write(start); w.Write(pageSize);
                foreach (string word in words) {
                    w.Write(offset);
                    offset += Encoding.Unicode.GetByteCount(word)+2;
                }
                foreach (string word in words) w.Write(Encoding.Unicode.GetBytes(word+"\0"));
                mem.Position = 0;
                w.Write(offset);
                return mem.ToArray();
            }
        }

        static void Candidates() {
            string[] words = {"へんかん","変換","返還","ABC偏官","変換する","変換器","変換表"};
            byte[] data = CandidateData(words,4,3,3);
            var page = CandidatePage.Decode(data,data.Length,10);
            Check(page.Start == 3 && page.Selected == 4 && page.Items[1] == "変換する","decode Japanese candidate page and selected entry");
            var size = new Size(180,140);
            var bounds = page.Bounds(size,new Point(175,120),20,22,120);
            Check(bounds.Right == size.Width && bounds.Bottom == 120,"place candidate list above the bottom-right caret");
            Check(page.Bounds(size,new Point(8,0),20,22,120).Top == 20,"place candidate list below the first line");
            using (var bitmap = new Bitmap(size.Width,size.Height))
            using (var g = Graphics.FromImage(bitmap))
            using (var fonts = new GridFontSet()) {
                fonts.Configure("Consolas:h10,Yu Gothic UI");
                fonts.Rebuild(g.DpiY);
                page.Layout(fonts,5);
                page.Draw(g,bounds,22,5);
                bool glyph = false;
                for (int y=bounds.Top+23; y<bounds.Top+45; y++)
                    for (int x=bounds.Left+6; x<bounds.Right-1; x++)
                        if (bitmap.GetPixel(x,y).ToArgb() != SystemColors.Highlight.ToArgb()) glyph = true;
                Check(bitmap.GetPixel(bounds.Left+2,bounds.Top+24).ToArgb() == SystemColors.Highlight.ToArgb()
                    && bitmap.GetPixel(bounds.Left+2,bounds.Top+2).ToArgb() == SystemColors.Window.ToArgb()
                    && glyph,"paint candidate text and distinguish the selected row");
            }
            byte[] last = CandidateData(words,6,0,0);
            page = CandidatePage.Decode(last,last.Length,2);
            Check(page.Items.Length == 2 && page.Items[1] == "変換表","keep the selection visible in a short viewport with unspecified page size");
            Array.Copy(BitConverter.GetBytes(1),0,data,24+3*4,4);
            Check(CandidatePage.Decode(data,data.Length,10) == null && CandidatePage.Decode(last,20,10) == null,
                "fall back for invalid offsets or truncated candidate lists");
        }

        [DllImport("user32",CharSet=CharSet.Unicode)]
        static extern IntPtr SendMessage(IntPtr hwnd,int message,IntPtr wParam,IntPtr lParam);
        [DllImport("user32")] static extern IntPtr WindowFromPoint(Point point);
        [DllImport("user32")] static extern IntPtr GetCapture();
        [DllImport("user32")] static extern int GetScrollPos(IntPtr hwnd,int bar);
        [DllImport("dwmapi")] static extern int DwmFlush();
        [DllImport("user32")] static extern void mouse_event(uint flags,uint x,uint y,uint data,UIntPtr extra);
        [DllImport("user32")] static extern IntPtr GetSystemMenu(IntPtr hwnd,bool revert);
        [DllImport("user32")] static extern uint GetMenuItemID(IntPtr menu,int position);
        [DllImport("user32")] static extern bool PostMessage(IntPtr hwnd,int message,IntPtr wParam,IntPtr lParam);
        [DllImport("user32")] static extern IntPtr SetFocus(IntPtr hwnd);

        [StructLayout(LayoutKind.Sequential)]
        struct ImeCharPosition {
            public uint size,index;
            public Point pos;
            public uint height;
            public int left,top,right,bottom;
        }
        [DllImport("user32",CharSet=CharSet.Unicode)]
        static extern IntPtr SendMessage(IntPtr hwnd,int message,IntPtr wParam,ref ImeCharPosition position);

        static Point ImePoint(EditorGrid grid,int index,out int height) {
            var pos = new ImeCharPosition { size=(uint)Marshal.SizeOf(typeof(ImeCharPosition)),index=(uint)index };
            if (SendMessage(grid.Handle,0x288,new IntPtr(6),ref pos) == IntPtr.Zero)
                throw new Exception("IMR_QUERYCHARPOSITION failed at "+index);
            height = (int)pos.height;
            return grid.PointToClient(pos.pos);
        }

        static void WaitForPreedit(EditorGrid grid,string text) {
            PumpUntil(() => {
                var pos = new ImeCharPosition { size=(uint)Marshal.SizeOf(typeof(ImeCharPosition)),index=(uint)text.Length };
                return SendMessage(grid.Handle,0x288,new IntPtr(6),ref pos) != IntPtr.Zero;
            },"obtain measured IMM positions for the current composition");
        }

        static Bitmap Snapshot(EditorGrid grid) {
            var image = new Bitmap(grid.Width,grid.Height);
            grid.DrawToBitmap(image,grid.ClientRectangle);
            return image;
        }

        static void ApplyRedraw(Nvim n,EditorGrid grid,ConcurrentQueue<object[]> batches) {
            Eval(n,"vim.api.nvim__redraw({valid=false, cursor=true, flush=true})");
            object[] batch;
            while (batches.TryDequeue(out batch)) grid.Redraw(batch);
        }

        static void WheelScrolling(Nvim n,EditorGrid grid,ConcurrentQueue<object[]> batches) {
            Eval(n,@"vim.cmd('enew!')
                local lines = vim.fn.range(1,300)
                vim.api.nvim_buf_set_lines(0,0,-1,false,vim.tbl_map(tostring,lines))
                vim.cmd('set mouse=a mousescroll=ver:2 scrolloff=0')
                vim.cmd('normal! 100Gzt')
                local start = vim.fn.line('w0')
                vim.g.wheel_trace = ''
                vim.keymap.set('n','<F12>',function()
                    vim.g.wheel_trace = vim.g.wheel_trace..(vim.fn.line('w0')-start)..','
                end,{buffer=true})");
            ApplyRedraw(n,grid,batches);
            Point screen = grid.PointToScreen(new Point(10,65));
            var at = new IntPtr((screen.Y << 16) | (screen.X & 0xffff));
            Action<int> wheel = delta => SendMessage(grid.Handle,0x20a,new IntPtr(delta << 16),at); // WM_MOUSEWHEEL
            wheel(0); wheel(30); wheel(30); wheel(30); n.Input("<F12>");
            wheel(30); n.Input("<F12>");
            wheel(-240); n.Input("<F12>");
            wheel(270); n.Input("<F12>"); // two notches, 30 left over
            wheel(-60); n.Input("<F12>");
            wheel(-90); n.Input("<F12>");
            wheel(90);
            grid.Redraw(new object[]{new object[]{"mouse_off",new object[0]}});
            wheel(120);
            grid.Redraw(new object[]{new object[]{"mouse_on",new object[0]}});
            wheel(30); n.Input("<F12>");
            string trace = "";
            Until(() => {
                trace = (string)Eval(n,"return vim.g.wheel_trace");
                return trace.Split(',').Length == 8;
            },"handle all wheel inputs and sample the viewport");
            Check(trace == "0,-2,2,-2,-2,0,0,","scroll by signed wheel distance using Neovim's mousescroll: "+trace);
        }

        static void SideButtonHistory(Nvim n,EditorGrid grid,ConcurrentQueue<object[]> batches) {
            Eval(n,@"vim.cmd('enew!')
                vim.api.nvim_buf_set_lines(0, 0, -1, false, vim.fn.map(vim.fn.range(1, 9), 'string(v:val)'))
                vim.cmd('clearjumps')
                for _, line in ipairs({3,5,7,9}) do vim.cmd('normal! '..line..'G') end
                vim.o.mousetime = 2000
                vim.keymap.set({'n','x','s'}, '<F12>', function()
                    vim.g.side_trace = vim.g.side_trace..vim.fn.mode()..vim.fn.line('.')..' '
                end, {buffer=true})");
            ApplyRedraw(n,grid,batches);
            CheckSideClicks(n,grid,"n7 n5 n3 n1 n3 n5 n7 n9 ","navigate jump history with rapid side clicks");
            Eval(n,@"vim.api.nvim_win_set_cursor(0, {5, 0})
                vim.keymap.set('n', '<X1Mouse>', 'k', {buffer=true})
                vim.keymap.set('n', '<X2Mouse>', 'j', {buffer=true})");
            CheckSideClicks(n,grid,"n4 n3 n2 n1 n2 n3 n4 n5 ","honor custom mappings on each rapid side click");
            Rpc(n,"nvim_command","set mousetime&");
        }

        static void CheckSideClicks(Nvim n,EditorGrid grid,string expected,string name) {
            Eval(n,"vim.g.side_trace = ''");
            var position = new IntPtr((65 << 16) | 10);
            for (int button=1; button<=2; button++) {
                int held = button == 1 ? 0x20 : 0x40;
                for (int click=0; click<4; click++) {
                    int down = click % 2 == 0 ? 0x20b : 0x20d; // WM_XBUTTONDOWN / WM_XBUTTONDBLCLK
                    SendMessage(grid.Handle,down,new IntPtr((button << 16) | held),position);
                    SendMessage(grid.Handle,0x20c,new IntPtr(button << 16),position);
                    n.Input("<F12>"); // Record the mode and cursor after the entire click.
                }
            }
            string trace = "";
            Until(() => {
                trace = (string)Eval(n,"return vim.g.side_trace");
                return trace.TrimEnd().Split(' ').Length == 8;
            },"process four rapid back clicks and four rapid forward clicks");
            Check(trace == expected,name+" (mode and line after each release: "+trace.TrimEnd()+")");
        }

        static void MouseSideButtons(Nvim n,EditorGrid grid,ConcurrentQueue<object[]> batches) {
            Eval(n,@"vim.cmd('enew!')
                vim.api.nvim_buf_set_lines(0, 0, -1, false, {'one','two','three','four'})
                vim.cmd('clearjumps')
                vim.cmd('normal! G')
                vim.opt.mouse:append('n')
                vim.keymap.set('n', '<X1Mouse>', '<C-o>')
                vim.keymap.set('n', '<X2Mouse>', '<C-i>')
                vim.g.side_events = ''
                for _, key in ipairs({'X1Drag','X1Release','X2Drag','X2Release'}) do
                    vim.keymap.set('n', '<'..key..'>', function()
                        vim.g.side_events = vim.g.side_events .. key
                    end)
                end");
            ApplyRedraw(n,grid,batches);
            // WinForms reads the physical button state on WM_MOUSEMOVE. Supply its event directly for a synthetic drag.
            var mouseMove = typeof(EditorGrid).GetMethod("OnMouseMove",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            string expected = "";
            for (int button=1; button<=2; button++) {
                int held = button == 1 ? 0x20 : 0x40; // MK_XBUTTON1 / MK_XBUTTON2
                var position = new IntPtr((30 << 16) | 20);
                SendMessage(grid.Handle,0x20b,new IntPtr((button << 16) | held),position); // WM_XBUTTONDOWN
                int line = button == 1 ? 1 : 4;
                Until(() => Convert.ToInt32(Eval(n,"return vim.fn.line('.')")) == line,
                    "navigate the jump list with X"+button+"Mouse");
                var side = button == 1 ? MouseButtons.XButton1 : MouseButtons.XButton2;
                mouseMove.Invoke(grid,new object[]{new MouseEventArgs(side,0,60,30,0)});
                expected += "X"+button+"Drag";
                Until(() => (string)Eval(n,"return vim.g.side_events") == expected,"deliver X"+button+"Drag");
                SendMessage(grid.Handle,0x20c,new IntPtr(button << 16),new IntPtr((30 << 16) | 60)); // WM_XBUTTONUP
                expected += "X"+button+"Release";
                Until(() => (string)Eval(n,"return vim.g.side_events") == expected,"deliver X"+button+"Release");
            }
        }

        static void Decorations(Nvim n,EditorGrid grid,ConcurrentQueue<object[]> batches) {
            int width = Convert.ToInt32(Eval(n,@"vim.cmd('enew!')
                vim.cmd('set showtabline=0 laststatus=0 scrolloff=0 nonumber norelativenumber signcolumn=no foldcolumn=0 nolist')
                local bg, ink = '#000000', '#ff40bc'
                vim.api.nvim_set_hl(0, 'Normal', {fg='#dddddd', bg=bg})
                local mixed = ' ab日本xyz  '
                local width = vim.fn.strdisplaywidth(mixed)
                local blank = string.rep(' ', width)
                local lines = {mixed, blank, blank, blank, blank, mixed, blank, mixed, blank, 'xx'}
                vim.api.nvim_buf_set_lines(0, 0, -1, false, lines)
                local ns = vim.api.nvim_create_namespace('decorations')
                local styles = {{undercurl=true}, {undercurl=true}, {underline=true}, {underdouble=true},
                    {strikethrough=true}, {undercurl=true,strikethrough=true}, {strikethrough=true,reverse=true},
                    {underdotted=true}, {underdashed=true,reverse=true}}
                for i, style in ipairs(styles) do
                    style.fg, style.bg = bg, bg
                    if style.reverse then style.bg = ink else style.sp = ink end
                    local name = 'TestDecoration'..i
                    vim.api.nvim_set_hl(0, name, style)
                    vim.api.nvim_buf_set_extmark(0, ns, i-1, 1, {end_col=#lines[i]-1, hl_group=name})
                end
                vim.api.nvim_win_set_cursor(0, {#lines, 1})
                return width"));
            int bg = Color.Black.ToArgb(), ink = Color.FromArgb(0xff,0x40,0xbc).ToArgb();
            foreach (string options in new[]{"guifont=Consolas:h12 linespace=0","guifont=Consolas:h26 linespace=8"}) {
                Rpc(n,"nvim_command","set "+options);
                ApplyRedraw(n,grid,batches);
                int cw = grid.CellSize.Width, ch = grid.CellSize.Height;
                grid.Height = Math.Max(grid.Height,9*ch);
                using (var image = Snapshot(grid)) {
                    var wavePeaks = new HashSet<int>();
                    int thickness = Enumerable.Range(0,ch).Count(y => image.GetPixel(cw,y+2*ch).ToArgb() == ink);
                    Check(thickness > 0,"measure the underline in the rendered grid: "+options);
                    for (int x=cw; x<(width-1)*cw; x++) {
                        int peak = -1, strength = 0, doubles = 0, singles = 0, strikes = 0;
                        bool prevDouble = false;
                        for (int y=0; y<ch; y++) {
                            var wave = image.GetPixel(x,y);
                            if (wave.ToArgb() != image.GetPixel(x,y+ch).ToArgb())
                                throw new Exception("Wave changes phase at "+x+","+y+" in "+cw+"x"+ch+
                                    ": mixed="+wave+" blank="+image.GetPixel(x,y+ch));
                            if (wave.R > strength) { strength = wave.R; peak = y; }
                            bool single = image.GetPixel(x,y+2*ch).ToArgb() == ink;
                            bool dbl = image.GetPixel(x,y+3*ch).ToArgb() == ink;
                            bool strike = image.GetPixel(x,y+4*ch).ToArgb() == ink;
                            bool dot = single && x % (2*thickness) < thickness;
                            bool dash = single && x % (4*thickness) < 3*thickness;
                            if (image.GetPixel(x,y+7*ch).ToArgb() != (dot ? ink : bg) ||
                                image.GetPixel(x,y+8*ch).ToArgb() != (dash ? ink : bg))
                                throw new Exception("Incorrect dotted or dashed underline at "+x+","+y+" for "+options);
                            if (single) {
                                singles++;
                                if (!dbl || y < ch/2) throw new Exception("Single and double underline baselines differ");
                            }
                            if (dbl && !prevDouble) doubles++;
                            prevDouble = dbl;
                            if (strike) {
                                strikes++;
                                if (Math.Abs(y-ch/2) > ch/6 || dbl) throw new Exception("Misplaced strikethrough");
                            }
                            if (image.GetPixel(x,y+5*ch).ToArgb() != (strike ? ink : wave.ToArgb()) ||
                                image.GetPixel(x,y+6*ch) != image.GetPixel(x,y+4*ch))
                                throw new Exception("Incorrect combined decoration or reversed foreground fallback");
                        }
                        if (doubles != 2 || singles == 0 || strikes == 0 || peak < ch/2 || strength < 80)
                            throw new Exception("Missing decoration at column "+x+" for "+options);
                        wavePeaks.Add(peak);
                    }
                    for (int y=0; y<9*ch; y++)
                        if (image.GetPixel(cw-1,y).ToArgb() != bg || image.GetPixel((width-1)*cw,y).ToArgb() != bg)
                            throw new Exception("Decoration extends beyond its highlight");
                    Check(wavePeaks.Count >= 3,"render continuous wavy, single, double, dotted and dashed underlines and a centered strike: "+options);
                }
            }
        }

        static void WindowWidth(Nvim n,EditorGrid grid,ConcurrentQueue<object[]> batches) {
            const int rows = 12, tabColor = 0x285640, statusColor = 0x3969ab;
            Eval(n,@"vim.cmd('set laststatus=3 showtabline=2 cmdheight=1 guifont=Consolas:h14')
                vim.cmd('highlight TabLineFill guibg=#285640 gui=NONE')
                vim.cmd('highlight EdgeStatus guifg=#3969ab guibg=#eeeeee gui=reverse')
                vim.o.tabline = 'Tabs'
                vim.o.statusline = 'Status%=%#EdgeStatus#終'");
            ApplyRedraw(n,grid,batches);
            grid.Redraw(new object[]{new object[]{"grid_cursor_goto",new object[]{1,0,1}}});
            int ch;
            int cw = ImePoint(grid,0,out ch).X;
            foreach (int width in new[]{40*cw,40*cw+1,41*cw-1,43*cw+1,40*cw+1}) {
                grid.ClientSize = new Size(width,rows*ch);
                Rpc(n,"nvim_ui_try_resize",grid.Columns,grid.Rows);
                ApplyRedraw(n,grid,batches);
                int right = grid.Columns*cw;
                using (var image = Snapshot(grid)) {
                    for (int x=right-1; x<width; x++) {
                        if ((image.GetPixel(x,ch-1).ToArgb() & 0xffffff) != tabColor ||
                            (image.GetPixel(x,(rows-1)*ch-1).ToArgb() & 0xffffff) != statusColor)
                            throw new Exception("Bar background stops before the window edge at x="+x+" (width "+width+")");
                    }
                }
            }
            Check(true,"paint the real tabline and reverse-highlighted statusline to the last pixel across resizes");

            // Put a block cursor on the two-cell glyph at the end of the statusline.
            SetFocus(grid.Handle);
            grid.SetCursorColors("#cc4488","#cc4488");
            grid.Redraw(new object[]{new object[]{"grid_cursor_goto",new object[]{1,rows-2,grid.Columns-2}}});
            using (var image = Snapshot(grid)) {
                int y = (rows-1)*ch-1, right = grid.Columns*cw;
                Check((image.GetPixel(right-1,y).ToArgb() & 0xffffff) == 0xcc4488 &&
                    (image.GetPixel(right,y).ToArgb() & 0xffffff) == statusColor,
                    "keep the block cursor inside the last wide glyph");
            }
        }

        static bool SamePixels(Bitmap a,Bitmap b,Rectangle area) {
            for (int y=area.Top; y<area.Bottom; y++)
                for (int x=area.Left; x<area.Right; x++)
                    if (a.GetPixel(x,y) != b.GetPixel(x,y)) return false;
            return true;
        }

        static void FontFallback(Nvim n,EditorGrid grid,ConcurrentQueue<object[]> batches) {
            Eval(n,@"vim.cmd('enew!')
                vim.cmd('set guifont=Consolas:h16,Missing_Madobe_Test_Font,Yu_Gothic:h9,MS_Gothic:h9 showtabline=0 laststatus=0')
                vim.fn.setcellwidths({{0xe9, 0xe9, 2}})
                local text = 'AB日本éCDｶﾅ'
                vim.api.nvim_buf_set_lines(0, 0, -1, false, {text, text, 'xx'})
                vim.api.nvim_set_hl(0, 'FallbackEmphasis', {bold=true, italic=true})
                vim.api.nvim_buf_set_extmark(0, vim.api.nvim_create_namespace('fallback'), 1, 0,
                    {end_col=#text, hl_group='FallbackEmphasis'})
                vim.api.nvim_win_set_cursor(0, {3,1})");
            ApplyRedraw(n,grid,batches);
            int ch;
            int cw = ImePoint(grid,0,out ch).X;
            using (var fallback = Snapshot(grid)) {
                Rpc(n,"nvim_command","set guifont=Consolas:h16");
                ApplyRedraw(n,grid,batches);
                using (var regular = Snapshot(grid)) {
                    for (int row=0; row<2; row++) {
                        int y = row*ch;
                        Check(SamePixels(fallback,regular,new Rectangle(0,y,2*cw,ch)) &&
                            !SamePixels(fallback,regular,new Rectangle(2*cw,y,4*cw,ch)) &&
                            SamePixels(fallback,regular,new Rectangle(6*cw,y,4*cw,ch)) &&
                            !SamePixels(fallback,regular,new Rectangle(10*cw,y,2*cw,ch)),
                            "use coverage instead of cell width for the fallback font (row "+row+")");
                    }
                }
                Rpc(n,"nvim_command","set guifont=Consolas:h16,Courier_New:h9,Yu_Gothic:h9,MS_Gothic:h9");
                ApplyRedraw(n,grid,batches);
                using (var next = Snapshot(grid))
                    Check(SamePixels(fallback,next,new Rectangle(0,0,12*cw,2*ch)),"skip families without the glyph");
                Rpc(n,"nvim_command","set guifont=Consolas:h16,MS_Gothic:h9,Yu_Gothic:h9");
                ApplyRedraw(n,grid,batches);
                using (var next = Snapshot(grid))
                    Check(!SamePixels(fallback,next,new Rectangle(2*cw,0,4*cw,2*ch)),"select the first of two fonts with the glyph");
            }
            Rpc(n,"nvim_command","set guifont=Consolas:h14,Yu_Gothic,MS_Gothic");
            ApplyRedraw(n,grid,batches);
            cw = ImePoint(grid,0,out ch).X;
            using (var inherited = Snapshot(grid)) {
                var area = new Rectangle(0,0,12*cw,2*ch);
                var cellSize = grid.CellSize;
                Rpc(n,"nvim_command","set guifont=Consolas:h14,Yu_Gothic:h14,MS_Gothic:h14");
                ApplyRedraw(n,grid,batches);
                using (var sized = Snapshot(grid))
                    Check(SamePixels(inherited,sized,area),"inherit the primary size when a fallback omits :h");
                Eval(n,"vim.opt.guifont = 'Consolas,Yu Gothic,MS Gothic:h14'");
                ApplyRedraw(n,grid,batches);
                using (var shared = Snapshot(grid))
                    Check(grid.CellSize == cellSize && SamePixels(inherited,shared,area),
                        "apply a shared trailing :h to the primary and fallback glyphs");
            }
            Eval(n,"vim.fn.setcellwidths({})");
        }

        static Bitmap FontReference(string text,FontFamily family,float pixels,int glyphWidth,int ch) {
            var reference = new Bitmap(text.Length*glyphWidth,ch);
            using (var panel = new Panel { Size = reference.Size, BackColor = Color.White })
            using (var font = new Font(family,pixels,FontStyle.Regular,GraphicsUnit.Pixel)) {
                panel.Paint += (sender,e) => {
                    for (int i=0; i<text.Length; i++) {
                        var box = new Rectangle(i*glyphWidth,0,glyphWidth,ch);
                        TextRenderer.DrawText(e.Graphics,text[i].ToString(),font,box,Color.Black,TextFormatFlags.NoPadding |
                            TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
                    }
                };
                panel.DrawToBitmap(reference,panel.ClientRectangle);
            }
            return reference;
        }

        static void BizFonts(Nvim n,EditorGrid grid,ConcurrentQueue<object[]> batches) {
            const string sample = "日本語の書体、明朝と永遠。";
            Eval(n,@"vim.cmd('enew!')
                vim.cmd('set guifont=Consolas:h12 linespace=0 laststatus=0 showtabline=0 nonumber norelativenumber signcolumn=no')
                vim.api.nvim_set_hl(0, 'Normal', {fg='#000000', bg='#ffffff'})
                vim.api.nvim_buf_set_lines(0,0,-1,false,{'"+sample+@"','xx'})
                vim.api.nvim_win_set_cursor(0,{2,1})");
            ApplyRedraw(n,grid,batches);
            int ch;
            int cw = ImePoint(grid,0,out ch).X;
            using (var screen = grid.CreateGraphics())
            using (var minchoFamily = WindowsFamily("BIZ UDMincho Medium"))
            using (var gothicFamily = WindowsFamily("BIZ UDGothic")) {
                if (minchoFamily == null || gothicFamily == null) {
                    Console.WriteLine("SKIP BIZ comparison (Windows Japanese Supplemental Fonts not installed)");
                    return;
                }
                foreach (string name in new[]{"BIZ UDGothic","BIZ UDゴシック","BIZ UDMincho Medium","BIZ UDMincho","BIZ UD明朝"}) {
                    Rpc(n,"nvim_set_option_value","guifont","Consolas:h12,"+name,new Dictionary<string,object>());
                    ApplyRedraw(n,grid,batches);
                    // A separately installed edition may expose the unsuffixed family directly.
                    using (var exact = WindowsFamily(name))
                    using (var expected = FontReference(sample,exact ?? minchoFamily,12*screen.DpiY/72,2*cw,ch))
                    using (var actual = Snapshot(grid)) {
                        Check(SamePixels(actual,expected,new Rectangle(Point.Empty,expected.Size)),
                            "match the Windows reference glyphs for "+name);
                    }
                }
            }
        }

        static FontFamily WindowsFamily(string name) {
            try { return new FontFamily(name); }
            catch (ArgumentException) { return null; }
        }

        static void FontFamilyNames() {
            foreach (var names in new[]{
                new[]{"Franklin Gothic","Franklin Gothic Medium"},
                new[]{"JetBrainsMono Nerd Font Mono","JetBrainsMono NFM"}
            }) {
                using (var legacy = WindowsFamily(names[1]))
                using (var direct = WindowsFamily(names[0]))
                using (var font = new GridFontSet()) {
                    if (legacy == null) continue;
                    font.Configure(names[0]+":h13,Consolas:h10");
                    font.Rebuild(96);
                    Check(font.Primary.Faces[FontStyle.Regular].Name == (direct ?? legacy).Name && font.Primary.Points == 13,
                        "resolve the installed family "+names[0]+" before the next candidate");
                }
            }
            using (var font = new GridFontSet()) {
                using (var installed = WindowsFamily("MingLiU_HKSCS-ExtB")) {
                    if (installed != null) {
                        font.Configure("MingLiU_HKSCS-ExtB:h15,Consolas:h10");
                        font.Rebuild(96);
                        Check(font.Primary.Faces[FontStyle.Regular].Name == installed.Name && font.Primary.Points == 15,
                            "preserve a literal underscore in an installed family name");
                    }
                }
                font.Configure("Segoe_UI:h14,Consolas:h10");
                font.Rebuild(96);
                Check(font.Primary.Faces[FontStyle.Regular].Name == "Segoe UI" && font.Primary.Points == 14,
                    "accept underscores for spaces when no literal family matches");
                font.Configure("Segoe UI Nonexistent Style:h15,Consolas:h11");
                font.Rebuild(96);
                Check(font.Primary.Faces[FontStyle.Regular].Name == "Consolas" && font.Primary.Points == 11,
                    "skip a missing name that starts with a real family name");
                font.Configure(@"Missing\, Consolas:h11,Segoe_UI:h14");
                font.Rebuild(96);
                Check(font.Primary.Faces[FontStyle.Regular].Name == "Segoe UI" && font.Primary.Points == 14,
                    "treat an escaped comma as part of one font name");
                font.Configure("Consolas,Missing Madobe Test Font:h11");
                font.Rebuild(96);
                Check(font.Primary.Points == 11,"apply a shared size even if the last font is missing");
                font.Configure("Missing Madobe Test Font:h11,Consolas,Segoe_UI:h10");
                font.Rebuild(96);
                Check(!font.Primary.Points.HasValue,"keep sizes per font when an earlier sized family is missing");
                font.Configure("Missing Madobe Test Font:h20");
                font.Rebuild(96);
                Check(font.Primary.Faces[FontStyle.Regular].Name == "Consolas" && !font.Primary.Points.HasValue,
                    "use default family and size if all candidates are missing");
            }
        }

        static void PreeditSpacing(Nvim n,EditorGrid grid,ConcurrentQueue<object[]> batches,string options) {
            Rpc(n,"nvim_command","enew!");
            Rpc(n,"nvim_command","set showtabline=0 laststatus=0 nowrap "+options);
            int starWidth = (string)Eval(n,"return vim.o.ambiwidth") == "single" ? 2 : 1;
            Eval(n,"vim.fn.setcellwidths({{0x2606,0x2606,"+starWidth+"}})");
            n.Input("i");
            Until(() => (string)Eval(n,"return vim.fn.mode()") == "i","start IME spacing test");
            ApplyRedraw(n,grid,batches);
            SetFocus(grid.Handle);
            System.Windows.Forms.Application.DoEvents();
            SendMessage(grid.Handle,0x10d,IntPtr.Zero,IntPtr.Zero);
            grid.SetPreedit("i☆");
            int height;
            WaitForPreedit(grid,"i☆");
            Until(() => {
                System.Windows.Forms.Application.DoEvents();
                int first = ImePoint(grid,0,out height).X, star = ImePoint(grid,1,out height).X;
                return ImePoint(grid,2,out height).X-star == (star-first)*starWidth;
            },"apply current setcellwidths() on composition start");
            string text = "あカ漢字。ＷiWｶﾞか\u3099𠮷·☆☰🀀👨‍💻❤️🇯🇵\ue0b0\U000f0001";
            var elements = (object[])Rpc(n,"nvim_call_function","split",new object[]{text,@"\zs"});
            grid.SetPreedit("先に取り消した変換");
            SendMessage(grid.Handle,0x10e,IntPtr.Zero,IntPtr.Zero);
            SendMessage(grid.Handle,0x10d,IntPtr.Zero,IntPtr.Zero);
            grid.SetPreedit(text+"仮");
            grid.SetPreedit(text);
            WaitForPreedit(grid,text);
            var preview = new Point[elements.Length+1];
            int index = 0;
            for (int i=0; i<elements.Length; i++) {
                preview[i] = ImePoint(grid,index,out height);
                var glyph = (string)elements[i];
                for (int j=1; j<glyph.Length; j++)
                    if (ImePoint(grid,index+j,out height) != preview[i]) throw new Exception("Split IME cluster: "+glyph);
                index += glyph.Length;
            }
            preview[elements.Length] = ImePoint(grid,index,out height);
            using (var before = Snapshot(grid)) {
                SendMessage(grid.Handle,0x10e,IntPtr.Zero,IntPtr.Zero);
                n.CommitText(text);
                Until(() => (string)Rpc(n,"nvim_get_current_line") == text,"commit the same mixed-width string");
                ApplyRedraw(n,grid,batches);
                var committedEnd = ImePoint(grid,0,out height);
                if (committedEnd != preview[elements.Length])
                    throw new Exception("Expected end "+committedEnd+", preedit "+preview[elements.Length]+" with "+options);
                using (var after = Snapshot(grid)) {
                    // Omit the preedit caret at the first pixel and the conversion underline.
                    for (int y=preview[0].Y; y<preview[0].Y+height-3; y++)
                        for (int x=preview[0].X+1; x<preview[elements.Length].X; x++)
                            if (before.GetPixel(x,y) != after.GetPixel(x,y))
                                throw new Exception("Different glyph pixels at "+x+","+y+" with "+options);
                }
            }
            int byteColumn = 0;
            for (int i=0; i<elements.Length; i++) {
                Rpc(n,"nvim_win_set_cursor",0,new object[]{1,byteColumn});
                ApplyRedraw(n,grid,batches);
                var actual = ImePoint(grid,0,out height);
                if (actual != preview[i]) throw new Exception("At "+elements[i]+": expected "+actual+", preedit "+preview[i]+" with "+options);
                byteColumn += Encoding.UTF8.GetByteCount((string)elements[i]);
            }
            Check(true,"preedit pixels and IMM offsets match Neovim's committed grid: "+options);
            n.Input("<Esc>");
            Until(() => (string)Eval(n,"return vim.fn.mode()") == "n","finish IME spacing test");
        }

        static void DelayedPreedit(Nvim n,EditorGrid grid,ConcurrentQueue<object[]> batches) {
            Rpc(n,"nvim_command","enew! | set number tabstop=8 nolist");
            n.Input("i");
            Until(() => (string)Eval(n,"return vim.fn.mode()") == "i","prepare a delayed IME measurement");
            ApplyRedraw(n,grid,batches);
            var busy = n.Call("nvim_exec_lua","vim.uv.sleep(750)",Array.Empty<object>());
            SendMessage(grid.Handle,0x10d,IntPtr.Zero,IntPtr.Zero);
            grid.SetPreedit("取り消す変換");
            SendMessage(grid.Handle,0x10e,IntPtr.Zero,IntPtr.Zero);
            SendMessage(grid.Handle,0x10d,IntPtr.Zero,IntPtr.Zero);
            grid.SetPreedit("\tあ");
            Check(!busy.IsCompleted,"cancel and restart composition while Neovim is busy");
            WaitForPreedit(grid,"\tあ");
            int height;
            Point preview = ImePoint(grid,1,out height);
            Check((string)Rpc(n,"nvim_get_current_line") == "","measure preedit without inserting either pending string");
            SendMessage(grid.Handle,0x10e,IntPtr.Zero,IntPtr.Zero);
            Rpc(n,"nvim_set_current_line","\tあ");
            Rpc(n,"nvim_win_set_cursor",0,new object[]{1,1});
            ApplyRedraw(n,grid,batches);
            Check(ImePoint(grid,0,out height) == preview,"use buffer tab stops when line numbers offset the grid");
            Rpc(n,"nvim_command","set nonumber");
            n.Input("<Esc>");
        }

        static int CursorPixel(EditorGrid grid,int x,int y) {
            using (var image = new Bitmap(grid.Width,grid.Height)) {
                grid.DrawToBitmap(image,grid.ClientRectangle);
                return image.GetPixel(x,y).ToArgb() & 0xffffff;
            }
        }

        static void CursorShapes(Nvim n,EditorGrid grid,ConcurrentQueue<object[]> batches) {
            Eval(n,@"vim.cmd('enew! | set nonumber norelativenumber signcolumn=no foldcolumn=0 showtabline=0')
                vim.api.nvim_set_current_line('    ')
                vim.api.nvim_win_set_cursor(0,{1,1})");
            grid.SetCursorColors("#347bca","#347bca");
            SetFocus(grid.Handle);
            foreach (string shape in new[]{"ver","hor"})
                foreach (int percent in new[]{25,75,100}) {
                    Rpc(n,"nvim_command","set guicursor=a:"+shape+percent);
                    ApplyRedraw(n,grid,batches);
                    int height;
                    Point origin = ImePoint(grid,0,out height);
                    int width = origin.X;
                    int expectedWidth = shape == "ver" ? Math.Max(1,(width*percent+50)/100) : width;
                    int expectedHeight = shape == "hor" ? Math.Max(1,(height*percent+50)/100) : height;
                    using (var image = Snapshot(grid)) {
                        for (int x=0; x<width; x++)
                            for (int y=0; y<height; y++) {
                                bool filled = (image.GetPixel(origin.X+x,origin.Y+y).ToArgb() & 0xffffff) == 0x347bca;
                                if (filled != (x < expectedWidth && y >= height-expectedHeight))
                                    throw new Exception("Cursor pixels disagree with guicursor="+shape+percent);
                            }
                    }
                    Check(width > 0,"follow live guicursor="+shape+percent+" in the current mode");
                }
            CursorBlink(n,grid,batches);
            Eval(n,@"vim.o.guicursor='a:hor20-blinkon0'
                vim.o.backspace='indent,eol,start'
                vim.api.nvim_set_current_line('x漢後')
                vim.api.nvim_win_set_cursor(0,{1,1})");
            n.Input("i<BS>");
            Until(() => (string)Rpc(n,"nvim_get_current_line") == "漢後","remove one character before a wide glyph");
            ApplyRedraw(n,grid,batches);
            int cellHeight;
            Point wide = ImePoint(grid,0,out cellHeight);
            int right = wide.X+2*grid.CellSize.Width;
            using (var image = Snapshot(grid)) {
                int y = wide.Y+cellHeight-1;
                Check((image.GetPixel(right-1,y).ToArgb() & 0xffffff) == 0x347bca &&
                    (image.GetPixel(right,y).ToArgb() & 0xffffff) != 0x347bca,
                    "span both cells of the Japanese character under the horizontal cursor after Backspace");
            }
            n.Input("<Esc>");
            Rpc(n,"nvim_command","set guicursor&");
            grid.SetCursorColors(null,null);
        }

        static void CursorBlink(Nvim n,EditorGrid grid,ConcurrentQueue<object[]> batches) {
            Rpc(n,"nvim_command","set guicursor=n:block-blinkon0,i:ver25-blinkwait120-blinkoff180-blinkon80");
            n.Input("i");
            Until(() => (string)Eval(n,"return vim.fn.mode()") == "i","enter Insert with a blinking cursor");
            ApplyRedraw(n,grid,batches);
            int height;
            Point caret = ImePoint(grid,0,out height);
            Func<bool> visible = () => CursorPixel(grid,caret.X,caret.Y+1) == 0x347bca;
            Check(visible(),"show the cursor during blinkwait");
            PumpUntil(() => {
                ApplyRedraw(n,grid,batches);
                return !visible();
            },"hide the insert cursor after blinkwait despite unrelated redraws");
            PumpUntil(visible,"show the insert cursor after blinkoff");
            PumpUntil(() => !visible(),"hide the insert cursor again after blinkon");

            SendMessage(grid.Handle,0x100,new IntPtr((int)Keys.Left),IntPtr.Zero);
            Check(visible(),"show the cursor immediately on input during blinkoff");
            ApplyRedraw(n,grid,batches);
            caret = ImePoint(grid,0,out height);
            PumpUntil(() => !visible(),"blink at the new cursor position");
            Eval(n,"vim.api.nvim_win_set_cursor(0,{1,2})");
            ApplyRedraw(n,grid,batches);
            caret = ImePoint(grid,0,out height);
            Check(visible(),"restart blinkwait when Neovim moves the cursor");
            PumpUntil(() => !visible(),"blink again after the move");

            SendMessage(grid.Handle,0x10d,IntPtr.Zero,IntPtr.Zero); // WM_IME_STARTCOMPOSITION
            Check(visible(),"show the composition caret immediately");
            PumpUntil(() => !visible(),"apply Insert blink timing to the composition caret");
            SendMessage(grid.Handle,0x10e,IntPtr.Zero,IntPtr.Zero); // WM_IME_ENDCOMPOSITION
            Check(visible(),"restart the editing cursor after composition");
            PumpUntil(() => !visible(),"resume blinking after composition");
            SetFocus(IntPtr.Zero);
            SetFocus(grid.Handle);
            Check(visible(),"restart blinkwait on regaining focus");

            n.Input("<Esc>");
            Until(() => (string)Eval(n,"return vim.fn.mode()") == "n","return to a steady normal cursor");
            ApplyRedraw(n,grid,batches);
            caret = ImePoint(grid,0,out height);
            foreach (string settings in new[]{"n:block-blinkwait0-blinkon40-blinkoff40",
                "n:block-blinkwait40-blinkon0-blinkoff40","n:block-blinkwait40-blinkon40-blinkoff0",""}) {
                Rpc(n,"nvim_command","set guicursor="+settings);
                ApplyRedraw(n,grid,batches);
                Thread.Sleep(100);
                Application.DoEvents();
                Check(visible(),"keep the normal cursor steady with guicursor="+settings);
            }
        }

        static void PageKeys(Nvim n,EditorGrid grid) {
            Eval(n,@"vim.g.page_keys = ''
                for _,key in ipairs({'PageUp','PageDown'}) do
                    vim.keymap.set('n','<'..key..'>',function() vim.g.page_keys = vim.g.page_keys..key end,{buffer=true})
                end");
            foreach (var key in new[]{Keys.PageUp,Keys.PageDown})
                SendMessage(grid.Handle,0x100,new IntPtr((int)key),IntPtr.Zero);
            Until(() => (string)Eval(n,"return vim.g.page_keys") == "PageUpPageDown",
                "deliver Windows page keys to the corresponding Neovim mappings");
        }

        static void CursorColors(object[] configured) {
            using (var grid = new EditorGrid()) {
                grid.Size = new Size(100,80);
                grid.CreateControl();
                SetFocus(grid.Handle);
                Check(grid.Focused,"focus the test grid");
                grid.UpdateImeWidth(false,0);
                int normal = CursorPixel(grid,1,1);
                grid.UpdateImeWidth(true,0x19);
                Check(CursorPixel(grid,1,1) == normal,"keep the normal-mode cursor in the half-width color");
                grid.Redraw(new object[]{new object[]{"mode_change",new object[]{"insert",0}}});
                grid.UpdateImeWidth(true,0x19); // hiragana + full shape + roman
                Check(CursorPixel(grid,1,1) == 0xffb454 && normal != 0xffb454,"show full-width color before composition begins");
                grid.SetCursorColors(configured[0],configured[1]);
                Check(CursorPixel(grid,1,1) == 0xff8040,"use configured full-width block color");
                grid.UpdateImeWidth(false,0x19);
                Check(CursorPixel(grid,1,1) == 0x0080ff,"IME off uses half-width color even with a remembered full-shape flag");
                grid.UpdateImeWidth(true,3); // half-width katakana
                Check(CursorPixel(grid,1,1) == 0x0080ff,"open IME in half-width katakana uses half-width color");
                grid.Redraw(new object[]{
                    new object[]{"mode_info_set",new object[]{true,new object[]{new Dictionary<string,object>{{"cursor_shape","vertical"}}}}},
                    new object[]{"mode_change",new object[]{"insert",0}}
                });
                grid.UpdateImeWidth(true,8); // full-width alphanumeric
                Check(CursorPixel(grid,0,1) == 0xff8040 && CursorPixel(grid,3,1) != 0xff8040,"tint the insert cursor in full-width alphanumeric mode");
                SendMessage(grid.Handle,0x10d,IntPtr.Zero,IntPtr.Zero);
                grid.UpdateImeWidth(true,0x1b); // full-width katakana
                Check(CursorPixel(grid,0,1) == 0xff8040,"tint the preedit caret");
                SendMessage(grid.Handle,0x10e,IntPtr.Zero,IntPtr.Zero);
                grid.SetCursorColors("invalid",null);
                grid.UpdateImeWidth(false,0);
                Check(CursorPixel(grid,0,1) == normal,"fall back to the normal cursor for an invalid setting");
            }
        }

        static void CompletionAndIme(Nvim n,EditorGrid grid) {
            Rpc(n,"nvim_command","enew!");
            grid.Engine = n;
            n.Input("i");
            n.CommitText("日本語");
            Until(() => (string)Rpc(n,"nvim_get_current_line") == "日本語","start completion after Japanese input");
            Eval(n,"vim.opt.completeopt='menuone,noselect,noinsert'; vim.fn.complete(vim.fn.col('.'), {'候補一','候補二'})");
            Until(() => Convert.ToInt32(Eval(n,"return vim.fn.pumvisible()")) == 1,"show insert completion menu");
            n.Input("<C-n><C-y>");
            Until(() => (string)Rpc(n,"nvim_get_current_line") == "日本語候補一","accept completion");

            SendMessage(grid.Handle,0x10d,IntPtr.Zero,IntPtr.Zero); // WM_IME_STARTCOMPOSITION
            n.CommitText("再変換");
            SendMessage(grid.Handle,0x10e,IntPtr.Zero,IntPtr.Zero); // WM_IME_ENDCOMPOSITION
            SendMessage(grid.Handle,0x282,new IntPtr(3),new IntPtr(1)); // late IMN_CHANGECANDIDATE
            SendMessage(grid.Handle,0x102,new IntPtr('!'),IntPtr.Zero); // ordinary WM_CHAR
            Until(() => (string)Rpc(n,"nvim_get_current_line") == "日本語候補一再変換!",
                "accept the next ordinary character after a late IME candidate notification");

            var closing = n.Call("nvim_command","confirm qall");
            Until(() => (string)((Dictionary<string,object>)Rpc(n,"nvim_get_mode"))["mode"] == "r?","show unsaved close confirmation");
            SendMessage(grid.Handle,0x100,new IntPtr(27),IntPtr.Zero); // ordinary VK_ESCAPE
            Check(closing.Wait(3000),"cancel pending close from the grid");
            Check((string)Rpc(n,"nvim_get_current_line") == "日本語候補一再変換!" &&
                (bool)Eval(n,"return vim.bo.modified"),"cancel preserves unsaved edits");
        }

        static void BlinkCompletion(Nvim n,EditorGrid grid) {
            n.Input("<Esc>");
            Until(() => (string)Eval(n,"return vim.fn.mode()") == "n","return to normal mode after cancel");
            Rpc(n,"nvim_command","enew!");
            Eval(n,@"vim.opt.rtp:prepend(vim.env.MADOBE_TEST_BLINK)
                require('blink.cmp').setup({
                    fuzzy={implementation='lua'}, sources={default={'buffer'}},
                    keymap={preset='none', ['<C-Space>']={'show'}, ['<Tab>']={'select_next','fallback'}, ['<CR>']={'accept','fallback'}},
                    completion={menu={auto_show=true},list={selection={preselect=false,auto_insert=true}}}
                })
                vim.api.nvim_create_autocmd('User',{pattern='BlinkCmpAccept',once=true,callback=function()
                    vim.g.test_blink_accepted=true
                end})
                vim.api.nvim_buf_set_lines(0,0,-1,false,{'completionWord',''})
                vim.api.nvim_win_set_cursor(0,{2,0})");
            n.Input("i");
            n.CommitText("日本語 compl");
            Until(() => (string)Rpc(n,"nvim_get_current_line") == "日本語 compl","enter Japanese before blink.cmp completion");
            n.Input("<C-Space>");
            Until(() => (bool)Eval(n,"return require('blink.cmp').is_menu_visible()"),"open blink.cmp buffer candidates");
            n.Input("<Tab>");
            Until(() => (string)Rpc(n,"nvim_get_current_line") == "日本語 completionWord","preview blink.cmp selection");
            n.Input("<CR>");
            Until(() => (bool)Eval(n,"return vim.g.test_blink_accepted == true"),"accept blink.cmp selection with Enter");
            SendMessage(grid.Handle,0x10d,IntPtr.Zero,IntPtr.Zero);
            n.CommitText("再入力");
            SendMessage(grid.Handle,0x10e,IntPtr.Zero,IntPtr.Zero);
            SendMessage(grid.Handle,0x282,new IntPtr(3),new IntPtr(1));
            SendMessage(grid.Handle,0x100,new IntPtr(27),IntPtr.Zero);
            Until(() => (string)Eval(n,"return vim.fn.mode()") == "n" &&
                (string)Rpc(n,"nvim_get_current_line") == "日本語 completionWord再入力",
                "commit again after blink.cmp and leave insert mode");
        }

        static void ExpectCaption(EditorWindow frame,int color,string name) {
            Until(() => {
                System.Windows.Forms.Application.DoEvents();
                return frame.AppliedCaptionColor == ColorTranslator.ToWin32(Color.FromArgb(color));
            },name);
        }

        static void TitleBar(Nvim n,EditorWindow frame) {
            Check((bool)Eval(n,"return vim.g.madobe == true and package.loaded['config.madobe_config'] == true"),
                "load config.madobe_config from init.lua only under madobe");
            frame.ApplyPreferences(new Preferences { TitleBackground="#1256AB" });
            ExpectCaption(frame,0x1256ab,"apply the configured native title bar color on startup");
            frame.ApplyPreferences(new Preferences());
            Eval(n,"vim.api.nvim_set_hl(0, 'Normal', {bg='#faf3dd'})");
            ExpectCaption(frame,0xfaf3dd,"follow a light editor background");
            Rpc(n,"nvim_command","colorscheme madobe-test");
            ExpectCaption(frame,0x253142,"follow a colorscheme switch to a dark background");
            frame.ApplyPreferences(new Preferences { TitleBackground="#DEEDED" });
            Eval(n,"vim.api.nvim_set_hl(0, 'Normal', {bg='#382926'})");
            ExpectCaption(frame,0xdeeded,"keep an explicit caption color after the background changes");
            frame.ApplyPreferences(new Preferences());
            ExpectCaption(frame,0x382926,"resume matching the current background when the override is removed");
            Rpc(n,"nvim_command","colorscheme default");
        }

        static void Editor(string dir) {
            string config = Path.Combine(dir,"CONFIG","madobe-smoke");
            Directory.CreateDirectory(Path.Combine(config,"lua","config"));
            Directory.CreateDirectory(Path.Combine(config,"colors"));
            File.WriteAllText(Path.Combine(config,"lua","config","madobe_config.lua"),"");
            File.WriteAllText(Path.Combine(config,"colors","madobe-test.lua"),
                "vim.api.nvim_set_hl(0, 'Normal', {bg='#253142'})\n");
            File.WriteAllText(Path.Combine(config,"init.lua"),
                "if vim.g.madobe then require('config.madobe_config') end\n" +
                "vim.o.laststatus=3\nvim.o.showtabline=2\nvim.o.guifont='Consolas:h14,Missing Madobe Test Font:h16,Yu Gothic:h9,Segoe UI:h9'\nvim.o.title=true\n",
                new UTF8Encoding(false));
            string path = Path.Combine(dir,"日本語 space [a] %.txt");
            string second = Path.Combine(dir,"次 #2.txt");
            File.WriteAllText(path,"",new UTF8Encoding(false));
            var batches = new ConcurrentQueue<object[]>();
            using (var n = new Nvim())
            using (var frame = new EditorWindow(Array.Empty<string>(),Path.Combine(dir,"frame-state.txt")))
            using (var grid = new EditorGrid()) {
                Check(frame.Handle != IntPtr.Zero,"create the native test window");
                n.Notification += frame.OnNvimNotification;
                grid.Size = new Size(800,480);
                grid.CreateControl();
                string title = null;
                grid.TitleChanged += value => title = value;
                n.Notification += (name,args) => {
                    if (name == "redraw") batches.Enqueue(args);
                };
                n.Start(dir,path,second);
                Check(n.InitializeClient().Wait(5000),"initialize the GUI client before attaching");
                Check(n.AttachUi(80,24).Wait(5000),"attach the GUI");
                Until(() => Convert.ToInt32(Eval(n,"return vim.v.vim_did_enter")) == 1,"Neovim finished startup");
                CursorColors(new object[]{"#0080FF","#FF8040"});
                TitleBar(n,frame);
                string opened = (string)Eval(n,"return vim.api.nvim_buf_get_name(0)");
                string next = (string)Eval(n,"return vim.fn.fnamemodify(vim.fn.argv(1), ':p')");
                Check(String.Equals(Path.GetFullPath(opened),path,StringComparison.OrdinalIgnoreCase) &&
                    String.Equals(Path.GetFullPath(next),second,StringComparison.OrdinalIgnoreCase),"pass both Unicode paths intact at startup");
                Check((bool)Eval(n,"return vim.o.laststatus==3 and vim.o.showtabline==2"),"preserve user interface options from init.lua");
                int columns = grid.Columns;
                Until(() => {
                    object[] batch;
                    while (batches.TryDequeue(out batch)) grid.Redraw(batch);
                    return grid.Columns < columns && !String.IsNullOrEmpty(title);
                },"apply guifont and title from real redraw events");
                Rpc(n,"nvim_ui_try_resize",60,20);
                Until(() => (bool)Eval(n,"return vim.o.columns==60 and vim.o.lines==20"),"resize the attached grid");
                n.Input("i");
                Until(() => (string)Eval(n,"return vim.fn.mode()") == "i","enter insert mode");
                string text = "日本語 <Esc> 𠮷";
                n.CommitText(text);
                n.Input("<Esc>");
                Until(() => (string)Eval(n,"return vim.fn.mode()") == "n" && (string)Rpc(n,"nvim_get_current_line") == text,
                    "commit literal Japanese, angle brackets and a surrogate pair exactly once before Escape");
                Rpc(n,"nvim_command","write");
                Check(File.ReadAllText(path).TrimEnd('\r','\n') == text,"save committed text through Neovim");
                n.Input("u");
                Until(() => (string)Rpc(n,"nvim_get_current_line") == "","undo the conversion as one edit");
                var longText = new StringBuilder();
                for (int i=0; i<1800; i++) longText.Append("𠮷<語>");
                string longLine = longText.ToString();
                n.Input("i");
                n.CommitText(longLine);
                n.Input("<Esc>");
                Until(() => (string)Eval(n,"return vim.fn.mode()") == "n" && (string)Rpc(n,"nvim_get_current_line") == longLine,
                    "preserve a conversion larger than the Neovim input buffer");
                n.Input("/");
                Until(() => (string)Eval(n,"return vim.fn.getcmdtype()") == "/","enter command-line search");
                n.CommitText("変換");
                Until(() => (string)Eval(n,"return vim.fn.getcmdline()") == "変換","commit in command-line mode");
                n.Input("<Esc>");
                Until(() => (string)Eval(n,"return vim.fn.mode()") == "n","leave command-line mode");
                CompletionAndIme(n,grid);
                n.Input("<Esc>");
                Until(() => (string)Eval(n,"return vim.fn.mode()") == "n","prepare preedit comparisons");
                FontFallback(n,grid,batches);
                BizFonts(n,grid,batches);
                PreeditSpacing(n,grid,batches,"guifont=Consolas:h12 ambiwidth=single");
                PreeditSpacing(n,grid,batches,"guifont=Consolas:h17,Yu_Gothic,Segoe_UI ambiwidth=double");
                PreeditSpacing(n,grid,batches,"guifont=Segoe_UI:h14 ambiwidth=single noemoji");
                DelayedPreedit(n,grid,batches);
                if (!String.IsNullOrEmpty(Environment.GetEnvironmentVariable("MADOBE_TEST_BLINK"))) BlinkCompletion(n,grid);
                Decorations(n,grid,batches);
                CursorShapes(n,grid,batches);
                PageKeys(n,grid);
                SideButtonHistory(n,grid,batches);
                MouseSideButtons(n,grid,batches);
                WheelScrolling(n,grid,batches);
                WindowWidth(n,grid,batches);
                RetainedScrolling(n);
                using (var exited = new ManualResetEventSlim()) {
                    n.Stopped += reason => exited.Set();
                    n.Notify("nvim_command","qa!");
                    Check(exited.Wait(5000),"close through Neovim");
                }
            }
        }

        static void PumpUntil(Func<bool> ready,string name) {
            Until(() => { Application.DoEvents(); return ready(); },name);
        }

        [DllImport("dwmapi")] static extern int DwmGetWindowAttribute(IntPtr hwnd,int attribute,out int value,int size);
        [StructLayout(LayoutKind.Sequential)]
        struct WindowFrameBounds { public int Left, Top, Right, Bottom; }
        [DllImport("dwmapi")] static extern int DwmGetWindowAttribute(IntPtr hwnd,int attribute,out WindowFrameBounds value,int size);
        static bool StartupCloaked(Form frame) {
            int flags;
            if (DwmGetWindowAttribute(frame.Handle,14,out flags,sizeof(int)) != 0)
                throw new Exception("Cannot query the DWM window cloak");
            return (flags & 1) != 0; // DWM_CLOAKED_APP
        }
        static void StartupPresentation(string dir) {
            string config = Path.Combine(dir,"first-frame.lua");
            string state = Path.Combine(dir,"first-frame-state.txt");
            File.WriteAllText(config,"vim.cmd('sleep 160m')\nvim.o.guifont='Consolas:h18'\n"+
                "vim.api.nvim_set_hl(0,'Normal',{bg='#265533'})\nvim.api.nvim_set_current_line('first frame')");
            using (var frame = new EditorWindow(new[]{"-u",config},state)) {
                var grid = frame.Controls.OfType<EditorGrid>().Single();
                bool paintedTheme = false, exposedPlaceholder = false;
                grid.Paint += (s,e) => {
                    bool cloaked = StartupCloaked(frame);
                    if ((grid.BackColor.ToArgb() & 0xffffff) == 0x265533) paintedTheme |= cloaked;
                    else if (!cloaked) exposedPlaceholder = true;
                };
                frame.ShowInTaskbar = false;
                frame.Opacity = 0;
                frame.Show();
                Check(StartupCloaked(frame),"cloak the native window before its first show");
                PumpUntil(() => grid.AllowDrop && !StartupCloaked(frame),"present the first editor frame");
                Check(paintedTheme && !exposedPlaceholder,"paint the configured background before exposing the window");
                Check((bool)Rpc(grid.Engine,"nvim_exec_lua","local w,h=...; return vim.o.columns==w and vim.o.lines==h",
                    new object[]{grid.Columns,grid.Rows}),"present the first frame at the configured font size");
                grid.Engine.Notify("nvim_command","qa!");
                PumpUntil(() => frame.IsDisposed,"close the first-frame test window");
            }
            foreach (string input in new[]{"vim.fn.input('Startup prompt: ')","vim.fn.getcharstr()"}) {
                File.WriteAllText(config,"vim.g.startup_answer = "+input);
                using (var frame = new EditorWindow(new[]{"-u",config},state)) {
                    frame.ShowInTaskbar = false;
                    frame.Opacity = 0;
                    frame.Show();
                    var grid = frame.Controls.OfType<EditorGrid>().Single();
                    PumpUntil(() => grid.AllowDrop && !StartupCloaked(frame),"show the window during "+input);
                    grid.Engine.Input(input.Contains("input(") ? "x<CR>" : "x");
                    PumpUntil(() => (string)Eval(grid.Engine,"return vim.g.startup_answer") == "x","accept input before VimEnter");
                    grid.Engine.Notify("nvim_command","qa!");
                    PumpUntil(() => frame.IsDisposed,"close the startup input test");
                }
            }
        }

        static EditorGrid ShowTestWindow(EditorWindow frame,bool visible = false) {
            frame.ShowInTaskbar = false;
            if (!visible) frame.Opacity = 0;
            frame.Show();
            var grid = frame.Controls.OfType<EditorGrid>().Single();
            PumpUntil(() => grid.AllowDrop && !StartupCloaked(frame) && Convert.ToInt32(Eval(grid.Engine,"return vim.v.vim_did_enter")) == 1,
                "enable Explorer drops after attaching Neovim");
            return grid;
        }

        static void ScrollMouse(EditorScrollBar bar,int message,int x,int y) {
            var point = new IntPtr(((y+bar.Bounds.Top)<<16)|((x+bar.Bounds.Left)&0xffff));
            SendMessage(bar.Grid.Handle,message,message == 0x202 ? IntPtr.Zero : new IntPtr(1),point);
        }

        static void DragScrollBar(EditorScrollBar bar,bool toEnd) {
            var thumb = bar.ThumbBounds;
            Check(!thumb.IsEmpty,"find a draggable vertical scrollbar");
            int x = thumb.Left+thumb.Width/2, y = thumb.Top+thumb.Height/2;
            ScrollMouse(bar,0x201,x,y);
            y = toEnd ? bar.Bounds.Height+12 : -12;
            ScrollMouse(bar,0x200,x,y);
            ScrollMouse(bar,0x202,x,y);
        }

        static EditorScrollBar BarFor(EditorGrid grid,int window) {
            return grid.Scrollbars == null ? null : grid.Scrollbars.Bars.SingleOrDefault(bar => bar.WindowId == window);
        }

        static void ScrollbarAppearance(EditorScrollBar bar) {
            var grid = bar.Grid;
            bar.Hover(false);
            var idle = bar.ThumbBounds;
            var original = grid.BackColor;
            foreach (var bg in new[]{Color.FromArgb(25,28,33),Color.FromArgb(245,246,248)}) {
                grid.BackColor = bg;
                using (var bitmap = Snapshot(grid)) {
                    var sample = bitmap.GetPixel(bar.Bounds.Left+idle.Left+idle.Width/2,bar.Bounds.Top+idle.Top+idle.Height/2);
                    Check(bg.R < 100 ? sample.R > bg.R : sample.R < bg.R,"paint a contrasting thumb on "+bg.Name);
                    Check(bitmap.GetPixel(bar.Bounds.Left,bar.Bounds.Bottom-1).ToArgb() == bg.ToArgb(),"keep the scrollbar track in the background color");
                }
            }
            grid.BackColor = original;
            bar.Hover(true);
            Check(bar.ThumbBounds.Width > idle.Width && bar.ThumbBounds.Height == idle.Height,"widen the thumb on hover without moving its endpoints");
        }

        static void VerticalDragTracking(Nvim n,EditorScrollBar bar,string dir) {
            string file = Path.Combine(dir,"drag-1000.txt");
            var lines = new string[1000];
            for (int i=0;i<lines.Length;i++) lines[i] = "line "+(i+1);
            File.WriteAllLines(file,lines);
            Rpc(n,"nvim_exec_lua","vim.cmd.edit(vim.fn.fnameescape(...)); vim.o.scrolloff=0",new object[]{file});
            PumpUntil(() => bar.NeedsScroll && !bar.ThumbBounds.IsEmpty,"open a 1000-line file with a vertical scrollbar");
            var thumb = bar.ThumbBounds;
            int grab = thumb.Height/2, x = thumb.Left+thumb.Width/2, start = thumb.Top+grab;
            int travel = bar.Bounds.Height-2*thumb.Top-thumb.Height;
            int rows = Convert.ToInt32(Eval(n,"return vim.fn.line('w$')"));
            Action<int,int> mouse = (message,y) => ScrollMouse(bar,message,x,y);
            mouse(0x201,start);
            mouse(0x200,start+travel/2);
            PumpUntil(() => bar.Grid.Capture && bar.ThumbBounds.Y+grab == start+travel/2 &&
                Math.Abs(Convert.ToInt32(Eval(n,"return vim.fn.line('w0')"))-(1+(lines.Length-rows)/2)) <= 2,
                "follow the held thumb to the middle of the file");
            int end = start+travel/4;
            int painted = -1;
            PaintEventHandler recordPaint = (s,e) => painted = bar.ThumbBounds.Y+grab;
            bar.Grid.Paint += recordPaint;
            mouse(0x200,start+3*travel/4);
            mouse(0x200,end);
            bar.Grid.Paint -= recordPaint;
            Check(painted == end,"paint a fast reversal immediately");
            mouse(0x202,end);
            Check(!bar.Grid.Capture && bar.ThumbBounds.Y+grab == end,"keep the released thumb at the pointer while Neovim catches up");
            int target = 1+(int)Math.Round((lines.Length-rows)*(double)(end-start)/travel);
            PumpUntil(() => {
                if (Math.Abs(bar.ThumbBounds.Y+grab-end) > 1)
                    throw new Exception("Stale viewport moved the released thumb: actual="+(bar.ThumbBounds.Y+grab)+
                        ", expected="+end+", top="+Eval(n,"return vim.fn.line('w0')")+", target="+target+
                        ", rows="+rows+", track="+bar.Bounds.Height);
                return Convert.ToInt32(Eval(n,"return vim.fn.line('w0')")) == target;
            },"apply the last drag position after reversing direction");
            n.Input("gg");
            PumpUntil(() => bar.ThumbBounds.Y == thumb.Top,"resume following keyboard scrolling after release");
            Eval(n,"vim.cmd.enew()");
        }

        static bool ContinuousThumb(Bitmap image,EditorScrollBar bar) {
            var thumb = bar.ThumbBounds;
            thumb.Offset(bar.Bounds.Location);
            int x = thumb.Left+thumb.Width/2;
            var ink = image.GetPixel(x,thumb.Top+thumb.Height/2);
            if (ink.ToArgb() == bar.Grid.BackColor.ToArgb()) return false;
            for (int y=thumb.Top+thumb.Width; y<thumb.Bottom-thumb.Width; y++)
                if (image.GetPixel(x,y) != ink) return false;
            return true;
        }

        static void CheckScrollbarRows(EditorGrid grid,EditorScrollBar bar,int columns) {
            var n = grid.Engine;
            Eval(n,@"vim.cmd('set laststatus=3 cmdheight=2 mouse=a')
                vim.api.nvim_set_hl(0,'EdgeTest',{bg='#285640'})
                vim.o.statusline='%=%#EdgeTest#%1@v:lua.EdgeClick@Z%T'
                _G.EdgeClick=function() vim.g.edge_click=vim.fn.getmousepos().screencol end
                vim.cmd('set cursorline guicursor=n:block-blinkon0')
                vim.cmd('highlight CursorLine guibg=#3969ab gui=NONE')
                vim.fn.setline(1,string.rep('W',vim.o.columns))
                vim.fn.setline(2,string.rep(' ',vim.o.columns-2)..'界')
                vim.api.nvim_win_set_cursor(0,{5,0})
                vim.cmd('redraw!')");
            int ch = grid.CellSize.Height, statusY = (grid.Rows-3)*ch;
            int lastPixel = grid.ClientSize.Width-1;
            PumpUntil(() => bar.Bounds.Bottom == statusY && (bool)Eval(n,
                "return vim.fn.screenstring(vim.o.lines-2,vim.o.columns)=='Z'"),
                "right-align the native statusline in the last column above a two-row command line");
            using (var image = Snapshot(grid)) {
                Check((image.GetPixel(lastPixel,statusY+ch-1).ToArgb() & 0xffffff) == 0x285640,
                    "paint the statusline highlight through the last client pixel with a visible scrollbar");
            }
            int lineY = bar.Bounds.Height/2;
            int center = (columns-1)*grid.CellSize.Width+grid.CellSize.Width/2;
            Check(!bar.Bounds.Contains(center,lineY) &&
                grid.Scrollbars.HitTest(new Point(lastPixel,statusY+ch/2)) == null &&
                grid.GetChildAtPoint(new Point(lastPixel,statusY+2*ch)) == null,
                "leave the final text cell selectable and both bottom rows outside the scrollbar hit area");
            var bars = grid.Scrollbars;
            var thumb = bar.ThumbBounds;
            int thumbX = bar.Bounds.Left+thumb.Left+thumb.Width/2;
            Check(thumbX < columns*grid.CellSize.Width && thumb.Top < ch && thumb.Bottom > ch,
                "exercise the thumb over the last ASCII and wide glyphs");
            using (var image = Snapshot(grid)) {
                Check((image.GetPixel(bar.Bounds.Left-1,5*ch-1).ToArgb() & 0xffffff) == 0x3969ab &&
                    image.GetPixel(bar.Bounds.Left,5*ch-1).ToArgb() == grid.BackColor.ToArgb(),
                    "stop the current-line highlight at the scrollbar");
                Check(ContinuousThumb(image,bar),"draw a continuous thumb over the rightmost ASCII and wide glyphs");
            }
            Check(bars.HitTest(new Point(thumbX,ch/2)) == bar &&
                bars.HitTest(new Point(thumbX,ch+ch/2)) == bar &&
                bars.HitTest(new Point(bar.Bounds.Left,2*ch+ch/2)) == bar,
                "reach the same scrollbar over text and blank rows");
            ScrollMouse(bar,0x201,thumbX-bar.Bounds.Left,ch/2);
            Check(grid.Capture && bar.Dragging,"grab the visible thumb over the last glyph");
            ScrollMouse(bar,0x202,thumbX-bar.Bounds.Left,ch/2);
            var accessible = grid.AccessibilityObject.GetChild(0);
            Check(accessible.Role == AccessibleRole.ScrollBar && accessible.Bounds == grid.RectangleToScreen(bar.Bounds),
                "expose the painted scrollbar with its current screen bounds");
            string edgeInk = (grid.BackColor.ToArgb() & 0xffffff).ToString("x6");
            Eval(n,"vim.fn.setline(5,string.rep(' ',vim.o.columns)); vim.cmd('highlight Visual guifg=#"+edgeInk+
                " guibg=#594079 gui=NONE'); vim.cmd('normal! gg')");
            n.Input("V4j");
            PumpUntil(() => {
                using (var image = Snapshot(grid))
                    return (image.GetPixel(bar.Bounds.Left-1,5*ch-1).ToArgb() & 0xffffff) == 0x594079 &&
                        image.GetPixel(bar.Bounds.Left,5*ch-1).ToArgb() == grid.BackColor.ToArgb();
            },"stop the full-line Visual selection before the scrollbar");
            using (var image = Snapshot(grid))
                Check(ContinuousThumb(image,bar),"keep the thumb continuous over selected edge glyphs");
            n.Input("<Esc>");
            var textPoint = new IntPtr(((ch/2)<<16)|center);
            SendMessage(grid.Handle,0x201,new IntPtr(1),textPoint);
            SendMessage(grid.Handle,0x202,IntPtr.Zero,textPoint);
            PumpUntil(() => (bool)Eval(n,"return vim.fn.line('.')==1 and vim.fn.virtcol('.')==vim.o.columns"),
                "click the visible part of the last glyph beside the scrollbar");
            grid.SetCursorColors("#ee5588","#ee5588");
            Eval(n,"vim.fn.setline(1,string.rep(' ',vim.o.columns)); vim.api.nvim_win_set_cursor(0,{1,vim.o.columns-1}); vim.cmd('redraw!')");
            PumpUntil(() => {
                using (var image = Snapshot(grid))
                    return (image.GetPixel(center,ch/2).ToArgb() & 0xffffff) == 0xee5588 && ContinuousThumb(image,bar);
            },"draw the thumb over the block cursor while keeping the rest of the cursor visible");
            var point = new IntPtr(((statusY+ch/2)<<16)|lastPixel);
            SendMessage(grid.Handle,0x201,new IntPtr(1),point);
            SendMessage(grid.Handle,0x202,IntPtr.Zero,point);
            PumpUntil(() => Convert.ToInt32(Eval(n,"return vim.g.edge_click")) == columns,
                "deliver a click at the far right to the last statusline item");
            n.Input(":"+new string(' ',columns-4)+"xy");
            PumpUntil(() => (bool)Eval(n,"return vim.fn.screenstring(vim.o.lines-1,vim.o.columns-1)=='y'"),
                "type to the right edge of the command line with the scrollbar visible");
            n.Input("<Esc>");
            Eval(n,"vim.fn.setline(1,{'short','short'}); vim.api.nvim_win_set_cursor(0,{1,0}); vim.cmd('set cmdheight=1 laststatus=2 statusline& nocursorline')");
            PumpUntil(() => bar.Bounds.Bottom == (grid.Rows-2)*ch,"restore the normal text height for split tests");
        }

        static void CheckVerticalScrollbar(EditorWindow frame,EditorGrid grid,EditorScrollBar right,string dir) {
            var n = grid.Engine;
            frame.Width += grid.Columns*grid.CellSize.Width+1-grid.ClientSize.Width;
            PumpUntil(() => (bool)Rpc(n,"nvim_exec_lua","local w,h=...; return vim.o.columns==w and vim.o.lines==h",
                new object[]{grid.Columns,grid.Rows}),"finish resizing before measuring scrollbar geometry");
            int columns = Convert.ToInt32(Eval(n,"return vim.o.columns"));
            VerticalDragTracking(n,right,dir);
            Eval(n,@"vim.api.nvim_buf_set_lines(0,0,-1,false,vim.fn['repeat']({'short'},400))
                vim.o.scrolloff=0");
            PumpUntil(() => right.NeedsScroll && !right.ThumbBounds.IsEmpty,"show the vertical scrollbar for a long buffer");
            Check(right.Bounds.Right == frame.ClientSize.Width && GridBelowCaption(frame,grid) &&
                grid.Columns == columns && Convert.ToInt32(Eval(n,"return vim.o.columns")) == columns,
                "keep every Neovim column when the outer scrollbar appears");
            CheckScrollbarRows(grid,right,columns);
            int railHeight = right.Bounds.Height, thumbHeight = right.ThumbBounds.Height;
            int duplicate = Convert.ToInt32(Eval(n,"vim.cmd('vsp'); return vim.api.nvim_get_current_win()"));
            PumpUntil(() => BarFor(grid,duplicate) != null && BarFor(grid,duplicate).NeedsScroll,"show both scrollbars on the first :vsp");
            var other = BarFor(grid,duplicate);
            grid.CheckFrame("match a fresh paint with two visible split scrollbars");
            Check(right.Bounds.Height == railHeight && other.Bounds.Height == railHeight &&
                right.ThumbBounds.Height == thumbHeight && other.ThumbBounds.Height == thumbHeight,
                String.Format("keep rail/thumb heights on :vsp: before {0}/{1}, original {2}/{3}, new {4}/{5} px",
                    railHeight,thumbHeight,right.Bounds.Height,right.ThumbBounds.Height,other.Bounds.Height,other.ThumbBounds.Height));
            Eval(n,"vim.cmd('close')");
            PumpUntil(() => other.Removed && right.Bounds.Height == railHeight && right.ThumbBounds.Height == thumbHeight,
                "keep scrollbar dimensions after closing the vertical split");
            ScrollbarAppearance(right);
            SetFocus(grid.Handle);
            DragScrollBar(right,true);
            PumpUntil(() => Convert.ToInt32(Eval(n,"return vim.fn.line('w$')")) == 400,"drag vertically to the last line");
            grid.CheckFrame("match a fresh paint after dragging the scrollbar to the end");
            Check(grid.Focused,"preserve editor keyboard focus during scrollbar drags");
            var original = right;
            int split = Convert.ToInt32(Eval(n,@"vim.g.scroll_original=vim.api.nvim_get_current_win()
                vim.cmd('leftabove vnew'); return vim.api.nvim_get_current_win()"));
            PumpUntil(() => BarFor(grid,split) != null && !BarFor(grid,split).NeedsScroll && original.NeedsScroll,
                "keep the original scrollbar when an empty split is active");
            right = BarFor(grid,split);
            Eval(n,"vim.api.nvim_buf_set_lines(0,0,-1,false,vim.fn['repeat']({'split'},1200))");
            PumpUntil(() => right.NeedsScroll && right.Bounds.Left < original.Bounds.Left && right.Bounds.Width < grid.CellSize.Width,
                "put the inner scrollbar in the separator and leave room to resize the split");
            int separatorX = right.Bounds.Right, y = right.Bounds.Top + right.Bounds.Height/2;
            Eval(n,"vim.o.mouse='a'");
            int previousX = right.Bounds.Left;
            var grip = new IntPtr((y<<16)|separatorX);
            int widerX = separatorX+3*grid.CellSize.Width;
            var wider = new IntPtr((y<<16)|widerX);
            SendMessage(grid.Handle,0x201,new IntPtr(1),grip);
            PumpUntil(() => Convert.ToInt32(Eval(n,"return vim.fn.getmousepos().screencol")) == 1+separatorX/grid.CellSize.Width,
                "press the uncovered separator cell before moving the mouse");
            // WM_MOUSEMOVE reads the physical button state in WinForms; supply the held button in this simulated drag.
            typeof(EditorGrid).GetMethod("OnMouseMove",System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                .Invoke(grid,new object[]{new MouseEventArgs(MouseButtons.Left,0,widerX,y,0)});
            PumpUntil(() => right.Bounds.Left == previousX+3*grid.CellSize.Width,"drag the separator beside its scrollbar to resize the split");
            SendMessage(grid.Handle,0x202,IntPtr.Zero,wider);
            Eval(n,"vim.g.scroll_old_top=vim.fn.getwininfo(vim.g.scroll_original)[1].topline");
            DragScrollBar(right,true);
            PumpUntil(() => (bool)Eval(n,@"return vim.fn.line('w$')==1200
                and vim.fn.getwininfo(vim.g.scroll_original)[1].topline==vim.g.scroll_old_top"),"scroll only the active split");
            n.Input("i");
            PumpUntil(() => (string)Eval(n,"return vim.api.nvim_get_mode().mode") == "i","enter Insert mode in the active split");
            DragScrollBar(original,false);
            PumpUntil(() => (bool)Eval(n,@"return vim.fn.getwininfo(vim.g.scroll_original)[1].topline==1
                and vim.fn.line('w$')==1200 and vim.api.nvim_get_mode().mode=='i'") &&
                Convert.ToInt32(Eval(n,"return vim.api.nvim_get_current_win()")) == split,
                "drag the inactive split without changing the active window, Insert mode or its view");
            n.Input("<Esc>");
            int top = Convert.ToInt32(Eval(n,"vim.cmd('aboveleft split'); vim.wo.winbar='Title'; return vim.api.nvim_get_current_win()"));
            PumpUntil(() => BarFor(grid,top) != null && BarFor(grid,top).NeedsScroll && BarFor(grid,top).Bounds.Bottom <= right.Bounds.Top &&
                BarFor(grid,top).Bounds.Top >= grid.CellSize.Height && original.Bounds.Height > right.Bounds.Height,
                "place independent bars in a nested split below its winbar and above its statusline");
            var upper = BarFor(grid,top);
            DragScrollBar(right,false);
            PumpUntil(() => Convert.ToInt32(Eval(n,"return vim.fn.getwininfo("+split+")[1].topline")) == 1 &&
                Convert.ToInt32(Eval(n,"return vim.fn.line('w$')")) == 1200,"keep separate views of the same buffer");
            int oldHeight = upper.Bounds.Height;
            int textRows = Convert.ToInt32(Eval(n,"vim.cmd('resize 4'); return vim.fn.getwininfo(vim.api.nvim_get_current_win())[1].height"));
            PumpUntil(() => upper.Bounds.Height != oldHeight && upper.Bounds.Height == textRows*grid.CellSize.Height,"resize the rail with its split");
            Eval(n,@"local info=vim.fn.getwininfo(vim.api.nvim_get_current_win())[1]
                vim.g.scroll_float=vim.api.nvim_open_win(vim.api.nvim_create_buf(false,true),false,
                    {relative='editor',row=info.winrow,col=info.wincol+info.width-2,width=5,height=2,style='minimal',border='none'})");
            PumpUntil(() => grid.Scrollbars.HitTest(new Point(upper.Bounds.X+1,upper.Bounds.Y+1)) == null,"leave a floating window in front of the inner scrollbar");
            Eval(n,"vim.api.nvim_win_close(vim.g.scroll_float,true)");
            PumpUntil(() => grid.Scrollbars.HitTest(new Point(upper.Bounds.X+1,upper.Bounds.Y+1)) == upper,"restore the inner scrollbar after closing a float");
            Eval(n,"vim.cmd('tabnew')");
            PumpUntil(() => right.Removed && original.Removed && upper.Removed && GridBelowCaption(frame,grid),
                "release the previous tab's scrollbar controls on an empty tab");
            Eval(n,"vim.cmd('tabclose'); vim.cmd('close'); vim.api.nvim_set_current_win("+split+")");
            PumpUntil(() => BarFor(grid,top) == null && BarFor(grid,split) != null && BarFor(grid,split).NeedsScroll &&
                grid.Scrollbars.Bars.Count() == 2,"restore the tab layout and remove the closed split");
            right = BarFor(grid,split);
            n.Input("gg");
            PumpUntil(() => right.ThumbBounds.Y < 8,"follow keyboard scrolling");
            Eval(n,"vim.cmd('1,800fold')");
            PumpUntil(() => right.ThumbBounds.Height > right.Bounds.Height/2,"represent a closed fold at the top of a long buffer");
            DragScrollBar(right,true);
            PumpUntil(() => Convert.ToInt32(Eval(n,"return vim.fn.line('w$')")) == 1200,"reach the last line when the starting view contains a large fold");
            Eval(n,@"vim.cmd('enew!'); vim.wo.wrap=true
                vim.api.nvim_set_current_line(string.rep('x',20000))");
            PumpUntil(() => !right.ThumbBounds.IsEmpty && right.ThumbBounds.Y < 8,
                "show a vertical thumb for a single wrapped line taller than the window");
            DragScrollBar(right,true);
            PumpUntil(() => right.ThumbBounds.Y > right.Bounds.Height/2 &&
                Convert.ToInt32(Eval(n,"return vim.fn.winsaveview().skipcol")) > 15000,"drag within a long wrapped line");
            DragScrollBar(right,false);
            PumpUntil(() => Convert.ToInt32(Eval(n,"return vim.fn.winsaveview().skipcol")) == 0,"return to the start of a wrapped line");
            Eval(n,"vim.api.nvim_buf_set_lines(vim.api.nvim_win_get_buf(vim.g.scroll_original),0,-1,false,{'fits'})");
            PumpUntil(() => !BarFor(grid,original.WindowId).NeedsScroll && right.NeedsScroll && GridBelowCaption(frame,grid),
                "keep the full grid width when only an inner split needs to scroll");
        }

        static bool GridBelowCaption(EditorWindow frame,EditorGrid grid) {
            return grid.Bounds == Rectangle.FromLTRB(0,frame.Padding.Top,frame.ClientSize.Width,frame.ClientSize.Height);
        }

        static void Scrollbars(string dir) {
            string config = Path.Combine(dir,"vertical_scrollbar.lua");
            File.WriteAllText(config,"vim.o.wrap=false\n");
            foreach (bool enabled in new[]{false,true}) {
                string state = Path.Combine(dir,"scrollbar-"+enabled+".json");
                if (enabled) new SettingsStore(state).SavePreferences(new Preferences(),new Preferences { VerticalScrollbar=true });
                using (var frame = new EditorWindow(new[]{"-u",config},state)) {
                    var grid = ShowTestWindow(frame);
                    var n = grid.Engine;
                    int win = Convert.ToInt32(Eval(n,"return vim.api.nvim_get_current_win()"));
                    PumpUntil(() => (BarFor(grid,win) != null) == enabled && grid.Controls.Count == 0,
                        "create only the configured vertical control for "+enabled);
                    var right = BarFor(grid,win);
                    Eval(n,@"vim.api.nvim_set_current_line(string.rep('日',500))
                        vim.cmd('normal! $')");
                    PumpUntil(() => Convert.ToInt32(Eval(n,"return vim.fn.winsaveview().leftcol")) > 0 &&
                        GridBelowCaption(frame,grid),
                        "scroll a wide line with Neovim using the area below the caption for "+enabled);
                    if (!enabled) {
                        Eval(n,"vim.cmd('split'); vim.cmd('vsplit')");
                        Check((bool)Eval(n,@"for name in pairs(vim.api.nvim_get_namespaces()) do
                                if name:match('^madobe%.vertical_scrollbar%.') then return false end
                            end
                            return not vim.iter(vim.api.nvim_get_autocmds({})):any(function(a)
                                return (a.group_name or ''):match('^MadobeVerticalScrollbar') end)") &&
                            grid.Scrollbars == null,"install no scrollbar observers or split controls by default");
                    } else {
                        Eval(n,"vim.cmd('enew!')");
                        CheckVerticalScrollbar(frame,grid,right,dir);
                    }
                    n.Notify("nvim_command","qa!");
                    PumpUntil(() => frame.IsDisposed,"close scrollbar test window");
                }
            }
        }

        static IntPtr ScreenPosition(Control control,int x,int y) {
            var point = control.PointToScreen(new Point(x,y));
            return new IntPtr((point.X & 0xffff) | (point.Y << 16));
        }

        static int VisibleTitleHeight(Form frame,Control content) {
            WindowFrameBounds bounds;
            if (DwmGetWindowAttribute(frame.Handle,9,out bounds,Marshal.SizeOf(typeof(WindowFrameBounds))) != 0)
                throw new Exception("Cannot measure the visible DWM frame");
            return content.PointToScreen(Point.Empty).Y-bounds.Top;
        }

        static void ClickButton(Button button,Func<bool> result,string name,bool nearTop=false) {
            var original = Cursor.Position;
            var label = String.IsNullOrEmpty(button.Name) ? button.Text : button.Name;
            var point = button.PointToScreen(new Point(button.Width/2,nearTop ? 2 : button.Height/2));
            Cursor.Position = point;
            try {
                PumpUntil(() => WindowFromPoint(Cursor.Position) == button.Handle,"place the mouse over "+label);
                mouse_event(2,0,0,0,UIntPtr.Zero); // MOUSEEVENTF_LEFTDOWN
                try { PumpUntil(() => GetCapture() == button.Handle,"deliver mouse-down to "+label); }
                finally { mouse_event(4,0,0,0,UIntPtr.Zero); } // MOUSEEVENTF_LEFTUP
                PumpUntil(result,name);
            } finally {
                var current = Cursor.Position;
                if (Math.Abs(current.X-point.X) <= 2 && Math.Abs(current.Y-point.Y) <= 2)
                    Cursor.Position = original;
            }
        }

        static void CheckSettingsCaption(EditorWindow frame) {
            var gear = (Button)frame.Controls["CaptionSettings"];
            var original = Cursor.Position;
            Exception failure = null;
            bool inspected = false;
            Point? away = null;
            using (var timer = new System.Windows.Forms.Timer { Interval=350 }) {
                timer.Tick += (sender,e) => {
                    var dialog = Application.OpenForms.OfType<SettingsDialog>().SingleOrDefault();
                    if (dialog == null || !dialog.Visible) return;
                    if (!away.HasValue) {
                        away = dialog.PointToScreen(new Point(20,20));
                        Cursor.Position = away.Value;
                        return;
                    }
                    timer.Stop();
                    try {
                        using (var strip = new Bitmap(frame.ClientSize.Width,gear.Height))
                        using (var graphics = Graphics.FromImage(strip)) {
                            graphics.CopyFromScreen(frame.PointToScreen(Point.Empty),Point.Empty,strip.Size);
                            foreach (string name in new[]{"Title","CaptionSettings","CaptionMinimize","CaptionMaximize","CaptionClose"}) {
                                int x = name == "Title" ? gear.Left-20 : frame.Controls[name].Left+8;
                                var body = strip.GetPixel(x,gear.Height/3);
                                Check(Enumerable.Range(0,gear.Height/3).All(y => {
                                    var top = strip.GetPixel(x,y);
                                    return Math.Abs(top.R-body.R)+Math.Abs(top.G-body.G)+Math.Abs(top.B-body.B)<24;
                                }),
                                    name+" keeps its background to the top edge while settings are open");
                            }
                        }
                        var escape = Message.Create(dialog.Handle,0x100,(IntPtr)Keys.Escape,IntPtr.Zero); // WM_KEYDOWN
                        Check(dialog.PreProcessMessage(ref escape) && dialog.DialogResult == DialogResult.Cancel,
                            "dismiss settings with Escape while the pointer is away from the gear");
                    } catch (Exception ex) { failure = ex; }
                    finally {
                        inspected = true;
                        if (dialog.DialogResult == DialogResult.None) dialog.Close();
                    }
                };
                timer.Start();
                try {
                    ClickButton(gear,() => inspected,"open settings with the mouse and inspect the inactive caption");
                    if (failure != null) throw failure;
                    using (var image = new Bitmap(gear.Width,gear.Height)) {
                        gear.DrawToBitmap(image,gear.ClientRectangle);
                        Check(image.GetPixel(3,gear.Height/2).ToArgb() == gear.BackColor.ToArgb(),
                            "clear the gear highlight when settings close with the pointer away");
                    }
                } finally {
                    if (Cursor.Position == away) Cursor.Position = original;
                }
            }
        }

        static void CaptionGeometryAndButtons(string dir) {
            int normalHeight, maximizedHeight, dpi;
            Rectangle bounds;
            using (var native = new Form { Text="Madobe standard frame test",Size=new Size(1100,800),ShowInTaskbar=false,
                StartPosition=FormStartPosition.CenterScreen }) {
                native.Show();
                Application.DoEvents();
                bounds = native.Bounds;
                dpi = native.DeviceDpi;
                normalHeight = VisibleTitleHeight(native,native);
                native.WindowState = FormWindowState.Maximized;
                Application.DoEvents();
                maximizedHeight = VisibleTitleHeight(native,native);
            }
            var state = Path.Combine(dir,"caption-test.json");
            new SettingsStore(state).SavePreferences(new Preferences(),new Preferences { TitleBackground="#24273A" });
            using (var frame = new EditorWindow(new[]{"--clean"},state) {
                StartPosition=FormStartPosition.Manual,Bounds=bounds,TopMost=true }) {
                var grid = ShowTestWindow(frame,true);
                Check(frame.DeviceDpi == dpi,"measure both frames on the same DPI");
                Console.WriteLine("Frame inset {0}, visible title {1}, button {2}",frame.PointToScreen(Point.Empty).Y-frame.Top,VisibleTitleHeight(frame,grid),frame.Controls["CaptionClose"].Size);
                PumpUntil(() => VisibleTitleHeight(frame,grid) == normalHeight,
                    "match the standard title height ("+normalHeight+" px at "+dpi+" DPI)");
                frame.WindowState = FormWindowState.Maximized;
                PumpUntil(() => VisibleTitleHeight(frame,grid) == maximizedHeight,
                    "match the maximized standard title height ("+maximizedHeight+" px at "+dpi+" DPI)");
                frame.WindowState = FormWindowState.Normal;
                PumpUntil(() => VisibleTitleHeight(frame,grid) == normalHeight,"restore the normal title height");
                foreach (string name in new[]{"CaptionSettings","CaptionMinimize","CaptionMaximize","CaptionClose"}) {
                    var button = frame.Controls[name];
                    Check(VisibleTitleHeight(frame,button) == (dpi+48)/96 && button.Bottom == grid.Top &&
                        button.Width == (46*dpi+48)/96,name+" fills the title bar below the visible border");
                }

                CheckSettingsCaption(frame);
                Check(grid.Focused,"return keyboard focus to the editor after closing settings");
                EditGuiSettings(frame,(Button)frame.Controls["CaptionSettings"],false,dialog => {
                    var windowPage = SelectSettingsTab(dialog,"Window");
                    foreach (string field in new[]{"WindowX","WindowWidth","WindowHeight"}) {
                        string option = field == "WindowX" ? "StartupPosition" : field+"Unit";
                        var items = windowPage.Controls.Find(option,true).Single().ContextMenuStrip.Items;
                        items[field == "WindowHeight" ? 3 : 2].PerformClick();
                        var pair = windowPage.Controls.Find(field,true).Single().Parent;
                        Check(pair.Visible && pair.Controls.Cast<Control>().All(c => pair.ClientRectangle.Contains(c.Bounds)),
                            "fit all "+option+" inputs and the current-value button inside their row at "+dpi+" DPI");
                    }
                    windowPage.Controls.Find("StartupPosition",true).Single().ContextMenuStrip.Items[1].PerformClick();
                    var anchors = windowPage.Controls.Find("AnchorPicker",true).Single();
                    Check(anchors.Visible && anchors.Controls.OfType<RadioButton>().Count() == 9 &&
                        anchors.Controls.Cast<Control>().All(c => anchors.ClientRectangle.Contains(c.Bounds)) &&
                        !windowPage.Controls.Find("WindowX",true).Single().Visible,
                        "fit all nine anchors and offsets in place of the coordinates at "+dpi+" DPI");
                    var center = (RadioButton)anchors.Controls["AnchorCenter"];
                    Check(center.Checked,"select the center anchor by default");
                    center.Focus();
                    foreach (var key in new[]{Keys.Right,Keys.Down}) {
                        var arrow = Message.Create(dialog.ActiveControl.Handle,0x100,(IntPtr)key,IntPtr.Zero);
                        dialog.ActiveControl.PreProcessMessage(ref arrow);
                    }
                    Check(((RadioButton)anchors.Controls["AnchorBottomRight"]).Checked,"navigate the anchor grid with arrow keys");
                    SelectSettingsTab(dialog,"Input");
                    var fields = SettingCheckBox(dialog,"コマンドライン").Parent;
                    var row = fields.Controls.OfType<Button>().Single(b => b.Text == "半角・直接入力のカーソル色");
                    row.Focus();
                    var menu = row.ContextMenuStrip;
                    ClickButton(row,() => menu.Visible,"open the cursor color menu");
                    ClickButton(row,() => !row.Capture,"release the mouse over the same color row",true);
                    Check(!menu.Visible,"keep the menu closed after clicking its row outside the dropdown");
                    ClickButton(row,() => menu.Visible,"reopen the color menu on the next click");
                    menu.Close();
                    var fontsPage = SelectSettingsTab(dialog,"Fonts");
                    var font = (Button)dialog.Controls.Find("FontFamily0",true).Single();
                    font.Focus();
                    ClickButton(font,() => font.ContextMenuStrip.Visible,"open the font menu with the mouse");
                    var list = FontList(font);
                    Check(font.ContextMenuStrip.Renderer.GetType() == menu.Renderer.GetType() && list.Focused,
                        "use the color menu theme and route keyboard input to the font list");
                    var initial = font.Text;
                    int index = list.TopIndex+2;
                    if ((string)list.Items[index] == initial) index++;
                    int position = 10 | ((index-list.TopIndex)*list.ItemHeight+4)<<16;
                    SendMessage(list.Handle,0x200,IntPtr.Zero,(IntPtr)position);
                    Check(list.SelectedIndex == index && font.Text == initial,"hover without applying the highlighted font");
                    list.Update();
                    int repaints = 0;
                    list.DrawItem += (sender,e) => repaints++;
                    for (int dx=1; dx<=10; dx++) SendMessage(list.Handle,0x200,IntPtr.Zero,(IntPtr)(position+dx));
                    list.Update();
                    Check(repaints == 0,"avoid repainting the same font while moving within a menu item");
                    ScrollFontMenu(font,list);
                    ClickButton(font,() => !font.Capture,"toggle the font menu from its selector");
                    Check(!font.ContextMenuStrip.Visible && !list.Scrolling,"closing the font menu also stops wheel movement");
                    font.PerformClick();
                    var target = (string)list.Items[list.TopIndex+(position>>16)/list.ItemHeight];
                    SendMessage(list.Handle,0x201,(IntPtr)1,(IntPtr)position);
                    SendMessage(list.Handle,0x202,IntPtr.Zero,(IntPtr)position);
                    Check(!font.ContextMenuStrip.Visible && font.Text == target,"apply a font on mouse click");
                    var size = (TextBox)dialog.Controls.Find("FontSize0",true).Single();
                    var arrows = size.Parent;
                    size.Focus();
                    Check(arrows.Height == font.Height && size.ForeColor == font.ForeColor && arrows.Controls.Count == 1,
                        "draw both size arrows in the themed field without native button windows");
                    int before = Int32.Parse(size.Text);
                    int paints = 0;
                    arrows.Paint += (sender,e) => paints++;
                    foreach (int direction in new[]{1,-1}) {
                        int y = direction == 1 ? arrows.Height/4 : 3*arrows.Height/4;
                        var point = new IntPtr(arrows.Width-12 | (y<<16));
                        SendMessage(arrows.Handle,0x200,IntPtr.Zero,point);
                        arrows.Update();
                        paints = 0;
                        for (int dx=1; dx<=6; dx++) {
                            SendMessage(arrows.Handle,0x200,IntPtr.Zero,point+dx);
                            arrows.Update();
                        }
                        Check(paints == 0,"avoid repainting while hovering within one size arrow");
                        SendMessage(arrows.Handle,0x201,(IntPtr)1,point);
                        SendMessage(arrows.Handle,0x202,IntPtr.Zero,point);
                        Check(size.Text == (direction == 1 ? before+1 : before).ToString() && !arrows.Capture,
                            "adjust by one point with the "+(direction == 1 ? "up" : "down")+" button");
                    }
                    var original = Cursor.Position;
                    var up = arrows.PointToScreen(new Point(arrows.Width-12,arrows.Height/4));
                    Cursor.Position = up;
                    try {
                        PumpUntil(() => WindowFromPoint(Cursor.Position) == arrows.Handle,"move onto the increment arrow");
                        mouse_event(2,0,0,0,UIntPtr.Zero);
                        try { PumpUntil(() => Int32.Parse(size.Text) >= before+2,"repeat whole-point steps while holding the arrow"); }
                        finally { mouse_event(4,0,0,0,UIntPtr.Zero); }
                        PumpUntil(() => !arrows.Capture,"stop repeating on mouse release");
                    } finally { if (Cursor.Position == up) Cursor.Position = original; }
                    CheckSettingsScrollBar(fontsPage);
                });
                SendMessage(frame.Handle,0x1a,IntPtr.Zero,IntPtr.Zero); // WM_SETTINGCHANGE
                frame.Refresh();
                Check(VisibleTitleHeight(frame,grid) == normalHeight,"redraw the caption after refreshing system fonts");
                var minimize = (Button)frame.Controls.Find("CaptionMinimize",false).Single();
                var close = (Button)frame.Controls.Find("CaptionClose",false).Single();
                Check(SendMessage(frame.Handle,0x84,IntPtr.Zero,ScreenPosition(frame,frame.Width/3,1)).ToInt32() == 12,
                    "keep the top edge resizable above the title");
                ClickButton(minimize,() => frame.WindowState == FormWindowState.Minimized,"minimize near the top of the button",true);
                frame.WindowState = FormWindowState.Normal;
                frame.Activate();
                PumpUntil(() => grid.Focused && frame.ActiveControl == grid,"restore keyboard input to the editor after minimizing");
                Eval(grid.Engine,"vim.api.nvim_set_current_line('unsaved')");
                ClickButton(close,() => frame.Text.StartsWith("終了の確認"),"ask before closing with unsaved edits on mouse click");
                PumpUntil(() => (string)((Dictionary<string,object>)Rpc(grid.Engine,"nvim_get_mode"))["mode"] == "r?",
                    "display the Neovim confirmation prompt");
                grid.Engine.Input("<Esc>");
                PumpUntil(() => !frame.IsDisposed && !frame.Text.StartsWith("終了の確認"),"keep the editor open after Escape");
                Check((string)Eval(grid.Engine,"return vim.api.nvim_get_current_line()") == "unsaved","keep the unsaved edits");
                Eval(grid.Engine,"vim.bo.modified=false");
                bool flashed = false;
                frame.TextChanged += (s,e) => flashed |= frame.Text.StartsWith("終了の確認");
                ClickButton(close,() => frame.IsDisposed,"close near the top of the button when no changes need saving",true);
                Check(!flashed,"never flash the confirmation title after clearing edits");
            }
        }

        static void EditGuiSettings(EditorWindow frame,Button gear,bool fromMenu,Action<SettingsDialog> edit) {
            Exception failure = null;
            bool ran = false;
            using (var timer = new System.Windows.Forms.Timer { Interval=20 }) {
                timer.Tick += (sender,e) => {
                    var dialog = Application.OpenForms.OfType<SettingsDialog>().SingleOrDefault();
                    if (dialog == null || !dialog.Visible) return;
                    timer.Stop();
                    try {
                        var area = Screen.FromControl(frame).WorkingArea;
                        Check(area.Contains(dialog.Bounds) &&
                            (Math.Abs(dialog.Left+dialog.Right-frame.Left-frame.Right) <= 1 ||
                                dialog.Left == area.Left || dialog.Right == area.Right) &&
                            (Math.Abs(dialog.Top+dialog.Bottom-frame.Top-frame.Bottom) <= 1 ||
                                dialog.Top == area.Top || dialog.Bottom == area.Bottom),
                            "center settings over Madobe within the working area");
                        edit(dialog);
                        ran = true;
                    }
                    catch (Exception ex) { failure = ex; }
                    finally {
                        if (dialog.PendingSave == null && dialog.DialogResult == DialogResult.None) dialog.Close();
                    }
                };
                timer.Start();
                if (fromMenu) {
                    SendMessage(frame.Handle,0x112,new IntPtr(0x1a00),IntPtr.Zero);
                    PumpUntil(() => ran || failure != null,"open settings from the Windows system menu");
                } else gear.PerformClick();
            }
            if (failure != null) throw failure;
            Check(ran,"open and interact with Madobe settings");
        }

        static Panel SelectSettingsTab(SettingsDialog dialog,string name) {
            var before = dialog.Bounds;
            var tab = (RadioButton)dialog.Controls.Find(name+"Tab",true).Single();
            tab.PerformClick();
            var page = (Panel)dialog.Controls[name+"Page"];
            Check(tab.Checked && page.Visible && dialog.Bounds == before &&
                dialog.Controls.OfType<Panel>().Count(p => p.Visible && p.AccessibleRole == AccessibleRole.PropertyPage) == 1,
                "show only the "+name+" page without resizing the dialog");
            return page;
        }

        static CheckBox SettingCheckBox(SettingsDialog dialog,string label) {
            var fields = dialog.Controls.OfType<Panel>().Single(panel => panel.Visible &&
                panel.AccessibleRole == AccessibleRole.PropertyPage).Controls.OfType<TableLayoutPanel>().Single();
            return fields.Controls.OfType<CheckBox>().Single(control => control.AccessibleName.StartsWith(label,StringComparison.Ordinal));
        }

        static UpdateRelease ParseUpdate(string json,string current) {
            using (var input = new MemoryStream(Encoding.UTF8.GetBytes(json)))
                return UpdateRelease.Parse(input,new Version(current));
        }

        static void Updates(string dir) {
            const string hash = "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad";
            const string json = "{\"tag_name\":\"v2.10.0\",\"draft\":false,\"prerelease\":false,\"assets\":["+
                "{\"name\":\"Madobe-2.10.0-Setup-x64.exe\",\"state\":\"uploaded\",\"size\":3,\"digest\":\"sha256:"+hash+"\"}]}";
            Check(UpdateRelease.Current == new Version(2,9,9),"read the release version from the running executable");
            var release = ParseUpdate(json,UpdateRelease.Current.ToString());
            Check(release.Version == new Version(2,10,0) && ParseUpdate(json,"2.10.0") == null && ParseUpdate(json,"3.0.0") == null,
                "offer only newer releases using numeric version comparison");
            foreach (string invalid in new[]{json.Replace("false","true"),json.Replace("v2.10.0","v2.10.0-beta"),
                json.Replace("Setup-x64","Setup-arm64"),json.Replace(hash,""),json.Replace("uploaded","open")}) {
                try { ParseUpdate(invalid,"2.9.9"); throw new Exception("accepted an invalid release"); }
                catch (InvalidDataException) { }
            }
            string cache = Path.Combine(dir,"updates");
            var bytes = Encoding.ASCII.GetBytes("abc");
            foreach (string invalid in new[]{"ab","abd"}) {
                try { release.Stage(Encoding.ASCII.GetBytes(invalid),cache); throw new Exception("accepted corrupt update"); }
                catch (InvalidDataException) { }
            }
            Check(!Directory.GetFiles(cache).Any(),"reject invalid release metadata, size or SHA-256 without leaving an installer");
            using (var frame = new EditorWindow(new[]{"--clean"},Path.Combine(dir,"update-state.json"))) {
                var n = ShowTestWindow(frame).Engine;
                Eval(n,"vim.api.nvim_set_current_line('unsaved')");
                frame.CloseForUpdate(release.Stage(bytes,cache));
                PumpUntil(() => (string)((Dictionary<string,object>)Rpc(n,"nvim_get_mode"))["mode"] == "r?",
                    "let Neovim prompt before updating with unsaved changes");
                n.Input("<Esc>");
                PumpUntil(() => frame.PendingUpdate == null,"cancel the update when the user cancels closing");
                Check(!Directory.GetFiles(cache).Any() && (bool)Eval(n,"return vim.bo.modified"),
                    "remove the staged installer and preserve unsaved edits");
                Eval(n,"vim.bo.modified=false");
                using (var installer = release.Stage(bytes,cache)) {
                    try { File.Delete(Directory.GetFiles(cache).Single()); throw new Exception("verified file was not locked"); }
                    catch (IOException) { }
                    frame.CloseForUpdate(installer);
                    PumpUntil(() => frame.IsDisposed,"finish closing before handing off the update");
                    Check(frame.PendingUpdate == installer,"keep the verified installer for launch on normal exit");
                }
            }
        }

        static void SettingsPersistence(string dir) {
            string path = Path.Combine(dir,"preferences.json");
            var store = new SettingsStore(path);
            var defaults = new Preferences();
            var edited = defaults.Copy();
            // Exercise every persisted field independently, including future additions.
            var fields = typeof(Preferences).GetFields(System.Reflection.BindingFlags.Instance |
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
            foreach (var field in fields) {
                if (field.FieldType == typeof(bool)) field.SetValue(edited,!(bool)field.GetValue(defaults));
                else if (field.FieldType == typeof(string)) field.SetValue(edited,"#123456");
                else if (field.FieldType.IsEnum) field.SetValue(edited,Enum.ToObject(field.FieldType,1));
                else if (field.FieldType == typeof(Point?) || field.FieldType == typeof(Point)) field.SetValue(edited,new Point(-200,30));
                else if (field.FieldType == typeof(WindowDimension)) field.SetValue(edited,new WindowDimension(SizeUnit.Cells,60));
                else throw new Exception("Add a test value for "+field.Name);
                store.SavePreferences(defaults,edited);
                var saved = store.Load().Preferences;
                Check(Object.Equals(field.GetValue(saved),field.GetValue(edited)),"persist "+field.Name);
                edited = defaults.Copy();
            }
            var merged = store.Load().Preferences;
            Check(fields.All(f => !Object.Equals(f.GetValue(merged),f.GetValue(defaults))),
                "keep unrelated changes while merging stale preference snapshots");
            store.SavePreferences(merged,defaults);
            var restored = store.Load().Preferences;
            Check(fields.All(f => Object.Equals(f.GetValue(restored),f.GetValue(defaults))),
                "restore every preference to its default value");

            using (var form = new Form())
            using (var mutex = store.OpenMutex()) {
                var placement = WindowPlacement.Capture(form,false);
                mutex.WaitOne();
                try {
                    var attempt = System.Threading.Tasks.Task.Run(() => {
                        var elapsed = Stopwatch.StartNew();
                        store.SaveWindow(placement);
                        return elapsed.ElapsedMilliseconds;
                    });
                    Check(attempt.Result < 1000 && !store.Load().Window.HasValue,
                        "skip automatic placement save promptly when another writer owns the settings lock");
                } finally { mutex.ReleaseMutex(); }

                store.SaveWindow(placement);
                File.SetLastWriteTimeUtc(path,DateTime.UtcNow.AddDays(-1));
                var unchanged = File.GetLastWriteTimeUtc(path);
                store.SaveWindow(placement);
                Check(File.GetLastWriteTimeUtc(path) == unchanged,
                    "avoid rewriting settings for an unchanged placement");

                // A second window can save different bounds and preferences before this one closes.
                var other = new SettingsStore(path);
                form.Left += 15;
                var moved = WindowPlacement.Capture(form,false);
                other.SaveWindow(moved);
                other.SavePreferences(defaults,new Preferences { VerticalScrollbar=true });
                Check(store.Load().Window.Value.SameAs(moved),"save changed window coordinates");
                store.SaveWindow(placement);
                var latest = store.Load();
                Check(latest.Window.Value.SameAs(placement) && latest.Preferences.VerticalScrollbar,
                    "restore the last closing window's placement while retaining another window's preferences");
            }

            CheckDamagedSettings(path,"{\"preferences\":{\"ligatures\":false},\"window\":{\"width\":");
            CheckDamagedSettings(path,"null");
            CheckDamagedSettings(path,"[]");
        }

        static void CheckDamagedSettings(string path,string damaged) {
            var store = new SettingsStore(path);
            File.WriteAllText(path,damaged);
            Check(store.Load().Preferences.Ligatures,"start with defaults if settings are unreadable");
            using (var form = new Form()) store.SaveWindow(WindowPlacement.Capture(form,false));
            Check(File.ReadAllText(path) == damaged,"preserve damaged settings during automatic placement save");
            bool rejected = false;
            try { store.SavePreferences(new Preferences(),new Preferences { VerticalScrollbar=true }); }
            catch (IOException) { rejected = true; }
            Check(rejected && File.ReadAllText(path) == damaged,"report damaged settings without overwriting on explicit save");
        }

        static SettingsDialog.FontListBox FontList(Button picker) {
            return (SettingsDialog.FontListBox)((ToolStripControlHost)picker.ContextMenuStrip.Items[0]).Control;
        }

        static Bitmap ScrollBarPixels(Control control) {
            control.Update();
            DwmFlush();
            var strip = new Bitmap(control.Width-control.ClientSize.Width,control.Height);
            using (var g = Graphics.FromImage(strip))
                g.CopyFromScreen(control.PointToScreen(new Point(control.ClientSize.Width,0)),Point.Empty,strip.Size);
            return strip;
        }

        static void CheckSettingsScrollBar(Panel viewport) {
            // Exercise the scrollbar even on screens tall enough to fit every setting.
            viewport.AutoScrollMinSize = new Size(0,viewport.Height*2);
            viewport.AutoScrollPosition = Point.Empty;
            using (var top = ScrollBarPixels(viewport)) {
                viewport.AutoScrollPosition = new Point(0,viewport.Height);
                using (var bottom = ScrollBarPixels(viewport)) {
                    Check(!SamePixels(top,bottom,new Rectangle(Point.Empty,top.Size)),
                        "move the visible settings scrollbar with the settings panel");
                    if (!SystemInformation.HighContrast)
                        Check(EditorWindow.IsDark(top.GetPixel(top.Width/2,top.Height*3/4)) == EditorWindow.IsDark(viewport.BackColor),
                            "match the settings scrollbar track to the dialog theme");
                }
            }
        }

        static void ScrollFontMenu(Button picker,SettingsDialog.FontListBox list) {
            int height = list.ItemHeight, page = list.ClientSize.Height/height;
            int lines = SystemInformation.MouseWheelScrollLines;
            if (lines == 0 || list.Items.Count <= page) return;
            int step = (lines < 0 ? page : Math.Min(page,lines))*height;
            int limit = (list.Items.Count-page)*height;
            var original = Cursor.Position;
            var at = new Point(list.ClientSize.Width/2,height*3+height/2);
            var screen = list.PointToScreen(at);
            string initial = picker.Text;
            Action<int> wheel = delta => SendMessage(list.Handle,0x20a,new IntPtr(delta<<16),ScreenPosition(list,at.X,at.Y));
            try {
                Cursor.Position = screen;
                list.TopIndex = 0;
                list.Update();
                var positions = new List<int>();
                var thumbPositions = new List<int>();
                DrawItemEventHandler sample = (sender,e) => {
                    if (e.Bounds.Y <= 0) {
                        positions.Add(e.Index*height-e.Bounds.Y);
                        thumbPositions.Add(GetScrollPos(list.Handle,1));
                    }
                };
                list.DrawItem += sample;
                for (int i=0; i<8; i++) wheel(-120);
                PumpUntil(() => !list.Scrolling,"finish a burst of wheel input in the font list");
                list.Update();
                list.DrawItem -= sample;
                Check(thumbPositions.SequenceEqual(positions.Select(p => p/height)),
                    "keep the native scrollbar position in sync with the first visible font");
                Check(list.ScrollPosition == Math.Min(limit,step*8) && picker.Text == initial,
                    "combine wheel ticks without changing the applied font");
                if (SystemInformation.IsComboBoxAnimationEnabled)
                    Check(positions.Any(pos => pos%height != 0) && positions.SequenceEqual(positions.OrderBy(pos => pos)),
                        "draw intermediate pixel positions without jumping back between frames");
                wheel(-120);
                int turn = list.ScrollPosition;
                wheel(120);
                PumpUntil(() => !list.Scrolling,"stop after reversing the font wheel");
                Check(list.ScrollPosition == Math.Max(0,turn-step),"reverse immediately from the displayed position");
                wheel(-30000);
                PumpUntil(() => !list.Scrolling && list.ScrollPosition == limit,"clamp font scrolling at the last page");
                // The native position can be correct even while the visible thumb is stale.
                using (var end = ScrollBarPixels(list)) {
                    if (!SystemInformation.HighContrast)
                        Check(EditorWindow.IsDark(end.GetPixel(end.Width/4,end.Height/2)) == EditorWindow.IsDark(list.BackColor),
                            "match the native scrollbar track to the font menu's light or dark theme");
                    wheel(30000);
                    PumpUntil(() => !list.Scrolling && list.ScrollPosition == 0,"clamp font scrolling at the first page");
                    using (var start = ScrollBarPixels(list)) {
                        int half = start.Height/2;
                        Check(!SamePixels(start,end,new Rectangle(0,0,start.Width,half)) &&
                            !SamePixels(start,end,new Rectangle(0,half,start.Width,half)),
                            "repaint the visible font scrollbar thumb at both ends of the track");
                    }
                }
                int middle = (list.Items.Count-page)/2;
                wheel(-120);
                SendMessage(list.Handle,0x115,new IntPtr((middle<<16)|5),IntPtr.Zero); // WM_VSCROLL, SB_THUMBTRACK
                Check(!list.Scrolling && list.TopIndex == middle,"let dragging the thumb take over wheel scrolling");
                SendMessage(list.Handle,0x115,new IntPtr(4),IntPtr.Zero); // SB_THUMBPOSITION
                SendMessage(list.Handle,0x115,new IntPtr(8),IntPtr.Zero); // SB_ENDSCROLL
                wheel(-30);
                PumpUntil(() => !list.Scrolling,"finish a high-resolution wheel movement");
                Check(list.ScrollPosition == Math.Min(limit,(int)Math.Round(step/4.0)),"honor fractional wheel ticks in pixels");
                bool aligned = true;
                DrawItemEventHandler verifyPosition = (sender,e) => {
                    aligned &= e.Bounds.Top == e.Index*height-list.ScrollPosition;
                };
                list.DrawItem += verifyPosition;
                SendMessage(list.Handle,0x200,IntPtr.Zero,(IntPtr)(10 | (height*5+height/2)<<16));
                list.Update();
                list.DrawItem -= verifyPosition;
                Check(aligned,"align hover repaints with the pixel offset of the list");
                int y = 2*height-1;
                string expected = (string)list.Items[(list.ScrollPosition+y)/height];
                var point = new IntPtr(10 | (y<<16));
                SendMessage(list.Handle,0x201,(IntPtr)1,point);
                SendMessage(list.Handle,0x202,IntPtr.Zero,point);
                Check(!picker.ContextMenuStrip.Visible && picker.Text == expected,"click the visible font between whole-row positions");
                picker.PerformClick();
                wheel(-120);
            } finally { if (Cursor.Position == screen) Cursor.Position = original; }
        }

        static void PickFont(SettingsDialog dialog,string button,string name) {
            var picker = (Button)dialog.Controls.Find(button,true).Single();
            picker.PerformClick();
            var list = FontList(picker);
            Check(picker.ContextMenuStrip.Visible && list.Height >= list.ItemHeight*10 &&
                list.SelectedIndex == list.Items.IndexOf(picker.Text),"open the scrollable font list on the current choice");
            list.SelectedItem = name;
            var enter = Message.Create(list.Handle,0x100,(IntPtr)Keys.Enter,IntPtr.Zero);
            if (!list.PreProcessMessage(ref enter)) SendMessage(list.Handle,enter.Msg,enter.WParam,enter.LParam);
            Check(!picker.ContextMenuStrip.Visible && dialog.PendingSave == null,"confirm "+name+" without saving the dialog");
        }

        static void FontSettings(string dir) {
            string state = Path.Combine(dir,"font-settings.json"), config = Path.Combine(dir,"font-settings.lua");
            const string initial = "Consolas,Courier_New:h13.5";
            string script = "vim.o.guifont='"+initial+"'\n";
            File.WriteAllText(config,script);
            var store = new SettingsStore(state);
            Size saved = Size.Empty;
            using (var frame = new EditorWindow(new[]{"-u",config},state)) {
                var grid = ShowTestWindow(frame);
                var gear = (Button)frame.Controls["CaptionSettings"];
                Size original = grid.CellSize;
                EditGuiSettings(frame,gear,false,dialog => {
                    SelectSettingsTab(dialog,"Fonts");
                    foreach (string field in new[]{"FontFamily0","FontSize0","AddFont"})
                        SendMessage(dialog.Controls.Find(field,true).Single().Handle,0x20a,new IntPtr(-120<<16),IntPtr.Zero);
                    Check(!dialog.Controls.Find("ResetFonts",true).Single().Enabled &&
                        dialog.Controls.Find("FontFamily1",true).Single().Text == "Courier New" &&
                        dialog.Controls.Find("FontSize0",true).Single().Text == "14",
                        "show the rounded shared size without overriding Neovim when scrolling");
                    ((Button)dialog.AcceptButton).PerformClick();
                });
                Check(store.Load().Preferences.GuiFont == null,"do not pin an unedited Neovim font on save");
                EditGuiSettings(frame,gear,false,dialog => {
                    SelectSettingsTab(dialog,"Fonts");
                    var size = (TextBox)dialog.Controls.Find("FontSize0",true).Single();
                    size.Focus();
                    size.Text = "16.5";
                    Check(size.Text == "14" && grid.CellSize == original,"reject pasted decimal font sizes without previewing them");
                    SendMessage(size.Handle,0x100,(IntPtr)Keys.Up,IntPtr.Zero);
                    Check(size.Text == "15","increase the size by one point with the keyboard");
                    SendMessage(size.Handle,0x100,(IntPtr)Keys.Down,IntPtr.Zero);
                    Check(size.Text == "14","decrease the size by one point with the keyboard");
                    size.Text = "24";
                    Check(grid.CellSize.Height > original.Height && store.Load().Preferences.GuiFont == null,
                        "preview a typed point size before leaving the field or saving");
                    ((Button)dialog.Controls.Find("FontDown0",true).Single()).PerformClick();
                    Check(dialog.Controls.Find("FontFamily0",true).Single().Text == "Courier New" &&
                        dialog.Controls.Find("FontSize1",true).Single().Text == "24",
                        "move a font with its own point size");
                    Check((string)Eval(grid.Engine,"return vim.o.guifont") == initial,"leave guifont untouched during preview");
                    ((Button)dialog.CancelButton).PerformClick();
                });
                Check(grid.CellSize == original && store.Load().Preferences.GuiFont == null,"cancel the font preview");
                EditGuiSettings(frame,gear,false,dialog => {
                    SelectSettingsTab(dialog,"Fonts");
                    ((Button)dialog.Controls.Find("RemoveFont1",true).Single()).PerformClick();
                    PickFont(dialog,"FontFamily0","Courier New");
                    PickFont(dialog,"AddFont","Consolas");
                    dialog.Controls.Find("FontSize1",true).Single().Text = "21";
                    ((Button)dialog.Controls.Find("FontUp1",true).Single()).PerformClick();
                    saved = grid.CellSize;
                    Check(saved.Height > original.Height && dialog.Controls.Find("FontFamily0",true).Single().Text == "Consolas",
                        "preview an added fallback as the primary font");
                    ((Button)dialog.AcceptButton).PerformClick();
                });
                Check(store.Load().Preferences.GuiFont == "Consolas:h21,Courier New:h14" && grid.CellSize == saved &&
                    (string)Eval(grid.Engine,"return vim.o.guifont") == initial,"persist the font list only in Madobe");
                grid.Engine.Notify("nvim_command","qa!");
                PumpUntil(() => frame.IsDisposed,"close the font preview window");
            }
            using (var frame = new EditorWindow(new[]{"-u",config},state)) {
                var grid = ShowTestWindow(frame);
                var gear = (Button)frame.Controls["CaptionSettings"];
                Check(grid.CellSize == saved && grid.NvimFont == initial,"prefer the saved font over init.lua on startup");
                EditGuiSettings(frame,gear,false,dialog => {
                    SelectSettingsTab(dialog,"Fonts");
                    Eval(grid.Engine,"vim.o.guifont='Consolas:h10'");
                    PumpUntil(() => grid.NvimFont == "Consolas:h10","track Neovim changes beneath the override");
                    Check(grid.CellSize == saved,"keep the override across Neovim font changes");
                    ((Button)dialog.Controls.Find("ResetFonts",true).Single()).PerformClick();
                    Check(grid.CellSize.Height < saved.Height && dialog.Controls.Find("FontSize0",true).Single().Text == "10",
                        "preview the latest Neovim font when resetting");
                    Eval(grid.Engine,"vim.o.guifont='Consolas:h14'");
                    PumpUntil(() => dialog.Controls.Find("FontSize0",true).Single().Text == "14",
                        "refresh the inherited size while settings are open");
                    dialog.Close();
                });
                Check(grid.CellSize == saved,"restore the saved font when closing without saving a reset");
                EditGuiSettings(frame,gear,false,dialog => {
                    SelectSettingsTab(dialog,"Fonts");
                    ((Button)dialog.Controls.Find("ResetFonts",true).Single()).PerformClick();
                    ((Button)dialog.AcceptButton).PerformClick();
                });
                Check(!File.ReadAllText(state).Contains("guifont") && File.ReadAllText(config) == script,
                    "remove the saved override and preserve the Neovim configuration");
                Eval(grid.Engine,"vim.o.guifont='Consolas:h30'");
                PumpUntil(() => grid.CellSize.Height > saved.Height,"follow Neovim again after saving the reset");
                grid.Engine.Notify("nvim_command","qa!");
                PumpUntil(() => frame.IsDisposed,"close the font reset window");
            }
        }

        static void ChangeGuiSettings(string dir) {
            string state = Path.Combine(dir,"gui-settings.json");
            var store = new SettingsStore(state);
            File.WriteAllText(state,"{\"preferences\":{}}");
            var defaults = store.Load().Preferences;
            Check(defaults.Ligatures && defaults.CommandLineIme && !defaults.VerticalScrollbar,"read defaults for missing settings");
            using (var frame = new EditorWindow(new[]{"--clean"},state)) {
                var grid = ShowTestWindow(frame);
                var gear = (Button)frame.Controls.Find("CaptionSettings",false).Single();
                Check(gear.Visible && gear.Bottom == grid.Top && gear.Width > 0,"place the settings button in the title bar");
                Check(GetMenuItemID(GetSystemMenu(frame.Handle,false),0) == 0x1a00,"offer settings in the Windows system menu");
                Check(SendMessage(frame.Handle,0x84,IntPtr.Zero,ScreenPosition(gear,gear.Width/2,gear.Height/2)).ToInt32() == 1 &&
                    SendMessage(frame.Handle,0x84,IntPtr.Zero,ScreenPosition(frame,gear.Left/2,gear.Height/2)).ToInt32() == 2,
                    "keep the settings button clickable and the rest of the title bar draggable");
                var maximize = (Button)frame.Controls.Find("CaptionMaximize",false).Single();
                foreach (var expected in new[]{FormWindowState.Maximized,FormWindowState.Normal}) {
                    var screen = ScreenPosition(maximize,maximize.Width/2,maximize.Height/2);
                    Check(SendMessage(frame.Handle,0x84,IntPtr.Zero,screen).ToInt32() == 9,
                        "expose the maximize button as a native maximize hit target");
                    SendMessage(frame.Handle,0xa1,new IntPtr(9),screen);
                    var location = new IntPtr((maximize.Top+maximize.Height/2 << 16) | (maximize.Left+maximize.Width/2));
                    SendMessage(frame.Handle,0x202,IntPtr.Zero,location);
                    Check(frame.WindowState == expected,"click the caption button and switch to "+expected);
                }
                var n = grid.Engine;
                int channel = Convert.ToInt32(((object[])Rpc(n,"nvim_get_api_info"))[0]);
                string observer = "return vim.fn.exists('#MadobeVerticalScrollbar"+channel+"') == 1";
                Eval(n,"vim.api.nvim_buf_set_lines(0,0,-1,false,vim.fn['repeat']({'line'},300))");
                Eval(n,"vim.cmd('normal! gg')");
                int win = Convert.ToInt32(Eval(n,"return vim.api.nvim_get_current_win()"));
                EditGuiSettings(frame,gear,false,dialog => {
                    var update = (Button)dialog.Controls.Find("CheckForUpdates",true).Single();
                    var defaultApps = (Button)dialog.Controls.Find("DefaultApps",true).Single();
                    Check(defaultApps.Visible && defaultApps.Enabled && defaultApps.AccessibleName.Contains("既定のアプリ") &&
                        defaultApps.DialogResult == DialogResult.None,"offer Windows default apps from General without closing settings");
                    Check(update.Enabled && update.AccessibleName.Contains("更新を確認") && update.Text.Contains(UpdateRelease.Current.ToString()),
                        "show the running version and update action in settings");
                    SettingCheckBox(dialog,"縦スクロールバー").Checked = true;
                    PumpUntil(() => BarFor(grid,win) != null && (bool)Eval(n,observer),"preview the scrollbar without restarting");
                    SelectSettingsTab(dialog,"Input");
                    SettingCheckBox(dialog,"コマンドライン").Checked = false;
                    Check(store.Load().Preferences.CommandLineIme,"wait for Save before committing IME preferences");
                    ((Button)dialog.CancelButton).PerformClick();
                });
                PumpUntil(() => grid.Scrollbars == null && !(bool)Eval(n,observer),"cancel and remove the preview observer");
                Check(!store.Load().Preferences.VerticalScrollbar && store.Load().Preferences.CommandLineIme,"leave saved preferences intact on cancel");
                EditGuiSettings(frame,gear,true,dialog => {
                    SettingCheckBox(dialog,"縦スクロールバー").Checked = true;
                    SelectSettingsTab(dialog,"Input");
                    SettingCheckBox(dialog,"挿入・置換モード").Checked = true;
                    SettingCheckBox(dialog,"コマンドライン").Checked = false;
                    using (var mutex = store.OpenMutex()) {
                        mutex.WaitOne();
                        try {
                            ((Button)dialog.AcceptButton).PerformClick();
                            bool responded = false;
                            dialog.BeginInvoke((Action)(() => responded = true));
                            PumpUntil(() => responded,"process UI messages while waiting for the settings lock");
                            Check(!dialog.Enabled && !dialog.PendingSave.IsCompleted && !store.Load().Preferences.VerticalScrollbar,
                                "prevent duplicate saves and cancellation while the write is pending");
                        } finally { mutex.ReleaseMutex(); }
                    }
                });
                PumpUntil(() => BarFor(grid,win) != null && (bool)Eval(n,observer),"keep the saved scrollbar enabled after closing the dialog");
                var saved = store.Load().Preferences;
                Check(saved.VerticalScrollbar && saved.RestoreInsertIme && !saved.CommandLineIme && grid.RestoreImeInInsert,
                    "save and apply the IME preferences");

                var colorChange = saved.Copy();
                colorChange.TitleBackground = "#123456";
                colorChange.RestoreInsertIme = false;
                var previousCaption = frame.AppliedCaptionColor;
                store.SavePreferences(saved,colorChange);
                EditGuiSettings(frame,gear,false,dialog => {
                    Check(grid.RestoreImeInInsert,"keep the current IME policy while previewing another window's settings");
                    SettingCheckBox(dialog,"縦スクロールバー").Checked = false;
                    ((Button)dialog.CancelButton).PerformClick();
                });
                Check(frame.AppliedCaptionColor == previousCaption && grid.Scrollbars != null && grid.RestoreImeInInsert,
                    "restore this window's appearance and IME settings on cancel after an external save");
                Check(!store.Load().Preferences.RestoreInsertIme,"preserve the other window's IME settings on cancel");
                EditGuiSettings(frame,gear,false,dialog => {
                    var fields = SettingCheckBox(dialog,"縦スクロールバー").Parent;
                    var title = fields.Controls.OfType<Button>().Single(b => b.Text == "タイトルバーの背景色");
                    Check(title.AccessibleName.Contains("#123456"),"show the saved title color in the settings row");
                    title.PerformClick();
                    var menu = title.ContextMenuStrip;
                    Check(menu.Visible && ((ToolStripMenuItem)menu.Items[1]).Checked,"mark the active custom color in the menu");
                    menu.Items[0].PerformClick();
                    menu.Close();
                    Check(frame.AppliedCaptionColor == ColorTranslator.ToWin32(grid.BackColor) &&
                        ((ToolStripMenuItem)menu.Items[0]).Checked,"preview the automatic title color from the settings menu");
                    ((Button)dialog.CancelButton).PerformClick();
                });
                Check(store.Load().Preferences.TitleBackground == "#123456","keep the custom color after cancelling the preview");
                n.Notify("nvim_command","qa!");
                PumpUntil(() => frame.IsDisposed,"save window placement after the settings test");
                var merged = store.Load();
                Check(merged.Window.HasValue && merged.Preferences.VerticalScrollbar && merged.Preferences.TitleBackground == "#123456",
                    "merge edits to different settings and keep them when a stale window closes");
            }
            using (var frame = new EditorWindow(new[]{"--clean"},state)) {
                var grid = ShowTestWindow(frame);
                ExpectCaption(frame,0x123456,"restore saved appearance on the next launch");
                Check(grid.Scrollbars != null && !grid.RestoreImeInInsert,"restore scrollbar and IME settings on the next launch");
                using (var exited = new ManualResetEventSlim()) {
                    grid.Engine.Stopped += reason => exited.Set();
                    EditGuiSettings(frame,(Button)frame.Controls["CaptionSettings"],false,dialog => {
                        var fonts = SelectSettingsTab(dialog,"Fonts");
                        ((CheckBox)fonts.Controls.Find("Ligatures",true).Single()).Checked = false;
                        using (var mutex = store.OpenMutex()) {
                            mutex.WaitOne();
                            try {
                                ((Button)dialog.AcceptButton).PerformClick();
                                grid.Engine.Notify("nvim_command","qa!");
                                PumpUntil(() => exited.IsSet,"handle Neovim exit during a pending settings write");
                                Application.DoEvents();
                                Check(!frame.IsDisposed && dialog.Visible,"defer closing until the explicit save finishes");
                            } finally { mutex.ReleaseMutex(); }
                        }
                    });
                    PumpUntil(() => frame.IsDisposed,"close the restored settings test window");
                    Check(!store.Load().Preferences.Ligatures,"finish the pending preference write before shutdown");
                }
            }
        }

        static Bitmap FontSnapshot(EditorGrid grid,string lua,bool? ligatures = null) {
            if (ligatures.HasValue) grid.SetLigatures(ligatures.Value);
            Eval(grid.Engine,lua+"\nvim.api.nvim__redraw({valid=false, cursor=true, flush=true})");
            Application.DoEvents();
            return Snapshot(grid);
        }

        static void CachedRowScrolling() {
            using (var grid = new EditorGrid())
            using (var reference = new EditorGrid()) {
                foreach (var view in new[]{grid,reference}) {
                    view.Size = new Size(160,90);
                    view.CreateControl();
                    view.Redraw(new object[]{new object[]{"grid_resize",new object[]{1,5,3}}});
                }
                Action<EditorGrid,int,string> line = (view,row,text) => {
                    var cells = Array.ConvertAll(text.ToCharArray(),c => new object[]{c.ToString(),0});
                    view.Redraw(new object[]{new object[]{"grid_line",new object[]{1,row,0,cells}}});
                };
                Action<string,string,string,string> expect = (a,b,c,message) => {
                    line(reference,0,a); line(reference,1,b); line(reference,2,c);
                    using (var expected = Snapshot(reference))
                    using (var painted = Snapshot(grid))
                        Check(SamePixels(expected,painted,grid.ClientRectangle),message);
                };
                line(grid,0,"a=>bc"); line(grid,1,"d!=ef"); line(grid,2,"12+34");
                expect("a=>bc","d!=ef","12+34","paint the initial ASCII rows");
                grid.Redraw(new object[]{new object[]{"grid_scroll",new object[]{1,0,3,0,5,1,0}}});
                expect("d!=ef","12+34","     ","scroll cached rows up and clear the exposed row");
                grid.Redraw(new object[]{new object[]{"grid_scroll",new object[]{1,0,3,0,5,-1,0}}});
                expect("     ","d!=ef","12+34","scroll cached rows down");
                grid.Redraw(new object[]{new object[]{"grid_scroll",new object[]{1,1,3,1,4,0,1}}});
                expect("     ","d=e f","1+3 4","rebuild ASCII spans after a partial horizontal scroll");
                grid.Redraw(new object[]{new object[]{"grid_scroll",new object[]{1,0,3,1,4,1,0}}});
                expect(" =e  ","d+3 f","1   4","keep columns outside a vertical scroll region");
                grid.Redraw(new object[]{new object[]{"grid_clear",new object[]{1}}});
                expect("     ","     ","     ","clear cached ASCII text");
            }
        }

        static void GridEvent(EditorGrid grid,string name,params object[] args) {
            grid.Redraw(new object[]{new object[]{name,args}});
        }
        static void RetainedScrolling(Nvim n) {
            using (var form = new Form { ShowInTaskbar=false, Opacity=0 })
            using (var grid = new EditorGrid { Engine=n }) {
                form.Controls.Add(grid);
                form.Show();
                SetFocus(grid.Handle);
                const int width=30, height=16;
                grid.Size = form.ClientSize = new Size(width*grid.CellSize.Width+2,height*grid.CellSize.Height);
                GridEvent(grid,"grid_resize",1,width,height);
                GridEvent(grid,"mode_change","insert",0);
                GridEvent(grid,"grid_cursor_goto",1,4,2);
                Action<int,int> line = (r,id) => {
                    string s = (id.ToString("D3")+" => left   |  right "+id.ToString("D2")).PadRight(width);
                    GridEvent(grid,"grid_line",1,r,0,Array.ConvertAll(s.ToCharArray(),c=>new object[]{c.ToString(),0}));
                    GridEvent(grid,"grid_line",1,r,25,new object[]{new object[]{"語",0},new object[]{""}});
                };
                for (int r=0; r<height; r++) line(r,r);
                GridEvent(grid,"flush");
                grid.Refresh();
                Action<int,int,int,int,int,string> scroll = (top,bottom,left,right,dy,name) => {
                    GridEvent(grid,"grid_scroll",1,top,bottom,left,right,dy,0);
                    GridEvent(grid,"flush");
                    grid.CheckFrame(name);
                };
                scroll(0,height,0,width,3,"move the retained rows up without copying the old cursor");
                scroll(0,height,0,width,-2,"move overlapping rows down with Japanese text");
                for (int r=0; r<height; r++) line(r,r);
                GridEvent(grid,"flush");
                grid.Update();
                for (int r=0; r<height; r++) line(r,(r+height-3)%height);
                GridEvent(grid,"flush");
                grid.CheckFrame("infer a reverse scroll from grid_line events without a scroll hint");
                GridEvent(grid,"grid_line",1,6,1,new object[]{new object[]{"X",0}});
                GridEvent(grid,"flush");
                grid.Update();
                GridEvent(grid,"grid_cursor_goto",1,5,3);
                scroll(0,height,0,width,1,"scroll after a partial edit and cursor move");
                scroll(0,8,0,width,-1,"keep the lower pane intact during a horizontal split scroll");
                scroll(0,height,0,13,2,"keep the separator and right pane intact during a vertical split scroll");
                scroll(0,height,14,width,-1,"scroll only the right pane");
                SendMessage(grid.Handle,0x10d,IntPtr.Zero,IntPtr.Zero);
                grid.SetPreedit("日本語変換");
                WaitForPreedit(grid,"日本語変換");
                grid.Refresh();
                scroll(0,height,0,width,2,"keep the IME preedit anchored during scroll");
                grid.ShowTestCandidates(CandidateData(new[]{"変換","返還","変換中"},1,0,3));
                grid.Update();
                scroll(0,height,0,width,-2,"keep inline IME candidates in place during reverse scroll");
                SendMessage(grid.Handle,0x10e,IntPtr.Zero,IntPtr.Zero);
                scroll(0,height,0,width,1,"remove the IME overlay without moving its pixels");
                grid.Height += 1; // Same row cache geometry, different DIB.
                scroll(0,height,0,width,-1,"initialize the replacement frame after a resize");
                grid.EnableFlipPresentation();
                grid.Refresh();
                scroll(0,height,0,width,2,"move retained rows after enabling flip presentation");
            }
        }
        static void JapaneseRowPixels() {
            using (var grid = new EditorGrid())
            using (var reference = new EditorGrid()) {
                var style = new Dictionary<string,object>{{"foreground",0xffeedd},{"background",0x284169},
                    {"special",0xff9900},{"undercurl",true}};
                foreach (var view in new[]{grid,reference}) {
                    view.CreateControl();
                    GridEvent(view,"option_set","guifont","Consolas:h12,Yu Gothic");
                    GridEvent(view,"hl_attr_define",1,style);
                    GridEvent(view,"grid_resize",1,8,view == grid ? 4 : 1);
                    view.Size = new Size(8*view.CellSize.Width+3,(view == grid ? 4 : 1)*view.CellSize.Height);
                }
                Func<int,string[],object[][]> cells = (hl,text) => Array.ConvertAll(text,t => new object[]{t,hl});
                var a = cells(1,new[]{"日","","か\u3099","","ｶ","A","本",""});
                var b = cells(0,new[]{"仮","","名","","=",">","𠮷",""});
                var c = cells(1,new[]{"漢","","字","","、","","。",""});
                var d = cells(0,new[]{"日","","か\u3099","","ｶ","A","本",""});
                Action<object[][][],string> expect = (rows,message) => {
                    using (var actual = Snapshot(grid)) {
                        for (int r=0; r<rows.Length; r++) {
                            // A one-row viewport always uses the direct text painter.
                            GridEvent(reference,"grid_line",1,0,0,rows[r]);
                            using (var expected = Snapshot(reference))
                            using (var band = actual.Clone(new Rectangle(0,r*expected.Height,expected.Width,expected.Height),actual.PixelFormat))
                                if (!SamePixels(expected,band,reference.ClientRectangle)) throw new Exception(message+" at row "+r);
                        }
                    }
                    Check(true,message);
                };
                var initial = new[]{a,b,c,d};
                for (int r=0; r<initial.Length; r++) GridEvent(grid,"grid_line",1,r,0,initial[r]);
                expect(initial,"match direct Japanese glyphs, combining marks, full-width punctuation and decorations");
                GridEvent(grid,"grid_scroll",1,0,4,0,8,1,0);
                GridEvent(grid,"grid_line",1,3,0,a);
                expect(new[]{b,c,d,a},"move Japanese pixels up without carrying the previous row's style");
                for (int r=0; r<initial.Length; r++) GridEvent(grid,"grid_line",1,r,0,initial[r]);
                expect(initial,"restore Japanese rows sent as grid_line updates without a scroll event");
                GridEvent(grid,"grid_scroll",1,0,4,0,8,-1,0);
                GridEvent(grid,"grid_line",1,0,0,d);
                expect(new[]{d,a,b,c},"move Japanese pixels down with a highlighted wide cell at the right edge");
                style["background"] = 0x386547;
                foreach (var view in new[]{grid,reference}) GridEvent(view,"hl_attr_define",1,style);
                expect(new[]{d,a,b,c},"refresh cached Japanese rows when a highlight ID is redefined");

                // Move two rows at once, then reuse their glyphs at different
                // columns. The direct one-row renderer is the pixel reference.
                var e = cells(0,new[]{"本","","日","","か\u3099","","日",""});
                var f = cells(0,new[]{"日","","本","","日","","か\u3099",""});
                GridEvent(grid,"grid_scroll",1,0,4,0,8,-2,0);
                GridEvent(grid,"grid_line",1,0,0,e);
                GridEvent(grid,"grid_line",1,1,0,f);
                expect(new[]{e,f,d,a},"reuse wide cells while scrolling several rows toward the start");
                style["undercurl"] = false;
                foreach (var view in new[]{grid,reference}) GridEvent(view,"hl_attr_define",1,style);
                var g = cells(1,new[]{"か\u3099","","日","","日","","本",""});
                GridEvent(grid,"grid_line",1,0,0,g);
                expect(new[]{g,f,d,a},"keep wide glyph colors and the last cell background after a style change");
                GridEvent(grid,"grid_resize",1,8,2);
                using (var image = Snapshot(grid))
                    Check(image.GetPixel(0,image.Height-1).ToArgb() == grid.BackColor.ToArgb(),
                        "clear unused space below cached rows after a grid resize");
            }
        }

        [DllImport("gdi32")] static extern uint GetPixel(IntPtr dc,int x,int y);
        static void InputDamage(bool enableFlip) {
            using (var frame = new Form { ShowInTaskbar=false, Opacity=0 })
            using (var grid = new EditorGrid()) {
                frame.Controls.Add(grid);
                frame.Show();
                int cw = grid.CellSize.Width, ch = grid.CellSize.Height;
                grid.Size = frame.ClientSize = new Size(10*cw,6*ch);
                GridEvent(grid,"grid_resize",1,10,6);
                GridEvent(grid,"grid_line",1,0,0,Array.ConvertAll(new[]{"日","","本","","=",">"},t => new object[]{t,0}));
                GridEvent(grid,"grid_cursor_goto",1,0,5);
                GridEvent(grid,"flush");
                grid.Refresh();
                if (enableFlip) {
                    grid.EnableFlipPresentation();
                    grid.Update();
                    grid.Refresh(); // Creating the presentation window can invalidate the grid.
                }
                var areas = new List<Rectangle>();
                grid.Paint += (sender,e) => areas.Add(e.ClipRectangle);
                GridEvent(grid,"grid_line",1,0,5,new object[]{new object[]{"!",0}});
                GridEvent(grid,"grid_cursor_goto",1,0,6);
                GridEvent(grid,"grid_line",1,4,0,new object[]{new object[]{"1",0}});
                GridEvent(grid,"flush");
                grid.Update();
                Check(areas.Count == 2 && areas.Contains(new Rectangle(4*cw,0,6*cw,ch)) &&
                    areas.Contains(new Rectangle(0,4*ch,10*cw,ch)),
                    "repaint the possible ligature and status line without repainting preceding wide glyphs " + String.Join(", ",areas));
                GridEvent(grid,"grid_line",1,2,0,Array.ConvertAll(new[]{"日","","本","","語","","文","","字",""},t => new object[]{t,0}));
                GridEvent(grid,"flush");
                grid.Update();
                areas.Clear();
                GridEvent(grid,"grid_line",1,2,2,new object[]{new object[]{"漢",0}});
                GridEvent(grid,"flush");
                grid.Update();
                Check(areas.Count == 1 && areas[0] == new Rectangle(2*cw,2*ch,2*cw,ch),
                    "repaint both halves of a replaced wide glyph without redrawing the Japanese suffix");
                areas.Clear();
                GridEvent(grid,"grid_line",1,2,2,new object[]{new object[]{"=",0},new object[]{">"}});
                GridEvent(grid,"grid_line",1,2,6,new object[]{new object[]{"仮",0},new object[]{""}});
                GridEvent(grid,"flush");
                grid.Update();
                Check(areas.Count == 1 && areas[0] == new Rectangle(2*cw,2*ch,6*cw,ch),
                    "merge separated edits on one line while preserving both outer glyphs");
                areas.Clear();
                GridEvent(grid,"grid_line",1,2,2,new object[]{new object[]{"!",0}});
                GridEvent(grid,"flush");
                grid.Update();
                Check(areas.Count == 1 && areas[0] == new Rectangle(2*cw,2*ch,2*cw,ch),
                    "include the rest of a possible ligature before a wide glyph");
                areas.Clear();
                grid.Width -= cw;
                grid.Invalidate(new Rectangle(0,0,cw,ch));
                grid.Update();
                Check(areas.Count == 1 && areas[0] == grid.ClientRectangle,
                    "initialize the entire resized surface before presenting another edit " + String.Join(", ",areas));
                grid.Refresh();
                areas.Clear();
                GridEvent(grid,"grid_line",1,0,6,new object[]{new object[]{"a",0}});
                GridEvent(grid,"flush");
                grid.Update();
                Check(areas.Count == 1 && areas[0] == new Rectangle(4*cw,0,5*cw,ch),
                    "resume partial input updates after resizing the presentation surface " + String.Join(", ",areas));
            }
        }

        static void PresentationDamage() {
            using (var frame = new Form { ShowInTaskbar=false, Opacity=0 })
            using (var panel = new Panel { Size=new Size(96,70) })
            using (var presenter = new WindowPresenter()) {
                frame.Controls.Add(panel);
                frame.Show();
                panel.Invalidate();
                if (!presenter.PaintWindow(panel,e => {
                    Check(e.ClipRectangle == panel.ClientRectangle,"initialize the entire presentation bitmap");
                    e.Graphics.Clear(Color.SteelBlue);
                })) {
                    throw new Exception("Cannot present the initial GDI frame");
                }
                var damage = new Rectangle(16,12,20,18);
                panel.Invalidate(damage);
                Check(presenter.PaintWindow(panel,e => {
                    Check(e.ClipRectangle == damage,"submit only the damaged rectangle for a small edit");
                    IntPtr dc = e.Graphics.GetHdc();
                    try { Check(GetPixel(dc,2,2) == ColorTranslator.ToWin32(Color.SteelBlue),"retain pixels outside a partial update"); }
                    finally { e.Graphics.ReleaseHdc(dc); }
                    e.Graphics.FillRectangle(Brushes.Tomato,damage);
                }),"present a partial frame");
                using (var graphics = panel.CreateGraphics()) {
                    IntPtr dc = graphics.GetHdc();
                    try {
                        Check(GetPixel(dc,damage.Left,damage.Top) == ColorTranslator.ToWin32(Color.Tomato) &&
                            GetPixel(dc,damage.Right,damage.Top) == ColorTranslator.ToWin32(Color.SteelBlue),
                            "copy the damaged pixels to the window without changing adjacent pixels");
                    } finally { graphics.ReleaseHdc(dc); }
                }
                var first = new Rectangle(4,2,40,6);
                var status = new Rectangle(50,52,30,9);
                panel.Invalidate(first);
                panel.Invalidate(status);
                var areas = new List<Rectangle>();
                Check(presenter.PaintWindow(panel,e => {
                    areas.Add(e.ClipRectangle);
                    e.Graphics.FillRectangle(Brushes.Gold,e.ClipRectangle);
                }) && areas.Count == 2 && areas.Contains(first) && areas.Contains(status),
                    "paint disjoint input and status line rectangles separately");
                using (var graphics = panel.CreateGraphics()) {
                    IntPtr dc = graphics.GetHdc();
                    try {
                        Check(GetPixel(dc,first.Left,first.Top) == ColorTranslator.ToWin32(Color.Gold) &&
                            GetPixel(dc,status.Left,status.Top) == ColorTranslator.ToWin32(Color.Gold) &&
                            GetPixel(dc,damage.Left,damage.Top) == ColorTranslator.ToWin32(Color.Tomato),
                            "copy both disjoint rectangles and preserve pixels between them");
                    } finally { graphics.ReleaseHdc(dc); }
                }
                areas.Clear();
                for (int i=0; i<9; i++) panel.Invalidate(new Rectangle(0,2*i,20,1));
                Check(presenter.PaintWindow(panel,e => areas.Add(e.ClipRectangle)) &&
                    areas.Count == 1 && areas[0] == new Rectangle(0,0,20,17),
                    "fall back to the bounding rectangle for fragmented damage");
                panel.Width += 10;
                panel.Invalidate(damage);
                Check(presenter.PaintWindow(panel,e => {
                    Check(e.ClipRectangle == panel.ClientRectangle,"initialize all pixels again after resizing the target");
                    e.Graphics.Clear(Color.DarkGreen);
                }),"present the resized frame");
            }
        }

        static void ProgrammingLigatures(string dir) {
            string config = Path.Combine(dir,"ligatures.lua");
            File.WriteAllText(config,"vim.o.guifont='Cascadia Code:h16'\n");
            using (var frame = new EditorWindow(new[]{"-u",config},Path.Combine(dir,"ligatures.json"))) {
                var grid = ShowTestWindow(frame);
                var n = grid.Engine;
                SetFocus(grid.Handle);
                Eval(n,@"vim.cmd('set nonumber norelativenumber signcolumn=no foldcolumn=0 laststatus=0 showtabline=0')
                    vim.api.nvim_set_hl(0,'Normal',{fg='#222222',bg='#ffffff'})
                    vim.api.nvim_buf_set_lines(0,0,-1,false,{'a=>b!=c日本','xx'})
                    vim.api.nvim_win_set_cursor(0,{2,1})");
                bool tested = false;
                foreach (string name in new[]{"Fira Code","Cascadia Code","JetBrainsMono NFM"}) {
                    using (var installed = WindowsFamily(name)) { if (installed == null) continue; }
                    tested = true;
                    using (var plain = FontSnapshot(grid,"vim.o.guifont='"+name+":h16'; vim.api.nvim_win_set_cursor(0,{2,1})",false))
                    using (var joined = FontSnapshot(grid,"",true)) {
                        int ch;
                        int cw = ImePoint(grid,0,out ch).X;
                        var arrow = new Rectangle(cw,0,2*cw,ch);
                        var unequal = new Rectangle(4*cw,0,2*cw,ch);
                        Check(!SamePixels(plain,joined,arrow) && !SamePixels(plain,joined,unequal),
                            "draw the font's => and != ligatures with "+name);
                        Check(SamePixels(plain,joined,new Rectangle(0,0,cw,ch)) &&
                            SamePixels(plain,joined,new Rectangle(6*cw,0,cw,ch)),"keep neighboring letters aligned");
                        Check(SamePixels(plain,joined,new Rectangle(7*cw,0,4*cw,ch)),"preserve the Japanese cells after the operators");
                        using (var caret = FontSnapshot(grid,"vim.o.guicursor='n:ver10'; vim.api.nvim_win_set_cursor(0,{1,2})")) {
                            int height;
                            Check(ImePoint(grid,0,out height).X == 2*cw &&
                                SamePixels(joined,caret,new Rectangle(cw,0,cw,ch)) &&
                                SamePixels(joined,caret,new Rectangle(2*cw+2,0,cw-2,ch)),
                                "retain the ligature with the cursor on its second character");
                        }
                        using (var block = FontSnapshot(grid,"vim.o.guicursor='n:block'")) {
                            Check(SamePixels(joined,block,new Rectangle(cw,0,cw,ch)) &&
                                !SamePixels(joined,block,new Rectangle(2*cw,0,cw,ch)) &&
                                SamePixels(joined,block,new Rectangle(3*cw,0,4*cw,ch)),
                                "paint a block cursor over a single cell of the ligature");
                        }
                        n.Input("x");
                        PumpUntil(() => (string)Eval(n,"return vim.api.nvim_get_current_line()") == "a=b!=c日本",
                            "delete only the second character of the ligature");
                        n.Input("u");
                        PumpUntil(() => (string)Eval(n,"return vim.api.nvim_get_current_line()") == "a=>b!=c日本",
                            "restore the original operator with undo");
                        using (var split = FontSnapshot(grid,@"vim.api.nvim_win_set_cursor(0,{2,1})
                            vim.api.nvim_set_hl(0,'SplitOperator',{fg='#0055aa'})
                            vim.api.nvim_buf_set_extmark(0,vim.api.nvim_create_namespace('liga'),0,2,{end_col=3,hl_group='SplitOperator'})"))
                        using (var splitPlain = FontSnapshot(grid,"",false)) {
                            Check(SamePixels(splitPlain,split,arrow) && SamePixels(joined,split,unequal) &&
                                !SamePixels(splitPlain,split,unequal),"break shaping at highlight boundaries");
                        }
                        using (var restored = FontSnapshot(grid,"vim.api.nvim_buf_clear_namespace(0,vim.api.nvim_create_namespace('liga'),0,-1)"))
                            Check(SamePixels(plain,restored,new Rectangle(0,0,11*cw,ch)),"disable ligatures live");
                    }
                }
                if (!tested) Console.WriteLine("SKIP programming ligature pixels (no supported test font installed)");
                using (var plain = FontSnapshot(grid,"vim.o.guifont='Consolas:h16'",false))
                using (var enabled = FontSnapshot(grid,"",true)) {
                    int ch;
                    int cw = ImePoint(grid,0,out ch).X;
                    Check(SamePixels(plain,enabled,new Rectangle(0,0,11*cw,ch)),"keep ordinary operator glyphs in Consolas");
                }
                n.Notify("nvim_command","qa!");
                PumpUntil(() => frame.IsDisposed,"close the ligature test window");
            }
        }

        static void IconFallback(string dir) {
            using (var fonts = new GridFontSet()) {
                fonts.Configure("Consolas:h16,Yu Gothic,Segoe MDL2 Assets:h9");
                fonts.Rebuild(96);
                Check(fonts.FontFor(FontStyle.Regular,"\ue700").Name == "Segoe MDL2 Assets",
                    "use the installed font that provides the private-use character");
                Check(fonts.FontFor(FontStyle.Regular,"\uf07b").Name == fonts.FontFor(FontStyle.Regular,"\U000f0238").Name &&
                    fonts.FontFor(FontStyle.Regular,"\uf07b").Name != fonts.Primary.Faces[FontStyle.Regular].Name,
                    "use the bundled icons in both private-use planes");
                Check(fonts.FontFor(FontStyle.Regular,"\uf300").Name == fonts.Primary.Faces[FontStyle.Regular].Name,
                    "exclude Font Logos from the bundled font");
                using (var japanese = WindowsFamily("Yu Gothic"))
                    Check(japanese != null && fonts.FontFor(FontStyle.Regular,"か\u3099").Name == japanese.Name,
                        "select one fallback for a base character and combining mark");
                float iconSize = fonts.FontFor(FontStyle.Regular,"\uf07b").Size;
                fonts.Rebuild(144);
                Check(Math.Abs(fonts.FontFor(FontStyle.Regular,"\uf07b").Size-1.5f*iconSize) < 0.01f,
                    "rebuild the bundled icon font at the new DPI on first use");
            }

            string config = Path.Combine(dir,"icon-fallback.lua");
            File.WriteAllText(config,"vim.o.guifont='Consolas:h16,Yu Gothic,Segoe MDL2 Assets:h9'\n");
            using (var frame = new EditorWindow(new[]{"-u",config},Path.Combine(dir,"icon-fallback-state.txt"))) {
                var grid = ShowTestWindow(frame);
                using (var startup = FontSnapshot(grid,@"vim.cmd('set laststatus=0 showtabline=0')
                    vim.fn.setcellwidths({{0xe700,0xe700,1},{0xf0238,0xf0238,2}})
                    local text = 'AB日'..vim.fn.nr2char(0xe700)..vim.fn.nr2char(0xf0238)..'Z'
                    vim.api.nvim_buf_set_lines(0,0,-1,false,{text,'xx'})
                    vim.api.nvim_win_set_cursor(0,{2,1})"))
                using (var normal = FontSnapshot(grid,"vim.o.guifont='Consolas:h16,Yu Gothic'")) {
                    int ch;
                    int cw = ImePoint(grid,0,out ch).X;
                    Check(cw > 0 && SamePixels(startup,normal,new Rectangle(0,0,4*cw,ch)) &&
                        SamePixels(startup,normal,new Rectangle(5*cw,0,3*cw,ch)),
                        "preserve text and bundled icon positions when changing guifont");
                    Check(!SamePixels(startup,normal,new Rectangle(4*cw,0,cw,ch)),
                        "refresh an already drawn icon after changing the installed fallback");
                    using (var restored = FontSnapshot(grid,"vim.o.guifont='Consolas:h16,Yu Gothic,Missing Madobe Font,Segoe MDL2 Assets:h9'"))
                        Check(SamePixels(startup,restored,new Rectangle(0,0,8*cw,ch)),"restore the installed icon fallback");

                    using (var bundled = FontSnapshot(grid,@"vim.o.guifont='Consolas:h16,Yu Gothic'
                        vim.fn.setcellwidths({{0xe010,0xe010,1},{0xe011,0xe011,2},{0xf0238,0xf0238,2}})
                        local icon = vim.fn.nr2char
                        vim.api.nvim_buf_set_lines(0,0,1,false,{'AB日'..icon(0xf07b)..icon(0xf0238)..'Z'})"))
                    using (var missing = FontSnapshot(grid,@"local icon = vim.fn.nr2char
                        vim.api.nvim_buf_set_lines(0,0,1,false,{'AB日'..icon(0xe010)..icon(0xe011)..'Z'})"))
                    using (var blank = FontSnapshot(grid,"vim.api.nvim_buf_set_lines(0,0,1,false,{'AB日   Z'})")) {
                        foreach (var area in new[]{new Rectangle(4*cw,0,cw,ch),new Rectangle(5*cw,0,2*cw,ch)})
                            Check(!SamePixels(bundled,missing,area) && !SamePixels(bundled,blank,area),
                                "draw bundled icons with their Neovim cell widths");
                        Check(SamePixels(bundled,blank,new Rectangle(0,0,4*cw,ch)) &&
                            SamePixels(bundled,blank,new Rectangle(7*cw,0,cw,ch)),
                            "preserve text and cell widths around bundled icons");
                    }

                    const string sample = "\ue0b0\ue725";
                    using (var actual = FontSnapshot(grid,@"vim.fn.setcellwidths({{0xe0b0,0xe0b0,1},{0xe725,0xe725,1}})
                        vim.api.nvim_set_hl(0,'Normal',{fg='#000000',bg='#ffffff'})
                        vim.api.nvim_buf_set_lines(0,0,1,false,{'" + sample + "'})"))
                    using (var fonts = new System.Drawing.Text.PrivateFontCollection())
                    using (var screen = grid.CreateGraphics()) {
                        fonts.AddFontFile(Path.Combine(dir,"fonts","MadobeIcons.otf"));
                        using (var family = fonts.Families.Single())
                        using (var expected = FontReference(sample,family,16*screen.DpiY/72,cw,ch))
                            Check(SamePixels(actual,expected,new Rectangle(Point.Empty,expected.Size)),
                                "match GDI reference pixels for bundled icons");
                    }
                }
                grid.Engine.Notify("nvim_command","qa!");
                PumpUntil(() => frame.IsDisposed,"close the icon font test window");
            }
        }

        static void AttachToServer(string dir) {
            string pipe = @"\\.\pipe\madobe-接続-"+Guid.NewGuid().ToString("N");
            string state = Path.Combine(dir,"attached-window.json");
            var store = new SettingsStore(state);
            var original = store.SavePreferences(new Preferences(),new Preferences { TitleBackground="#263748",VerticalScrollbar=true });
            using (var server = new Nvim()) {
                server.Start(dir,"--headless","--clean","--listen",pipe);
                Until(() => (bool)Eval(server,"return vim.v.vim_did_enter==1"),"start an independent headless Neovim");
                Check(pipe == (string)Eval(server,"return vim.v.servername"),"connect using the published Windows pipe address");
                string tcp = (string)Eval(server,@"vim.api.nvim_set_current_line('未保存')
                    vim.cmd('split')
                    vim.keymap.set('n','<X1Mouse>','custom')
                    vim.g.madobe_title_background_color='#509981'
                    vim.g.madobe_vertical_scrollbar=false
                    return vim.fn.serverstart('127.0.0.1:0')");
                var pid = Eval(server,"return vim.fn.getpid()");
                // Stand in for a terminal UI that was already showing this session.
                Rpc(server,"nvim_ui_attach",80,24,new Dictionary<string,object>{{"ext_linegrid",true},{"rgb",true}});
                using (var first = new EditorWindow(new[]{"--server",pipe},state))
                using (var second = new EditorWindow(new[]{"--server="+tcp},state)) {
                    var grid = ShowTestWindow(first);
                    Check(pid.Equals(Eval(grid.Engine,"return vim.fn.getpid()")) &&
                        (bool)Eval(grid.Engine,@"return vim.bo.modified and vim.api.nvim_get_current_line()=='未保存'
                            and #vim.api.nvim_list_wins()==2 and vim.fn.maparg('<X1Mouse>','n')=='custom' and vim.g.madobe==nil"),
                        "attach to the named pipe with existing buffers, splits and mappings");
                    ExpectCaption(first,0x263748,"use local GUI settings when attaching to a running session");
                    Check((bool)Eval(server,"return #vim.api.nvim_list_uis()==2"),"keep the original UI connected");
                    Rpc(server,"nvim_ui_detach");
                    var other = ShowTestWindow(second);
                    var chan = Convert.ToInt32(((object[])Rpc(grid.Engine,"nvim_get_api_info"))[0]);
                    var otherChan = Convert.ToInt32(((object[])Rpc(other.Engine,"nvim_get_api_info"))[0]);
                    string observers = "return {vim.fn.exists('#MadobeVerticalScrollbar"+chan+"'),vim.fn.exists('#MadobeVerticalScrollbar"+otherChan+"')}";
                    PumpUntil(() => Convert.ToInt32(((object[])Eval(server,observers))[1]) == 1,"attach a viewport observer for each enabled GUI");
                    Check(pid.Equals(Eval(other.Engine,"return vim.fn.getpid()")) &&
                        (bool)Eval(server,"return #vim.api.nvim_list_uis()==2"),"attach a second GUI via TCP");
                    grid.Engine.Input("A");
                    grid.Engine.CommitText(" 編集");
                    grid.Engine.Input("<Esc>");
                    first.Close();
                    PumpUntil(() => first.IsDisposed,"detach the pipe GUI with unsaved edits");
                    var remaining = (object[])Eval(server,observers);
                    Check(Convert.ToInt32(remaining[0]) == 0 && Convert.ToInt32(remaining[1]) == 1,"remove only the detached GUI's scrollbar observer");
                    Check((bool)Eval(other.Engine,@"return #vim.api.nvim_list_uis()==1 and vim.bo.modified
                        and vim.api.nvim_get_current_line()=='未保存 編集'"),"preserve pending input and the other attached UI");
                    var updated = original.Copy();
                    updated.TitleBackground = "#451234";
                    second.ApplyPreferences(store.SavePreferences(original,updated));
                    ExpectCaption(second,0x451234,"update settings in the remaining GUI after the first one leaves");
                    second.Close();
                    PumpUntil(() => second.IsDisposed,"detach the last GUI without quitting the server");
                }
                Check((bool)Eval(server,@"vim.g.madobe_title_background_color='#567890'
                    return #vim.api.nvim_list_uis()==0 and vim.bo.modified and #vim.api.nvim_list_wins()==2
                        and #vim.fn.getcompletion('MadobeConfigChanged','function')==0"),
                    "leave a headless session and its settings usable after all GUIs close");
                Rpc(server,"nvim_call_function","serverstop",new object[]{tcp});
                using (var refused = new Nvim()) {
                    try {
                        refused.Connect(tcp).GetAwaiter().GetResult();
                        throw new Exception("Connected after the TCP listener was stopped");
                    } catch (IOException ex) {
                        Check(ex.Message.Contains(tcp),"identify an unavailable server in the connection error");
                    }
                }
                using (var again = new EditorWindow(new[]{"--server",pipe},state)) {
                    ShowTestWindow(again);
                    ExpectCaption(again,0x451234,"reconnect to the same server with the saved local settings");
                    server.Notify("nvim_command","qa!");
                    PumpUntil(() => again.IsDisposed,"close the attached GUI when Neovim exits");
                }
            }
        }

        static void StartupErrors(string dir) {
            string originalExe = Environment.GetEnvironmentVariable("MADOBE_NVIM");
            string originalPath = Environment.GetEnvironmentVariable("PATH");
            string missing = Path.Combine(dir,"未インストール","nvim.exe");
            string invalid = Path.Combine(dir,"invalid.exe");
            File.WriteAllText(invalid,"not an executable");
            try {
                Environment.SetEnvironmentVariable("PATH",dir);
                foreach (var configured in new[]{null,missing,invalid}) {
                    Environment.SetEnvironmentVariable("MADOBE_NVIM",configured);
                    using (var client = new Nvim()) {
                        try {
                            client.Start(dir);
                            throw new Exception("Started a missing or invalid Neovim executable");
                        } catch (IOException ex) {
                            Check(ex.Message.Contains(configured ?? "where.exe nvim.exe") &&
                                ex.Message.Contains(configured == null ? "PATH" : "MADOBE_NVIM") &&
                                ex.Message.Contains(configured == invalid ? "起動できません" : "見つかりません") &&
                                ex.InnerException != null && ex.Message.Contains(ex.InnerException.Message),
                                "explain the Windows launch error for "+(configured ?? "an empty search path"));
                        }
                    }
                }
            } finally {
                Environment.SetEnvironmentVariable("MADOBE_NVIM",originalExe);
                Environment.SetEnvironmentVariable("PATH",originalPath);
            }
            var version = new Dictionary<string,object>{{"major",0},{"minor",10},{"patch",4}};
            foreach (bool embedded in new[]{true,false}) {
                try {
                    Nvim.CheckVersion(version,embedded);
                    throw new Exception("Accepted unsupported Neovim");
                } catch (IOException ex) {
                    Check(ex.Message.Contains("0.10.4") && ex.Message.Contains("0.11") &&
                        ex.Message.Contains(embedded ? "MADOBE_NVIM" : "接続先"),"identify the detected version and which Neovim to update");
                }
            }
            version["minor"] = 11;
            Nvim.CheckVersion(version,true);
        }

        static void StartupArguments(string dir) {
            string original = Environment.CurrentDirectory;
            var pathComparer = StringComparer.OrdinalIgnoreCase;
            string state = Path.Combine(dir,"args-state.txt");
            string folder = "起動 project", first = Path.Combine(folder,"first file.txt");
            string config = Path.Combine(folder,"起動 設定.lua");
            try {
                Environment.CurrentDirectory = dir;
                Directory.CreateDirectory(folder);
                File.WriteAllLines(first,new[]{"one","two","three"});
                File.WriteAllText(config,"vim.g.from_config = vim.g.before_config\n");
                string[] args = {first,"-u",config,"--cmd","let g:before_config = g:madobe","-p",
                    "-c","let g:after_config = g:from_config","-c","","-c","\" a \"quoted\" comment \\\" \\\\\" ending\\",
                    "+2","--","-日本語 #2.txt","+plus.txt"};
                using (var frame = new EditorWindow(args,state)) {
                    var n = ShowTestWindow(frame).Engine;
                    Check((bool)Rpc(n,"nvim_exec_lua","return vim.deep_equal({unpack(vim.v.argv,3)}, ...)",new object[]{args}),
                        "forward the original argument order, empty strings, quotes and backslashes");
                    Check((bool)Eval(n,"return vim.g.after_config == true and vim.fn.line('.') == 2 and vim.fn.tabpagenr('$') == 3"),
                        "apply --cmd before the relative -u config, then -c, +2 and -p");
                    Check(pathComparer.Equals((string)Eval(n,"return vim.fn.getcwd()"),dir) &&
                        pathComparer.Equals((string)Rpc(n,"nvim_buf_get_name",0),Path.GetFullPath(first)) &&
                        (bool)Eval(n,"return vim.fn.argv(1) == '-日本語 #2.txt' and vim.fn.argv(2) == '+plus.txt'"),
                        "resolve mixed arguments in the caller directory and honor the literal -- separator");
                    frame.Close();
                    PumpUntil(() => frame.IsDisposed,"close the option-based launch");
                }
                using (var frame = new EditorWindow(new[]{first,"other.txt"},state)) {
                    var n = ShowTestWindow(frame).Engine;
                    Check(pathComparer.Equals((string)Eval(n,"return vim.fn.getcwd()"),Path.GetFullPath(folder)) &&
                        pathComparer.Equals((string)Eval(n,"return vim.fn.fnamemodify(vim.fn.argv(1), ':p')"),Path.Combine(dir,"other.txt")),
                        "preserve the first file's working directory and resolve all original relative paths");
                    CloseWithoutPrompt(frame,"close the file-only launch");
                }
                using (var frame = new EditorWindow(new[]{folder+Path.DirectorySeparatorChar},state)) {
                    var n = ShowTestWindow(frame).Engine;
                    Check(pathComparer.Equals((string)Eval(n,"return vim.fn.getcwd()"),Path.GetFullPath(folder)),
                        "launch in a directory whose quoted name ends in a backslash");
                    frame.Close();
                    PumpUntil(() => frame.IsDisposed,"close the directory-only launch");
                }
                string pipe = @"\\.\pipe\madobe-smoke-"+Guid.NewGuid().ToString("N");
                using (var frame = new EditorWindow(new[]{"--clean","--listen",pipe,"-d",first,"other.txt"},state)) {
                    var n = ShowTestWindow(frame).Engine;
                    Check((bool)Eval(n,"return vim.g.madobe and vim.g.madobe_ime_cursor_colors == nil and vim.wo.diff") &&
                        (string)Eval(n,"return vim.v.servername") == pipe,"honor --clean, --listen and diff mode");
                    frame.Close();
                    PumpUntil(() => frame.IsDisposed,"close the clean diff session");
                }
            } finally { Environment.CurrentDirectory = original; }
        }

        [DllImport("imm32")] static extern IntPtr ImmGetContext(IntPtr hwnd);
        [DllImport("imm32")] static extern bool ImmReleaseContext(IntPtr hwnd,IntPtr ctx);
        [DllImport("imm32")] static extern bool ImmGetOpenStatus(IntPtr ctx);
        [DllImport("imm32")] static extern bool ImmSetOpenStatus(IntPtr ctx,bool open);

        static bool HasJapaneseInputContext() {
            if (InputLanguage.CurrentInputLanguage.Culture.TwoLetterISOLanguageName != "ja") return false;
            using (var probe = new Control()) {
                IntPtr ctx = ImmGetContext(probe.Handle);
                if (ctx == IntPtr.Zero) return false;
                ImmReleaseContext(probe.Handle,ctx);
                return true;
            }
        }

        static bool NativeImeOpen(EditorGrid grid,bool? setOpen = null) {
            IntPtr ctx = ImmGetContext(grid.Handle);
            if (ctx == IntPtr.Zero) return false;
            try {
                if (setOpen.HasValue) ImmSetOpenStatus(ctx,setOpen.Value);
                return ImmGetOpenStatus(ctx);
            } finally { ImmReleaseContext(grid.Handle,ctx); }
        }

        static void ExpectImeMode(EditorGrid grid,string keys,string mode,bool allow,string name) {
            grid.Engine.Input(keys);
            PumpUntil(() => (string)Eval(grid.Engine,"return vim.fn.mode()") == mode && grid.AcceptsIme == allow,name);
        }

        static void ImeModeChanges(EditorGrid grid) {
            SetFocus(grid.Handle);
            var n = grid.Engine;
            Check(!grid.RestoreImeInInsert,"default to direct input on every Insert");
            Eval(n,"vim.o.guicursor=''; vim.keymap.set('i','jj','<Esc>',{buffer=true})");
            Check(grid.ImeMode == ImeMode.Disable && !NativeImeOpen(grid,true),"prevent IME activation in Normal mode");
            ExpectImeMode(grid,"i","i",true,"unlock IME in Insert even with guicursor unset");
            bool japanese = HasJapaneseInputContext();
            if (japanese)
                Check(!NativeImeOpen(grid) && NativeImeOpen(grid,true),"allow the native Japanese IME to be turned on in Insert");
            else Console.WriteLine("SKIP native IME toggling (no Japanese input context in this session)");
            ExpectImeMode(grid,"<Insert>","R",true,"allow IME in Replace");
            if (japanese) Check(NativeImeOpen(grid),"preserve the IME selection across Insert and Replace");
            ExpectImeMode(grid,"<Insert>","i",true,"return from Replace to Insert");
            ExpectImeMode(grid,"jj","n",false,"close IME on a mapped exit from Insert");
            Check(!NativeImeOpen(grid,true),"keep native IME off after leaving Insert");
            SendMessage(grid.Handle,0x286,new IntPtr('i'),IntPtr.Zero); // delayed WM_IME_CHAR
            ExpectImeMode(grid,"v","v",false,"ignore a late composition result and keep Visual mode in direct input");
            ExpectImeMode(grid,"<Esc>/","c",true,"allow Japanese search input");
            if (japanese) Check(NativeImeOpen(grid,true),"enable native IME in the search prompt");
            ExpectImeMode(grid,"<Esc>","n",false,"close IME on leaving search");
            ExpectImeMode(grid,"?","c",true,"allow Japanese in reverse search");
            ExpectImeMode(grid,"<Esc>","n",false,"leave reverse search");
            ExpectImeMode(grid,":","c",true,"allow Japanese in Ex command arguments");
            ExpectImeMode(grid,"<Esc>i","i",true,"reenter Insert in direct input");
            Check(!NativeImeOpen(grid),"start the next Insert session with IME off");
            if (japanese) Check(NativeImeOpen(grid,true),"turn IME back on during a later Insert session");
            ExpectImeMode(grid,"<C-r>=","c",true,"enter the expression prompt directly from Insert");
            PumpUntil(() => !NativeImeOpen(grid),"return to direct input on switching from Insert to the expression prompt");
            ExpectImeMode(grid,"<Esc>","i",true,"return from the expression prompt to Insert");
            ExpectImeMode(grid,"<C-[>","n",false,"return to direct input with Ctrl-[");
            Eval(n,"vim.api.nvim_open_term(0,{}); vim.cmd.startinsert()");
            ExpectImeMode(grid,"","t",true,"allow IME in terminal input");
            ExpectImeMode(grid,"<C-\\><C-n>","n",false,"lock IME in terminal Normal mode");
            Rpc(n,"nvim_command","enew");
        }

        static void RestoreInsertIme(EditorGrid grid) {
            SetFocus(grid.Handle);
            Check(grid.RestoreImeInInsert,"enable Insert IME restoration from saved preferences");
            Eval(grid.Engine,"vim.api.nvim_buf_set_lines(0,0,-1,false,{'one','two'})");
            ExpectImeMode(grid,"i","i",true,"enter Insert with restoration enabled");
            Check(!NativeImeOpen(grid),"start the first Insert in direct input");
            bool japanese = HasJapaneseInputContext();
            if (japanese) {
                ImeContext.SetImeStatus(ImeMode.Katakana,grid.Handle);
                Check(ImeContext.GetImeMode(grid.Handle) == ImeMode.Katakana,"select full-width Katakana in Insert");
            }
            ExpectImeMode(grid,"<Esc>","n",false,"leave Insert with restoration enabled");
            Check(!NativeImeOpen(grid,true),"lock the IME in Normal while remembering the Insert mode");
            ExpectImeMode(grid,"jA","i",true,"resume Insert on the next line");
            Check(Convert.ToInt32(Eval(grid.Engine,"return vim.fn.line('.')")) == 2,"move down in Normal before appending");
            if (japanese) Check(ImeContext.GetImeMode(grid.Handle) == ImeMode.Katakana,"resume Katakana input after Esc, j, A");
            ExpectImeMode(grid,"<Esc>","n",false,"leave Insert before replacing");
            ExpectImeMode(grid,"R","R",true,"enter Replace directly from Normal");
            if (japanese) Check(ImeContext.GetImeMode(grid.Handle) == ImeMode.Katakana,"restore Katakana in Replace");
            ExpectImeMode(grid,"<C-r>=","c",false,"honor the saved command-line IME setting");
            ExpectImeMode(grid,"<Esc>","R",true,"return from the expression prompt to Replace");
            if (japanese) {
                Check(ImeContext.GetImeMode(grid.Handle) == ImeMode.Katakana,"retain the saved mode across the expression prompt");
                Check(!NativeImeOpen(grid,false),"turn the IME off in Replace");
            }
            ExpectImeMode(grid,"<Esc>","n",false,"leave Replace in direct input");
            ExpectImeMode(grid,"A","i",true,"reenter Insert at the end of the line");
            Check(!NativeImeOpen(grid),"remember the most recent switch back to direct input");
            ExpectImeMode(grid,"<Esc>","n",false,"finish the Insert IME restoration test");
        }

        static void MousePointer(EditorWindow frame,EditorGrid grid) {
            var n = grid.Engine;
            var bounds = frame.Bounds;
            var originalPointer = Control.MousePosition;
            frame.Size = frame.MinimumSize;
            var area = Screen.FromControl(frame).WorkingArea;
            // Keep the pointer test away from screen edges and shell overlays.
            frame.Location = new Point(area.Left+(area.Width-frame.Width)/2,area.Top+(area.Height-frame.Height)/2);
            frame.TopMost = true;
            var point = grid.PointToScreen(new Point(grid.Width/2,grid.Height/2));
            try {
                SetFocus(grid.Handle);
                Cursor.Position = point;
                PumpUntil(() => WindowFromPoint(Control.MousePosition) == grid.Handle,"put the pointer over the visible test editor");
                Rpc(n,"nvim_command","set mouse=");
                ExpectImeMode(grid,"i","i",true,"enter Insert for mouse pointer input");
                Cursor.Current = Cursors.IBeam;
                SendMessage(grid.Handle,0x102,new IntPtr('a'),IntPtr.Zero);
                var client = grid.PointToClient(Control.MousePosition);
                var position = new IntPtr((client.Y << 16) | client.X);
                Check(Cursor.Current == null,"hide the editor pointer on typed text with Neovim mouse input disabled"+
                    String.Format(" (focus: {0}, client hit: {1}, client point: {2}, grid bounds: {3})",
                        grid.Focused,WindowFromPoint(Control.MousePosition)==grid.Handle,client,grid.ClientSize));
                SendMessage(grid.Handle,0x20,grid.Handle,new IntPtr(1)); // WM_SETCURSOR, HTCLIENT
                SendMessage(grid.Handle,0x200,IntPtr.Zero,position); // same-position WM_MOUSEMOVE
                Check(Cursor.Current == null,"keep a stationary pointer hidden");
                SendMessage(grid.Handle,0x200,IntPtr.Zero,new IntPtr(position.ToInt64()+1));
                Check(Cursors.IBeam.Equals(Cursor.Current),"restore the I-beam on mouse movement");
                Until(() => (string)Rpc(n,"nvim_get_current_line") == "a","deliver text while the mouse pointer is hidden");
                SendMessage(grid.Handle,0x10d,IntPtr.Zero,IntPtr.Zero);
                Check(Cursor.Current == null,"hide the pointer when IME composition begins");
                SendMessage(grid.Handle,0x10e,IntPtr.Zero,IntPtr.Zero);
                Rpc(n,"nvim_command","set nomousehide");
                PumpUntil(() => Cursors.IBeam.Equals(Cursor.Current),"restore a hidden pointer when mousehide is disabled");
                SendMessage(grid.Handle,0x102,new IntPtr('b'),IntPtr.Zero);
                Check(Cursors.IBeam.Equals(Cursor.Current),"keep the pointer visible with nomousehide");
                Eval(n,"vim.o.mousehide=true; vim.api.nvim__redraw({flush=true})");
                Application.DoEvents();
                SendMessage(grid.Handle,0x100,new IntPtr((int)Keys.Left),IntPtr.Zero);
                Check(Cursor.Current == null,"honor a live mousehide change on a navigation key");
                SetFocus(IntPtr.Zero);
                Check(Cursors.IBeam.Equals(Cursor.Current),"restore the pointer when the editor loses focus");
                SetFocus(grid.Handle);
                frame.Left = point.X+64;
                var outsideCursor = Cursor.Current;
                SendMessage(grid.Handle,0x102,new IntPtr('x'),IntPtr.Zero);
                Check(Object.Equals(outsideCursor,Cursor.Current),"leave the pointer alone outside the editor");
                n.Input("<Esc>");
                Until(() => (string)Eval(n,"return vim.fn.mode()") == "n","finish mouse pointer input");
                Rpc(n,"nvim_command","enew! | set mouse&");
            } finally {
                if (Control.MousePosition == point) Cursor.Position = originalPointer;
                frame.TopMost = false;
                frame.Opacity = 0;
                frame.Bounds = bounds;
            }
        }

        static void DropFiles(EditorGrid grid,string dir) {
            var n = grid.Engine;
            var target = (IDropTarget)grid;
            var plain = new DragEventArgs(new DataObject("plain text"),0,0,0,DragDropEffects.Copy,DragDropEffects.None);
            target.OnDragEnter(plain);
            Check(plain.Effect == DragDropEffects.None,"ignore a text drag");
            string first = Path.Combine(dir,"ドロップ [ab] % # $HOME.txt"), second = Path.Combine(dir,"次の 𠮷.txt");
            File.WriteAllText(first,"first");
            File.WriteAllText(second,"second");
            File.WriteAllText(first.Replace("[ab]","a"),"other");
            Eval(n,"vim.o.hidden=false; vim.api.nvim_set_current_line('unsaved'); vim.g.original_buf=vim.api.nvim_get_current_buf()");
            var data = new DataObject(DataFormats.FileDrop,new[]{first,second});
            var drag = new DragEventArgs(data,0,0,0,DragDropEffects.Copy | DragDropEffects.Move,DragDropEffects.None);
            target.OnDragEnter(drag);
            target.OnDragOver(drag);
            Check(drag.Effect == DragDropEffects.Copy,"advertise a copy while dragging files");
            target.OnDragDrop(drag);
            PumpUntil(() => (string)Rpc(n,"nvim_get_current_line") == "first","open the first literal dropped path");
            Check((bool)Rpc(n,"nvim_exec_lua",@"local path = ...
                for _,b in ipairs(vim.api.nvim_list_bufs()) do
                    if vim.bo[b].buflisted and vim.api.nvim_buf_get_name(b) == path then return true end
                end
                return false",new object[]{second}),"list the rest of the dropped files");
            Check((bool)Eval(n,"return vim.bo[vim.g.original_buf].modified and vim.api.nvim_buf_get_lines(vim.g.original_buf,0,1,false)[1]=='unsaved' and #vim.api.nvim_list_wins()==2"),
                "keep the original unsaved buffer in its window");
            Eval(n,"vim.api.nvim_set_current_win(vim.fn.win_findbuf(vim.g.original_buf)[1])");
            target.OnDragDrop(drag);
            PumpUntil(() => (string)Rpc(n,"nvim_get_current_line") == "first" && Convert.ToInt32(Eval(n,"return #vim.api.nvim_list_wins()")) == 2,
                "reuse the window when a file is dropped again");
        }

        static void PressF11(EditorGrid grid,bool repeat = false) {
            // Posted keyboard messages go through WinForms command-key processing.
            if (!PostMessage(grid.Handle,0x100,new IntPtr((int)Keys.F11),new IntPtr(repeat ? 0x40570001 : 0x00570001)))
                throw new Exception("Cannot post F11");
            Application.DoEvents();
        }

        static void Fullscreen(EditorWindow frame,EditorGrid grid) {
            var state = frame.WindowState;
            var normal = state == FormWindowState.Normal ? frame.Bounds : frame.RestoreBounds;
            var monitor = Screen.FromControl(frame).Bounds;
            var n = grid.Engine;
            SetFocus(grid.Handle);
            Eval(n,"vim.keymap.set('i','<F11>',function() vim.g.f11_received=true end)");
            ExpectImeMode(grid,"i","i",true,"enter Insert before F11");
            PressF11(grid);
            Check(frame.FormBorderStyle == FormBorderStyle.None && grid.RectangleToScreen(grid.ClientRectangle) == monitor,
                "fill the current monitor from "+state);
            PumpUntil(() => (bool)Rpc(n,"nvim_exec_lua","local w,h=...; return vim.o.columns==w and vim.o.lines==h",
                new object[]{grid.Columns,grid.Rows}),"resize the Neovim grid for fullscreen");
            PressF11(grid,true);
            Check(frame.FormBorderStyle == FormBorderStyle.None,"consume a held F11 without toggling again");
            PressF11(grid);
            var restored = frame.WindowState == FormWindowState.Normal ? frame.Bounds : frame.RestoreBounds;
            Check(frame.FormBorderStyle == FormBorderStyle.Sizable && frame.WindowState == state && restored == normal,
                "restore the "+state+" window after F11: "+normal+" -> "+frame.WindowState+" "+restored);
            Check(grid.Focused && (bool)Eval(n,"return vim.fn.mode()=='i' and not vim.g.f11_received"),
                "keep editor focus and Insert mode while consuming F11");
            ExpectImeMode(grid,"<Esc>","n",false,"return to Normal after the fullscreen test");
            PressF11(grid);
            Check(frame.FormBorderStyle == FormBorderStyle.None,"enter fullscreen in Normal mode before closing");
        }

        static void MousePointer(string dir) {
            using (var pointerFrame = new EditorWindow(Array.Empty<string>(),Path.Combine(dir,"pointer.json"))) {
                var pointerGrid = ShowTestWindow(pointerFrame,true);
                MousePointer(pointerFrame,pointerGrid);
                pointerGrid.Engine.Notify("nvim_command","qa!");
                PumpUntil(() => pointerFrame.IsDisposed,"close the pointer test window");
            }
        }

        static void AnchorPositions() {
            var area = new Rectangle(-1200,75,1001,801);
            var size = new Size(400,300);
            var x = new[]{-1180,-880,-619};
            var y = new[]{105,355,546};
            foreach (WindowAnchor anchor in Enum.GetValues(typeof(WindowAnchor))) {
                var actual = WindowPlacement.AnchoredLocation(area,size,anchor,new Point(20,30));
                Check(actual == new Point(x[(int)anchor%3],y[(int)anchor/3]),"apply inward offsets at "+anchor);
            }
            Check(WindowPlacement.AnchoredLocation(area,size,WindowAnchor.Center,new Point(-12,-25)) == new Point(-912,300),
                "move left and up from the center with negative offsets");
            Check(WindowPlacement.AnchoredLocation(area,size,WindowAnchor.BottomRight,new Point(Int32.MaxValue,Int32.MinValue)) ==
                new Point(area.Left,area.Bottom-size.Height),"clamp extreme offsets without overflowing");
        }

        static void StartupWindowSettings(string dir) {
            AnchorPositions();
            string path = Path.Combine(dir,"window-options.json");
            var store = new SettingsStore(path);
            Rectangle expected;
            using (var frame = new EditorWindow(Array.Empty<string>(),path)) {
                ShowTestWindow(frame);
                var gear = (Button)frame.Controls["CaptionSettings"];
                var area = Screen.FromControl(frame).WorkingArea;
                frame.Bounds = new Rectangle(area.Left+20,area.Top+30,480,320);
                var original = frame.Bounds;
                expected = new Rectangle(area.Left+35,area.Top+45,520,360);
                EditGuiSettings(frame,gear,false,dialog => {
                    var page = SelectSettingsTab(dialog,"Window");
                    Check(!page.Controls.Find("WindowX",true).Single().Visible,"hide coordinates when restoring the previous position");
                    page.Controls.Find("StartupPosition",true).Single().ContextMenuStrip.Items[2].PerformClick();
                    foreach (string field in new[]{"WindowWidth","WindowHeight"}) {
                        var units = page.Controls.Find(field+"Unit",true).Single().ContextMenuStrip.Items;
                        Check(units.Count == 4 && units[0].Text.StartsWith("前回") &&
                            units[2].Text.Contains(field == "WindowWidth" ? "列" : "行"),"offer independent units for "+field);
                        units[1].PerformClick();
                    }
                    page.Controls.Find("StartupState",true).Single().ContextMenuStrip.Items[2].PerformClick();
                    var x = page.Controls.Find("WindowX",true).Single();
                    var width = page.Controls.Find("WindowWidth",true).Single();
                    Check(x.Visible && width.Visible && x.Text == original.X.ToString() && width.Text == original.Width.ToString(),
                        "offer current normal bounds for fixed placement");
                    x.Text = "-123";
                    ((Button)page.Controls.Find("WindowXCurrent",true).Single()).PerformClick();
                    Check(x.Text == original.X.ToString(),"copy the current coordinates");
                    x.Text = expected.X.ToString();
                    page.Controls.Find("WindowY",true).Single().Text = expected.Y.ToString();
                    width.Text = expected.Width.ToString();
                    page.Controls.Find("WindowHeight",true).Single().Text = expected.Height.ToString();
                    SelectSettingsTab(dialog,"General");
                    Check(frame.Bounds == original && frame.WindowState == FormWindowState.Normal,
                        "leave the running editor untouched while editing startup options");
                    ((Button)dialog.AcceptButton).PerformClick();
                });
                var saved = store.Load().Preferences;
                Check(saved.FixedPosition == expected.Location && saved.Width.Unit == SizeUnit.Pixels && saved.Width.Value == expected.Width &&
                    saved.Height.Unit == SizeUnit.Pixels && saved.Height.Value == expected.Height &&
                    saved.State == StartupState.Maximized,"save fixed coordinates, size and state from another tab");
                frame.Close();
                PumpUntil(() => frame.IsDisposed,"close with different bounds from the fixed settings");
            }
            using (var frame = new EditorWindow(Array.Empty<string>(),path)) {
                ShowTestWindow(frame);
                Check(frame.WindowState == FormWindowState.Maximized,"force maximized startup after a normal close");
                frame.WindowState = FormWindowState.Normal;
                Check(frame.Bounds == expected,"use the specified placement after unmaximizing");
                EditGuiSettings(frame,(Button)frame.Controls["CaptionSettings"],false,dialog => {
                    var page = SelectSettingsTab(dialog,"Window");
                    page.Controls.Find("StartupPosition",true).Single().ContextMenuStrip.Items[1].PerformClick();
                    ((RadioButton)page.Controls.Find("AnchorTopLeft",true).Single()).PerformClick();
                    page.Controls.Find("AnchorOffsetX",true).Single().Text = "42";
                    ((Button)dialog.CancelButton).PerformClick();
                });
                var unchanged = store.Load().Preferences;
                Check(unchanged.Position == StartupPosition.Fixed && unchanged.Anchor == WindowAnchor.Center &&
                    unchanged.AnchorOffset.IsEmpty,"discard placement changes on cancel");
                EditGuiSettings(frame,(Button)frame.Controls["CaptionSettings"],false,dialog => {
                    var page = SelectSettingsTab(dialog,"Window");
                    page.Controls.Find("WindowWidthUnit",true).Single().ContextMenuStrip.Items[0].PerformClick();
                    page.Controls.Find("WindowHeightUnit",true).Single().ContextMenuStrip.Items[0].PerformClick();
                    Check(!page.Controls.Find("WindowWidth",true).Single().Visible,"hide dimensions for the previous size");
                    page.Controls.Find("StartupPosition",true).Single().ContextMenuStrip.Items[1].PerformClick();
                    ((RadioButton)page.Controls.Find("AnchorBottomRight",true).Single()).PerformClick();
                    page.Controls.Find("AnchorOffsetX",true).Single().Text = "20";
                    page.Controls.Find("AnchorOffsetY",true).Single().Text = "30";
                    page.Controls.Find("StartupState",true).Single().ContextMenuStrip.Items[1].PerformClick();
                    SelectSettingsTab(dialog,"General");
                    ((Button)dialog.AcceptButton).PerformClick();
                });
                var previous = store.Load().Preferences;
                Check(previous.Width.Unit == SizeUnit.Last && previous.Height.Unit == SizeUnit.Last,
                    "clear the specified size when returning to the previous size");
                frame.Close();
                PumpUntil(() => frame.IsDisposed,"close the fixed placement window");
            }
            using (var frame = new EditorWindow(Array.Empty<string>(),path)) {
                ShowTestWindow(frame);
                var area = Screen.FromControl(frame).WorkingArea;
                Check(frame.Size == expected.Size && frame.Right == area.Right-20 && frame.Bottom == area.Bottom-30,
                    "relaunch at the bottom right with saved offsets and the previous size");
                CloseWithoutPrompt(frame,"close the anchored window");
            }
            using (var form = new Form()) {
                var last = store.Load().Window;
                var area = Screen.FromControl(form).WorkingArea;
                var options = new Preferences { Position=StartupPosition.Anchor,State=StartupState.Normal };
                WindowPlacement.RestoreStartup(form,last,options);
                Check(form.Size == expected.Size && form.Left == area.Left+(area.Width-form.Width)/2 &&
                    form.Top == area.Top+(area.Height-form.Height)/2,"center the previous size");
                var fixedSize = new Size(460,310);
                var dimensions = new Preferences { Width=new WindowDimension(SizeUnit.Pixels,fixedSize.Width),
                    Height=new WindowDimension(SizeUnit.Pixels,fixedSize.Height) };
                WindowPlacement.RestoreStartup(form,last,dimensions);
                Check(form.Location == last.Value.Bounds.Location && form.Size == fixedSize,"restore position independently of size");
                dimensions.Position = StartupPosition.Anchor;
                dimensions.Anchor = WindowAnchor.TopRight;
                dimensions.AnchorOffset = new Point(16,24);
                WindowPlacement.RestoreStartup(form,last,dimensions);
                Check(form.Right == area.Right-16 && form.Top == area.Top+24 && form.Size == fixedSize,
                    "anchor after applying a fixed size");
            }
        }

        static void IndependentDimensions(string dir) {
            using (var form = new Form()) {
                var area = Screen.FromControl(form).WorkingArea;
                form.Bounds = new Rectangle(area.Left+10,area.Top+10,425,320);
                var last = WindowPlacement.Capture(form,false);
                var cell = new Size(8,16);
                var border = new Size(16,39);
                int[] widths = { 425,500,496,(area.Width+1)/2 };
                int[] heights = { 320,290,359,area.Height };
                int[] x = { 0,500,60,50 }, y = { 0,290,20,100 };
                for (int i=0; i<4; i++) for (int j=0; j<4; j++) {
                    var options = new Preferences { Width=new WindowDimension((SizeUnit)i,x[i]),
                        Height=new WindowDimension((SizeUnit)j,y[j]) };
                    WindowPlacement.RestoreStartup(form,last,options,cell,border);
                    Check(form.Width == widths[i] && form.Height == heights[j] && form.WindowState == FormWindowState.Normal,
                        "combine "+options.Width.Unit+" width with "+options.Height.Unit+" height");
                }
            }
            string path = Path.Combine(dir,"window-dimensions.json");
            string config = Path.Combine(dir,"dimensions.lua");
            File.WriteAllText(config,"vim.o.guifont='Consolas:h14'\nvim.o.linespace=3\n");
            var store = new SettingsStore(path);
            store.SavePreferences(new Preferences(),new Preferences {
                Width=new WindowDimension(SizeUnit.Cells,56),Height=new WindowDimension(SizeUnit.Cells,16),
                Position=StartupPosition.Anchor,Anchor=WindowAnchor.BottomRight });
            using (var frame = new EditorWindow(new[]{"-u",config},path)) {
                var grid = ShowTestWindow(frame);
                Check(grid.Columns == 56 && grid.Rows == 16 && (bool)Eval(grid.Engine,"return vim.o.columns==56 and vim.o.lines==16"),
                    "fit both grid dimensions after loading guifont and linespace: "+grid.Columns+"x"+grid.Rows);
                EditGuiSettings(frame,(Button)frame.Controls["CaptionSettings"],false,dialog => {
                    var page = SelectSettingsTab(dialog,"Window");
                    var width = page.Controls.Find("WindowWidth",true).Single();
                    var height = page.Controls.Find("WindowHeight",true).Single();
                    width.Text = "40";
                    ((Button)page.Controls.Find("WindowWidthCurrent",true).Single()).PerformClick();
                    Check(width.Text == "56","copy the current number of columns");
                    width.Text = "60";
                    var units = page.Controls.Find("WindowHeightUnit",true).Single().ContextMenuStrip.Items;
                    units[3].PerformClick();
                    height.Text = "100";
                    units[2].PerformClick();
                    Check(height.Text == "16" && width.Text == "60","keep edits independent when changing height units");
                    units[3].PerformClick();
                    ((Button)dialog.AcceptButton).PerformClick();
                });
                frame.Close();
                PumpUntil(() => frame.IsDisposed,"close the grid-sized window");
            }
            using (var frame = new EditorWindow(new[]{"-u",config},path)) {
                var grid = ShowTestWindow(frame);
                var area = Screen.FromControl(frame).WorkingArea;
                Check(grid.Columns == 60 && frame.Height == area.Height && frame.Right == area.Right &&
                    frame.WindowState == FormWindowState.Normal,"relaunch with columns and full work-area height at the right edge");
                frame.Close();
                PumpUntil(() => frame.IsDisposed,"close the mixed-unit window");
            }
            string maximized = Path.Combine(dir,"maximized-dimensions.json");
            new SettingsStore(maximized).SavePreferences(new Preferences(),new Preferences {
                Height=new WindowDimension(SizeUnit.Cells,17),State=StartupState.Maximized,
                Position=StartupPosition.Anchor,Anchor=WindowAnchor.BottomRight });
            using (var frame = new EditorWindow(new[]{"-u",config},maximized)) {
                int initialWidth = 0;
                frame.Load += (sender,e) => initialWidth = frame.Width;
                var grid = ShowTestWindow(frame);
                Check(frame.WindowState == FormWindowState.Maximized,"start maximized with independent normal dimensions");
                frame.WindowState = FormWindowState.Normal;
                var area = Screen.FromControl(frame).WorkingArea;
                Check(frame.Width == Math.Min(initialWidth,area.Width) && grid.Rows == 17 && frame.Bottom == area.Bottom,
                    "keep the initial width and 17 rows after maximizing without previous bounds: "+frame.Bounds+" rows="+grid.Rows);
                frame.Close();
                PumpUntil(() => frame.IsDisposed,"close the restored mixed-unit window");
            }
        }

        static void CloseWithoutPrompt(EditorWindow frame,string description) {
            bool flashed = false;
            frame.TextChanged += (s,e) => flashed |= frame.Text.StartsWith("終了の確認");
            frame.Close();
            PumpUntil(() => frame.IsDisposed,description);
            Check(!flashed,description+" without flashing the confirmation title");
        }

        static void DropAndPlacement(string dir) {
            string state = Path.Combine(dir,"placement","settings.json");
            Rectangle normal;
            using (var frame = new EditorWindow(Array.Empty<string>(),state)) {
                var grid = ShowTestWindow(frame,true);
                ImeModeChanges(grid);
                DropFiles(grid,dir);
                var area = Screen.FromControl(frame).WorkingArea;
                frame.Bounds = new Rectangle(area.X+25,area.Y+30,510,365);
                normal = frame.Bounds;
                Fullscreen(frame,grid);
                frame.Close();
                PumpUntil(() => (string)((Dictionary<string,object>)Rpc(grid.Engine,"nvim_get_mode"))["mode"] == "r?",
                    "ask before closing a window with unsaved dropped-session edits");
                grid.Engine.Input("<Esc>");
                PumpUntil(() => !frame.IsDisposed && !frame.Text.StartsWith("終了の確認"),"cancel the close");
                Check(frame.FormBorderStyle == FormBorderStyle.None,"remain fullscreen after cancelling an unsaved close");
                Check(!File.Exists(state),"save placement only when the window closes");
                grid.Engine.Notify("nvim_command","qa!");
                PumpUntil(() => frame.IsDisposed,"close the first window through Neovim");
            }
            new SettingsStore(state).SavePreferences(new Preferences(),new Preferences { CommandLineIme=false,RestoreInsertIme=true });
            using (var frame = new EditorWindow(Array.Empty<string>(),state)) {
                var grid = ShowTestWindow(frame);
                Check(frame.Bounds == normal && frame.WindowState == FormWindowState.Normal,"restore position and normal size on relaunch");
                RestoreInsertIme(grid);
                frame.WindowState = FormWindowState.Maximized;
                frame.WindowState = FormWindowState.Minimized;
                grid.Engine.Notify("nvim_command","qa!");
                PumpUntil(() => frame.IsDisposed,"close while minimized from maximized");
            }
            using (var frame = new EditorWindow(Array.Empty<string>(),state)) {
                var grid = ShowTestWindow(frame);
                Check(frame.WindowState == FormWindowState.Maximized,"relaunch maximized after closing while minimized");
                Fullscreen(frame,grid);
                frame.Close();
                PumpUntil(() => frame.IsDisposed,"close fullscreen after entering from maximized");
            }
            using (var frame = new EditorWindow(Array.Empty<string>(),state)) {
                ShowTestWindow(frame);
                Check(frame.FormBorderStyle == FormBorderStyle.Sizable && frame.WindowState == FormWindowState.Maximized,
                    "relaunch maximized with window borders after closing fullscreen");
                frame.WindowState = FormWindowState.Normal;
                Check(frame.Bounds == normal,"retain the normal bounds behind maximization");
                frame.Close();
                PumpUntil(() => frame.IsDisposed,"save normal bounds through the close button");
            }
            using (var frame = new Form()) {
                string legacy = Path.Combine(dir,"placement","window-state.txt");
                File.WriteAllText(legacy,"-30000 -30000 700 450 0");
                WindowPlacement.RestoreStartup(frame,WindowPlacement.ReadLegacy(legacy),new Preferences());
                Check(Screen.FromRectangle(frame.Bounds).WorkingArea.Contains(frame.Bounds),"recover a window from a disconnected monitor");
                File.WriteAllText(legacy,"incomplete");
                Check(!WindowPlacement.ReadLegacy(legacy).HasValue,"ignore an incomplete placement record");
            }
        }

        [STAThread] static int Main(string[] args) {
            int exitCode = 0;
            // A modal WinForms error dialog can block the run and still leave a successful exit code.
            Application.ThreadException += (sender,e) => {
                Console.Error.WriteLine(e.Exception);
                exitCode = 1;
                Application.ExitThread();
            };
            bool captionOnly = args.Length == 2 && args[1] == "--caption";
            if (captionOnly) {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
            }
            foreach (string part in new[]{"DATA","CONFIG","STATE","CACHE"})
                Environment.SetEnvironmentVariable("XDG_"+part+"_HOME",Path.Combine(args[0],part));
            Environment.SetEnvironmentVariable("NVIM_APPNAME","madobe-smoke");
            using (var dispatch = new Control()) {
                dispatch.CreateControl();
                dispatch.BeginInvoke((Action)(() => {
                    try {
                        if (captionOnly) {
                            IndependentDimensions(Directory.CreateDirectory(Path.Combine(args[0],"dpi")).FullName);
                            CaptionGeometryAndButtons(args[0]);
                            MousePointer(args[0]);
                        }
                        else {
                            SettingsPersistence(args[0]); Updates(args[0]); StartupErrors(args[0]); StartupPresentation(args[0]);
                            StartupWindowSettings(args[0]); IndependentDimensions(args[0]);
                            FontSettings(args[0]); ChangeGuiSettings(args[0]); Scrollbars(args[0]);
                            CachedRowScrolling(); JapaneseRowPixels(); InputDamage(false); InputDamage(true);
                            PresentationDamage(); ProgrammingLigatures(args[0]);
                            AttachToServer(args[0]); FontFamilyNames(); Candidates(); Editor(args[0]); IconFallback(args[0]);
                            StartupArguments(args[0]); DropAndPlacement(args[0]);
                        }
                    }
                    catch (Exception ex) { Console.Error.WriteLine(ex); exitCode = 1; }
                    finally { Application.ExitThread(); }
                }));
                Application.Run();
            }
            return exitCode;
        }
    }
}
