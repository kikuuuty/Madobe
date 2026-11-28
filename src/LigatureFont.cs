using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;

namespace Madobe {
    // Shape single-cell ASCII runs with the same GDI font used by TextRenderer.
    internal sealed class LigatureFont : IDisposable {
        [StructLayout(LayoutKind.Sequential)] struct Item { public int Start, Analysis; }
        [StructLayout(LayoutKind.Sequential)] struct Feature { public uint Tag; public int Enabled; }
        [StructLayout(LayoutKind.Sequential)] unsafe struct Features { public Feature* Records; public int Count; }
        [StructLayout(LayoutKind.Sequential)] struct Rect { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential,Size=60)] struct TextMetrics { public int Height, Ascent; }

        [DllImport("usp10",CharSet=CharSet.Unicode,ExactSpelling=true)]
        static extern int ScriptItemizeOpenType(string text,int length,int capacity,IntPtr control,IntPtr state,
            [Out] Item[] items,[Out] uint[] tags,out int count);
        [DllImport("usp10",CharSet=CharSet.Unicode,ExactSpelling=true)]
        static extern unsafe int ScriptShapeOpenType(IntPtr dc,ref IntPtr cache,ref int analysis,uint script,uint language,
            ref int rangeLength,Features** features,int ranges,string text,int length,int capacity,
            [Out] ushort[] clusters,[Out] ushort[] charProps,[Out] ushort[] glyphs,[Out] uint[] glyphProps,out int count);
        [DllImport("usp10",CharSet=CharSet.Unicode,ExactSpelling=true)]
        static extern unsafe int ScriptPlaceOpenType(IntPtr dc,ref IntPtr cache,ref int analysis,uint script,uint language,
            ref int rangeLength,Features** features,int ranges,string text,ushort[] clusters,ushort[] charProps,int length,
            ushort[] glyphs,uint[] glyphProps,int count,[Out] int[] advances,[Out] Point[] offsets,IntPtr abc);
        [DllImport("usp10")] static extern int ScriptTextOut(IntPtr dc,ref IntPtr cache,int x,int y,uint options,
            ref Rect clip,ref int analysis,IntPtr reserved,int reservedLength,ushort[] glyphs,int count,int[] advances,
            IntPtr justified,Point[] offsets);
        [DllImport("usp10")] static extern int ScriptFreeCache(ref IntPtr cache);
        [DllImport("gdi32",CharSet=CharSet.Unicode)] static extern uint GetGlyphIndicesW(IntPtr dc,string text,int length,[Out] ushort[] glyphs,uint flags);
        [DllImport("gdi32")] static extern bool GetTextMetricsW(IntPtr dc,out TextMetrics metrics);
        [DllImport("gdi32")] static extern IntPtr SelectObject(IntPtr dc,IntPtr obj);
        [DllImport("gdi32")] static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32")] static extern int SaveDC(IntPtr dc);
        [DllImport("gdi32")] static extern bool RestoreDC(IntPtr dc,int saved);
        [DllImport("gdi32")] static extern uint SetTextColor(IntPtr dc,int rgb);
        [DllImport("gdi32")] static extern int SetBkMode(IntPtr dc,int mode);
        [DllImport("gdi32")] static extern uint SetTextAlign(IntPtr dc,uint align);

        internal sealed class Run {
            readonly LigatureFont font;
            internal readonly ushort[] Glyphs;
            internal readonly int[] Advances;
            internal readonly Point[] Offsets;
            internal int Analysis;
            internal Run(LigatureFont font,ushort[] glyphs,int[] advances,Point[] offsets,int analysis) {
                this.font = font;
                Glyphs = glyphs; Advances = advances; Offsets = offsets; Analysis = analysis;
            }
            public bool Draw(Graphics g,Rectangle bounds,Rectangle clip,Color ink) {
                return font.Draw(g,this,bounds,clip,ink);
            }
        }
        static readonly int latinAnalysis;
        static readonly uint latinTag;
        static LigatureFont() {
            var items = new Item[3];
            var tags = new uint[3];
            int count;
            if (ScriptItemizeOpenType("a",1,items.Length,IntPtr.Zero,IntPtr.Zero,items,tags,out count) == 0 && count == 1) {
                latinAnalysis = items[0].Analysis;
                latinTag = tags[0];
            }
        }

        readonly IntPtr font;
        IntPtr cache;
        TextMetrics metrics;
        readonly Dictionary<string,Run> runs = new Dictionary<string,Run>();
        public LigatureFont(Font face) {
            // WinForms TextRenderer rounds fractional pixel heights up when creating its GDI font.
            using (var pixels = new Font(face.FontFamily,(float)Math.Ceiling(face.Size),face.Style,GraphicsUnit.Pixel,face.GdiCharSet))
                font = pixels.ToHfont();
        }

