using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    public class GameCompressionResult
    {
        public int ScannedVersions;
        public int RemappedObjects;
        public int UpdatedIndexes;
        public int UpdatedVersionFiles;
        public int RestoredVersions;
        public int DownloadedFiles;
        public int FailedDownloads;
        public List<string> Errors = new List<string>();
    }

    /// <summary>
    /// 「压缩游戏」：把不同实例 assetIndex 中「同名但不同 hash/size」的资源统一指向体积最小的一份，
    /// 重算 assetIndex 的 SHA1 并回写所有引用该 assetIndex 的版本 JSON。
    /// 关闭压缩时重新联网获取官方版本 JSON / assetIndex 并补全缺失的 asset 文件。
    /// 同名判定：对象 key 最后一个 '/' 之后的文件名完全一致。
    /// </summary>
    public static class GameAssetCompressor
    {
        private const string OfficialManifestUrl = "https://piston-meta.mojang.com/mc/game/version_manifest.json";
        private const string OfficialResourcesUrl = "https://resources.download.minecraft.net";

        private class IndexDoc
        {
            public string Id;
            public string Path;
            public Dictionary<string, object> Root;
            public Dictionary<string, object> Objects;
            public bool Modified;
        }

        private class VersionDoc
        {
            public string Path;
            public Dictionary<string, object> Root;
            public Dictionary<string, object> AssetIndex;
            public string AssetId;
            public bool Modified;
        }

        private class AssetEntry
        {
            public IndexDoc Index;
            public Dictionary<string, object> Obj;
            public string Hash;
            public long Size;
            public string BaseName;
        }

        public static bool IsEnabled()
        {
            try { return SettingsManager.GetCompressGameAssets(); }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/GameAssetCompressor.cs:65");
 return false; }
        }

        // ============================================================
        //  压缩优化
        // ============================================================

        /// <summary>对目前已有的全部实例执行一次压缩优化（只比较磁盘上实际存在的文件）。</summary>
        public static GameCompressionResult OptimizeExisting(string minecraftDir)
        {
            return Optimize(minecraftDir, onlyExistingFiles: true);
        }

        /// <summary>下载/安装某个版本后调用（启用压缩时）：优化它引用的 assetIndex 及与其同名的资源。</summary>
        public static GameCompressionResult OptimizeForAssetIndex(string minecraftDir, string assetIndexId)
        {
            return Optimize(minecraftDir, onlyExistingFiles: false);
        }

        private static GameCompressionResult Optimize(string minecraftDir, bool onlyExistingFiles)
        {
            var result = new GameCompressionResult();
            if (string.IsNullOrEmpty(minecraftDir)) return result;

            var versions = new List<VersionDoc>();
            var indexes = new Dictionary<string, IndexDoc>(StringComparer.OrdinalIgnoreCase);
            LoadDocuments(minecraftDir, versions, indexes);
            result.ScannedVersions = versions.Count;

            // 收集所有 assetIndex 对象条目
            var entries = new List<AssetEntry>();
            foreach (var idx in indexes.Values)
            {
                foreach (var kv in idx.Objects)
                {
                    var obj = kv.Value as Dictionary<string, object>;
                    if (obj == null) continue;

                    string hash = JsonHelper.GetString(obj, "hash");
                    if (string.IsNullOrEmpty(hash)) continue;

                    long size = JsonHelper.GetLong(obj, "size", -1);
                    if (size <= 0)
                    {
                        string sub = hash.Length >= 2 ? hash.Substring(0, 2) : "00";
                        string full = System.IO.Path.Combine(minecraftDir, "assets", "objects", sub, hash);
                        try { if (File.Exists(full)) size = new FileInfo(full).Length; } catch (Exception __jclEx) {
    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/GameAssetCompressor.cs:111");
 }
                    }

                    entries.Add(new AssetEntry
                    {
                        Index = idx,
                        Obj = obj,
                        Hash = hash,
                        Size = size,
                        BaseName = GetBaseName(kv.Key),
                    });
                }
            }

            // 按「最后一个斜杠后的文件名」分组（不区分大小写，Windows 文件系统语义）
            var groups = new Dictionary<string, List<AssetEntry>>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in entries)
            {
                List<AssetEntry> list;
                if (!groups.TryGetValue(e.BaseName, out list))
                {
                    list = new List<AssetEntry>();
                    groups[e.BaseName] = list;
                }
                list.Add(e);
            }

            foreach (var g in groups)
            {
                var allEntries = g.Value;
                if (allEntries.Count <= 1) continue;

                // 同一个 assetIndex 里如果有多个不同 hash 的同名对象（例如各种方块踩踏音效
                // step1.ogg、各种生物的 1.ogg），它们其实是不同的资源，绝不能合并。
                // 只有「每个索引里同名对象唯一，但不同索引之间 hash 不同」的跨版本同名资源才优化。
                var hashesPerIndex = new Dictionary<IndexDoc, HashSet<string>>();
                foreach (var e in allEntries)
                {
                    HashSet<string> set;
                    if (!hashesPerIndex.TryGetValue(e.Index, out set))
                    {
                        set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        hashesPerIndex[e.Index] = set;
                    }
                    set.Add(e.Hash);
                }

                bool ambiguous = false;
                foreach (var set in hashesPerIndex.Values)
                {
                    if (set.Count > 1) { ambiguous = true; break; }
                }
                if (ambiguous) continue;

                var list = allEntries;
                if (onlyExistingFiles)
                    list = list.Where(e => ObjectFileExists(minecraftDir, e.Hash)).ToList();
                if (list.Count <= 1) continue;

                bool hasDifferent = false;
                var distinctHashes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var e in list) distinctHashes.Add(e.Hash);
                if (distinctHashes.Count <= 1) continue;
                hasDifferent = true;
                if (!hasDifferent) continue;

                // 选最小的一份：size 小者优先；size 相同优先已有的物理文件
                AssetEntry best = null;
                foreach (var e in list)
                {
                    if (best == null) { best = e; continue; }

                    bool eEffective = e.Size > 0 ? true : false;
                    bool bestEffective = best.Size > 0 ? true : false;
                    long es = eEffective ? e.Size : long.MaxValue;
                    long bs = bestEffective ? best.Size : long.MaxValue;

                    if (es < bs) { best = e; continue; }
                    if (es > bs) continue;

                    bool eExists = ObjectFileExists(minecraftDir, e.Hash);
                    bool bExists = ObjectFileExists(minecraftDir, best.Hash);
                    if (eExists != bExists)
                    {
                        if (eExists) best = e;
                        continue;
                    }

                    if (string.Compare(e.Hash, best.Hash, StringComparison.OrdinalIgnoreCase) < 0)
                        best = e;
                }

                if (best == null) continue;

                long bestSize = best.Size;
                if (bestSize <= 0)
                {
                    try
                    {
                        string full = ObjectPath(minecraftDir, best.Hash);
                        if (File.Exists(full)) bestSize = new FileInfo(full).Length;
                    }
                    catch (Exception __jclEx) {
                        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/GameAssetCompressor.cs:213");
 }
                }

                foreach (var e in list)
                {
                    if (string.Equals(e.Hash, best.Hash, StringComparison.OrdinalIgnoreCase) &&
                        (bestSize <= 0 || e.Size == bestSize))
                        continue;

                    e.Obj["hash"] = best.Hash;
                    if (bestSize > 0) e.Obj["size"] = bestSize;
                    e.Index.Modified = true;
                    result.RemappedObjects++;
                }
            }

            // 写回被修改的 assetIndex，并重算 SHA1 / size
            foreach (var idx in indexes.Values)
            {
                if (!idx.Modified) continue;

                try
                {
                    File.WriteAllText(idx.Path, Serialize(idx.Root), new UTF8Encoding(false));
                    string sha1 = ComputeSha1(idx.Path);
                    long length = new FileInfo(idx.Path).Length;

                    foreach (var v in versions)
                    {
                        if (!string.Equals(v.AssetId, idx.Id, StringComparison.OrdinalIgnoreCase)) continue;

                        v.AssetIndex["sha1"] = sha1;
                        v.AssetIndex["size"] = length;
                        v.Modified = true;
                    }

                    result.UpdatedIndexes++;
                }
                catch (Exception ex)
                {
                    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(ex, "Java/GameAssetCompressor.cs:251");

                    result.Errors.Add("写入 assetIndex 失败 " + idx.Id + ": " + ex.Message);
                }
            }

            foreach (var v in versions)
            {
                if (!v.Modified) continue;
                try
                {
                    File.WriteAllText(v.Path, Serialize(v.Root), new UTF8Encoding(false));
                    result.UpdatedVersionFiles++;
                }
                catch (Exception ex)
                {
                    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(ex, "Java/GameAssetCompressor.cs:265");

                    result.Errors.Add("写入版本 JSON 失败 " + v.Path + ": " + ex.Message);
                }
            }

            return result;
        }

        private static void LoadDocuments(string minecraftDir, List<VersionDoc> versions,
            Dictionary<string, IndexDoc> indexes)
        {
            string versionsDir = System.IO.Path.Combine(minecraftDir, "versions");
            string assetsIndexesDir = System.IO.Path.Combine(minecraftDir, "assets", "indexes");

            if (!Directory.Exists(versionsDir)) return;

            foreach (var versionDir in Directory.GetDirectories(versionsDir))
            {
                string versionName = System.IO.Path.GetFileName(versionDir);
                string jsonPath = System.IO.Path.Combine(versionDir, versionName + ".json");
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
                catch (Exception __jclEx) {
                    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/GameAssetCompressor.cs:299");
 continue; }

                if (root == null) continue;

                var assetIndex = JsonHelper.GetObject(root, "assetIndex");
                if (assetIndex == null) continue;

                string id = JsonHelper.GetString(assetIndex, "id");
                if (string.IsNullOrEmpty(id)) continue;

                var vd = new VersionDoc
                {
                    Path = jsonPath,
                    Root = root,
                    AssetIndex = assetIndex,
                    AssetId = id,
                };
                versions.Add(vd);

                if (!indexes.ContainsKey(id))
                {
                    string idxPath = System.IO.Path.Combine(assetsIndexesDir, id + ".json");
                    if (File.Exists(idxPath))
                    {
                        try
                        {
                            var ser = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
                            var idxRoot = ser.Deserialize<Dictionary<string, object>>(File.ReadAllText(idxPath));
                            var objects = JsonHelper.GetObject(idxRoot, "objects");
                            if (idxRoot != null && objects != null)
                            {
                                indexes[id] = new IndexDoc
                                {
                                    Id = id,
                                    Path = idxPath,
                                    Root = idxRoot,
                                    Objects = objects,
                                };
                            }
                        }
                        catch (Exception __jclEx) {
                            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/GameAssetCompressor.cs:339");
 }
                    }
                }
            }
        }

        private static string GetBaseName(string key)
        {
            if (string.IsNullOrEmpty(key)) return "";
            int slash = key.LastIndexOf('/');
            if (slash >= 0 && slash + 1 < key.Length) return key.Substring(slash + 1);
            return key;
        }

        private static string ObjectPath(string minecraftDir, string hash)
        {
            string sub = hash.Length >= 2 ? hash.Substring(0, 2) : "00";
            return System.IO.Path.Combine(minecraftDir, "assets", "objects", sub, hash);
        }

        private static bool ObjectFileExists(string minecraftDir, string hash)
        {
            try { return File.Exists(ObjectPath(minecraftDir, hash)); }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/GameAssetCompressor.cs:362");
 return false; }
        }

        private static string Serialize(Dictionary<string, object> root)
        {
            var ser = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            return ser.Serialize(root);
        }

        private static string ComputeSha1(string file)
        {
            using (var sha = SHA1.Create())
            using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                byte[] hash = sha.ComputeHash(fs);
                var sb = new StringBuilder(hash.Length * 2);
                foreach (var b in hash) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }

        // ============================================================
        //  关闭压缩：重新联网恢复官方 version.json / assetIndex 并补全文件
        // ============================================================

        public static GameCompressionResult RestoreOriginalFromNetwork(string minecraftDir, Action<string> log = null)
        {
            var result = new GameCompressionResult();

            if (string.IsNullOrEmpty(minecraftDir) || !Directory.Exists(minecraftDir))
                throw new DirectoryNotFoundException("未找到 .minecraft 目录：" + minecraftDir);

            string versionsDir = System.IO.Path.Combine(minecraftDir, "versions");
            string assetsDir = System.IO.Path.Combine(minecraftDir, "assets");

            string manifestJson;
            try
            {
                manifestJson = HttpGetString(OfficialManifestUrl);
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException("获取官方版本清单失败：" + ex.Message, ex);
            }

            var manifestUrls = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var ser = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
                var manifest = ser.Deserialize<Dictionary<string, object>>(manifestJson);
                var versionsArr = JsonHelper.GetArray(manifest, "versions");
                if (versionsArr != null)
                {
                    foreach (var item in versionsArr)
                    {
                        var v = item as Dictionary<string, object>;
                        if (v == null) continue;
                        string id = JsonHelper.GetString(v, "id");
                        string url = JsonHelper.GetString(v, "url");
                        if (!string.IsNullOrEmpty(id) && !string.IsNullOrEmpty(url))
                            manifestUrls[id] = url;
                    }
                }
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException("解析官方版本清单失败：" + ex.Message, ex);
            }

            if (!Directory.Exists(versionsDir)) return result;

            var fetchedIndexes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var versionDir in Directory.GetDirectories(versionsDir))
            {
                string versionName = System.IO.Path.GetFileName(versionDir);
                string jsonPath = System.IO.Path.Combine(versionDir, versionName + ".json");
                if (!File.Exists(jsonPath))
                {
                    var jsons = Directory.GetFiles(versionDir, "*.json");
                    if (jsons.Length == 0) continue;
                    jsonPath = jsons[0];
                }

                result.ScannedVersions++;
                Dictionary<string, object> root = null;
                Dictionary<string, object> existingRoot = null;
                try { existingRoot = Deserialize(File.ReadAllText(jsonPath)); } catch (Exception __jclEx) {
    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/GameAssetCompressor.cs:449");
 }
                bool existingIsLoader = IsLoaderModified(existingRoot);

                string officialUrl;
                bool isOfficial = manifestUrls.TryGetValue(versionName, out officialUrl);

                if (isOfficial && !existingIsLoader)
                {
                    try
                    {
                        string freshJson = HttpGetString(officialUrl);
                        var freshRoot = Deserialize(freshJson);
                        if (freshRoot == null) throw new InvalidDataException("版本 JSON 内容为空");
                        File.WriteAllText(jsonPath, freshJson, new UTF8Encoding(false));
                        root = freshRoot;
                        result.RestoredVersions++;
                        if (log != null) log("已重新获取版本 JSON：" + versionName);
                    }
                    catch (Exception ex)
                    {
                        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(ex, "Java/GameAssetCompressor.cs:467");

                        result.Errors.Add(versionName + " 版本 JSON 获取失败: " + ex.Message);
                        if (log != null) log("版本 JSON 获取失败：" + versionName + " - " + ex.Message);
                    }
                }
                else if (existingIsLoader)
                {
                    // Forge / NeoForge / Fabric / Quilt / LabyMod 等版本的 JSON 不是官方原版 JSON，
                    // 绝不能用官方同名的原版 JSON 覆盖，否则加载器定义会丢失。
                    root = existingRoot;
                    if (log != null) log("检测到加载器版本，保留现有版本 JSON：" + versionName);
                }
                else
                {
                    if (log != null) log("非官方清单中的版本，保留现有版本 JSON：" + versionName);
                }

                if (root == null)
                {
                    root = existingRoot;
                }

                if (root == null) continue;

                var assetIndex = JsonHelper.GetObject(root, "assetIndex");
                if (assetIndex == null) continue;

                string id = JsonHelper.GetString(assetIndex, "id");
                if (string.IsNullOrEmpty(id)) continue;

                string indexUrl = JsonHelper.GetString(assetIndex, "url");
                string idxPath = System.IO.Path.Combine(assetsDir, "indexes", id + ".json");

                bool needFetchIndex = !fetchedIndexes.Contains(id) && !string.IsNullOrEmpty(indexUrl);
                if (needFetchIndex)
                {
                    try
                    {
                        string idxJson = HttpGetString(indexUrl);
                        if (Deserialize(idxJson) == null) throw new InvalidDataException("assetIndex 内容为空");
                        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(idxPath));
                        File.WriteAllText(idxPath, idxJson, new UTF8Encoding(false));
                        fetchedIndexes.Add(id);
                        if (log != null) log("已重新获取 assetIndex：" + id);
                    }
                    catch (Exception ex)
                    {
                        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(ex, "Java/GameAssetCompressor.cs:513");

                        result.Errors.Add(versionName + " assetIndex 获取失败: " + ex.Message);
                        if (log != null) log("assetIndex 获取失败：" + id + " - " + ex.Message);
                    }
                }

                if (!File.Exists(idxPath)) continue;

                // 让版本 JSON 的 assetIndex.sha1 / size 与实际索引文件一致
                try
                {
                    string actualSha1 = ComputeSha1(idxPath);
                    long actualLength = new FileInfo(idxPath).Length;
                    bool changed = false;

                    if (!string.Equals(JsonHelper.GetString(assetIndex, "sha1"), actualSha1,
                        StringComparison.OrdinalIgnoreCase))
                    {
                        assetIndex["sha1"] = actualSha1;
                        changed = true;
                    }
                    if (JsonHelper.GetLong(assetIndex, "size", -1) != actualLength)
                    {
                        assetIndex["size"] = actualLength;
                        changed = true;
                    }
                    if (changed)
                    {
                        File.WriteAllText(jsonPath, Serialize(root), new UTF8Encoding(false));
                        result.UpdatedVersionFiles++;
                    }
                }
                catch (Exception ex)
                {
                    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(ex, "Java/GameAssetCompressor.cs:546");

                    result.Errors.Add(versionName + " 版本 JSON 更新失败: " + ex.Message);
                }

                // 补全缺失的 asset 对象
                Dictionary<string, object> idxRoot;
                try { idxRoot = Deserialize(File.ReadAllText(idxPath)); }
                catch (Exception __jclEx) {
                    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/GameAssetCompressor.cs:554");
 continue; }

                var objects = JsonHelper.GetObject(idxRoot, "objects");
                if (objects == null) continue;

                string objectsDir = System.IO.Path.Combine(assetsDir, "objects");

                foreach (var kv in objects)
                {
                    var obj = kv.Value as Dictionary<string, object>;
                    if (obj == null) continue;

                    string hash = JsonHelper.GetString(obj, "hash");
                    if (string.IsNullOrEmpty(hash) || hash.Length < 2) continue;

                    string full = System.IO.Path.Combine(objectsDir, hash.Substring(0, 2), hash);
                    if (File.Exists(full) && new FileInfo(full).Length > 0) continue;

                    string url = OfficialResourcesUrl + "/" + hash.Substring(0, 2) + "/" + hash;
                    try
                    {
                        HttpDownloadFile(url, full);
                        result.DownloadedFiles++;
                    }
                    catch (Exception ex)
                    {
                        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(ex, "Java/GameAssetCompressor.cs:578");

                        result.FailedDownloads++;
                        result.Errors.Add(versionName + " 补全资源失败 " + hash + ": " + ex.Message);
                        if (log != null) log("补全资源失败：" + hash + " - " + ex.Message);
                    }
                }
            }

            return result;
        }

        /// <summary>
        /// 判断版本 JSON 是否是加载器 / 整合实例（不能当作原版 JSON 被官方版本覆盖）。
        /// </summary>
        private static bool IsLoaderModified(Dictionary<string, object> root)
        {
            if (root == null) return false;

            string mainClass = JsonHelper.GetString(root, "mainClass") ?? "";
            string id = JsonHelper.GetString(root, "id") ?? "";
            string inherits = JsonHelper.GetString(root, "inheritsFrom") ?? "";
            string combined = (mainClass + " " + id).ToLowerInvariant();

            if (!string.IsNullOrEmpty(inherits)) return true;

            string[] markers =
            {
                "forge", "neoforge", "fabric", "quilt", "labymod",
                "launchwrapper", "liteloader", "tweak", "knotclient",
            };
            foreach (var m in markers)
                if (combined.IndexOf(m, StringComparison.OrdinalIgnoreCase) >= 0) return true;

            var libraries = JsonHelper.GetArray(root, "libraries");
            if (libraries != null)
            {
                foreach (var item in libraries)
                {
                    var lib = item as Dictionary<string, object>;
                    if (lib == null) continue;
                    string name = (JsonHelper.GetString(lib, "name") ?? "").ToLowerInvariant();
                    if (name.Contains("net.minecraftforge") || name.Contains("net.neoforged") ||
                        name.Contains("net.fabricmc") || name.Contains("org.quiltmc") ||
                        name.Contains("liteloader") || name.Contains("labymod"))
                        return true;
                }
            }

            return false;
        }

        private static Dictionary<string, object> Deserialize(string json)
        {
            try
            {
                var ser = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
                return ser.Deserialize<Dictionary<string, object>>(json);
            }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/GameAssetCompressor.cs:637");
 return null; }
        }

        private static HttpWebRequest CreateRequest(string url)
        {
            try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; } catch (Exception __jclEx) {
    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/GameAssetCompressor.cs:642");
 }

            var req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) JerryCraftLauncher/1.0";
            req.Timeout = 30000;
            req.ReadWriteTimeout = 60000;
            req.AllowAutoRedirect = true;
            req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            return req;
        }

        private static string HttpGetString(string url)
        {
            var req = CreateRequest(url);
            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var stream = resp.GetResponseStream())
            using (var sr = new StreamReader(stream, Encoding.UTF8))
                return sr.ReadToEnd();
        }

        private static void HttpDownloadFile(string url, string dest)
        {
            string dir = System.IO.Path.GetDirectoryName(dest);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            string tmp = dest + ".gc_tmp";
            try
            {
                var req = CreateRequest(url);
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var stream = resp.GetResponseStream())
                using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    byte[] buffer = new byte[81920];
                    int read;
                    while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
                        fs.Write(buffer, 0, read);
                }

                if (File.Exists(dest)) File.Delete(dest);
                File.Move(tmp, dest);
            }
            catch
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch (Exception __jclEx) {
    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/GameAssetCompressor.cs:687");
 }
                throw;
            }
        }
    }
}
