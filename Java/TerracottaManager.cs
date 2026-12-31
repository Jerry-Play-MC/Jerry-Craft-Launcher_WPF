using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    /// <summary>陶瓦联机（Terracotta）官方发行包下载与安装。目录：Launcher Setting\Online\Terracotta。</summary>
    internal static class TerracottaManager
    {
        public const string Version = "0.4.2";
        public const string LatestReleaseApi = "https://api.github.com/repos/burningtnt/Terracotta/releases/latest";
        private const string Classifier = "windows-x86_64";
        private const string PackageHash =
            "6a98f524d4f00373696517306af8aa50d01d55ce4eadb27e9e4bc2f882707a0b5f20d5d4c33371d1459dcf5bf144ffed9beb414202d9ccf32b11dbbfcf19d650";
        private static readonly Dictionary<string, string> Files =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { "terracotta-" + Version + "-" + Classifier + ".exe", "6e98d1f2380ed22fb5a2dd4aafce6c773e9cf69100c8bb8e49e7d6983756bdb9a31f80e06bcfbe5a2742144fe806d3d687dec54d8f09d87c659341f99dd9fd80" },
                { "VCRUNTIME140.DLL", "3d4b24061f72c0e957c7b04a0c4098c94c8f1afb4a7e159850b9939c7210d73398be6f27b5ab85073b4e8c999816e7804fef0f6115c39cd061f4aaeb4dcda8cf" }
            };
        private static readonly string[] Urls =
        {
            "https://github.com/burningtnt/Terracotta/releases/download/v" + Version + "/terracotta-" + Version + "-" + Classifier + "-pkg.tar.gz",
            "https://gitee.com/burningtnt/Terracotta/releases/download/v" + Version + "/terracotta-" + Version + "-" + Classifier + "-pkg.tar.gz",
            "https://cnb.cool/HMCL-Terracotta/Terracotta/-/releases/download/v" + Version + "/terracotta-" + Version + "-" + Classifier + "-pkg.tar.gz",
            "https://alist.8mi.tech/d/mirror/HMCL-Terracotta/Auto/v" + Version + "/terracotta-" + Version + "-" + Classifier + "-pkg.tar.gz"
        };

        public static string RootDir
        {
            get { return Path.Combine(App.settingPath, "Online", "Terracotta"); }
        }

        public static string ExePath
        {
            get
            {
                string v = GetInstalledVersion();
                return Path.Combine(RootDir, "terracotta-" + (string.IsNullOrEmpty(v) ? Version : v) + "-" + Classifier + ".exe");
            }
        }

        public static string GetInstalledVersion()
        {
            try
            {
                if (!Directory.Exists(RootDir)) return null;
                string best = null;
                foreach (var f in Directory.GetFiles(RootDir, "terracotta-*-" + Classifier + ".exe"))
                {
                    string name = Path.GetFileName(f);
                    string prefix = "terracotta-";
                    string suffix = "-" + Classifier + ".exe";
                    if (!name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ||
                        !name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) continue;
                    string v = name.Substring(prefix.Length, name.Length - prefix.Length - suffix.Length);
                    if (best == null || string.CompareOrdinal(v, best) > 0) best = v;
                }
                return best;
            }
            catch { return null; }
        }

        public static bool IsInstalled()
        {
            try
            {
                string v = GetInstalledVersion();
                if (string.IsNullOrEmpty(v)) return false;
                string exe = Path.Combine(RootDir, "terracotta-" + v + "-" + Classifier + ".exe");
                string dll = Path.Combine(RootDir, "VCRUNTIME140.DLL");
                return File.Exists(exe) && new FileInfo(exe).Length > 0 &&
                       File.Exists(dll) && new FileInfo(dll).Length > 0;
            }
            catch { return false; }
        }

        public sealed class ReleaseInfo
        {
            public string Version;
            public string AssetName;
            public string DownloadUrl;
            public string Sha256;
        }

        public static async Task<ReleaseInfo> CheckLatestAsync(CancellationToken ct = default(CancellationToken))
        {
            var req = (HttpWebRequest)WebRequest.Create(LatestReleaseApi);
            req.Timeout = 15000; req.ReadWriteTimeout = 15000;
            req.UserAgent = "JerryCraftLauncher-Terracotta-Updater";
            req.Accept = "application/vnd.github+json";
            using (var resp = (HttpWebResponse)await req.GetResponseAsync().ConfigureAwait(false))
            using (var reader = new StreamReader(resp.GetResponseStream()))
            {
                string json = await reader.ReadToEndAsync().ConfigureAwait(false);
                var root = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<Dictionary<string, object>>(json);
                string tag = root != null && root.ContainsKey("tag_name") ? Convert.ToString(root["tag_name"]) : null;
                if (string.IsNullOrEmpty(tag)) throw new InvalidDataException("GitHub Releases 响应缺少 tag_name");
                string version = tag.TrimStart('v', 'V');
                var assets = root.ContainsKey("assets") ? root["assets"] as System.Collections.ArrayList : null;
                var info = new ReleaseInfo { Version = version };
                if (assets != null) foreach (var item in assets)
                {
                    var a = item as Dictionary<string, object>;
                    if (a == null) continue;
                    string name = a.ContainsKey("name") ? Convert.ToString(a["name"]) : null;
                    if (!string.Equals(name, "terracotta-" + version + "-" + Classifier + "-pkg.tar.gz",
                            StringComparison.OrdinalIgnoreCase)) continue;
                    info.AssetName = name;
                    info.DownloadUrl = a.ContainsKey("browser_download_url") ? Convert.ToString(a["browser_download_url"]) : null;
                    string digest = a.ContainsKey("digest") ? Convert.ToString(a["digest"]) : null;
                    if (!string.IsNullOrEmpty(digest) && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
                        info.Sha256 = digest.Substring(7);
                    break;
                }
                if (string.IsNullOrEmpty(info.DownloadUrl)) throw new InvalidDataException("Release 中没有 Windows x86_64 安装包");
                return info;
            }
        }

        /// <summary>下载官方包（SHA-512 校验）并按官方目录释放 exe 与 VCRUNTIME140.DLL。</summary>
        public static async Task InstallAsync(Action<int> progress, CancellationToken ct = default(CancellationToken),
            ReleaseInfo release = null)
        {
            string dir = RootDir;
            Directory.CreateDirectory(dir);
            string pkg = Path.Combine(Path.GetTempPath(), "jcl-terracotta-" + Guid.NewGuid().ToString("N") + ".tar.gz");
            string version = release != null && !string.IsNullOrEmpty(release.Version) ? release.Version : Version;
            string[] urls = BuildUrls(version, release);
            string expectedSha512 = version == Version ? PackageHash : null;
            string expectedSha256 = release != null ? release.Sha256 : null;
            if (expectedSha512 == null && string.IsNullOrEmpty(expectedSha256))
                throw new InvalidDataException("没有可用的陶瓦安装包校验信息，已拒绝下载");
            Exception last = null;
            try
            {
                bool verified = false;
                foreach (string url in urls)
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        await DownloadPackageAsync(url, pkg, progress, ct).ConfigureAwait(false);
                        if (expectedSha512 != null)
                        {
                            if (string.Equals(ComputeHash(pkg, "SHA512"), expectedSha512, StringComparison.OrdinalIgnoreCase))
                            { verified = true; break; }
                        }
                        else if (string.Equals(ComputeHash(pkg, "SHA256"), expectedSha256, StringComparison.OrdinalIgnoreCase))
                        { verified = true; break; }
                        last = new InvalidDataException("陶瓦安装包 SHA-512 不匹配");
                    }
                    catch (Exception ex)
                    {
                        last = ex;
                        try { if (File.Exists(pkg)) File.Delete(pkg); } catch { }
                        App.AppLog.recordLog(App.AppLog.LogLevel.Warn, "[Terracotta] 下载失败（" + url + "）: " + ex.Message);
                    }
                }
                if (!verified)
                    throw new Exception("陶瓦安装包下载失败", last);
                ExtractPackage(pkg, dir, progress, ct, version);
                App.AppLog.recordLog(App.AppLog.LogLevel.Info, "[Terracotta] 陶瓦 " + version + " 安装完成: " + dir);
            }
            finally { try { if (File.Exists(pkg)) File.Delete(pkg); } catch { } }
        }

        private static string[] BuildUrls(string version, ReleaseInfo release)
        {
            var list = new List<string>();
            if (release != null && !string.IsNullOrEmpty(release.DownloadUrl)) list.Add(release.DownloadUrl);
            foreach (string u in Urls)
            {
                string candidate = u.Replace("/v" + Version + "/", "/v" + version + "/")
                    .Replace("-" + Version + "-", "-" + version + "-");
                if (!list.Contains(candidate)) list.Add(candidate);
            }
            return list.ToArray();
        }

        private static async Task DownloadPackageAsync(string url, string dest, Action<int> progress, CancellationToken ct)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Timeout = 30000; req.ReadWriteTimeout = 60000;
            req.AllowAutoRedirect = true;
            using (var resp = (HttpWebResponse)await req.GetResponseAsync().ConfigureAwait(false))
            using (var input = resp.GetResponseStream())
            using (var output = new FileStream(dest, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                long total = resp.ContentLength;
                long done = 0; int last = -1; byte[] buf = new byte[65536]; int n;
                while ((n = await input.ReadAsync(buf, 0, buf.Length, ct).ConfigureAwait(false)) > 0)
                {
                    await output.WriteAsync(buf, 0, n, ct).ConfigureAwait(false);
                    done += n;
                    int pct = total > 0 ? (int)Math.Min(95, done * 95 / total) : 0;
                    if (pct != last && progress != null) { last = pct; progress(pct); }
                }
            }
        }

        private static void ExtractPackage(string tarGz, string dir, Action<int> progress, CancellationToken ct,
            string version)
        {
            string tar = tarGz + ".tar";
            string exeName = "terracotta-" + version + "-" + Classifier + ".exe";
            try
            {
                using (var gz = new GZipStream(File.OpenRead(tarGz), CompressionMode.Decompress))
                using (var output = File.Create(tar))
                    gz.CopyTo(output);
                using (var fs = File.OpenRead(tar))
                {
                    byte[] header = new byte[512];
                    while (fs.Read(header, 0, 512) == 512)
                    {
                        ct.ThrowIfCancellationRequested();
                        bool empty = true; for (int i = 0; i < 512; i++) if (header[i] != 0) { empty = false; break; }
                        if (empty) break;
                        string name = ReadString(header, 0, 100);
                        string prefix = ReadString(header, 345, 155);
                        if (!string.IsNullOrEmpty(prefix)) name = prefix.TrimEnd('/') + "/" + name;
                        name = name.TrimStart('.', '/').Replace('\\', '/');
                        long size = 0;
                        try { size = Convert.ToInt64(ReadString(header, 124, 12).Trim('\0', ' ').Trim(), 8); } catch { }
                        byte type = header[156];
                        long blocks = ((size + 511) / 512) * 512;
                        if ((type == 0 || type == (byte)'0') && size > 0)
                        {
                            string fileName = Path.GetFileName(name);
                            if (string.Equals(fileName, exeName, StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(fileName, "VCRUNTIME140.DLL", StringComparison.OrdinalIgnoreCase))
                            {
                                byte[] data = new byte[size];
                                int read = 0;
                                while (read < size) { int n = fs.Read(data, read, (int)Math.Min(size - read, 1048576)); if (n <= 0) throw new InvalidDataException("陶瓦安装包不完整"); read += n; }
                                string expected = version == Version && Files.ContainsKey(fileName)
                                    ? Files[fileName] : null;
                                if (expected != null)
                                {
                                    if (!string.Equals(Sha512(data), expected, StringComparison.OrdinalIgnoreCase))
                                        throw new InvalidDataException("陶瓦文件校验失败: " + fileName);
                                }
                                else if (fileName == exeName && (data.Length < 2 || data[0] != 0x4D || data[1] != 0x5A))
                                {
                                    throw new InvalidDataException("陶瓦程序文件不是有效的 Windows 可执行文件");
                                }
                                File.WriteAllBytes(Path.Combine(dir, fileName), data);
                                if (progress != null) progress(96);
                                blocks -= size;
                            }
                        }
                        if (blocks > 0) fs.Seek(blocks, SeekOrigin.Current);
                    }
                }
                if (!File.Exists(Path.Combine(dir, exeName)) ||
                    !File.Exists(Path.Combine(dir, "VCRUNTIME140.DLL")))
                    throw new InvalidDataException("陶瓦安装包缺少预期文件");
                if (progress != null) progress(100);
            }
            finally { try { if (File.Exists(tar)) File.Delete(tar); } catch { } }
        }

        private static string ReadString(byte[] b, int off, int len)
        {
            int end = off; int max = off + len;
            while (end < max && b[end] != 0) end++;
            return System.Text.Encoding.UTF8.GetString(b, off, end - off);
        }

        private static string Sha512(byte[] data)
        {
            using (var sha = new SHA512Managed()) return ToHex(sha.ComputeHash(data));
        }

        private static string ComputeHash(string path, string alg)
        {
            using (var stream = File.OpenRead(path))
            {
                HashAlgorithm sha;
                if (alg == "SHA512") sha = new SHA512Managed();
                else if (alg == "SHA256") sha = new SHA256Managed();
                else sha = new SHA1Managed();
                using (sha) return ToHex(sha.ComputeHash(stream));
            }
        }

        private static string ToHex(byte[] b)
        {
            var sb = new System.Text.StringBuilder(b.Length * 2);
            foreach (byte x in b) sb.Append(x.ToString("x2"));
            return sb.ToString();
        }
    }
}
