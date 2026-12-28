using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Madobe {
    // Keep the last frame in a top-down DIB. GDI draws both text and overlays,
    // so either presentation path can use the same damaged rectangles.
    internal sealed partial class WindowPresenter : IDisposable {
        [StructLayout(LayoutKind.Sequential)]
        struct Rect { public int Left, Top, Right, Bottom; }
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
        [DllImport("user32")] static extern int GetUpdateRgn(IntPtr hwnd,IntPtr region,bool erase);
        [DllImport("gdi32")] static extern IntPtr CreateRectRgn(int left,int top,int right,int bottom);
        [DllImport("gdi32")] static extern int GetRegionData(IntPtr region,int bytes,[Out] int[] data);
        [DllImport("gdi32")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32")] static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32")] static extern IntPtr CreateDIBSection(IntPtr dc,ref BitmapHeader header,uint usage,out IntPtr bits,IntPtr section,uint offset);
        [DllImport("gdi32")] static extern IntPtr SelectObject(IntPtr dc,IntPtr obj);
        [DllImport("gdi32")] static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32")] static extern bool GdiFlush();
        [DllImport("gdi32")] static extern bool BitBlt(IntPtr dst,int x,int y,int width,int height,
            IntPtr src,int sx,int sy,int operation);
        IntPtr frameDC, dib, previousBitmap, damage, bits;
        FlipPresenter flip;
        bool useFlip;

        // RGNDATAHEADER followed by up to eight RECTs. For fragmented
        // damage, paint the bounding box once instead.
        const int MaxAreas = 8, HeaderInts = 8, RectInts = 4;
        readonly Rectangle[] areas = new Rectangle[MaxAreas];
        readonly int[] regionData = new int[HeaderInts+RectInts*MaxAreas];
        Size size;
        bool unavailable, painting, resetPending;
        Graphics frameGraphics;
        object frameIdentity;

        // A print or DrawToBitmap can use the same grid without drawing into our DIB.
        internal object FrameFor(Graphics target) {
            return target == frameGraphics ? frameIdentity : null;
        }

        public void EnableFlip() { useFlip = true; }

        void ReleaseFlip() {
            if (flip == null) return;
            flip.Dispose();
            flip = null;
        }

        bool Present(IntPtr hwnd,int count) {
            if (!useFlip) return false;
            // Limit the pair of additional BGRA buffers to 32 MiB. Large
            // scrolling windows are faster when GDI transfers the DIB directly.
            if ((long)size.Width*size.Height > 4*1024*1024) {
                ReleaseFlip();
                return false;
            }
            if (flip == null) flip = new FlipPresenter();
            try {
                if (GdiFlush() && flip.Present(hwnd,size,bits,areas,count)) return true;
            } catch (DllNotFoundException) { }
              catch (EntryPointNotFoundException) { }
              catch (System.ComponentModel.Win32Exception) { }
            ReleaseFlip();
            useFlip = false;
            return false;
        }

        bool Prepare(IntPtr windowDC,Size next) {
            if (size == next) return true;
            ReleaseFrame();
            var header = new BitmapHeader { HeaderSize=40, Width=next.Width, Height=-next.Height, Planes=1, BitsPerPixel=32 };
            frameDC = CreateCompatibleDC(windowDC);
            if (frameDC == IntPtr.Zero) return false;
            dib = CreateDIBSection(windowDC,ref header,0,out bits,IntPtr.Zero,0);
            if (dib == IntPtr.Zero) return false;
            previousBitmap = SelectObject(frameDC,dib);
            if (previousBitmap == IntPtr.Zero) return false;
            frameIdentity = new object();
            size = next;
            return true;
        }

        int DamageRects(IntPtr hwnd) {
            if (damage == IntPtr.Zero) damage = CreateRectRgn(0,0,0,0);
            if (damage == IntPtr.Zero || GetUpdateRgn(hwnd,damage,false) != 3) return 0; // COMPLEXREGION
            int bytes = GetRegionData(damage,regionData.Length*sizeof(int),regionData);
            int count = regionData[2]; // RGNDATAHEADER.nCount
            if (count < 2 || count > MaxAreas || bytes != (HeaderInts+RectInts*count)*sizeof(int)) return 0;
            for (int i=0; i<count; i++) {
                int p = HeaderInts+RectInts*i;
                areas[i] = Rectangle.FromLTRB(regionData[p],regionData[p+1],regionData[p+2],regionData[p+3]);
                // The software upload reads the DIB directly, without DC clipping.
                if (areas[i].Width <= 0 || areas[i].Height <= 0 ||
                    !new Rectangle(Point.Empty,size).Contains(areas[i])) return 0;
            }
            return count;
        }

        public bool PaintWindow(Control control,Action<PaintEventArgs> draw) {
            var next = control.ClientSize;
            if (unavailable || painting || next.Width <= 0 || next.Height <= 0) return false;
            IntPtr hwnd = control.Handle;
            // BeginPaint validates the update region. Keep disjoint edits
            // (typically the input line and the status line) separate.
            int count = size == next ? DamageRects(hwnd) : 0;
            Paint paint;
            if (BeginPaint(hwnd,out paint) == IntPtr.Zero) return false;
            bool ok = false, hadFrame = !size.IsEmpty;
            painting = true;
            try {
                var clip = size != next ? control.ClientRectangle :
                    Rectangle.Intersect(control.ClientRectangle,Rectangle.FromLTRB(paint.Area.Left,paint.Area.Top,paint.Area.Right,paint.Area.Bottom));
                if (clip.Width <= 0 || clip.Height <= 0) return true;
                if (Prepare(paint.DC,next)) {
                    if (count == 0) {
                        areas[0] = clip;
                        count = 1;
                    }
                    using (var g = Graphics.FromHdc(frameDC)) {
                        frameGraphics = g;
                        for (int i=0; i<count; i++) {
                            var area = areas[i];
                            using (var e = new PaintEventArgs(g,area)) {
                                g.SetClip(area);
                                draw(e);
                            }
                            if (resetPending) return true; // A Paint handler recreated the HWND.
                        }
                    }
                    if (Present(hwnd,count)) return true;
                    for (int i=0; i<count; i++) {
                        var area = areas[i];
                        ok = BitBlt(paint.DC,area.Left,area.Top,area.Width,area.Height,
                            frameDC,area.Left,area.Top,0x00cc0020); // SRCCOPY
                        if (!ok) break;
                    }
                    ok = ok && GdiFlush();
                }
            } finally {
                frameGraphics = null;
                EndPaint(hwnd,ref paint);
                painting = false;
                if (resetPending) Dispose();
            }
            if (!ok) {
                // Retry after losing an existing buffer. Fall back to WinForms
                // if we cannot allocate or present even the first frame.
                Dispose();
                unavailable = !hadFrame;
                control.Invalidate();
            }
            return ok;
        }
        void ReleaseFrame() {
            if (previousBitmap != IntPtr.Zero) { SelectObject(frameDC,previousBitmap); previousBitmap = IntPtr.Zero; }
            if (dib != IntPtr.Zero) { DeleteObject(dib); dib = IntPtr.Zero; }
            if (frameDC != IntPtr.Zero) { DeleteDC(frameDC); frameDC = IntPtr.Zero; }
            size = Size.Empty;
        }
        public void Dispose() {
            if (painting) { resetPending = true; return; }
            ReleaseFlip();
            ReleaseFrame();
            if (damage != IntPtr.Zero) { DeleteObject(damage); damage = IntPtr.Zero; }
            unavailable = false;
            resetPending = false;
        }
    }
}
