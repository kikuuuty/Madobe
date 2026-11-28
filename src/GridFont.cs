using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using Media = System.Windows.Media;

// WinForms owns the process DPI policy. Font lookup must not change it.
[assembly: System.Windows.Media.DisableDpiAwareness]

namespace Madobe {
    internal sealed class GridFont : IDisposable {
        public readonly Dictionary<FontStyle,Font> Faces = new Dictionary<FontStyle,Font>();
        readonly Dictionary<FontStyle,Media.GlyphTypeface> glyphFaces = new Dictionary<FontStyle,Media.GlyphTypeface>();
        readonly Dictionary<FontStyle,LigatureFont> ligatureFonts = new Dictionary<FontStyle,LigatureFont>();
        string family;
        public float? Points { get; private set; }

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

        public bool Configure(string value) {
            string name = null;
            float? points = null;
            foreach (string choice in value.Split(',')) {
                var parts = choice.Split(':');
                string candidate = parts[0].Replace("\\ "," ").Trim();
                if (candidate.Length == 0) continue;
                name = InstalledFamily(candidate) ?? TypographicFamily(candidate);
                if (name == null && candidate.IndexOf('_') >= 0) {
                    string spaced = candidate.Replace('_',' ');
                    name = InstalledFamily(spaced) ?? TypographicFamily(spaced);
                }
                if (name == null) continue;
                for (int i=1; i<parts.Length; i++) {
                    float h;
                    if (parts[i].StartsWith("h") && Single.TryParse(parts[i].Substring(1),
                        NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out h) && !Single.IsNaN(h))
                        points = Math.Max(4,Math.Min(96,h));
                }
                break;
            }
            if (name == family && points == Points) return false;
            family = name;
            Points = points;
            return true;
        }

        public void Rebuild(float dpi,float defaultPoints,string defaultFamily = null) {
            ClearFaces();
            string name = family ?? defaultFamily;
            if (name == null) return;
            float pixels = (Points ?? defaultPoints) * dpi / 72f;
            foreach (var style in new[]{FontStyle.Regular,FontStyle.Bold,FontStyle.Italic,FontStyle.Bold|FontStyle.Italic})
                Faces[style] = new Font(name,pixels,style,GraphicsUnit.Pixel);
        }

        bool HasGlyph(FontStyle style,int scalar) {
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
            ushort glyph;
            return face != null && face.CharacterToGlyphMap.TryGetValue(scalar,out glyph) && glyph != 0;
        }

        // UCharCategory values from the Windows ICU headers.
        enum CharacterCategory : sbyte { PrivateUse = 17, MathSymbol = 24, CurrencySymbol, ModifierSymbol, OtherSymbol }
        [DllImport("icu.dll",CallingConvention=CallingConvention.Cdecl)]
        static extern CharacterCategory u_charType(int scalar);

        public bool SuppliesIcon(FontStyle style,string text,GridFont textFont) {
            if (Faces.Count == 0 || String.IsNullOrEmpty(text)) return false;
            // Leave runs and presentation/combining sequences together for the text renderer.
            bool pair = Char.IsSurrogatePair(text,0);
            if (text.Length != (pair ? 2 : 1)) return false;
            int scalar = pair ? Char.ConvertToUtf32(text,0) : text[0];
            switch (u_charType(scalar)) {
                case CharacterCategory.PrivateUse: return HasGlyph(style,scalar);
                case CharacterCategory.MathSymbol: case CharacterCategory.CurrencySymbol:
                case CharacterCategory.ModifierSymbol: case CharacterCategory.OtherSymbol:
                    return !textFont.HasGlyph(style,scalar) && HasGlyph(style,scalar);
                default: return false;
            }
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
        public void Dispose() { ClearFaces(); }
    }
}
