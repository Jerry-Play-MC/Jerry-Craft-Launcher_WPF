using System;
using System.Collections;
using System.Collections.Generic;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    /// <summary>
    /// 加载器合并版本 JSON 的公共逻辑，避免各加载器重复出现同一类去重/参数 bug。
    /// </summary>
    internal static class VersionJsonMergeHelper
    {
        public static bool HasNativeClassifiers(Dictionary<string, object> lib)
        {
            if (lib == null || !lib.ContainsKey("downloads")) return false;
            var downloads = lib["downloads"] as Dictionary<string, object>;
            return downloads != null && downloads.ContainsKey("classifiers");
        }

        /// <summary>
        /// 合并 child + parent 的 libraries：
        /// 1. child 优先（允许加载器覆盖父库）；
        /// 2. 同名库如果一条带 classifiers、另一条不带，优先保留带 classifiers 的条目
        ///    （Minecraft 1.16.5 等版本有普通 LWJGL 与 native classifiers 同名两条）。
        /// </summary>
        public static List<object> MergeLibraries(Dictionary<string, object> childRoot,
            Dictionary<string, object> parentRoot)
        {
            var result = new List<object>();
            var indexByName = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            Action<Dictionary<string, object>> add = lib =>
            {
                if (lib == null || !lib.ContainsKey("name")) return;
                string name = Convert.ToString(lib["name"]);
                if (string.IsNullOrEmpty(name)) return;
                int index;
                if (!indexByName.TryGetValue(name, out index))
                {
                    indexByName[name] = result.Count;
                    result.Add(lib);
                    return;
                }
                var existing = result[index] as Dictionary<string, object>;
                if (existing != null && HasNativeClassifiers(lib) && !HasNativeClassifiers(existing))
                    result[index] = lib;
            };

            AppendLibraries(childRoot, add);
            AppendLibraries(parentRoot, add);
            return result;
        }

        private static void AppendLibraries(Dictionary<string, object> root,
            Action<Dictionary<string, object>> add)
        {
            if (root == null || !root.ContainsKey("libraries")) return;
            var libs = root["libraries"] as IList;
            if (libs == null) return;
            foreach (var item in libs)
            {
                var lib = item as Dictionary<string, object>;
                if (lib != null) add(lib);
            }
        }

        /// <summary>
        /// 旧版版本 JSON（1.12.2 及更早 / 部分旧加载器）使用 minecraftArguments 字符串；
        /// 合并时父版本和子版本参数都需要保留，不能直接覆盖。
        /// </summary>
        public static string CombineMinecraftArguments(Dictionary<string, object> childRoot,
            Dictionary<string, object> parentRoot)
        {
            string parent = parentRoot != null && parentRoot.ContainsKey("minecraftArguments")
                ? parentRoot["minecraftArguments"] as string : null;
            string child = childRoot != null && childRoot.ContainsKey("minecraftArguments")
                ? childRoot["minecraftArguments"] as string : null;
            if (string.IsNullOrEmpty(parent) && string.IsNullOrEmpty(child)) return null;
            if (string.IsNullOrEmpty(parent)) return child;
            if (string.IsNullOrEmpty(child)) return parent;
            return parent + " " + child;
        }
    }
}
