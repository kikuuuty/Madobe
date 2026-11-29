using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Madobe {
    // GDI draws the text and overlays. Direct2D presents the retained bitmap on WM_PAINT.
    internal sealed class WindowPresenter : IDisposable {
        [StructLayout(LayoutKind.Sequential)]
        struct TargetProperties {
            public int Type, Format, AlphaMode;
            public float DpiX, DpiY;
            public int Usage, MinLevel;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct WindowProperties { public IntPtr Window; public Size Size; public int PresentOptions; }
        [StructLayout(LayoutKind.Sequential)]
        struct Rect { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)]
        struct BitmapProperties { public int Format, AlphaMode; public float DpiX, DpiY; }
        [StructLayout(LayoutKind.Sequential)]
        struct BitmapHeader {
            public int HeaderSize, Width, Height;
            public ushort Planes, BitsPerPixel;
            public uint Compression, ImageSize;
            public int XPixelsPerMeter, YPixelsPerMeter;
            public uint ColorsUsed, ColorsImportant;
        }
        [StructLayout(LayoutKind.Sequential)]
        unsafe struct Paint {
            public IntPtr DC;
            public int Erase;
            public Rect Area;
            public int Restore, Update;
            public fixed byte Reserved[32];
        }
        [DllImport("user32")] static extern IntPtr BeginPaint(IntPtr hwnd,out Paint paint);
        [DllImport("user32")] static extern bool EndPaint(IntPtr hwnd,ref Paint paint);
        [DllImport("d2d1")] static extern int D2D1CreateFactory(int type,ref Guid iid,IntPtr options,out IntPtr factory);
        [DllImport("gdi32")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32")] static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32")] static extern IntPtr CreateDIBSection(IntPtr dc,ref BitmapHeader header,uint usage,out IntPtr bits,IntPtr section,uint offset);
        [DllImport("gdi32")] static extern IntPtr SelectObject(IntPtr dc,IntPtr obj);
        [DllImport("gdi32")] static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32")] static extern bool GdiFlush();
        // Slots in the Windows SDK's ID2D1Factory, ID2D1HwndRenderTarget and
        // ID2D1Bitmap interfaces, including their inherited methods.
        delegate int CreateTarget(IntPtr factory,ref TargetProperties props,ref WindowProperties window,out IntPtr target);
        delegate void BeginDraw(IntPtr target);
        delegate int EndDraw(IntPtr target,IntPtr tag1,IntPtr tag2);
        delegate int Resize(IntPtr target,ref Size size);
        delegate int CreateBitmap(IntPtr target,Size pixels,IntPtr data,uint pitch,ref BitmapProperties props,out IntPtr bitmap);
        delegate int CopyFromMemory(IntPtr bitmap,ref Rect dest,IntPtr data,uint pitch);
        delegate void DrawBitmap(IntPtr target,IntPtr bitmap,IntPtr dest,float opacity,int interpolation,IntPtr source);
        static T Method<T>(IntPtr instance,int slot) where T : class {
            var address = Marshal.ReadIntPtr(Marshal.ReadIntPtr(instance),slot*IntPtr.Size);
            return (T)(object)Marshal.GetDelegateForFunctionPointer(address,typeof(T));
        }
        IntPtr factory, target, bitmap;
        IntPtr frameDC, dib, previousBitmap, bits;
        BeginDraw begin;
        EndDraw end;
        Resize resize;
        CreateBitmap createBitmap;
        CopyFromMemory upload;
        DrawBitmap drawBitmap;
        Size size;
        bool unavailable, painting, resetPending;

        bool CreateTargetForWindow(IntPtr hwnd,Size next) {
            var factoryId = new Guid("06152247-6f50-465a-9245-118bfd3b6007");
            if (factory == IntPtr.Zero && D2D1CreateFactory(0,ref factoryId,IntPtr.Zero,out factory) < 0) return false;
            // BGRA8, opaque alpha and 96 DPI give the source and destination a 1:1 pixel mapping.
            var props = new TargetProperties { Format=87, AlphaMode=3, DpiX=96, DpiY=96 };
            var window = new WindowProperties { Window=hwnd, Size=next, PresentOptions=2 }; // IMMEDIATELY
            if (Method<CreateTarget>(factory,14)(factory,ref props,ref window,out target) < 0) return false;
            begin = Method<BeginDraw>(target,48);
            end = Method<EndDraw>(target,49);
            resize = Method<Resize>(target,58);
            createBitmap = Method<CreateBitmap>(target,4);
            drawBitmap = Method<DrawBitmap>(target,26);
            return true;
        }

        bool Prepare(IntPtr hwnd,IntPtr windowDC,Size next) {
            if (size == next) return true;
            ReleaseFrame();
            if (target == IntPtr.Zero) {
                if (!CreateTargetForWindow(hwnd,next)) return false;
            } else if (resize(target,ref next) < 0) return false;
            // A top-down DIB keeps ClearType and glyph positioning on the same GDI
            // path as WinForms. Only the dirty rectangle is uploaded on each paint.
            var header = new BitmapHeader { HeaderSize=40, Width=next.Width, Height=-next.Height, Planes=1, BitsPerPixel=32 };
            frameDC = CreateCompatibleDC(windowDC);
            if (frameDC == IntPtr.Zero) return false;
            dib = CreateDIBSection(windowDC,ref header,0,out bits,IntPtr.Zero,0);
            if (dib == IntPtr.Zero) return false;
            previousBitmap = SelectObject(frameDC,dib);
            if (previousBitmap == IntPtr.Zero) return false;
            var props = new BitmapProperties { Format=87, AlphaMode=3, DpiX=96, DpiY=96 };
            if (createBitmap(target,next,IntPtr.Zero,0,ref props,out bitmap) < 0) return false;
            upload = Method<CopyFromMemory>(bitmap,10);
            size = next;
            return true;
        }

        bool Present(Rectangle clip) {
            if (!GdiFlush()) return false;
            var dirty = new Rect { Left=clip.Left, Top=clip.Top, Right=clip.Right, Bottom=clip.Bottom };
            var source = IntPtr.Add(bits,(clip.Top*size.Width+clip.Left)*4);
            if (upload(bitmap,ref dirty,source,(uint)size.Width*4) < 0) return false;
            begin(target);
            drawBitmap(target,bitmap,IntPtr.Zero,1,0,IntPtr.Zero);
            return end(target,IntPtr.Zero,IntPtr.Zero) >= 0;
        }

        public bool PaintWindow(Control control,Action<PaintEventArgs> draw) {
            var next = control.ClientSize;
            if (unavailable || painting || next.Width <= 0 || next.Height <= 0) return false;
            IntPtr hwnd = control.Handle;
            Paint paint;
            if (BeginPaint(hwnd,out paint) == IntPtr.Zero) return false;
            bool ok = false, hadFrame = !size.IsEmpty;
            painting = true;
            try {
                var clip = size != next ? control.ClientRectangle :
                    Rectangle.Intersect(control.ClientRectangle,Rectangle.FromLTRB(paint.Area.Left,paint.Area.Top,paint.Area.Right,paint.Area.Bottom));
                if (clip.Width <= 0 || clip.Height <= 0) return true;
                if (Prepare(hwnd,paint.DC,next)) {
                    using (var g = Graphics.FromHdc(frameDC))
                    using (var e = new PaintEventArgs(g,clip)) {
                        g.SetClip(clip);
                        draw(e);
                    }
                    if (resetPending) return true; // A Paint handler destroyed or recreated the HWND.
                    ok = Present(clip);
                }
            } finally {
                EndPaint(hwnd,ref paint);
                painting = false;
                if (resetPending) Dispose();
            }
            if (!ok) {
                // Repaint this frame with WinForms. A previously working device
                // gets a fresh target on the next paint after device loss.
                Dispose();
                unavailable = !hadFrame;
                control.Invalidate();
            }
            return ok;
        }
        void ReleaseFrame() {
            if (bitmap != IntPtr.Zero) { Marshal.Release(bitmap); bitmap = IntPtr.Zero; }
            if (previousBitmap != IntPtr.Zero) { SelectObject(frameDC,previousBitmap); previousBitmap = IntPtr.Zero; }
            if (dib != IntPtr.Zero) { DeleteObject(dib); dib = IntPtr.Zero; }
            if (frameDC != IntPtr.Zero) { DeleteDC(frameDC); frameDC = IntPtr.Zero; }
            size = Size.Empty;
        }
        public void Dispose() {
            if (painting) { resetPending = true; return; }
            ReleaseFrame();
            if (target != IntPtr.Zero) { Marshal.Release(target); target = IntPtr.Zero; }
            if (factory != IntPtr.Zero) { Marshal.Release(factory); factory = IntPtr.Zero; }
            unavailable = false;
            resetPending = false;
        }
    }
}
