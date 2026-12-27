using System;
using System.Drawing;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Xml;

namespace Madobe {
    internal enum StartupPosition { Last, Anchor, Fixed }
    internal enum WindowAnchor {
        TopLeft, TopCenter, TopRight,
        MiddleLeft, Center, MiddleRight,
        BottomLeft, BottomCenter, BottomRight
    }
    internal enum StartupState { Last, Normal, Maximized }
    internal enum SizeUnit { Last, Pixels, Cells, Percent }

    [DataContract]
    internal struct WindowDimension {
        [DataMember(Name="unit")] internal SizeUnit Unit;
        [DataMember(Name="value")] internal int Value;

        internal WindowDimension(SizeUnit unit,int value) { Unit = unit; Value = value; }

        internal int Resolve(int previous,int available,int cell,int frame) {
            if (Value <= 0) return previous;
            switch (Unit) {
                case SizeUnit.Pixels: return Value;
                case SizeUnit.Cells: return (int)Math.Min(available,(long)Value*cell+frame);
                case SizeUnit.Percent: return (int)(((long)available*Math.Min(Value,100)+50)/100);
                default: return previous;
            }
        }
    }

    [DataContract]
    internal sealed class Preferences {
        [DataMember(Name="verticalScrollbar")] internal bool VerticalScrollbar;
        [DataMember(Name="guifont",EmitDefaultValue=false)] internal string GuiFont;
        [DataMember(Name="ligatures")] internal bool Ligatures;
        [DataMember(Name="titleBackground")] internal string TitleBackground;
        [DataMember(Name="restoreInsertIme")] internal bool RestoreInsertIme;
        [DataMember(Name="commandLineIme")] internal bool CommandLineIme;
        [DataMember(Name="halfWidthCursor")] internal string HalfWidthCursor;
        [DataMember(Name="fullWidthCursor")] internal string FullWidthCursor;
        [DataMember(Name="startupPosition",EmitDefaultValue=false)] internal StartupPosition Position;
        [DataMember(Name="windowAnchor")] internal WindowAnchor Anchor;
        [DataMember(Name="anchorOffset",EmitDefaultValue=false)] internal Point AnchorOffset;
        [DataMember(Name="startupState",EmitDefaultValue=false)] internal StartupState State;
        [DataMember(Name="fixedPosition",EmitDefaultValue=false)] internal Point? FixedPosition;
        [DataMember(Name="startupWidth",EmitDefaultValue=false)] internal WindowDimension Width;
        [DataMember(Name="startupHeight",EmitDefaultValue=false)] internal WindowDimension Height;

        internal Preferences() { SetDefaults(); }

        // DataContractJsonSerializer bypasses the constructor. Supply defaults for omitted fields.
        [OnDeserializing]
        void OnDeserializing(StreamingContext context) { SetDefaults(); }

        void SetDefaults() {
            Ligatures = true;
            CommandLineIme = true;
            Anchor = WindowAnchor.Center;
        }

        internal Preferences Copy() { return (Preferences)MemberwiseClone(); }

        internal void MergeChanges(Preferences baseline,Preferences edited) {
            if (edited.VerticalScrollbar != baseline.VerticalScrollbar) VerticalScrollbar = edited.VerticalScrollbar;
            if (edited.GuiFont != baseline.GuiFont) GuiFont = edited.GuiFont;
            if (edited.Ligatures != baseline.Ligatures) Ligatures = edited.Ligatures;
            if (edited.TitleBackground != baseline.TitleBackground) TitleBackground = edited.TitleBackground;
            if (edited.RestoreInsertIme != baseline.RestoreInsertIme) RestoreInsertIme = edited.RestoreInsertIme;
            if (edited.CommandLineIme != baseline.CommandLineIme) CommandLineIme = edited.CommandLineIme;
            if (edited.HalfWidthCursor != baseline.HalfWidthCursor) HalfWidthCursor = edited.HalfWidthCursor;
            if (edited.FullWidthCursor != baseline.FullWidthCursor) FullWidthCursor = edited.FullWidthCursor;
            if (edited.Position != baseline.Position) Position = edited.Position;
            if (edited.Anchor != baseline.Anchor) Anchor = edited.Anchor;
            if (edited.AnchorOffset != baseline.AnchorOffset) AnchorOffset = edited.AnchorOffset;
            if (edited.State != baseline.State) State = edited.State;
            if (edited.FixedPosition != baseline.FixedPosition) FixedPosition = edited.FixedPosition;
            if (!edited.Width.Equals(baseline.Width)) Width = edited.Width;
            if (!edited.Height.Equals(baseline.Height)) Height = edited.Height;
        }
    }

