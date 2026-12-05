using System;
using System.Collections.Generic;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    /// <summary>
    /// 版本列表的数据源选择：官方源 / 国内镜像（BMCLAPI）/ 自动（镜像优先，失败回落官方）。
    /// 只影响"查询版本列表"（加载器版本列表、游戏版本清单等），不影响游戏文件的下载地址。
    /// </summary>
    public static class VersionSourceHelper
    {
        public const string Auto = "auto";
        public const string Mirror = "mirror";
        public const string Official = "official";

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

            if (mirror.Count == 0) return official.ToArray();
            if (official.Count == 0) return mirror.ToArray();

            switch (Current)
            {
                case Mirror:
                    return mirror.ToArray();

                case Official:
                    return official.ToArray();

                default:
                    var list = new List<string>(mirror.Count + official.Count);
                    list.AddRange(mirror);
                    list.AddRange(official);
                    return list.ToArray();
            }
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
