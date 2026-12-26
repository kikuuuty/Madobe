using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Media = System.Windows.Media;

// WinForms owns the process DPI policy. Font lookup must not change it.
[assembly: System.Windows.Media.DisableDpiAwareness]

namespace Madobe {
    internal sealed class FontChoice {
        internal const string DefaultFamily = "Consolas";
        internal const int DefaultPoints = 12, MinPoints = 4, MaxPoints = 96;
        internal string Name;
        internal float? Points;
        internal bool Missing;

        internal string ToOption() {
            return Name.Replace("\\","\\\\").Replace(",","\\,") +
                (Points.HasValue ? ":h"+Points.Value.ToString(CultureInfo.InvariantCulture) : "");
        }

        static string InstalledFamily(string name) {
            try { using (var installed = new FontFamily(name)) return installed.Name; }
            catch (ArgumentException) { return null; }
        }

        static string TypographicFamily(string name) {
            try {
                // A leading # selects the system collection. Treat the option as a literal family name.
                var typeface = new Media.Typeface("#"+Uri.EscapeDataString(name));
                Media.GlyphTypeface face;
                if (!typeface.TryGetGlyphTypeface(out face)) return null;
                // Typeface can match a shorter family and interpret the remaining words as a style.
                if (!typeface.FontFamily.FamilyNames.Values.Contains(name,StringComparer.OrdinalIgnoreCase)) return null;
                foreach (string win32Name in face.Win32FamilyNames.Values) {
                    string installed = InstalledFamily(win32Name);
                    if (installed != null) return installed;
                }
            } catch (FormatException) { } // Invalid name or font data: try the next configured candidate.
            return null;
        }

        static IEnumerable<string> FontChoices(string value) {
            var choice = new StringBuilder();
            for (int i=0; i<value.Length; i++) {
                char c = value[i];
                if (c == ',') {
                    yield return choice.ToString();
                    choice.Clear();
                } else {
                    if (c == '\\' && i+1<value.Length && (value[i+1] == ',' || value[i+1] == ' ' || value[i+1] == '\\'))
                        c = value[++i];
                    choice.Append(c);
                }
            }
            yield return choice.ToString();
        }

        static float? ParsePoints(string[] parts) {
            float? points = null;
            for (int i=1; i<parts.Length; i++) {
                float h;
                if (parts[i].StartsWith("h") && Single.TryParse(parts[i].Substring(1),
                    NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out h) && !Single.IsNaN(h))
                    points = Math.Max(MinPoints,Math.Min(MaxPoints,h));
            }
            return points;
        }

        internal static IEnumerable<FontChoice> Parse(string value) {
            var choices = FontChoices(value).Select(choice => choice.Split(':'))
                .Where(parts => !String.IsNullOrWhiteSpace(parts[0])).ToArray();
            var points = Array.ConvertAll(choices,ParsePoints);
            // A lone size on the last candidate applies to the entire list, as in Neovide.
            float? sharedPoints = choices.Length > 1 && !points.Take(points.Length-1).Any(size => size.HasValue)
                ? points[points.Length-1] : null;
            for (int i=0; i<choices.Length; i++) {
                string candidate = choices[i][0].Trim();
                string name = InstalledFamily(candidate) ?? TypographicFamily(candidate);
                if (name == null && candidate.IndexOf('_') >= 0) {
                    string spaced = candidate.Replace('_',' ');
                    name = InstalledFamily(spaced) ?? TypographicFamily(spaced);
                }
                yield return new FontChoice { Name = name ?? candidate, Missing = name == null, Points = points[i] ?? sharedPoints };
            }
        }
    }

    internal sealed class GridFont : IDisposable {
        public readonly Dictionary<FontStyle,Font> Faces = new Dictionary<FontStyle,Font>();
        readonly Dictionary<FontStyle,Media.GlyphTypeface> glyphFaces = new Dictionary<FontStyle,Media.GlyphTypeface>();
        readonly Dictionary<FontStyle,LigatureFont> ligatureFonts = new Dictionary<FontStyle,LigatureFont>();
        readonly string fontFile;
        PrivateFontCollection privateFonts;
        FontFamily privateFamily;
        Media.GlyphTypeface privateFace;
        IntPtr privateGdiFont;
        readonly string family;
        public float? Points { get; private set; }

        public GridFont(string fontFile = null) { this.fontFile = fontFile; }
        public GridFont(FontChoice choice) {
            family = choice.Name;
            Points = choice.Points;
        }