    [DataContract]
    internal sealed class Settings {
        [DataMember(Name="preferences")] internal Preferences Preferences = new Preferences();
        [DataMember(Name="window",EmitDefaultValue=false)] internal WindowPlacement? Window;
    }

    internal sealed class SettingsStore {
        const int PreferencesTimeoutMs = 2000, PlacementTimeoutMs = 100;
        readonly string path, mutexName;

        internal SettingsStore(string path) {
            this.path = Path.GetFullPath(path);
            using (var hash = SHA256.Create())
                mutexName = @"Global\Madobe.Settings." + Convert.ToBase64String(
                    hash.ComputeHash(Encoding.Unicode.GetBytes(this.path.ToUpperInvariant()))).Replace('/','_');
        }

        Settings Read() {
            try {
                using (var file = new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite | FileShare.Delete))
                using (var reader = JsonReaderWriterFactory.CreateJsonReader(file,XmlDictionaryReaderQuotas.Max)) {
                    // The serializer alone accepts an array as a settings object with no fields.
                    if (reader.MoveToContent() != XmlNodeType.Element || reader.GetAttribute("type") != "object")
                        throw new SerializationException();
                    var settings = (Settings)new DataContractJsonSerializer(typeof(Settings)).ReadObject(reader);
                    if (settings.Preferences == null) settings.Preferences = new Preferences();
                    if (String.IsNullOrWhiteSpace(settings.Preferences.GuiFont)) settings.Preferences.GuiFont = null;
                    return settings;
                }
            } catch (FileNotFoundException) { return new Settings(); }
              catch (DirectoryNotFoundException) { return new Settings(); }
              catch (SerializationException ex) { throw InvalidSettings(ex); }
              catch (XmlException ex) { throw InvalidSettings(ex); }
        }

        IOException InvalidSettings(Exception cause) {
            return new IOException("設定ファイルの形式が正しくありません。内容を確認してください。\n"+path,cause);
        }

        internal Settings Load() {
            try { return Read(); }
            catch (IOException) { return new Settings(); }
            catch (UnauthorizedAccessException) { return new Settings(); }
        }

        internal Preferences SavePreferences(Preferences baseline,Preferences edited) {
            return Update(PreferencesTimeoutMs,settings => {
                settings.Preferences.MergeChanges(baseline,edited);
                return true;
            }).Preferences;
        }

        internal void SaveWindow(WindowPlacement placement) {
            if (!placement.IsValid) return;
            try {
                Update(PlacementTimeoutMs,settings => {
                    // Another window may have saved new bounds since startup.
                    if (settings.Window.HasValue && placement.SameAs(settings.Window.Value)) return false;
                    settings.Window = placement;
                    return true;
                });
            } catch (IOException) { }
              catch (UnauthorizedAccessException) { }
        }

        internal Mutex OpenMutex() { return new Mutex(false,mutexName); }

        Settings Update(int timeoutMs,Func<Settings,bool> change) {
            using (var mutex = OpenMutex()) {
                try {
                    if (!mutex.WaitOne(timeoutMs)) throw new IOException("Madobe の設定ファイルは別のウィンドウで使用中です。");
                } catch (AbandonedMutexException) { }
                try {
                    var settings = Read();
                    if (!change(settings)) return settings;
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    string temp = path+"."+Guid.NewGuid().ToString("N")+".tmp";
                    try {
                        using (var file = new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)) {
                            new DataContractJsonSerializer(typeof(Settings)).WriteObject(file,settings);
                            file.Flush(true);
                        }
                        if (File.Exists(path)) File.Replace(temp,path,null);
                        else File.Move(temp,path);
                    } finally { File.Delete(temp); }
                    return settings;
                } finally { mutex.ReleaseMutex(); }
            }
        }
    }
}
