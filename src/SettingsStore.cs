using System;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace Madobe {
    [DataContract]
    internal sealed class Preferences {
        [DataMember(Name="verticalScrollbar")] internal bool VerticalScrollbar;
        [DataMember(Name="ligatures")] internal bool Ligatures = true;
        [DataMember(Name="titleBackground")] internal string TitleBackground;
        [DataMember(Name="restoreInsertIme")] internal bool RestoreInsertIme;
        [DataMember(Name="commandLineIme")] internal bool CommandLineIme = true;
        [DataMember(Name="halfWidthCursor")] internal string HalfWidthCursor;
        [DataMember(Name="fullWidthCursor")] internal string FullWidthCursor;

        [OnDeserializing]
        void SetDefaults(StreamingContext context) {
            Ligatures = true;
            CommandLineIme = true;
        }

        internal Preferences Copy() { return (Preferences)MemberwiseClone(); }

        internal void MergeChanges(Preferences baseline,Preferences edited) {
            if (edited.VerticalScrollbar != baseline.VerticalScrollbar) VerticalScrollbar = edited.VerticalScrollbar;
            if (edited.Ligatures != baseline.Ligatures) Ligatures = edited.Ligatures;
            if (edited.TitleBackground != baseline.TitleBackground) TitleBackground = edited.TitleBackground;
            if (edited.RestoreInsertIme != baseline.RestoreInsertIme) RestoreInsertIme = edited.RestoreInsertIme;
            if (edited.CommandLineIme != baseline.CommandLineIme) CommandLineIme = edited.CommandLineIme;
            if (edited.HalfWidthCursor != baseline.HalfWidthCursor) HalfWidthCursor = edited.HalfWidthCursor;
            if (edited.FullWidthCursor != baseline.FullWidthCursor) FullWidthCursor = edited.FullWidthCursor;
        }
    }

    [DataContract]
    internal sealed class Settings {
        [DataMember(Name="preferences")] internal Preferences Preferences = new Preferences();
        [DataMember(Name="window",EmitDefaultValue=false)] internal WindowPlacement? Window;
    }

    internal sealed class SettingsStore {
        readonly string path, mutexName;

        internal SettingsStore(string path) {
            this.path = Path.GetFullPath(path);
            using (var hash = SHA256.Create())
                mutexName = @"Global\Madobe.Settings." + Convert.ToBase64String(
                    hash.ComputeHash(Encoding.Unicode.GetBytes(this.path.ToUpperInvariant()))).Replace('/','_');
        }

        Settings Read() {
            try {
                using (var file = new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite | FileShare.Delete)) {
                    var settings = (Settings)new DataContractJsonSerializer(typeof(Settings)).ReadObject(file) ?? new Settings();
                    if (settings.Preferences == null) settings.Preferences = new Preferences();
                    return settings;
                }
            } catch (FileNotFoundException) { return new Settings(); }
              catch (DirectoryNotFoundException) { return new Settings(); }
              catch (SerializationException) { return new Settings(); }
        }

        internal Settings Load() {
            try { return Read(); }
            catch (IOException) { return new Settings(); }
            catch (UnauthorizedAccessException) { return new Settings(); }
        }

        internal Preferences SavePreferences(Preferences baseline,Preferences edited) {
            return Update(settings => settings.Preferences.MergeChanges(baseline,edited)).Preferences;
        }

        internal void SaveWindow(WindowPlacement placement) {
            if (!placement.IsValid) return;
            try { Update(settings => settings.Window = placement); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        Settings Update(Action<Settings> change) {
            using (var mutex = new Mutex(false,mutexName)) {
                try {
                    if (!mutex.WaitOne(2000)) throw new IOException("Madobe の設定ファイルは別のウィンドウで使用中です。");
                } catch (AbandonedMutexException) { }
                try {
                    var settings = Read();
                    change(settings);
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
