using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Web.Script.Serialization;
using static Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    internal class LabyMod : BaseLoaderLauncher
    {
        public override string LoaderName { get { return "LabyMod"; } }

        public static void LaunchClient(string minecraftDir, string versionName,
                                        bool isolated = false, string javaBaseDir = null,
                                        string username = null, string uuid = null,
                                        string accessToken = null, string userType = null,
                                        Action<LaunchProgress> onProgress = null)
        {
            new LabyMod().Launch(
                CreateClientContext(minecraftDir, versionName, isolated, javaBaseDir,
                                    username, uuid, accessToken, userType, onProgress));
        }

        public static void LaunchServer(string serverDir, string versionName,
                                        string javaBaseDir = null)
        {
            throw new NotSupportedException(
                "LabyMod 是纯客户端模组客户端，没有服务端。");
        }

        /// <summary>
        /// LabyMod 需要把原版 1.12.2 客户端 jar 也加进 classpath，
        /// 否则 GameProvider / FartMappingService 会拿到 null 路径崩掉。
        /// </summary>
        protected override List<string> ReorderClasspath(
            List<string> entries, LaunchContext context,
            Dictionary<string, object> root, string mainClass)
        {
            // 1) LabyMod 核心 jar 固定放首位
            string coreJar = Path.Combine(
                Path.Combine(Path.Combine(context.MinecraftDir, "versions"), context.VersionName),
                context.VersionName + ".jar");
            try
            {
                string versionDir = Path.Combine(Path.Combine(context.MinecraftDir, "versions"), context.VersionName);
                string neoRoot = Path.Combine(context.MinecraftDir, "labymod-neo");
                string neoLink = Path.Combine(versionDir, "labymod-neo");
                if (Directory.Exists(neoRoot) && !Directory.Exists(neoLink))
                {
                    InstallLabyMod.EnsureLabyModNeoLink(versionDir, neoRoot);
                    recordLog(LogLevel.Info, "[LabyMod] 已补建隔离实例的 labymod-neo 目录联接: " + neoLink + " -> " + neoRoot);
                }
            }
            catch (Exception ex)
            {
                recordLog(LogLevel.Warn, "[LabyMod] 补建 labymod-neo 目录联接失败: " + ex.Message);
            }

            if (File.Exists(coreJar))
            {
                entries.RemoveAll(e => string.Equals(e.Trim(), coreJar, StringComparison.OrdinalIgnoreCase));
                entries.Insert(0, coreJar);
            }

            // 2) 找原版 jar。LabyMod 的 JSON 里有 _minecraftVersion，
            //    优先用它；没有就退回 inheritsFrom / minecraftVersion。
            string mcVersion = null;
            if (root.ContainsKey("_minecraftVersion"))
                mcVersion = Convert.ToString(root["_minecraftVersion"]);
            else if (root.ContainsKey("inheritsFrom"))
                mcVersion = Convert.ToString(root["inheritsFrom"]);
            else if (root.ContainsKey("minecraftVersion"))
                mcVersion = Convert.ToString(root["minecraftVersion"]);

            if (!string.IsNullOrEmpty(mcVersion))
            {
                string vanillaJar = EnsureVanillaJar(context, mcVersion);

                if (File.Exists(vanillaJar))
                {
                    entries.RemoveAll(e => string.Equals(e.Trim(), vanillaJar, StringComparison.OrdinalIgnoreCase));

                    // 插到 LabyMod 核心 jar 之后
                    int idx = entries.IndexOf(coreJar) + 1;
                    if (idx <= 0) idx = 1;
                    if (idx > entries.Count) idx = entries.Count;
                    entries.Insert(idx, vanillaJar);

                    recordLog(LogLevel.Info, $"[LabyMod] 已把原版 jar 加入 classpath: {vanillaJar}");
                }
                else
                {
                    recordLog(LogLevel.Warn, $"[LabyMod] 警告：未找到原版 jar: {vanillaJar}");
                }
            }

            return entries.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>
        /// 新版的隔离安装不再保留 versions/&lt;mc&gt;/&lt;mc&gt;.jar。
        /// LabyMod 的 GameProvider 仍要求 vanilla client jar 出现在 classpath 中，
        /// 因此将它保存在 libraries 缓存中；已有版本目录或相邻目录有原版 jar 时直接复用，
        /// 否则按 Mojang 版本 JSON 下载一次（带 SHA-1 校验）。
        /// </summary>
        private static string EnsureVanillaJar(LaunchContext context, string mcVersion)
        {
            string oldPath = Path.Combine(Path.Combine(Path.Combine(context.MinecraftDir, "versions"), mcVersion), mcVersion + ".jar");
            if (File.Exists(oldPath) && new FileInfo(oldPath).Length > 0) return oldPath;

            string cache = Path.Combine(context.MinecraftDir, "libraries", "net", "minecraft", "client",
                mcVersion, mcVersion + "-client.jar");
            string labymodClient = Path.Combine(Path.Combine(context.MinecraftDir, "versions"),
                context.VersionName, mcVersion + "-client.jar");
            if (File.Exists(labymodClient) && new FileInfo(labymodClient).Length > 0) return labymodClient;
            if (File.Exists(cache) && new FileInfo(cache).Length > 0) return cache;
            try
            {
                if (VanillaPeerCache.TryCopyClientJar(mcVersion, cache)) return cache;
                var version = VersionManifestScanner.Fetch().FirstOrDefault(v =>
                    string.Equals(v.Id, mcVersion, StringComparison.OrdinalIgnoreCase));
                if (version == null || string.IsNullOrEmpty(version.Url)) return null;
                string json;
                var req = (HttpWebRequest)WebRequest.Create(version.Url);
                req.Timeout = 15000;
                req.ReadWriteTimeout = 15000;
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var reader = new StreamReader(resp.GetResponseStream()))
                    json = reader.ReadToEnd();
                var root = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json);
                var downloads = root != null && root.ContainsKey("downloads")
                    ? root["downloads"] as Dictionary<string, object> : null;
                var client = downloads != null && downloads.ContainsKey("client")
                    ? downloads["client"] as Dictionary<string, object> : null;
                string url = client != null && client.ContainsKey("url") ? Convert.ToString(client["url"]) : null;
                string sha1 = client != null && client.ContainsKey("sha1") ? Convert.ToString(client["sha1"]) : null;
                if (string.IsNullOrEmpty(url)) return null;
                if (SmartDownloader.DownloadSync(url, cache, null, default(System.Threading.CancellationToken),
                        expectedSha1: sha1, tempNamePrefix: "laby-client"))
                {
                    recordLog(LogLevel.Info, "[LabyMod] 已补全原版客户端 jar 供 classpath 使用: " + cache);
                    return cache;
                }
            }
            catch (Exception ex)
            {
                recordLog(LogLevel.Warn, "[LabyMod] 自动补全原版客户端 jar 失败: " + ex.Message);
            }
            return null;
        }
    }
}
