using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    /// <summary>
    /// 版本列表 / 下载地址的数据源选择：官方源 / 国内镜像（BMCLAPI）/ 自动（镜像优先，失败回落官方）。
    /// 无论设置成哪一种，都会保留另一侧作为兜底：
    /// 镜像挂掉（例如 BMCL maven 返回 403）时不会因此整批下载失败。
    /// </summary>
    public static class VersionSourceHelper
    {
        public const string Auto = "auto";
        public const string Mirror = "mirror";
        public const string Official = "official";
        public const string CategoryAsset = "asset";
        public const string CategoryLibrary = "library";
        public const string CategoryMinecraftVersion = "mcversion";
        public const string CategoryLoaderVersion = "loaderversion";
        public const string CategoryLoaderInstaller = "loaderinstaller";
        public const string CategoryLoaderLibrary = "loaderlibrary";

        /// <summary>按下载类别读取用户设置，默认值由产品要求决定。</summary>
        public static string PowerFor(string category)
        {
            switch (category)
            {
                case CategoryAsset: return SettingsManager.GetAssetSource();
                case CategoryLibrary: return SettingsManager.GetLibrarySource();
                case CategoryMinecraftVersion: return SettingsManager.GetMinecraftVersionListSource();
                case CategoryLoaderVersion: return SettingsManager.GetLoaderVersionListSource();
                case CategoryLoaderInstaller: return SettingsManager.GetLoaderInstallerSource();
                case CategoryLoaderLibrary: return SettingsManager.GetLoaderLibrarySource();
                default: return Current;
            }
        }

        /// <summary>按类别排序候选源；auto 表示官方优先、镜像兜底，显式选择镜像时镜像优先。</summary>
        public static string[] Build(string[] officialUrls, string[] mirrorUrls, string category)
        {
            List<string> official = Clean(officialUrls);
            List<string> mirror = Clean(mirrorUrls);
            string mode = PowerFor(category);
            if (mode == Auto && official.Count > 0 && mirror.Count > 0)
                mode = ResolveAutoMode(category, official[0], mirror[0]);
            return Order(official, mirror, mode);
        }
        public static string[] Build(string officialUrl, string mirrorUrl, string category)
        {
            string[] official = string.IsNullOrEmpty(officialUrl) ? null : new[] { officialUrl };
            string[] mirror = string.IsNullOrEmpty(mirrorUrl) ? null : new[] { mirrorUrl };
            return Build(official, mirror, category);
        }

        /// <summary>当前设置值。非法值/空值一律按 auto 处理。</summary>
        public static string Current
        {
            get
            {
                string v = SettingsManager.GetVersionListSource();

                if (string.Equals(v, Mirror, StringComparison.OrdinalIgnoreCase))
                    return Mirror;
                if (string.Equals(v, Official, StringComparison.OrdinalIgnoreCase))
                    return Official;

                return Auto;
            }
        }

        /// <summary>
        /// 按当前设置把候选 URL 排好序：
        ///   official → 只用官方；
        ///   mirror   → 只用镜像；
        ///   auto     → 镜像在前、官方兜底（调用方拿到第一个非空结果就停）。
        /// 某一侧为空时自动忽略该侧。
        /// </summary>
        public static string[] Build(string officialUrl, string mirrorUrl)
        {
            string[] official = string.IsNullOrEmpty(officialUrl) ? null : new[] { officialUrl };
            string[] mirror = string.IsNullOrEmpty(mirrorUrl) ? null : new[] { mirrorUrl };
            return Build(official, mirror);
        }

        public static string[] Build(string[] officialUrls, string[] mirrorUrls)
        {
            List<string> official = Clean(officialUrls);
            List<string> mirror = Clean(mirrorUrls);
            return Order(official, mirror, Current);
        }

        private static string[] Order(List<string> official, List<string> mirror, string mode)
        {
            if (mirror.Count == 0) return official.ToArray();
            if (official.Count == 0) return mirror.ToArray();

            // auto 采用官方优先、镜像兜底；这是原版权限 CDN 最快且避免 BMCLAPI 429 的行为。
            // 需要国内镜像的用户可显式选择“BMCLAPI 镜像”。
            switch (mode)
            {
                case Mirror:
                {
                    // 镜像优先，但镜像失败时必须回落官方，不能直接判死
                    var list = new List<string>(mirror.Count + official.Count);
                    list.AddRange(mirror);
                    list.AddRange(official);
                    return list.ToArray();
                }

                default:
                {
                    var list = new List<string>(official.Count + mirror.Count);
                    list.AddRange(official);
                    list.AddRange(mirror);
                    return list.ToArray();
                }
            }
        }

        private sealed class ProbeCacheEntry
        {
            public string Mode;
            public DateTime ExpiresUtc;
        }
        private static readonly object ProbeLock = new object();
        private static readonly Dictionary<string, ProbeCacheEntry> ProbeCache =
            new Dictionary<string, ProbeCacheEntry>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// 自动模式：用一次很小的 Range 请求分别测两边响应，选更快的优先源。
        /// 结果按类别/主机缓存 5 分钟，避免每个文件都测速。
        /// </summary>
        private static string ResolveAutoMode(string category, string officialUrl, string mirrorUrl)
        {
            string key;
            try
            {
                key = category + "|" + new Uri(officialUrl).Host + "|" + new Uri(mirrorUrl).Host;
            }
            catch { return Official; }
            lock (ProbeLock)
            {
                ProbeCacheEntry cached;
                if (ProbeCache.TryGetValue(key, out cached) && cached.ExpiresUtc > DateTime.UtcNow)
                    return cached.Mode;
                double officialMs = ProbeLatency(officialUrl);
                double mirrorMs = ProbeLatency(mirrorUrl);
                string chosen;
                if (officialMs == double.MaxValue && mirrorMs == double.MaxValue) chosen = Official;
                else if (mirrorMs < officialMs) chosen = Mirror;
                else chosen = Official;
                ProbeCache[key] = new ProbeCacheEntry
                {
                    Mode = chosen,
                    ExpiresUtc = DateTime.UtcNow.AddMinutes(chosen == Official && mirrorMs == double.MaxValue ? 1 : 5)
                };
                return chosen;
            }
        }

        private static double ProbeLatency(string url)
        {
            var sw = Stopwatch.StartNew();
            try
            {
                var req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "GET";
                req.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64)";
                req.Timeout = 2000;
                req.ReadWriteTimeout = 2000;
                req.AllowAutoRedirect = true;
                req.AutomaticDecompression = DecompressionMethods.None;
                req.AddRange(0, 127);
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var stream = resp.GetResponseStream())
                {
                    if ((int)resp.StatusCode < 200 || (int)resp.StatusCode >= 400)
                        return double.MaxValue;
                    byte[] buf = new byte[128];
                    stream.Read(buf, 0, buf.Length);
                }
                return sw.Elapsed.TotalMilliseconds;
            }
            catch { return double.MaxValue; }
        }

        private static List<string> Clean(string[] urls)
        {
            var list = new List<string>();
            if (urls == null) return list;

            foreach (string u in urls)
            {
                if (string.IsNullOrEmpty(u)) continue;
                if (list.Contains(u)) continue;
                list.Add(u);
            }
            return list;
        }
    }
}