        public Run Shape(Graphics g,string text,int cellWidth) {
            if (latinAnalysis == 0 || text.Length < 2 || text.Length > 32767) return null;
            Run run;
            if (runs.TryGetValue(text,out run)) return run;
            var dc = g.GetHdc();
            var previous = SelectObject(dc,font);
            try {
                if (previous == IntPtr.Zero || (metrics.Height == 0 && !GetTextMetricsW(dc,out metrics))) return null;
                run = Shape(dc,text,cellWidth);
            } finally { if (previous != IntPtr.Zero) SelectObject(dc,previous); g.ReleaseHdc(dc); }
            if (runs.Count >= 256) runs.Clear();
            runs.Add(text,run);
            return run;
        }

        unsafe Run Shape(IntPtr dc,string text,int cellWidth) {
            int length = text.Length, capacity = length + length/2 + 16, count;
            var clusters = new ushort[length];
            var charProps = new ushort[length];
            var glyphs = new ushort[capacity];
            var glyphProps = new uint[capacity];
            int analysis = latinAnalysis;
            Feature* records = stackalloc Feature[3];
            records[0] = new Feature { Tag=0x746c6163, Enabled=1 }; // calt
            records[1] = new Feature { Tag=0x6167696c, Enabled=1 }; // liga
            records[2] = new Feature { Tag=0x67696c63, Enabled=1 }; // clig
            var features = new Features { Records=records, Count=3 };
            Features* range = &features;
            int result = ScriptShapeOpenType(dc,ref cache,ref analysis,latinTag,0,ref length,&range,1,text,length,capacity,
                clusters,charProps,glyphs,glyphProps,out count);
            if (result != 0 || count == 0) return null;

            // Contextual alternates can change glyphs without changing their count (Fira Code).
            var nominal = new ushort[length];
            if (GetGlyphIndicesW(dc,text,length,nominal,1) == UInt32.MaxValue || Array.IndexOf(nominal,(ushort)0xffff) >= 0) return null;
            bool substituted = count != length;
            for (int i=0; !substituted && i<length; i++) substituted = nominal[i] != glyphs[i];
            if (!substituted) return null;

            var advances = new int[count];
            var offsets = new Point[count];
            if (ScriptPlaceOpenType(dc,ref cache,ref analysis,latinTag,0,ref length,&range,1,text,clusters,charProps,
                length,glyphs,glyphProps,count,advances,offsets,IntPtr.Zero) != 0) return null;
            // Keep native glyph offsets within each cluster, and start the next one on its Neovim cell.
            for (int start=0; start<length;) {
                int end = start+1;
                while (end<length && clusters[end] == clusters[start]) end++;
                int first = clusters[start], limit = end<length ? clusters[end] : count;
                if (first >= limit || limit > count) return null;
                int natural = 0;
                for (int i=first; i<limit; i++) natural += advances[i];
                advances[limit-1] += (end-start)*cellWidth-natural;
                start = end;
            }
            Array.Resize(ref glyphs,count);
            return new Run(this,glyphs,advances,offsets,analysis);
        }

        bool Draw(Graphics g,Run run,Rectangle bounds,Rectangle clip,Color ink) {
            clip.Intersect(Rectangle.Ceiling(g.VisibleClipBounds));
            if (clip.Width <= 0 || clip.Height <= 0) return true;
            var nativeClip = new Rect { Left=clip.Left, Top=clip.Top, Right=clip.Right, Bottom=clip.Bottom };
            var dc = g.GetHdc();
            int saved = SaveDC(dc);
            try {
                if (saved == 0 || SelectObject(dc,font) == IntPtr.Zero) return false;
                SetTextColor(dc,ColorTranslator.ToWin32(ink));
                SetBkMode(dc,1); // TRANSPARENT
                SetTextAlign(dc,24); // TA_BASELINE
                int baseline = bounds.Top+(bounds.Height-metrics.Height)/2+metrics.Ascent;
                return ScriptTextOut(dc,ref cache,bounds.Left,baseline,4,ref nativeClip,ref run.Analysis,IntPtr.Zero,0,
                    run.Glyphs,run.Glyphs.Length,run.Advances,IntPtr.Zero,run.Offsets) == 0;
            } finally { if (saved != 0) RestoreDC(dc,saved); g.ReleaseHdc(dc); }
        }
        public void Dispose() { ScriptFreeCache(ref cache); DeleteObject(font); }
    }
}
