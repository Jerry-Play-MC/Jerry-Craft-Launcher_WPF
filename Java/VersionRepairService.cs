using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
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
            Action<string> log, CancellationToken ct)
        {
            var result = new VersionRepairResult();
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
                    result.Checked++;
                    result.Failed++;
                    result.Failures.Add(jarName + ".jar（版本 JSON 没有 client 下载信息）");
                    report("缺失主 jar，但版本 JSON 没有 downloads.client：" + jarPath);
                }

                // ── 2. libraries ──
                foreach (var r in roots)
                {
                    var libs = GetArray(r, "libraries");
                    if (libs == null) continue;
                    foreach (var item in libs)
                    {
                        ct.ThrowIfCancellationRequested();
                        var lib = item as Dictionary<string, object>;
                        if (lib == null || !IsAllowedForWindows(lib)) continue;
                        string libName = GetStr(lib, "name") ?? "(未命名库)";
                        try
                        {
                            EnsureLibrary(lib, librariesDir, result, report, ct, seenTargets);
                        }
                        catch (OperationCanceledException) { throw; }
                        catch (Exception ex)
                        {
                            result.Failed++;
                            result.Failures.Add(libName + " <- " + ex.Message);
                            App.AppLog.RecordCaught(ex, "VersionRepairService library: " + libName);
                        }
                    }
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
                        try
                        {
                            EnsureFile(dest, url, hash, size, "资源 " + kv.Key, result, report, ct, seenTargets);
                        }
                        catch (OperationCanceledException) { throw; }
                        catch (Exception ex)
                        {
                            result.Failed++;
                            if (result.Failures.Count < 60) result.Failures.Add(kv.Key + " <- " + ex.Message);
                            App.AppLog.RecordCaught(ex, "VersionRepairService asset: " + kv.Key);
                        }
                    }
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
                result.Checked++;
                result.Failed++;
                string nm = GetStr(lib, "name") ?? "(未命名库)";
                result.Failures.Add(nm + "（无法解析 Maven 坐标）");
                report("无法解析库坐标：" + nm);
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
            HashSet<string> seenTargets)
        {
            ct.ThrowIfCancellationRequested();
            string full = Path.GetFullPath(dest);
            if (!seenTargets.Add(full)) return;
            result.Checked++;

            bool exists = File.Exists(dest);
            long actualSize = exists ? new FileInfo(dest).Length : -1;
            bool ok = exists && actualSize > 0 &&
                (expectedSize <= 0 || actualSize == expectedSize);
            if (ok) { result.Skipped++; return; }

            report("补全" + displayName);
            if (string.IsNullOrEmpty(url))
            {
                result.Failed++;
                if (result.Failures.Count < 60) result.Failures.Add(displayName + "（没有下载地址）");
                return;
            }
            bool downloaded = false;
            try
            {
                string dir = Path.GetDirectoryName(dest);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                downloaded = SmartDownloader.DownloadSync(url, dest, null, ct,
                    expectedSha1: sha1, tempNamePrefix: "repair");
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                App.AppLog.RecordCaught(ex, "VersionRepairService.Download: " + displayName);
            }
            if (downloaded)
            {
                long after = File.Exists(dest) ? new FileInfo(dest).Length : 0;
                bool verified = after > 0 &&
                    (expectedSize <= 0 || after == expectedSize);
                if (verified && !string.IsNullOrEmpty(sha1))
                {
                    try { verified = string.Equals(ComputeSha1(dest), sha1, StringComparison.OrdinalIgnoreCase); }
                    catch { verified = false; }
                }
                if (verified)
                {
                    result.Downloaded++;
                    result.DownloadedBytes += after;
                    report("已补全：" + displayName + "（" + FormatSize(after) + "）");
                    return;
                }
            }
            result.Failed++;
            if (result.Failures.Count < 60)
                result.Failures.Add(displayName + " <- " + url);
            report("补全失败：" + displayName);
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
