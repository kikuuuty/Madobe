using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Madobe {
    internal sealed class UpdateRelease {
        const string Latest = "https://api.github.com/repos/kikuuuty/Madobe/releases/latest";
        const string Downloads = "https://github.com/kikuuuty/Madobe/releases/download/";
        const int MaxInstallerSize = 32*1024*1024;

        [DataContract]
        sealed class Release {
            [DataMember(Name="tag_name",IsRequired=true)] internal string Tag { get; set; }
            [DataMember(Name="draft",IsRequired=true)] internal bool Draft { get; set; }
            [DataMember(Name="prerelease",IsRequired=true)] internal bool Prerelease { get; set; }
            [DataMember(Name="assets")] internal Asset[] Assets { get; set; }
        }

        [DataContract]
        sealed class Asset {
            [DataMember(Name="name")] internal string Name { get; set; }
            [DataMember(Name="state")] internal string State { get; set; }
            [DataMember(Name="size")] internal long Size { get; set; }
            [DataMember(Name="digest")] internal string Digest { get; set; }
        }

        internal static readonly Version Current = ReadVersion();
        internal readonly Version Version;
        readonly Asset installer;

        static Version ReadVersion() {
            var file = FileVersionInfo.GetVersionInfo(Application.ExecutablePath);
            return new Version(file.FileMajorPart,file.FileMinorPart,file.FileBuildPart);
        }

        UpdateRelease(Version version,Asset installer) {
            Version = version;
            this.installer = installer;
        }

        internal static UpdateRelease Parse(Stream json,Version current) {
            var release = (Release)new DataContractJsonSerializer(typeof(Release)).ReadObject(json);
            Version version;
            if (release == null || release.Draft || release.Prerelease ||
                !Regex.IsMatch(release.Tag ?? "",@"\Av[0-9]{1,5}\.[0-9]{1,5}\.[0-9]{1,5}\z") ||
                !Version.TryParse(release.Tag.Substring(1),out version) || "v"+version != release.Tag ||
                version.Major > 65535 || version.Minor > 65535 || version.Build > 65535)
                throw new InvalidDataException("正式版のバージョンを確認できませんでした。");
            if (version <= current) return null;

            string name = "Madobe-"+version+"-Setup-x64.exe";
            foreach (var asset in release.Assets ?? new Asset[0]) {
                if (asset != null && asset.Name == name && asset.State == "uploaded" &&
                    asset.Size > 0 && asset.Size <= MaxInstallerSize &&
                    Regex.IsMatch(asset.Digest ?? "",@"\Asha256:[0-9a-fA-F]{64}\z"))
                    return new UpdateRelease(version,asset);
            }
            throw new InvalidDataException("更新ファイルまたは SHA-256 が見つかりません。");
        }

        static async Task<byte[]> Fetch(string url,int limit,int seconds,CancellationToken token) {
            using (var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect=false })) {
                client.DefaultRequestHeaders.UserAgent.ParseAdd("Madobe/"+Current);
                client.MaxResponseContentBufferSize = limit;
                client.Timeout = TimeSpan.FromSeconds(seconds);
                using (var response = await client.GetAsync(url,token).ConfigureAwait(false)) {
                    // Only follow GitHub's HTTPS redirect to the release asset CDN.
                    var location = response.Headers.Location;
                    if (url != Latest && (int)response.StatusCode == 302 && location != null &&
                        location.IsAbsoluteUri && location.Scheme == "https" && location.IsDefaultPort &&
                        location.Host == "release-assets.githubusercontent.com") {
                        using (var asset = await client.GetAsync(location,token).ConfigureAwait(false))
                            return await asset.EnsureSuccessStatusCode().Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                    }
                    return await response.EnsureSuccessStatusCode().Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                }
            }
        }

        internal static async Task<UpdateRelease> CheckAsync(CancellationToken token) {
            var json = await Fetch(Latest,1024*1024,15,token).ConfigureAwait(false);
            using (var stream = new MemoryStream(json)) return Parse(stream,Current);
        }

        internal async Task<UpdateInstaller> DownloadAsync(string directory,CancellationToken token) {
            string url = Downloads+"v"+Version+"/"+installer.Name;
            var bytes = await Fetch(url,MaxInstallerSize,120,token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            return Stage(bytes,directory);
        }

        internal UpdateInstaller Stage(byte[] bytes,string directory) {
            if (bytes.Length != installer.Size) throw new InvalidDataException("更新ファイルのサイズが一致しません。");
            Directory.CreateDirectory(directory);
            // Reuse one cache slot. A second window cannot replace a verified file while it is open.
            string path = Path.Combine(directory,"Madobe-Setup-x64.exe");
            File.Delete(path);
            using (var output = new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                output.Write(bytes,0,bytes.Length);
            var file = File.OpenRead(path);
            try {
                using (var sha = SHA256.Create()) {
                    string digest = "sha256:"+BitConverter.ToString(sha.ComputeHash(file)).Replace("-","");
                    if (!String.Equals(digest,installer.Digest,StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("更新ファイルの SHA-256 が一致しません。");
                }
                return new UpdateInstaller(file);
            } catch {
                file.Dispose();
                File.Delete(path);
                throw;
            }
        }
    }

    internal sealed class UpdateInstaller : IDisposable {
        readonly FileStream file;
        bool launched;
        internal UpdateInstaller(FileStream file) { this.file = file; }

        internal void Launch() {
            // Keep the read lock from verification through process creation.
            var start = new ProcessStartInfo(file.Name,"/SILENT /NORESTART /NOCLOSEAPPLICATIONS /NORESTARTAPPLICATIONS /MADOBEUPDATE=1") {
                WorkingDirectory=Path.GetDirectoryName(file.Name), UseShellExecute=true
            };
            using (var process = Process.Start(start)) launched = process != null;
            if (!launched) throw new IOException("更新プログラムを起動できませんでした。");
        }

        public void Dispose() {
            file.Dispose();
            if (launched) return;
            try { File.Delete(file.Name); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
