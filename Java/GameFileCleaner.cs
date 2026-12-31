using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Web.Script.Serialization;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    public class GameFileCleanupResult
    {
        public int ScannedVersions;
        public int DeletedFiles;
        public long DeletedBytes;
        public int KeptLibraryFiles;
        public int KeptAssetFiles;
    }

    /// <summary>
    /// 清理没有被任何版本引用的游戏库与资源文件。
    /// 读取 .minecraft\versions\*\*.json，收集各版本的 libraries 条目与 assetIndex，
    /// 再遍历 .minecraft\libraries 和 .minecraft\assets，删除所有实例都没有引用的文件。
    /// 被占用的文件自动跳过。
    /// </summary>
    public static class GameFileCleaner
    {
        public static GameFileCleanupResult Clean(string minecraftDir)
        {
            return CleanInternal(minecraftDir, true);
        }

        /// <summary>只清理未被任何已安装版本 JSON 引用的 libraries 文件（保留 assets），用于安装后清理构建/处理器专用库。</summary>
        public static GameFileCleanupResult CleanBuildOnlyLibraries(string minecraftDir)
        {
            return CleanInternal(minecraftDir, false);
        }

        private static GameFileCleanupResult CleanInternal(string minecraftDir, bool includeAssets)
        {
            if (string.IsNullOrEmpty(minecraftDir) || !Directory.Exists(minecraftDir))
                throw new DirectoryNotFoundException("未找到 .minecraft 目录：" + minecraftDir);

            string versionsDir = Path.Combine(minecraftDir, "versions");
            string librariesDir = Path.Combine(minecraftDir, "libraries");
            string assetsDir = Path.Combine(minecraftDir, "assets");

            var keepLibraries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var keepIndexes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var keepObjects = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var keepLogConfigs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int versionCount = 0;

            if (Directory.Exists(versionsDir))
            {
                foreach (var versionDir in Directory.GetDirectories(versionsDir))
                {
                    string versionName = Path.GetFileName(versionDir);
                    string jsonPath = Path.Combine(versionDir, versionName + ".json");

                    if (!File.Exists(jsonPath))
                    {
                        var jsons = Directory.GetFiles(versionDir, "*.json");
                        if (jsons.Length == 0) continue;
                        jsonPath = jsons[0];
                    }

                    Dictionary<string, object> root;
                    try
                    {
                        var ser = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
                        root = ser.Deserialize<Dictionary<string, object>>(File.ReadAllText(jsonPath));
                    }
                    catch
                    {
                        // 无法解析的版本 JSON 不能确定它引用了什么，直接中止避免误删
                        throw new InvalidDataException("版本 JSON 解析失败，已取消清理：" + jsonPath);
                    }

                    if (root == null) continue;
                    versionCount++;

                    CollectLibraries(root, keepLibraries);
                    CollectLogConfig(root, keepLogConfigs);

                    string assetId = null;
                    var assetIndexObj = JsonHelper.GetObject(root, "assetIndex");
                    if (assetIndexObj != null) assetId = JsonHelper.GetString(assetIndexObj, "id");
                    if (string.IsNullOrEmpty(assetId)) assetId = JsonHelper.GetString(root, "assets");
                    if (!string.IsNullOrEmpty(assetId)) keepIndexes.Add(assetId);

                    // 带 inheritsFrom 的加载器 / 整合实例：父版本引用的库与资源同样要保留
                    string inherits = JsonHelper.GetString(root, "inheritsFrom");
                    if (!string.IsNullOrEmpty(inherits))
                    {
                        AddParentReferences(inherits, versionsDir, keepLibraries, keepIndexes,
                            keepLogConfigs, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
                    }
                }
            }

            if (versionCount == 0)
                throw new InvalidOperationException("没有找到任何有效的版本 JSON，已取消清理。");

            // 读取被引用的 asset index，收集其中所有对象哈希
            if (includeAssets && Directory.Exists(assetsDir))
            {
                foreach (var id in keepIndexes)
                {
                    string indexPath = Path.Combine(assetsDir, "indexes", id + ".json");
                    if (!File.Exists(indexPath)) continue;

                    try
                    {
                        var ser = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
                        var idx = ser.Deserialize<Dictionary<string, object>>(File.ReadAllText(indexPath));
                        var objects = JsonHelper.GetObject(idx, "objects");
                        if (objects == null) continue;

                        foreach (var kv in objects)
                        {
                            var obj = kv.Value as Dictionary<string, object>;
                            string hash = obj != null ? JsonHelper.GetString(obj, "hash") : null;
                            if (!string.IsNullOrEmpty(hash) && hash.Length >= 2)
                                keepObjects.Add(hash);
                        }
                    }
                    catch (Exception __jclEx) {
                        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/GameFileCleaner.cs:115");
 }
                }
            }

            var result = new GameFileCleanupResult { ScannedVersions = versionCount };

            // 清理 libraries 中没有被任何版本引用的文件
            if (Directory.Exists(librariesDir))
            {
                foreach (var file in SafeEnumerateFiles(librariesDir))
                {
                    string rel = GetRelativePath(librariesDir, file);
                    if (keepLibraries.Contains(rel))
                    {
                        result.KeptLibraryFiles++;
                        continue;
                    }
                    TryDeleteFile(file, result);
                }
                RemoveEmptySubdirectories(librariesDir);
            }

            // 清理 assets 中没有被任何版本引用的文件
            if (includeAssets && Directory.Exists(assetsDir))
            {
                foreach (var file in SafeEnumerateFiles(assetsDir))
                {
                    string rel = GetRelativePath(assetsDir, file);
                    if (IsAssetReferenced(rel, keepIndexes, keepObjects, keepLogConfigs))
                    {
                        result.KeptAssetFiles++;
                        continue;
                    }
                    TryDeleteFile(file, result);
                }
                RemoveEmptySubdirectories(assetsDir);
            }

            return result;
        }

        // ===================== 版本 JSON 引用收集 =====================

        /// <summary>
        /// Forge 1.13+ / 1.16.5 等版本的 version.json 只引用普通 forge jar，
        /// 但 FML 运行时还会按固定路径读取 installer 提供的 universal jar。
        /// 它不在任何 version.json 的 libraries 中，清理构建库时不能误删。
        /// </summary>
        private static bool IsLoaderRuntimeLibrary(string relativePath)
        {
            if (string.IsNullOrEmpty(relativePath)) return false;
            string rel = relativePath.Replace('\\', '/');
            string file = Path.GetFileName(rel);
            bool forgeRuntime = file.EndsWith("-universal.jar", StringComparison.OrdinalIgnoreCase) ||
                                file.EndsWith("-client.jar", StringComparison.OrdinalIgnoreCase) ||
                                file.EndsWith("-server.jar", StringComparison.OrdinalIgnoreCase);
            if (!forgeRuntime) return false;
            return rel.StartsWith("net/minecraftforge/forge/", StringComparison.OrdinalIgnoreCase) ||
                   rel.StartsWith("net/neoforged/neoforge/", StringComparison.OrdinalIgnoreCase) ||
                   rel.StartsWith("net/neoforged/forge/", StringComparison.OrdinalIgnoreCase);
        }

        private static void AddParentReferences(string versionName, string versionsDir,
            HashSet<string> keepLibraries, HashSet<string> keepIndexes,
            HashSet<string> keepLogConfigs, HashSet<string> visited)
        {
            if (string.IsNullOrEmpty(versionName) || !visited.Add(versionName)) return;

            string parentJson = Path.Combine(versionsDir, versionName, versionName + ".json");
            if (!File.Exists(parentJson)) return;

            try
            {
                var ser = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
                var root = ser.Deserialize<Dictionary<string, object>>(File.ReadAllText(parentJson));
                if (root == null) return;

                CollectLibraries(root, keepLibraries);
                CollectLogConfig(root, keepLogConfigs);

                string assetId = null;
                var assetIndexObj = JsonHelper.GetObject(root, "assetIndex");
                if (assetIndexObj != null) assetId = JsonHelper.GetString(assetIndexObj, "id");
                if (string.IsNullOrEmpty(assetId)) assetId = JsonHelper.GetString(root, "assets");
                if (!string.IsNullOrEmpty(assetId)) keepIndexes.Add(assetId);

                string inherits = JsonHelper.GetString(root, "inheritsFrom");
                if (!string.IsNullOrEmpty(inherits))
                    AddParentReferences(inherits, versionsDir, keepLibraries, keepIndexes,
                        keepLogConfigs, visited);
            }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/GameFileCleaner.cs:187");
 }
        }

        /// <summary>
        /// version JSON 的 logging.client.file.id 指向 assets/log_configs/&lt;id&gt;，
        /// 这些文件不在 assetIndex 里，但同样被版本引用，必须保留。
        /// </summary>
        private static void CollectLogConfig(Dictionary<string, object> root, HashSet<string> keep)
        {
            var logging = JsonHelper.GetObject(root, "logging");
            var client = JsonHelper.GetObject(logging, "client");
            var file = JsonHelper.GetObject(client, "file");
            string id = JsonHelper.GetString(file, "id");
            if (!string.IsNullOrEmpty(id))
                keep.Add(id);
        }

        private static void CollectLibraries(Dictionary<string, object> root,
            HashSet<string> keep)
        {
            var libs = JsonHelper.GetArray(root, "libraries");
            if (libs == null) return;

            foreach (var item in libs)
            {
                var lib = item as Dictionary<string, object>;
                if (lib == null) continue;

                string name = JsonHelper.GetString(lib, "name");

                // 无论有没有 downloads 字段，都由 maven 坐标推导出标准路径
                string mainPath = MavenNameToPath(name, null);
                AddKeepPath(keep, mainPath);

                var downloads = JsonHelper.GetObject(lib, "downloads");
                if (downloads != null)
                {
                    var artifact = JsonHelper.GetObject(downloads, "artifact");
                    if (artifact != null)
                        AddKeepPath(keep, JsonHelper.GetString(artifact, "path"));

                    var classifiers = JsonHelper.GetObject(downloads, "classifiers");
                    if (classifiers != null)
                    {
                        foreach (var kv in classifiers)
                        {
                            var c = kv.Value as Dictionary<string, object>;
                            if (c != null) AddKeepPath(keep, JsonHelper.GetString(c, "path"));
                        }
                    }
                }

                // 旧版 natives 映射：natives -> { windows: "natives-windows" }
                var natives = JsonHelper.GetObject(lib, "natives");
                if (natives != null)
                {
                    foreach (var kv in natives)
                    {
                        string classifier = kv.Value as string;
                        if (string.IsNullOrEmpty(classifier)) continue;

                        classifier = classifier.Replace("${arch}", "64");
                        AddKeepPath(keep, MavenNameToPath(name, classifier));
                    }
                }
            }
        }

        private static void AddKeepPath(HashSet<string> keep, string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            keep.Add(path.Replace('/', '\\').TrimStart('\\'));
        }

        /// <summary>group:artifact:version[:classifier][@ext] → maven 相对路径。</summary>
        private static string MavenNameToPath(string name, string classifierOverride)
        {
            if (string.IsNullOrEmpty(name)) return null;

            string ext = "jar";
            int at = name.LastIndexOf('@');
            if (at >= 0)
            {
                ext = name.Substring(at + 1);
                name = name.Substring(0, at);
            }

            var parts = name.Split(':');
            if (parts.Length < 3) return null;

            string group = parts[0];
            string artifact = parts[1];
            string version = parts[2];
            string classifier = parts.Length > 3 ? parts[3] : null;
            if (!string.IsNullOrEmpty(classifierOverride)) classifier = classifierOverride;

            string file = artifact + "-" + version
                + (string.IsNullOrEmpty(classifier) ? "" : "-" + classifier)
                + "." + ext;

            return group.Replace('.', '/') + "/" + artifact + "/" + version + "/" + file;
        }

        // ===================== 资源引用判断 =====================

        private static bool IsAssetReferenced(string relativePath,
            HashSet<string> keepIndexes, HashSet<string> keepObjects,
            HashSet<string> keepLogConfigs)
        {
            string rel = relativePath.Replace('\\', '/');

            if (rel.StartsWith("log_configs/", StringComparison.OrdinalIgnoreCase))
            {
                string logFile = rel.Substring("log_configs/".Length);
                return keepLogConfigs.Contains(logFile);
            }

            if (rel.StartsWith("indexes/", StringComparison.OrdinalIgnoreCase))
            {
                string fileName = rel.Substring("indexes/".Length);
                if (!fileName.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) return false;
                string id = fileName.Substring(0, fileName.Length - ".json".Length);
                return keepIndexes.Contains(id);
            }

            if (rel.StartsWith("objects/", StringComparison.OrdinalIgnoreCase))
            {
                string rest = rel.Substring("objects/".Length);
                string hash = rest.Contains("/") ? rest.Substring(rest.LastIndexOf('/') + 1) : rest;
                return keepObjects.Contains(hash);
            }

            // 旧版本的虚拟资源：virtual/<assetIndexId>/... 与 skins/<assetIndexId>/...
            if (rel.StartsWith("virtual/", StringComparison.OrdinalIgnoreCase) ||
                rel.StartsWith("skins/", StringComparison.OrdinalIgnoreCase))
            {
                string rest = rel.Substring(rel.IndexOf('/') + 1);
                int slash = rest.IndexOf('/');
                string id = slash >= 0 ? rest.Substring(0, slash) : rest;
                return keepIndexes.Contains(id);
            }

            return false;
        }

        // ===================== 文件与目录工具 =====================

        private static IEnumerable<string> SafeEnumerateFiles(string dir)
        {
            string[] files;
            try { files = Directory.GetFiles(dir); }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/GameFileCleaner.cs:338");
 files = new string[0]; }

            foreach (var f in files) yield return f;

            string[] subs;
            try { subs = Directory.GetDirectories(dir); }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/GameFileCleaner.cs:344");
 subs = new string[0]; }

            foreach (var sub in subs)
            {
                try
                {
                    if ((File.GetAttributes(sub) & FileAttributes.ReparsePoint) != 0) continue;
                }
                catch (Exception __jclEx) {
                    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/GameFileCleaner.cs:352");
 continue; }

                foreach (var f in SafeEnumerateFiles(sub)) yield return f;
            }
        }

        private static string GetRelativePath(string baseDir, string file)
        {
            string baseFull = Path.GetFullPath(baseDir).TrimEnd('\\') + "\\";
            string fileFull = Path.GetFullPath(file);

            if (fileFull.StartsWith(baseFull, StringComparison.OrdinalIgnoreCase))
                return fileFull.Substring(baseFull.Length);

            return Path.GetFileName(file);
        }

        private static void TryDeleteFile(string file, GameFileCleanupResult result)
        {
            try
            {
                long len = new FileInfo(file).Length;
                File.Delete(file);
                result.DeletedFiles++;
                result.DeletedBytes += len;
            }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/GameFileCleaner.cs:378");
 } // 被占用的文件跳过
        }

        private static void RemoveEmptySubdirectories(string root)
        {
            string[] subs;
            try { subs = Directory.GetDirectories(root); }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/GameFileCleaner.cs:385");
 return; }

            foreach (var sub in subs)
            {
                try
                {
                    if ((File.GetAttributes(sub) & FileAttributes.ReparsePoint) != 0) continue;
                }
                catch (Exception __jclEx) {
                    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/GameFileCleaner.cs:393");
 continue; }

                DeleteIfEmpty(sub);
            }
        }

        private static bool DeleteIfEmpty(string dir)
        {
            string[] subs;
            try { subs = Directory.GetDirectories(dir); }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/GameFileCleaner.cs:403");
 return false; }

            foreach (var sub in subs)
            {
                try
                {
                    if ((File.GetAttributes(sub) & FileAttributes.ReparsePoint) != 0) continue;
                }
                catch (Exception __jclEx) {
                    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/GameFileCleaner.cs:411");
 continue; }

                DeleteIfEmpty(sub);
            }

            try
            {
                if (Directory.GetFiles(dir).Length == 0 && Directory.GetDirectories(dir).Length == 0)
                {
                    Directory.Delete(dir, false);
                    return true;
                }
            }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/GameFileCleaner.cs:424");
 }
            return false;
        }
    }
}
