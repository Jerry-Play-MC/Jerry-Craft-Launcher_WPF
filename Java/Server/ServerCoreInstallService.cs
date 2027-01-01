using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    public sealed class PaperVersionInfo
    {
        public string Id { get; set; }
        public string SupportStatus { get; set; }
        public int BuildCount { get; set; }
        public bool IsStable { get { return !string.IsNullOrEmpty(Id) && Id.IndexOf('-') < 0; } }
        public bool HasBuilds { get { return BuildCount > 0; } }
        public override string ToString() { return Id ?? ""; }
    }

    public sealed class PaperBuildInfo
    {
        public int Id { get; set; }
        public DateTime TimeUtc { get; set; }
        public string Channel { get; set; }
        public string DownloadName { get; set; }
        public string DownloadUrl { get; set; }
        public string Sha256 { get; set; }
        public string Sha1 { get; set; }
        public long Size { get; set; }
        public bool IsStable { get { return string.Equals(Channel, "STABLE", StringComparison.OrdinalIgnoreCase); } }
        public DateTime TimeLocal { get { return TimeUtc == DateTime.MinValue ? DateTime.MinValue : TimeUtc.ToLocalTime(); } }
    }

    public sealed class ServerCoreDownloadProgress
    {
        public long BytesReceived { get; set; }
        public long TotalBytes { get; set; }
    }

    internal static class ServerCoreInstallService
    {
        private const string UserAgent = "JerryCraftLauncher/1.0 (+https://github.com/Jerry-Play-MC)";
        private const string PaperApiRoot = "https://fill.papermc.io/v3/projects/paper";
        private const string MojangManifestUrl = "https://piston-meta.mojang.com/mc/game/version_manifest_v2.json";
        private static readonly JavaScriptSerializer Json =
            new JavaScriptSerializer { MaxJsonLength = int.MaxValue };

        /// <summary>Paper API v3：获取 Paper 可用的版本列表（接口已按新到旧返回）。</summary>
        public static List<PaperVersionInfo> GetPaperVersions()
        {
            string json = HttpGetString(PaperApiRoot + "/versions");
            var root = Json.Deserialize<Dictionary<string, object>>(json);
            var list = root != null && root.ContainsKey("versions") ? root["versions"] as ArrayList : null;
            if (list == null) throw new InvalidDataException("Paper API 返回的版本列表无法识别");

            var result = new List<PaperVersionInfo>();
            foreach (object item in list)
            {
                var d = item as Dictionary<string, object>;
                if (d == null) continue;
                var vobj = GetDict(d, "version");
                string id = GetString(vobj, "id");
                if (string.IsNullOrEmpty(id)) continue;
                var support = GetDict(vobj, "support");
                var builds = GetList(d, "builds");
                result.Add(new PaperVersionInfo
                {
                    Id = id,
                    SupportStatus = GetString(support, "status"),
                    BuildCount = builds != null ? builds.Count : 0,
                });
            }
            if (result.Count == 0) throw new InvalidDataException("Paper API 没有返回可用版本");
            return result;
        }

        /// <summary>Paper API v3：获取指定版本的构建列表（含下载信息与 SHA256）。</summary>
        public static List<PaperBuildInfo> GetPaperBuilds(string version)
        {
            if (string.IsNullOrEmpty(version)) return new List<PaperBuildInfo>();
            string url = PaperApiRoot + "/versions/" + Uri.EscapeDataString(version) + "/builds";
            string json = HttpGetString(url);
            var list = Json.Deserialize<ArrayList>(json);
            if (list == null) throw new InvalidDataException("Paper API 返回的构建列表无法识别");

            var result = new List<PaperBuildInfo>();
            foreach (object item in list)
            {
                var d = item as Dictionary<string, object>;
                if (d == null) continue;
                int id;
                if (!int.TryParse(GetString(d, "id"), NumberStyles.Integer, CultureInfo.InvariantCulture, out id))
                    continue;

                var downloads = GetDict(d, "downloads");
                var server = downloads != null && downloads.ContainsKey("server:default")
                    ? downloads["server:default"] as Dictionary<string, object>
                    : null;
                if (server == null && downloads != null)
                {
                    foreach (object value in downloads.Values)
                    {
                        var candidate = value as Dictionary<string, object>;
                        if (candidate == null) continue;
                        string candidateUrl = GetString(candidate, "url");
                        string candidateName = GetString(candidate, "name");
                        if (!string.IsNullOrEmpty(candidateUrl) &&
                            candidateName.EndsWith(".jar", StringComparison.OrdinalIgnoreCase))
                        {
                            server = candidate;
                            break;
                        }
                    }
                }
                if (server == null) continue;

                var checksums = GetDict(server, "checksums");
                result.Add(new PaperBuildInfo
                {
                    Id = id,
                    TimeUtc = ParseUtc(GetString(d, "time")),
                    Channel = GetString(d, "channel"),
                    DownloadName = GetString(server, "name"),
                    DownloadUrl = GetString(server, "url"),
                    Size = GetLong(server, "size"),
                    Sha256 = GetString(checksums, "sha256"),
                    Sha1 = GetString(checksums, "sha1"),
                });
            }
            result = result
                .Where(b => !string.IsNullOrEmpty(b.DownloadUrl) && !string.IsNullOrEmpty(b.DownloadName))
                .OrderByDescending(b => b.Id)
                .ToList();
            return result;
        }

        /// <summary>Spigot 没有官方直接下载 API；这里读取 Mojang 正式版列表供选择 BuildTools 的 --rev。</summary>
        public static List<string> GetMinecraftReleaseVersions()
        {
            string json = HttpGetString(MojangManifestUrl);
            var root = Json.Deserialize<Dictionary<string, object>>(json);
            var list = root != null && root.ContainsKey("versions") ? root["versions"] as ArrayList : null;
            if (list == null) throw new InvalidDataException("Minecraft 版本清单无法识别");
            var result = new List<string>();
            foreach (object item in list)
            {
                var d = item as Dictionary<string, object>;
                if (d == null) continue;
                if (!string.Equals(GetString(d, "type"), "release", StringComparison.OrdinalIgnoreCase)) continue;
                string id = GetString(d, "id");
                if (!string.IsNullOrEmpty(id)) result.Add(id);
            }
            if (result.Count == 0) throw new InvalidDataException("Minecraft 版本清单没有可用正式版");
            return result;
        }

        public static void DownloadFile(string url, string destination, long expectedSize,
            IProgress<ServerCoreDownloadProgress> progress, System.Threading.CancellationToken token)
        {
            EnsureTls();
            var request = (HttpWebRequest)WebRequest.Create(url);
            request.Method = "GET";
            request.UserAgent = UserAgent;
            request.Timeout = 30000;
            request.ReadWriteTimeout = 60000;
            request.AllowAutoRedirect = true;

            using (token.Register(() => { try { request.Abort(); } catch { } }))
            using (var response = (HttpWebResponse)request.GetResponse())
            using (Stream input = response.GetResponseStream())
            using (var output = new FileStream(destination, FileMode.Create, FileAccess.Write,
                FileShare.None, 81920))
            {
                long total = response.ContentLength > 0 ? response.ContentLength : expectedSize;
                if (response.ContentLength <= 0) total = expectedSize;
                long received = 0;
                long lastReport = 0;
                byte[] buffer = new byte[81920];
                var sw = Stopwatch.StartNew();
                while (true)
                {
                    token.ThrowIfCancellationRequested();
                    int read;
                    try
                    {
                        read = input.Read(buffer, 0, buffer.Length);
                    }
                    catch (IOException)
                    {
                        token.ThrowIfCancellationRequested();
                        throw;
                    }
                    catch (WebException)
                    {
                        token.ThrowIfCancellationRequested();
                        throw;
                    }
                    if (read <= 0) break;
                    output.Write(buffer, 0, read);
                    received += read;
                    long now = sw.ElapsedMilliseconds;
                    if (progress != null && (now - lastReport >= 150 ||
                        (total > 0 && received >= total)))
                    {
                        lastReport = now;
                        progress.Report(new ServerCoreDownloadProgress
                        {
                            BytesReceived = received,
                            TotalBytes = total,
                        });
                    }
                }
                output.Flush();
                if (progress != null)
                {
                    progress.Report(new ServerCoreDownloadProgress
                    {
                        BytesReceived = received,
                        TotalBytes = total,
                    });
                }
            }
        }

        public static string ComputeSha256(string path)
        {
            using (var sha = SHA256.Create())
            using (var fs = File.OpenRead(path))
                return ToHex(sha.ComputeHash(fs));
        }

        public static string ComputeSha1(string path)
        {
            using (var sha = SHA1.Create())
            using (var fs = File.OpenRead(path))
                return ToHex(sha.ComputeHash(fs));
        }

        private static string ToHex(byte[] bytes)
        {
            var sb = new StringBuilder(bytes.Length * 2);
            foreach (byte b in bytes) sb.Append(b.ToString("x2"));
            return sb.ToString();
        }

        private static void EnsureTls()
        {
            try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; }
            catch { }
        }

        private static string HttpGetString(string url)
        {
            EnsureTls();
            var request = (HttpWebRequest)WebRequest.Create(url);
            request.Method = "GET";
            request.UserAgent = UserAgent;
            request.Accept = "application/json";
            request.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            request.Timeout = 30000;
            request.ReadWriteTimeout = 30000;
            using (var response = (HttpWebResponse)request.GetResponse())
            using (var stream = response.GetResponseStream())
            using (var reader = new StreamReader(stream, Encoding.UTF8))
                return reader.ReadToEnd();
        }

        private static Dictionary<string, object> GetDict(Dictionary<string, object> d, string key)
        {
            object value;
            if (d == null || !d.TryGetValue(key, out value)) return null;
            return value as Dictionary<string, object>;
        }

        private static ArrayList GetList(Dictionary<string, object> d, string key)
        {
            object value;
            if (d == null || !d.TryGetValue(key, out value)) return null;
            return value as ArrayList;
        }

        private static string GetString(Dictionary<string, object> d, string key)
        {
            object value;
            if (d == null || !d.TryGetValue(key, out value) || value == null) return "";
            return Convert.ToString(value, CultureInfo.InvariantCulture);
        }

        private static long GetLong(Dictionary<string, object> d, string key)
        {
            object value;
            if (d == null || !d.TryGetValue(key, out value) || value == null) return 0;
            long result;
            return long.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture),
                NumberStyles.Integer, CultureInfo.InvariantCulture, out result) ? result : 0;
        }

        private static DateTime ParseUtc(string value)
        {
            DateTime result;
            if (DateTime.TryParse(value, CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out result))
                return DateTime.SpecifyKind(result, DateTimeKind.Utc);
            return DateTime.MinValue;
        }
    }
}
