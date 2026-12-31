using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    /// <summary>FCL 风格深度删除：仅清理被删除版本引用、且其他版本未引用的库与资源。</summary>
    internal static class VersionDeepCleaner
    {
        private sealed class Refs
        {
            public HashSet<string> Libraries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public HashSet<string> AssetIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public HashSet<string> UnresolvedAssets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public HashSet<string> Objects = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }

        public sealed class CleanResult
        {
            public int Libraries, AssetIndexes, AssetObjects, VirtualDirs;
            public long FreedBytes;
        }

        public static CleanResult DeleteVersionAndClean(string gameDir, string versionName, string versionFolder)
        {
            string versionsDir = Path.Combine(gameDir, "versions");
            string librariesDir = Path.GetFullPath(Path.Combine(gameDir, "libraries"));
            string assetsDir = Path.GetFullPath(Path.Combine(gameDir, "assets"));
            string indexesDir = Path.Combine(assetsDir, "indexes");
            string objectsDir = Path.Combine(assetsDir, "objects");
            string virtualDir = Path.Combine(assetsDir, "virtual");

            // 必须先解析目标版本引用，再删除版本目录。
            var all = new Dictionary<string, Dictionary<string, object>>(StringComparer.OrdinalIgnoreCase);
            if (Directory.Exists(versionsDir))
            {
                foreach (var d in Directory.GetDirectories(versionsDir))
                {
                    string id = Path.GetFileName(d);
                    var root = ReadRoot(d, id);
                    if (root == null) return null; // 有不认识的版本时不做共享清理，宁可不删
                    all[id] = root;
                }
            }
            var targetRefs = CollectRefs(versionName, all, librariesDir, indexesDir, objectsDir);
            var protectedRefs = new Refs();
            foreach (var kv in all)
            {
                if (string.Equals(kv.Key, versionName, StringComparison.OrdinalIgnoreCase)) continue;
                var r = CollectRefs(kv.Key, all, librariesDir, indexesDir, objectsDir);
                protectedRefs.Libraries.UnionWith(r.Libraries);
                protectedRefs.AssetIds.UnionWith(r.AssetIds);
                protectedRefs.UnresolvedAssets.UnionWith(r.UnresolvedAssets);
                protectedRefs.Objects.UnionWith(r.Objects);
            }
            if (Directory.Exists(versionFolder)) Directory.Delete(versionFolder, true);

            var result = new CleanResult();
            foreach (string file in targetRefs.Libraries)
            {
                if (protectedRefs.Libraries.Contains(file)) continue;
                if (!IsWithin(file, librariesDir) || !File.Exists(file)) continue;
                try
                {
                    long size = new FileInfo(file).Length;
                    File.Delete(file);
                    result.Libraries++; result.FreedBytes += size;
                    PruneEmptyDirs(Path.GetDirectoryName(file), librariesDir);
                }
                catch { }
            }
            foreach (string assetId in targetRefs.AssetIds)
            {
                if (protectedRefs.AssetIds.Contains(assetId) || protectedRefs.UnresolvedAssets.Contains(assetId)) continue;
                string index = Path.Combine(indexesDir, assetId + ".json");
                if (IsWithin(index, indexesDir) && File.Exists(index))
                {
                    try
                    {
                        long size = new FileInfo(index).Length;
                        File.Delete(index); result.AssetIndexes++; result.FreedBytes += size;
                    }
                    catch { }
                }
                foreach (string obj in ObjectsForIndex(index, objectsDir))
                {
                    if (protectedRefs.Objects.Contains(obj) || !IsWithin(obj, objectsDir) || !File.Exists(obj)) continue;
                    try
                    {
                        long size = new FileInfo(obj).Length;
                        File.Delete(obj); result.AssetObjects++; result.FreedBytes += size;
                        PruneEmptyDirs(Path.GetDirectoryName(obj), objectsDir);
                    }
                    catch { }
                }
                string vdir = Path.Combine(virtualDir, assetId);
                if (IsWithin(vdir, virtualDir) && Directory.Exists(vdir))
                {
                    try { Directory.Delete(vdir, true); result.VirtualDirs++; }
                    catch { }
                }
            }
            return result;
        }

        private static Dictionary<string, object> ReadRoot(string folder, string id)
        {
            try
            {
                string path = Path.Combine(folder, id + ".json");
                if (!File.Exists(path)) return null;
                var ser = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
                return ser.Deserialize<Dictionary<string, object>>(File.ReadAllText(path));
            }
            catch { return null; }
        }

        private static Refs CollectRefs(string id, Dictionary<string, Dictionary<string, object>> all,
            string librariesDir, string indexesDir, string objectsDir)
        {
            var refs = new Refs();
            CollectRefsInternal(id, all, refs, new HashSet<string>(StringComparer.OrdinalIgnoreCase),
                librariesDir, indexesDir, objectsDir);
            return refs;
        }

        private static void CollectRefsInternal(string id, Dictionary<string, Dictionary<string, object>> all,
            Refs refs, HashSet<string> visited, string librariesDir, string indexesDir, string objectsDir)
        {
            if (string.IsNullOrEmpty(id) || !visited.Add(id)) return;
            Dictionary<string, object> root;
            if (!all.TryGetValue(id, out root) || root == null) return;
            object inherited;
            if (root.TryGetValue("inheritsFrom", out inherited) && inherited != null)
                CollectRefsInternal(Convert.ToString(inherited), all, refs, visited, librariesDir, indexesDir, objectsDir);
            var libs = root.ContainsKey("libraries") ? root["libraries"] as ArrayList : null;
            if (libs != null) foreach (var item in libs)
            {
                var lib = item as Dictionary<string, object>;
                if (lib == null) continue;
                var dl = lib.ContainsKey("downloads") ? lib["downloads"] as Dictionary<string, object> : null;
                if (dl != null)
                {
                    var artifact = dl.ContainsKey("artifact") ? dl["artifact"] as Dictionary<string, object> : null;
                    if (artifact != null && artifact.ContainsKey("path"))
                        refs.Libraries.Add(Path.GetFullPath(Path.Combine(librariesDir, Convert.ToString(artifact["path"]).Replace('/', '\\'))));
                    var cls = dl.ContainsKey("classifiers") ? dl["classifiers"] as Dictionary<string, object> : null;
                    if (cls != null) foreach (var kv in cls)
                    {
                        var c = kv.Value as Dictionary<string, object>;
                        if (c != null && c.ContainsKey("path"))
                            refs.Libraries.Add(Path.GetFullPath(Path.Combine(librariesDir, Convert.ToString(c["path"]).Replace('/', '\\'))));
                    }
                }
                else if (lib.ContainsKey("name"))
                {
                    string rel = MavenToPath(Convert.ToString(lib["name"]));
                    if (!string.IsNullOrEmpty(rel)) refs.Libraries.Add(Path.GetFullPath(Path.Combine(librariesDir, rel)));
                }
            }
            string aid = null;
            if (root.ContainsKey("assetIndex"))
            {
                var ai = root["assetIndex"] as Dictionary<string, object>;
                if (ai != null && ai.ContainsKey("id")) aid = Convert.ToString(ai["id"]);
            }
            if (string.IsNullOrEmpty(aid) && root.ContainsKey("assets")) aid = Convert.ToString(root["assets"]);
            if (string.IsNullOrEmpty(aid)) return;
            refs.AssetIds.Add(aid);
            string index = Path.Combine(indexesDir, aid + ".json");
            if (!File.Exists(index)) { refs.UnresolvedAssets.Add(aid); return; }
            try
            {
                var ser = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
                var idx = ser.Deserialize<Dictionary<string, object>>(File.ReadAllText(index));
                var objs = idx != null && idx.ContainsKey("objects") ? idx["objects"] as Dictionary<string, object> : null;
                if (objs == null) { refs.UnresolvedAssets.Add(aid); return; }
                foreach (var kv in objs)
                {
                    var obj = kv.Value as Dictionary<string, object>;
                    string hash = obj != null && obj.ContainsKey("hash") ? Convert.ToString(obj["hash"]) : null;
                    if (hash != null && hash.Length >= 2)
                        refs.Objects.Add(Path.GetFullPath(Path.Combine(objectsDir, hash.Substring(0, 2), hash)));
                }
            }
            catch { refs.UnresolvedAssets.Add(aid); }
        }

        private static IEnumerable<string> ObjectsForIndex(string index, string objectsDir)
        {
            var list = new List<string>();
            try
            {
                if (!File.Exists(index)) return list;
                var ser = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
                var idx = ser.Deserialize<Dictionary<string, object>>(File.ReadAllText(index));
                var objs = idx != null && idx.ContainsKey("objects") ? idx["objects"] as Dictionary<string, object> : null;
                if (objs != null) foreach (var kv in objs)
                {
                    var obj = kv.Value as Dictionary<string, object>;
                    string hash = obj != null && obj.ContainsKey("hash") ? Convert.ToString(obj["hash"]) : null;
                    if (hash != null && hash.Length >= 2)
                        list.Add(Path.GetFullPath(Path.Combine(objectsDir, hash.Substring(0, 2), hash)));
                }
            }
            catch { }
            return list;
        }

        private static string MavenToPath(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            var parts = name.Split(':');
            if (parts.Length < 3) return null;
            string group = parts[0].Replace('.', '/');
            string file = parts[1] + "-" + parts[2] + (parts.Length > 3 ? "-" + parts[3] : "") + ".jar";
            return group + "/" + parts[1] + "/" + parts[2] + "/" + file;
        }

        private static bool IsWithin(string file, string root)
        {
            try
            {
                string full = Path.GetFullPath(file).TrimEnd('\\');
                string r = Path.GetFullPath(root).TrimEnd('\\');
                return full.StartsWith(r + "\\", StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        private static void PruneEmptyDirs(string dir, string stopRoot)
        {
            try
            {
                string root = Path.GetFullPath(stopRoot).TrimEnd('\\');
                while (!string.IsNullOrEmpty(dir) && IsWithin(dir, root) &&
                       Directory.Exists(dir) && Directory.GetFiles(dir).Length == 0 &&
                       Directory.GetDirectories(dir).Length == 0)
                {
                    Directory.Delete(dir);
                    dir = Path.GetDirectoryName(dir);
                }
            }
            catch { }
        }
    }
}
