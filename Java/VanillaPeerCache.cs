using System;
using System.Collections.Generic;
using System.IO;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    /// <summary>查找同一电脑相邻 .minecraft 目录中相同原版版本的文件，命中后直接复制，省去重复下载。</summary>
    internal static class VanillaPeerCache
    {
        private static readonly object CacheLock = new object();
        private static string[] _roots = new string[0];
        private static DateTime _cachedAt = DateTime.MinValue;
        private static string _cachedFor;

        private static string[] GetRoots()
        {
            string current = App.Config != null ? App.Config.GameDir : null;
            if (string.IsNullOrEmpty(current)) return new string[0];
            lock (CacheLock)
            {
                if (_cachedFor == current && DateTime.UtcNow - _cachedAt < TimeSpan.FromMinutes(3))
                    return _roots;
                var list = new List<string>();
                try
                {
                    string full = Path.GetFullPath(current).TrimEnd('\\');
                    string parent = Path.GetDirectoryName(full);
                    for (int depth = 0; depth < 2 && !string.IsNullOrEmpty(parent); depth++)
                    {
                        try
                        {
                            foreach (string dir in Directory.GetDirectories(parent))
                            {
                                if (list.Count >= 40) break;
                                AddCandidate(list, dir, full);
                                string dotMc = Path.Combine(dir, ".minecraft");
                                if (Directory.Exists(dotMc)) AddCandidate(list, dotMc, full);
                            }
                        }
                        catch { }
                        parent = Path.GetDirectoryName(parent);
                    }
                }
                catch { }
                try
                {
                    string appDataMc = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), ".minecraft");
                    if (Directory.Exists(appDataMc)) AddCandidate(list, appDataMc, current);
                }
                catch { }
                _roots = list.ToArray();
                _cachedFor = current;
                _cachedAt = DateTime.UtcNow;
                return _roots;
            }
        }

        private static void AddCandidate(List<string> list, string dir, string current)
        {
            try
            {
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;
                string full = Path.GetFullPath(dir).TrimEnd('\\');
                if (string.Equals(full, Path.GetFullPath(current).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                    return;
                if (!Directory.Exists(Path.Combine(full, "libraries")) &&
                    !Directory.Exists(Path.Combine(full, "versions"))) return;
                if (!list.Contains(full)) list.Add(full);
            }
            catch { }
        }

        public static bool TryCopyRelative(string dest, long expectedSize)
        {
            try
            {
                if (File.Exists(dest)) return false;
                string full = Path.GetFullPath(dest);
                string sub; string rel;
                int i = full.IndexOf("\\libraries\\", StringComparison.OrdinalIgnoreCase);
                if (i >= 0) { sub = "libraries"; rel = full.Substring(i + "\\libraries\\".Length); }
                else
                {
                    i = full.IndexOf("\\assets\\", StringComparison.OrdinalIgnoreCase);
                    if (i < 0) return false;
                    sub = "assets"; rel = full.Substring(i + "\\assets\\".Length);
                }
                foreach (string root in GetRoots())
                {
                    string src = Path.Combine(root, sub, rel);
                    try
                    {
                        if (!File.Exists(src)) continue;
                        long len = new FileInfo(src).Length;
                        if (len <= 0 || (expectedSize > 0 && len != expectedSize)) continue;
                        string dir = Path.GetDirectoryName(dest);
                        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                        File.Copy(src, dest, true);
                        App.AppLog.recordLog(App.AppLog.LogLevel.Info,
                            "[Vanilla] 复用其他目录原版文件: " + src + " -> " + dest);
                        return true;
                    }
                    catch { }
                }
            }
            catch { }
            return false;
        }

        public static bool TryCopyClientJar(string version, string dest)
        {
            try
            {
                if (File.Exists(dest)) return false;
                foreach (string root in GetRoots())
                {
                    string src = Path.Combine(root, "versions", version, version + ".jar");
                    try
                    {
                        if (!File.Exists(src) || new FileInfo(src).Length <= 0) continue;
                        string dir = Path.GetDirectoryName(dest);
                        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                        File.Copy(src, dest, true);
                        App.AppLog.recordLog(App.AppLog.LogLevel.Info,
                            "[Vanilla] 复用其他目录原版主 jar: " + src);
                        return true;
                    }
                    catch { }
                }
            }
            catch { }
            return false;
        }
    }
}
