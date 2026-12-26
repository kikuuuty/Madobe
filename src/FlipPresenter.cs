using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Madobe {
    // GDI still renders the whole editor into the retained DIB. Submit its
    // changed pixels to the compositor without waiting for GDI redirection.
    internal sealed unsafe class FlipPresenter : NativeWindow, IDisposable {
        [DllImport("user32")]
        static extern bool SetWindowPos(IntPtr hwnd,IntPtr insertAfter,int x,int y,int width,int height,int flags);
        [StructLayout(LayoutKind.Sequential)]
        struct SwapChainDesc {
            public int Width, Height, RefreshNumerator, RefreshDenominator, Format, Scanline, Scaling;
            public int Samples, Quality, Usage, Buffers;
            public IntPtr Window;
            public int Windowed, Effect, Flags;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct PresentParameters {
            public int Count;
            public Rect* Areas;
            public IntPtr ScrollRect, ScrollOffset;
        }
        struct Rect { public int Left, Top, Right, Bottom; }
        struct Box { public int Left, Top, Front, Right, Bottom, Back; }

        [DllImport("d3d11.dll")]
        static extern int D3D11CreateDeviceAndSwapChain(IntPtr adapter,int driver,IntPtr software,int flags,
            IntPtr levels,int count,int sdk,ref SwapChainDesc desc,out IntPtr chain,out IntPtr device,
            IntPtr level,out IntPtr context);
        delegate int GetBuffer(IntPtr self,int index,ref Guid iid,out IntPtr texture);
        delegate int ResizeBuffers(IntPtr self,int count,int width,int height,int format,int flags);
        delegate void UpdateSubresource(IntPtr self,IntPtr texture,int index,ref Box box,IntPtr data,int pitch,int depth);
        delegate int Present1(IntPtr self,int interval,int flags,ref PresentParameters parameters);

        static T Method<T>(IntPtr instance,int slot) where T : class {
            IntPtr address = Marshal.ReadIntPtr(Marshal.ReadIntPtr(instance),slot*IntPtr.Size);
            return (T)(object)Marshal.GetDelegateForFunctionPointer(address,typeof(T));
        }

        IntPtr chain, device, context, texture;
        GetBuffer getBuffer;
        ResizeBuffers resize;
        UpdateSubresource update;
        Present1 present;
        Size size;
        bool fullFrame;

        bool Create(IntPtr hwnd,Size next) {
            // Windows stops redirecting GDI writes on a flip-model HWND, even
            // after releasing its swap chain. Keep the grid's input HWND intact.
            const int Child = 0x40000000, Disabled = 0x08000000, Visible = 0x10000000;
            const int Transparent = 0x20, NoParentNotify = 4, NoRedirectionBitmap = 0x00200000;
            CreateHandle(new CreateParams { Parent=hwnd, Width=next.Width, Height=next.Height,
                Style=Child | Disabled | Visible, ExStyle=Transparent | NoParentNotify | NoRedirectionBitmap });
            // Use the software driver. Only the grid's UI thread submits frames.
            const int Warp = 5, Bgra8 = 87, RenderTarget = 0x20, FlipSequential = 3, SingleThreaded = 1;
            var desc = new SwapChainDesc { Width=next.Width, Height=next.Height, Format=Bgra8,
                Samples=1, Usage=RenderTarget, Buffers=2, Window=Handle, Windowed=1, Effect=FlipSequential };
            IntPtr swap;
            if (D3D11CreateDeviceAndSwapChain(IntPtr.Zero,Warp,IntPtr.Zero,SingleThreaded,IntPtr.Zero,0,7,
                ref desc,out swap,out device,IntPtr.Zero,out context) < 0) return false;
            var iid = new Guid("790a45f7-0d42-4876-983a-0a55cfe6f4aa"); // IDXGISwapChain1
            try {
                if (Marshal.QueryInterface(swap,ref iid,out chain) < 0) return false;
            } finally { Marshal.Release(swap); }
            // Slots include IUnknown and inherited methods in the SDK vtables
            // (IDXGISwapChain1 in dxgi1_2.h and ID3D11DeviceContext in d3d11.h).
            getBuffer = Method<GetBuffer>(chain,9);
            resize = Method<ResizeBuffers>(chain,13);
            present = Method<Present1>(chain,22);
            update = Method<UpdateSubresource>(context,48); // ID3D11DeviceContext
            return true;
        }

        bool Prepare(IntPtr hwnd,Size next) {
            if (chain == IntPtr.Zero) {
                if (!Create(hwnd,next)) return false;
            } else {
                if (!SetWindowPos(Handle,IntPtr.Zero,0,0,next.Width,next.Height,0x14)) return false;
                Release(ref texture);
                if (resize(chain,0,next.Width,next.Height,0,0) < 0) return false;
            }
            var iid = new Guid("6f15aaf2-d208-4e89-9ab4-489535d34f9c"); // ID3D11Texture2D
            if (getBuffer(chain,0,ref iid,out texture) < 0) return false;
            size = next;
            fullFrame = true;
            return true;
        }

        public bool Present(IntPtr hwnd,Size next,IntPtr pixels,Rectangle[] areas,int count) {
            if (size != next && !Prepare(hwnd,next)) return false;
            if (fullFrame) count = 1;
            Rect* rects = stackalloc Rect[count];
            int pitch = size.Width*4;
            for (int i=0; i<count; i++) {
                Rectangle r = fullFrame ? new Rectangle(Point.Empty,size) : areas[i];
                rects[i] = new Rect { Left=r.Left, Top=r.Top, Right=r.Right, Bottom=r.Bottom };
                var box = new Box { Left=r.Left, Top=r.Top, Front=0, Right=r.Right, Bottom=r.Bottom, Back=1 };
                update(context,texture,0,ref box,pixels+r.Top*pitch+r.Left*4,pitch,0);
            }
            // Present exactly the pixels uploaded above. After occlusion the
            // next frame must initialize the entire surface again.
            var parameters = new PresentParameters { Count=count, Areas=rects };
            int result = present(chain,0,0,ref parameters);
            fullFrame = result != 0;
            return result >= 0;
        }

        static void Release(ref IntPtr p) {
            if (p != IntPtr.Zero) { Marshal.Release(p); p = IntPtr.Zero; }
        }
        public void Dispose() {
            Release(ref texture);
            Release(ref chain);
            Release(ref context);
            Release(ref device);
            if (Handle != IntPtr.Zero) DestroyHandle();
            size = Size.Empty;
        }
    }
}
