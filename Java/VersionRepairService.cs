using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    public class VersionRepairResult
    {
        public int Checked;
        public int Skipped;
        public int Downloaded;
        public int Failed;
        public int Completed;
        internal Action<int, int> ProgressCallback;
        public long DownloadedBytes;
        public readonly List<string> Failures = new List<string>();
        public string Summary = "";

        public string ToDisplayMessage()
        {
            var sb = new StringBuilder();
            sb.AppendLine(Summary);
            if (Failures.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("未能补全的项目（前 " + Math.Min(Failures.Count, 8) + " 项）：");
                for (int i = 0; i < Math.Min(Failures.Count, 8); i++)
                    sb.AppendLine("  • " + Failures[i]);
                if (Failures.Count > 8)
                    sb.AppendLine("  … 共 " + Failures.Count + " 项失败");
                sb.AppendLine();
                sb.AppendLine("请检查网络连接，或重新启动安装任务后再试。");
            }
            else
            {
                sb.AppendLine();
                sb.Append("所有核心文件均已完整。");
            }
            return sb.ToString();
        }
    }

    /// <summary>
    /// 版本一键补全：检查版本 JSON、主 jar、libraries、assets 索引和资源对象，仅补全缺失/大小不符的文件。
    /// 不会删除存档、Mod、配置或未识别的文件。
    /// </summary>
    public static class VersionRepairService
    {
        public static VersionRepairResult Repair(string versionName, string versionFolder, string gameDir,
            Action<string> log, CancellationToken ct, Action<int, int> progress = null)
        {
            var result = new VersionRepairResult();
            result.ProgressCallback = progress;
            Action<string> report = msg =>
            {
                try { if (log != null) log(msg); } catch { }
                try { App.AppLog.recordLog(App.AppLog.LogLevel.Info, "[VersionRepair] " + msg); } catch { }
            };
            try
            {
                ct.ThrowIfCancellationRequested();
                if (string.IsNullOrEmpty(versionName) || string.IsNullOrEmpty(versionFolder) ||
                    !Directory.Exists(versionFolder))
                    throw new DirectoryNotFoundException("版本目录不存在：" + versionFolder);

                string rootJsonPath = Path.Combine(versionFolder, versionName + ".json");
                if (!File.Exists(rootJsonPath))
                    throw new FileNotFoundException("找不到版本 JSON：" + rootJsonPath);

                var serializer = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
                var versionsDir = Path.Combine(gameDir, "versions");
                var librariesDir = Path.Combine(gameDir, "libraries");
                var assetsDir = Path.Combine(gameDir, "assets");
                var roots = new List<Dictionary<string, object>>();
                var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var root = serializer.Deserialize<Dictionary<string, object>>(File.ReadAllText(rootJsonPath));
                if (root == null) throw new InvalidDataException("版本 JSON 解析失败：" + rootJsonPath);
                roots.Add(root);
                visited.Add(versionName);

                // 如果有 inheritsFrom，也把父版本的库和资源索引纳入检查。
                string parentId = GetStr(root, "inheritsFrom");
                while (!string.IsNullOrEmpty(parentId) && visited.Add(parentId))
                {
                    string parentJson = Path.Combine(versionsDir, parentId, parentId + ".json");
                    if (!File.Exists(parentJson))
                    {
                        report("警告：找不到父版本 JSON，跳过其文件：" + parentJson);
                        break;
                    }
                    var parentRoot = serializer.Deserialize<Dictionary<string, object>>(File.ReadAllText(parentJson));
                    if (parentRoot == null) break;
                    roots.Add(parentRoot);
                    parentId = GetStr(parentRoot, "inheritsFrom");
                }

                var seenTargets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var seenAssetIndexes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                // ── 1. 主 jar ──
                string jarName = GetStr(root, "jar");
                if (string.IsNullOrEmpty(jarName)) jarName = versionName;
                string jarPath = Path.Combine(versionFolder, jarName + ".jar");
                Dictionary<string, object> clientDownload = null;
                foreach (var r in roots)
                {
                    var downloads = GetObject(r, "downloads");
                    var client = downloads != null ? GetObject(downloads, "client") : null;
                    if (client != null) { clientDownload = client; break; }
                }
                if (clientDownload != null)
                {
                    EnsureFile(jarPath, GetStr(clientDownload, "url"), GetStr(clientDownload, "sha1"),
                        GetLong(clientDownload, "size", -1), jarName + ".jar", result, report, ct, seenTargets);
                }
                else if (!File.Exists(jarPath) || new FileInfo(jarPath).Length == 0)
                {
                    lock (result)
                    {
                        result.Checked++;
                        result.Failed++;
                        result.Failures.Add(jarName + ".jar（版本 JSON 没有 client 下载信息）");
                    }
                    AdvanceRepairProgress(result);
                    report("缺失主 jar，但版本 JSON 没有 downloads.client：" + jarPath);
                }

                // ── 2. libraries ──
                var libraryTargets = new List<LibraryRepairTarget>();
                foreach (var r in roots)
                {
                    var libs = GetArray(r, "libraries");
                    if (libs == null) continue;
                    foreach (var item in libs)
                    {
                        ct.ThrowIfCancellationRequested();
                        var lib = item as Dictionary<string, object>;
                        if (lib == null || !IsAllowedForWindows(lib)) continue;
                        libraryTargets.Add(new LibraryRepairTarget
                        {
                            Lib = lib, Name = GetStr(lib, "name") ?? "(未命名库)"
                        });
                    }
                }
                DownloadLibraryTargets(libraryTargets, librariesDir, result, report, ct, seenTargets);
                try
                {
                    EnsureForgeUniversal(root, librariesDir, result, report, ct, seenTargets);
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                {
                    result.Failed++;
                    result.Failures.Add("Forge universal jar <- " + ex.Message);
                    App.AppLog.RecordCaught(ex, "VersionRepairService Forge universal");
                }
                try
                {
                    EnsureLabyModVanillaJar(root, versionFolder, gameDir, result, report, ct, seenTargets);
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                {
                    App.AppLog.RecordCaught(ex, "VersionRepairService LabyMod client jar");
                }

                // ── 3. assets ──
                foreach (var r in roots)
                {
                    var indexInfo = GetObject(r, "assetIndex");
                    if (indexInfo == null) continue;
                    string indexId = GetStr(indexInfo, "id");
                    if (string.IsNullOrEmpty(indexId) || !seenAssetIndexes.Add(indexId)) continue;
                    string indexPath = Path.Combine(assetsDir, "indexes", indexId + ".json");
                    EnsureFile(indexPath, GetStr(indexInfo, "url"), GetStr(indexInfo, "sha1"),
                        GetLong(indexInfo, "size", -1), "资源索引 " + indexId + ".json", result, report,
                        ct, seenTargets);
                    if (!File.Exists(indexPath))
                    {
                        report("缺少资源索引，跳过资源检查：" + indexPath);
                        continue;
                    }
                    Dictionary<string, object> indexRoot;
                    try { indexRoot = serializer.Deserialize<Dictionary<string, object>>(File.ReadAllText(indexPath)); }
                    catch (Exception ex)
                    {
                        result.Failed++;
                        result.Failures.Add("资源索引 " + indexId + " 解析失败 <- " + ex.Message);
                        App.AppLog.RecordCaught(ex, "VersionRepairService assets index: " + indexPath);
                        continue;
                    }
                    var objects = indexRoot != null ? GetObject(indexRoot, "objects") : null;
                    if (objects == null) continue;
                    var assetTargets = new List<AssetRepairTarget>();
                    foreach (var kv in objects)
                    {
                        ct.ThrowIfCancellationRequested();
                        var obj = kv.Value as Dictionary<string, object>;
                        if (obj == null) continue;
                        string hash = GetStr(obj, "hash");
                        long size = GetLong(obj, "size", -1);
                        if (string.IsNullOrEmpty(hash) || hash.Length < 2) continue;
                        string prefix = hash.Substring(0, 2);
                        string dest = Path.Combine(assetsDir, "objects", prefix, hash);
                        string url = "https://resources.download.minecraft.net/" + prefix + "/" + hash;
                        assetTargets.Add(new AssetRepairTarget
                        {
                            Dest = dest, Url = url,
                            MirrorUrl = "https://bmclapi2.bangbang93.com/assets/" + prefix + "/" + hash,
                            Hash = hash, Size = size, DisplayName = "资源 " + kv.Key
                        });
                    }
                    DownloadAssetTargets(assetTargets, result, report, ct, seenTargets);
                }
            }
            catch (OperationCanceledException)
            {
                result.Failures.Add("操作已取消");
                report("补全操作已取消");
            }
            catch (Exception ex)
            {
                result.Failed++;
                result.Failures.Add("检查失败 <- " + ex.Message);
                App.AppLog.RecordCaught(ex, "VersionRepairService.Repair: " + versionFolder);
                report("补全检查失败：" + ex.Message);
            }

            result.Summary = $"检查 {result.Checked} 项，已完整 {result.Skipped} 项，补全 {result.Downloaded} 项，失败 {result.Failed} 项，下载 {FormatSize(result.DownloadedBytes)}。";
            report(result.Summary);
            return result;
        }

        private static void EnsureLibrary(Dictionary<string, object> lib, string librariesDir,
            VersionRepairResult result, Action<string> report, CancellationToken ct,
            HashSet<string> seenTargets)
        {
            var downloads = GetObject(lib, "downloads");
            bool handled = false;
            if (downloads != null)
            {
                var artifact = GetObject(downloads, "artifact");
                if (artifact != null)
                {
                    string rel = GetStr(artifact, "path");
                    if (!string.IsNullOrEmpty(rel))
                    {
                        handled = true;
                        EnsureFile(Path.Combine(librariesDir, rel.Replace('/', '\\')),
                            GetStr(artifact, "url"), GetStr(artifact, "sha1"),
                            GetLong(artifact, "size", -1), "库 " + rel, result, report, ct, seenTargets);
                    }
                }
                var classifiers = GetObject(downloads, "classifiers");
                if (classifiers != null)
                {
                    foreach (var kv in classifiers)
                    {
                        if (kv.Key.IndexOf("windows", StringComparison.OrdinalIgnoreCase) < 0 &&
                            kv.Key.IndexOf("natives", StringComparison.OrdinalIgnoreCase) < 0) continue;
                        if (kv.Key.IndexOf("mac", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            kv.Key.IndexOf("linux", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                        var native = kv.Value as Dictionary<string, object>;
                        if (native == null) continue;
                        string rel = GetStr(native, "path");
                        if (string.IsNullOrEmpty(rel)) continue;
                        handled = true;
                        EnsureFile(Path.Combine(librariesDir, rel.Replace('/', '\\')),
                            GetStr(native, "url"), GetStr(native, "sha1"),
                            GetLong(native, "size", -1), "native 库 " + rel, result, report, ct, seenTargets);
                    }
                }
            }
            if (handled) return;

            string name = GetStr(lib, "name");
            string relPath = MavenNameToPath(name);
            if (string.IsNullOrEmpty(relPath))
            {
                string nm = GetStr(lib, "name") ?? "(未命名库)";
                lock (result)
                {
                    result.Checked++;
                    result.Failed++;
                    if (result.Failures.Count < 60)
                        result.Failures.Add(nm + "（无法解析 Maven 坐标）");
                }
                report("无法解析库坐标：" + nm);
                AdvanceRepairProgress(result);
                return;
            }
            string baseUrl = GetStr(lib, "url");
            string url = string.IsNullOrEmpty(baseUrl)
                ? null : (baseUrl.EndsWith("/") ? baseUrl : baseUrl + "/") + relPath;
            EnsureFile(Path.Combine(librariesDir, relPath.Replace('/', '\\')), url, null, -1,
                "库 " + relPath, result, report, ct, seenTargets);
        }

        private static void EnsureFile(string dest, string url, string sha1, long expectedSize,
            string displayName, VersionRepairResult result, Action<string> report, CancellationToken ct,
            HashSet<string> seenTargets, string fallbackUrl = null)
        {
            ct.ThrowIfCancellationRequested();
            string full = Path.GetFullPath(dest);
            lock (result)
            {
                if (!seenTargets.Add(full)) return;
                result.Checked++;
            }

            bool exists = File.Exists(dest);
            long actualSize = exists ? new FileInfo(dest).Length : -1;
            bool ok = false;
            if (exists && actualSize > 0)
            {
                if (!string.IsNullOrEmpty(sha1))
                {
                    try
                    {
                        ok = string.Equals(ComputeSha1(dest), sha1, StringComparison.OrdinalIgnoreCase);
                        if (ok && expectedSize > 0 && actualSize != expectedSize)
                            App.AppLog.recordLog(App.AppLog.LogLevel.Warn,
                                "[VersionRepair] 文件大小元数据不一致但 SHA-1 一致，按完整文件处理: " + displayName +
                                "（" + actualSize + "/" + expectedSize + "）");
                    }
                    catch { ok = false; }
                }
                else ok = expectedSize <= 0 || actualSize == expectedSize;
            }
            if (ok) { lock (result) { result.Skipped++; } AdvanceRepairProgress(result); return; }

            report("补全" + displayName);
            if (string.IsNullOrEmpty(url))
            {
                lock (result)
                {
                    result.Failed++;
                    if (result.Failures.Count < 60) result.Failures.Add(displayName + "（没有下载地址）");
                }
                AdvanceRepairProgress(result);
                return;
            }
            bool downloaded = false;
            string dir = Path.GetDirectoryName(dest);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var urls = new List<string>();
            if (!string.IsNullOrEmpty(fallbackUrl) &&
                !string.Equals(fallbackUrl, url, StringComparison.OrdinalIgnoreCase))
            {
                string category = (url ?? "").IndexOf("/assets/", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                  (url ?? "").IndexOf("resources.download.minecraft.net", StringComparison.OrdinalIgnoreCase) >= 0
                    ? VersionSourceHelper.CategoryAsset : VersionSourceHelper.CategoryLibrary;
                urls.AddRange(VersionSourceHelper.Build(new[] { url }, new[] { fallbackUrl }, category));
            }
            else if (!string.IsNullOrEmpty(url))
                urls.Add(url);
            Exception lastDownloadEx = null;
            foreach (string candidateUrl in urls)
            {
                try
                {
                    // 小资源不先发 HEAD 再下载（每个文件两次请求会让数千个资源变慢），
                    // 直接单流下载并校验；大资源仍走分段引擎。
                    if (expectedSize >= 0 && expectedSize < 256 * 1024)
                    {
                        DownloadSmallFile(candidateUrl, dest, ct);
                        if (!string.IsNullOrEmpty(sha1))
                        {
                            // SHA-1 是内容身份依据；部分接口（如 LabyMod API）返回的 size 元数据可能滞后。
                            if (!string.Equals(ComputeSha1(dest), sha1, StringComparison.OrdinalIgnoreCase))
                                throw new InvalidDataException("小资源 SHA1 校验失败");
                        }
                        else if (expectedSize > 0 && new FileInfo(dest).Length != expectedSize)
                            throw new InvalidDataException("小资源大小校验失败");
                        downloaded = true;
                    }
                    else
                    {
                        downloaded = SmartDownloader.DownloadSync(candidateUrl, dest, null, ct,
                            expectedSha1: sha1, tempNamePrefix: "repair");
                    }
                    if (downloaded) break;
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { lastDownloadEx = ex; }
            }
            if (lastDownloadEx != null && !downloaded)
                App.AppLog.RecordCaught(lastDownloadEx, "VersionRepairService.Download: " + displayName);
            if (downloaded)
            {
                long after = File.Exists(dest) ? new FileInfo(dest).Length : 0;
                bool verified = after > 0;
                if (!string.IsNullOrEmpty(sha1))
                {
                    try { verified = string.Equals(ComputeSha1(dest), sha1, StringComparison.OrdinalIgnoreCase); }
                    catch { verified = false; }
                    if (verified && expectedSize > 0 && after != expectedSize)
                        App.AppLog.recordLog(App.AppLog.LogLevel.Warn,
                            "[VersionRepair] 下载内容 SHA-1 一致但大小元数据不符，按完整文件处理: " + displayName +
                            "（" + after + "/" + expectedSize + "）");
                }
                else if (expectedSize > 0) verified = after == expectedSize;
                if (verified)
                {
                    lock (result)
                    {
                        result.Downloaded++;
                        result.DownloadedBytes += after;
                    }
                    report("已补全：" + displayName + "（" + FormatSize(after) + "）");
                    AdvanceRepairProgress(result);
                    return;
                }
            }
            lock (result)
            {
                result.Failed++;
                if (result.Failures.Count < 60)
                    result.Failures.Add(displayName + " <- " + url);
            }
            report("补全失败：" + displayName);
            AdvanceRepairProgress(result);
        }

        private static void AdvanceRepairProgress(VersionRepairResult result)
        {
            int completed, total;
            Action<int, int> callback;
            lock (result)
            {
                result.Completed++;
                completed = result.Completed;
                total = result.Checked;
                callback = result.ProgressCallback;
            }
            if (callback != null)
            {
                try { callback(completed, total); } catch { }
            }
        }

        private static void DownloadSmallFile(string url, string dest, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            string dir = Path.GetDirectoryName(dest);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64)";
            req.Timeout = 15000;
            req.ReadWriteTimeout = 15000;
            req.AllowAutoRedirect = true;
            req.AutomaticDecompression = DecompressionMethods.None;
            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var ns = resp.GetResponseStream())
            using (var fs = new FileStream(dest, FileMode.Create, FileAccess.Write,
                                           FileShare.None, 81920))
            {
                byte[] buf = new byte[81920];
                long total = resp.ContentLength;
                long received = 0;
                int read;
                while ((read = ns.Read(buf, 0, buf.Length)) > 0)
                {
                    ct.ThrowIfCancellationRequested();
                    fs.Write(buf, 0, read);
                    received += read;
                }
                if (total > 0 && received != total)
                    throw new IOException("小资源下载不完整: " + received + "/" + total);
            }
        }

        private sealed class AssetRepairTarget
        {
            public string Dest;
            public string Url;
            public string MirrorUrl;
            public string Hash;
            public long Size;
            public string DisplayName;
        }

        private sealed class LibraryRepairTarget
        {
            public Dictionary<string, object> Lib;
            public string Name;
        }

        /// <summary>加载器的几十个库也并发补全，避免大库一个接一个顺序下载。</summary>
        private static void DownloadLibraryTargets(List<LibraryRepairTarget> targets, string librariesDir,
            VersionRepairResult result, Action<string> report, CancellationToken ct,
            HashSet<string> seenTargets)
        {
            if (targets == null || targets.Count == 0) return;
            int next = 0;
            object queueLock = new object();
            var threads = new List<Thread>();
            int workers = Math.Min(8, targets.Count);
            for (int i = 0; i < workers; i++)
            {
                var worker = new Thread(() =>
                {
                    while (true)
                    {
                        if (ct.IsCancellationRequested) return;
                        LibraryRepairTarget lr;
                        lock (queueLock)
                        {
                            if (next >= targets.Count) return;
                            lr = targets[next++];
                        }
                        try
                        {
                            ct.ThrowIfCancellationRequested();
                            EnsureLibrary(lr.Lib, librariesDir, result, report, ct, seenTargets);
                        }
                        catch (OperationCanceledException) { return; }
                        catch (Exception ex)
                        {
                            lock (result)
                            {
                                result.Failed++;
                                if (result.Failures.Count < 60)
                                    result.Failures.Add(lr.Name + " <- " + ex.Message);
                            }
                            App.AppLog.RecordCaught(ex, "VersionRepairService library: " + lr.Name);
                        }
                    }
                });
                worker.IsBackground = true;
                worker.Name = "VersionRepair-Lib-" + i;
                worker.Start();
                threads.Add(worker);
            }
            foreach (var t in threads) t.Join();
            ct.ThrowIfCancellationRequested();
        }

        /// <summary>版本补全的数千个资源对象并发下载，释放更多带宽。</summary>
        private static void DownloadAssetTargets(List<AssetRepairTarget> targets,
            VersionRepairResult result, Action<string> report, CancellationToken ct,
            HashSet<string> seenTargets)
        {
            if (targets == null || targets.Count == 0) return;
            int next = 0;
            object queueLock = new object();
            var threads = new List<Thread>();
            int workers = Math.Min(12, targets.Count);
            for (int i = 0; i < workers; i++)
            {
                var worker = new Thread(() =>
                {
                    while (true)
                    {
                        if (ct.IsCancellationRequested) return;
                        AssetRepairTarget air;
                        lock (queueLock)
                        {
                            if (next >= targets.Count) return;
                            air = targets[next++];
                        }
                        try
                        {
                            ct.ThrowIfCancellationRequested();
                            EnsureFile(air.Dest, air.Url, air.Hash, air.Size, air.DisplayName,
                                result, report, ct, seenTargets, air.MirrorUrl);
                        }
                        catch (OperationCanceledException) { return; }
                        catch (Exception ex)
                        {
                            lock (result)
                            {
                                result.Failed++;
                                if (result.Failures.Count < 60)
                                    result.Failures.Add(air.DisplayName + " <- " + ex.Message);
                            }
                            App.AppLog.RecordCaught(ex, "VersionRepairService asset: " + air.DisplayName);
                        }
                    }
                });
                worker.IsBackground = true;
                worker.Name = "VersionRepair-" + i;
                worker.Start();
                threads.Add(worker);
            }
            foreach (var t in threads) t.Join();
            ct.ThrowIfCancellationRequested();
        }

        /// <summary>现代 Forge 的 FML 运行时会单独读取 universal jar（它不一定出现在 version.json）。</summary>
        private static void EnsureForgeUniversal(Dictionary<string, object> root, string librariesDir,
            VersionRepairResult result, Action<string> report, CancellationToken ct,
            HashSet<string> seenTargets)
        {
            var libs = GetArray(root, "libraries");
            if (libs == null) return;
            bool hasModLauncher = false;
            string forgeVersion = null;
            foreach (var item in libs)
            {
                var lib = item as Dictionary<string, object>;
                if (lib == null) continue;
                string name = GetStr(lib, "name");
                if (string.IsNullOrEmpty(name)) continue;
                if (name.StartsWith("cpw.mods:modlauncher:", StringComparison.OrdinalIgnoreCase))
                    hasModLauncher = true;
                var parts = name.Split(':');
                if (parts.Length >= 3 && parts[0] == "net.minecraftforge" && parts[1] == "forge")
                    forgeVersion = parts[2];
            }
            if (!hasModLauncher || string.IsNullOrEmpty(forgeVersion)) return;
            string rel = "net/minecraftforge/forge/" + forgeVersion + "/forge-" + forgeVersion + "-universal.jar";
            string dest = Path.Combine(librariesDir, rel.Replace('/', Path.DirectorySeparatorChar));
            string full = Path.GetFullPath(dest);
            if (!seenTargets.Add(full)) return;
            result.Checked++;
            if (File.Exists(dest) && new FileInfo(dest).Length > 0)
            {
                result.Skipped++;
                AdvanceRepairProgress(result);
                return;
            }

            report("补全 Forge universal jar");
            string[] urls = VersionSourceHelper.Build(
                new[] { "https://maven.minecraftforge.net/" + rel },
                new[] { "https://bmclapi2.bangbang93.com/maven/" + rel },
                VersionSourceHelper.CategoryLibrary);
            foreach (var url in urls)
            {
                ct.ThrowIfCancellationRequested();
                bool ok = false;
                try { ok = SmartDownloader.DownloadSync(url, dest, null, ct, tempNamePrefix: "repair"); }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { App.AppLog.RecordCaught(ex, "Forge universal 修复: " + url); }
                if (ok && File.Exists(dest) && new FileInfo(dest).Length > 0)
                {
                    bool isZip = false;
                    try
                    {
                        using (var fs = File.OpenRead(dest))
                            isZip = fs.ReadByte() == 0x50 && fs.ReadByte() == 0x4b;
                    }
                    catch { }
                    if (!isZip)
                    {
                        try { File.Delete(dest); } catch { }
                        continue;
                    }
                    long size = new FileInfo(dest).Length;
                    result.Downloaded++;
                    result.DownloadedBytes += size;
                    report("已补全：Forge universal jar（" + FormatSize(size) + "）");
                    AdvanceRepairProgress(result);
                    return;
                }
            }
            result.Failed++;
            if (result.Failures.Count < 60)
                result.Failures.Add("Forge universal jar（" + rel + "）");
            report("补全失败：Forge universal jar");
            AdvanceRepairProgress(result);
        }

        /// <summary>LabyMod 的 GameProvider 需要原版客户端 jar；一键补全同时维护 LabyMod 版本目录里的副本。</summary>
        private static void EnsureLabyModVanillaJar(Dictionary<string, object> root, string versionFolder,
            string gameDir, VersionRepairResult result, Action<string> report, CancellationToken ct,
            HashSet<string> seenTargets)
        {
            string mcVersion = GetStr(root, "_minecraftVersion");
            if (string.IsNullOrEmpty(mcVersion)) mcVersion = GetStr(root, "inheritsFrom");
            string id = GetStr(root, "id") ?? "";
            if (string.IsNullOrEmpty(mcVersion) ||
                (!id.StartsWith("LabyMod-", StringComparison.OrdinalIgnoreCase) &&
                 !root.ContainsKey("_minecraftVersion"))) return;
            string dest = Path.Combine(versionFolder, mcVersion + "-client.jar");
            string full = Path.GetFullPath(dest);
            if (File.Exists(dest) && new FileInfo(dest).Length > 0)
            {
                lock (result)
                {
                    if (!seenTargets.Add(full)) return;
                    result.Checked++;
                    result.Skipped++;
                }
                AdvanceRepairProgress(result);
                return;
            }
            // 已有旧缓存时先复制，不重复联网。
            try
            {
                string cache = Path.Combine(gameDir, "libraries", "net", "minecraft", "client",
                    mcVersion, mcVersion + "-client.jar");
                if (File.Exists(cache) && new FileInfo(cache).Length > 0)
                {
                    Directory.CreateDirectory(versionFolder);
                    File.Copy(cache, dest, true);
                    lock (result)
                    {
                        if (!seenTargets.Add(full)) return;
                        result.Checked++;
                        result.Skipped++;
                    }
                    AdvanceRepairProgress(result);
                    report("已复制：LabyMod 原版客户端 jar");
                    return;
                }
            }
            catch { }

            try
            {
                var entry = VersionManifestScanner.Fetch().FirstOrDefault(v =>
                    string.Equals(v.Id, mcVersion, StringComparison.OrdinalIgnoreCase));
                if (entry == null || string.IsNullOrEmpty(entry.Url))
                    throw new Exception("找不到原版 " + mcVersion + " 的版本清单");
                string json = DownloadTextSimple(entry.Url);
                var vroot = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }
                    .Deserialize<Dictionary<string, object>>(json);
                var downloads = GetObject(vroot, "downloads");
                var client = GetObject(downloads, "client");
                string url = GetStr(client, "url");
                if (string.IsNullOrEmpty(url)) throw new Exception("原版版本 JSON 缺少 downloads.client");
                EnsureFile(dest, url, GetStr(client, "sha1"), GetLong(client, "size", -1),
                    "LabyMod 原版客户端 jar", result, report, ct, seenTargets);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                lock (result)
                {
                    result.Checked++;
                    result.Failed++;
                    if (result.Failures.Count < 60)
                        result.Failures.Add("LabyMod 原版客户端 jar <- " + ex.Message);
                }
                AdvanceRepairProgress(result);
                report("补全失败：LabyMod 原版客户端 jar");
                App.AppLog.RecordCaught(ex, "VersionRepairService LabyMod VanillaJar");
            }
        }

        private static string DownloadTextSimple(string url)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Timeout = 15000;
            req.ReadWriteTimeout = 15000;
            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var reader = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                return reader.ReadToEnd();
        }

        private static string ComputeSha1(string path)
        {
            using (var sha = SHA1.Create())
            using (var fs = File.OpenRead(path))
            {
                byte[] hash = sha.ComputeHash(fs);
                var sb = new StringBuilder(hash.Length * 2);
                foreach (var b in hash) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }

        private static string FormatSize(long bytes)
        {
            if (bytes >= 1024L * 1024 * 1024) return (bytes / 1024.0 / 1024 / 1024).ToString("0.##") + " GB";
            if (bytes >= 1024L * 1024) return (bytes / 1024.0 / 1024).ToString("0.##") + " MB";
            if (bytes >= 1024) return (bytes / 1024.0).ToString("0.#") + " KB";
            return bytes + " B";
        }

        private static bool IsAllowedForWindows(Dictionary<string, object> lib)
        {
            var rules = GetArray(lib, "rules");
            if (rules == null || rules.Count == 0) return true;
            bool allowed = false;
            foreach (var item in rules)
            {
                var rule = item as Dictionary<string, object>;
                if (rule == null) continue;
                bool applies = true;
                var os = GetObject(rule, "os");
                if (os != null)
                {
                    string osName = GetStr(os, "name");
                    if (!string.IsNullOrEmpty(osName) &&
                        !string.Equals(osName, "windows", StringComparison.OrdinalIgnoreCase))
                        applies = false;
                }
                if (applies)
                {
                    string action = GetStr(rule, "action") ?? "allow";
                    allowed = string.Equals(action, "allow", StringComparison.OrdinalIgnoreCase);
                }
            }
            return allowed;
        }

        private static string MavenNameToPath(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            string[] parts = name.Split(':');
            if (parts.Length < 3) return null;
            string group = parts[0].Replace('.', '/');
            string artifact = parts[1];
            string version = parts[2];
            string classifier = parts.Length >= 4 ? parts[3] : null;
            string ext = ".jar";
            int at = version.IndexOf('@');
            if (at >= 0) { ext = "." + version.Substring(at + 1); version = version.Substring(0, at); }
            if (!string.IsNullOrEmpty(classifier) && classifier.Contains("@"))
            {
                int a2 = classifier.IndexOf('@');
                ext = "." + classifier.Substring(a2 + 1);
                classifier = classifier.Substring(0, a2);
            }
            string file = artifact + "-" + version +
                (string.IsNullOrEmpty(classifier) ? "" : "-" + classifier) + ext;
            return group + "/" + artifact + "/" + version + "/" + file;
        }

        private static string GetStr(Dictionary<string, object> dict, string key)
        {
            if (dict == null || !dict.ContainsKey(key) || dict[key] == null) return null;
            return Convert.ToString(dict[key]);
        }

        private static long GetLong(Dictionary<string, object> dict, string key, long fallback)
        {
            if (dict == null || !dict.ContainsKey(key) || dict[key] == null) return fallback;
            long value;
            return long.TryParse(Convert.ToString(dict[key]), out value) ? value : fallback;
        }

        private static Dictionary<string, object> GetObject(Dictionary<string, object> dict, string key)
        {
            if (dict == null || !dict.ContainsKey(key)) return null;
            return dict[key] as Dictionary<string, object>;
        }

        private static ArrayList GetArray(Dictionary<string, object> dict, string key)
        {
            if (dict == null || !dict.ContainsKey(key)) return null;
            return dict[key] as ArrayList;
        }
    }
}