        public void Rebuild(float dpi,float defaultPoints,string defaultFamily = null) {
            ClearFaces();
            float pixels = (Points ?? defaultPoints) * dpi / 72f;
            var styles = new[]{FontStyle.Regular,FontStyle.Bold,FontStyle.Italic,FontStyle.Bold|FontStyle.Italic};
            if (fontFile != null) {
                if (privateFamily == null && File.Exists(fontFile)) LoadPrivateFont();
                if (privateFamily != null)
                    foreach (var style in styles) Faces[style] = new Font(privateFamily,pixels,style,GraphicsUnit.Pixel);
                return;
            }
            string name = family ?? defaultFamily;
            if (name == null) return;
            foreach (var style in styles) Faces[style] = new Font(name,pixels,style,GraphicsUnit.Pixel);
        }

        [DllImport("gdi32.dll")]
        static extern IntPtr AddFontMemResourceEx(byte[] data,uint length,IntPtr reserved,out uint count);
        [DllImport("gdi32.dll")]
        static extern bool RemoveFontMemResourceEx(IntPtr font);

        void LoadPrivateFont() {
            var collection = new PrivateFontCollection();
            try {
                var face = new Media.GlyphTypeface(new Uri(fontFile));
                collection.AddFontFile(fontFile);
                byte[] data = File.ReadAllBytes(fontFile);
                var loadedFamily = collection.Families.FirstOrDefault();
                if (loadedFamily == null) return;
                // TextRenderer needs a process-private GDI registration for this FontFamily.
                uint count;
                privateGdiFont = AddFontMemResourceEx(data,(uint)data.Length,IntPtr.Zero,out count);
                if (privateGdiFont == IntPtr.Zero) {
                    loadedFamily.Dispose();
                    return;
                }
                privateFamily = loadedFamily;
                privateFace = face;
                privateFonts = collection;
            } catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (FormatException) { }
            catch (ArgumentException) { }
            finally { if (privateFonts == null) collection.Dispose(); }
        }

        Media.GlyphTypeface GlyphFace(FontStyle style) {
            if (privateFace != null) return privateFace;
            Media.GlyphTypeface face;
            if (!glyphFaces.TryGetValue(style,out face)) {
                var familyName = Faces[style].Name;
                var typeface = new Media.Typeface(new Media.FontFamily("#"+Uri.EscapeDataString(familyName)),
                    (style & FontStyle.Italic) != 0 ? System.Windows.FontStyles.Italic : System.Windows.FontStyles.Normal,
                    (style & FontStyle.Bold) != 0 ? System.Windows.FontWeights.Bold : System.Windows.FontWeights.Normal,
                    System.Windows.FontStretches.Normal);
                try { typeface.TryGetGlyphTypeface(out face); }
                catch (FormatException) { face = null; }
                glyphFaces[style] = face;
            }
            return face;
        }

        public bool HasGlyph(FontStyle style,int scalar) {
            var face = GlyphFace(style);
            ushort glyph;
            return face != null && face.CharacterToGlyphMap.TryGetValue(scalar,out glyph) && glyph != 0;
        }

        public LigatureFont Ligatures(FontStyle style) {
            LigatureFont shaper;
            if (!ligatureFonts.TryGetValue(style,out shaper)) ligatureFonts[style] = shaper = new LigatureFont(Faces[style]);
            return shaper;
        }

        void ClearFaces() {
            foreach (var shaper in ligatureFonts.Values) shaper.Dispose();
            ligatureFonts.Clear();
            glyphFaces.Clear();
            foreach (var font in Faces.Values) font.Dispose();
            Faces.Clear();
        }
        public void Dispose() {
            ClearFaces();
            if (privateFamily != null) privateFamily.Dispose();
            if (privateFonts != null) privateFonts.Dispose();
            if (privateGdiFont != IntPtr.Zero) {
                RemoveFontMemResourceEx(privateGdiFont);
                privateGdiFont = IntPtr.Zero;
            }
        }
    }

    internal sealed class GridFontSet : IDisposable {
        GridFont[] configured = new[]{new GridFont()};
        string option = "";
        readonly GridFont bundledIcons = new GridFont(Path.Combine(
            AppDomain.CurrentDomain.BaseDirectory,"fonts","MadobeIcons.otf"));
        float iconDpi, iconPoints;
        bool iconsReady;
        readonly bool[] primaryAscii = new bool[4];
        readonly Dictionary<string,Font>[] resolved = {
            new Dictionary<string,Font>(StringComparer.Ordinal), new Dictionary<string,Font>(StringComparer.Ordinal),
            new Dictionary<string,Font>(StringComparer.Ordinal), new Dictionary<string,Font>(StringComparer.Ordinal)
        };
        public GridFont Primary { get { return configured[0]; } }
        public int MaxTextHeight { get; private set; }

        public bool Configure(string value) {
            if (value == option) return false;
            var next = FontChoice.Parse(value).Where(choice => !choice.Missing).Select(choice => new GridFont(choice)).ToArray();
            foreach (var font in configured) font.Dispose();
            configured = next.Length == 0 ? new[]{new GridFont()} : next;
            option = value;
            return true;
        }

        public void Rebuild(float dpi) {
            ClearSelections();
            float points = Primary.Points ?? FontChoice.DefaultPoints;
            Primary.Rebuild(dpi,points,FontChoice.DefaultFamily);
            MaxTextHeight = Primary.Faces[FontStyle.Regular].Height;
            for (int i=1; i<configured.Length; i++) {
                configured[i].Rebuild(dpi,points);
                MaxTextHeight = Math.Max(MaxTextHeight,configured[i].Faces[FontStyle.Regular].Height);
            }
            // Register the bundled font only if a configured font cannot
            // supply a private-use glyph. Keep its size in sync on DPI changes.
            iconDpi = dpi;
            iconPoints = points;
            iconsReady = false;
            foreach (var style in Primary.Faces.Keys) {
                bool all = true;
                for (int c=' '; configured.Length > 1 && all && c<127; c++) all = Primary.HasGlyph(style,c);
                primaryAscii[(int)style] = all;
            }
        }

        // An ASCII run can use the primary shaper only if every printable ASCII glyph is available.
        public bool CanBatchAscii(FontStyle style) { return primaryAscii[(int)style]; }

        public Font FontFor(FontStyle style,string text,bool asciiRun = false) {
            if (asciiRun || (primaryAscii[(int)style] && text.Length == 1 && text[0] >= ' ' && text[0] < 127))
                return Primary.Faces[style];
            if (configured.Length == 1 && !IsPrivateUse(text))
                return Primary.Faces[style];

            var cache = resolved[(int)style];
            Font font;
            if (cache.TryGetValue(text,out font)) return font;
            font = Resolve(style,text);
            // Bound the cache for grids that keep introducing new text clusters.
            if (cache.Count >= 8192) cache.Clear();
            cache.Add(text,font);
            return font;
        }

        Font Resolve(FontStyle style,string text) {
            foreach (var font in configured)
                if (Covers(font,style,text)) return font.Faces[style];
            if (IsPrivateUse(text)) {
                if (!iconsReady) {
                    bundledIcons.Rebuild(iconDpi,iconPoints);
                    iconsReady = true;
                }
                if (bundledIcons.Faces.Count != 0 && bundledIcons.HasGlyph(style,Char.ConvertToUtf32(text,0)))
                    return bundledIcons.Faces[style];
            }
            // TextRenderer applies the Windows fallback when the configured faces lack the cluster.
            return Primary.Faces[style];
        }

        static bool IsPrivateUse(string text) {
            if (text.Length == 1) return text[0] >= 0xe000 && text[0] <= 0xf8ff;
            if (text.Length != 2 || !Char.IsSurrogatePair(text,0)) return false;
            int scalar = Char.ConvertToUtf32(text,0);
            return (scalar >= 0xf0000 && scalar <= 0xffffd) || (scalar >= 0x100000 && scalar <= 0x10fffd);
        }

        static bool Covers(GridFont font,FontStyle style,string text) {
            for (int i=0; i<text.Length; i++) {
                int scalar = text[i];
                if (Char.IsSurrogatePair(text,i)) scalar = Char.ConvertToUtf32(text,i++);
                // Joiners and variation selectors modify neighboring glyphs.
                if (scalar == 0x200c || scalar == 0x200d || (scalar >= 0xfe00 && scalar <= 0xfe0f) ||
                    (scalar >= 0xe0100 && scalar <= 0xe01ef)) continue;
                if (!font.HasGlyph(style,scalar)) return false;
            }
            return true;
        }

        void ClearSelections() {
            foreach (var cache in resolved) cache.Clear();
        }

        public void Dispose() {
            foreach (var font in configured) font.Dispose();
            bundledIcons.Dispose();
        }
    }
}
