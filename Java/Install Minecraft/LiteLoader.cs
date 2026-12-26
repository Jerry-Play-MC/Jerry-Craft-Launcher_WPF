using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using static Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    internal class InstallLiteLoader
    {
        // ===================== 源 =====================
        private const string BMCL_BASE = "https://bmclapi2.bangbang93.com";
        private const string BMCL_MAVEN = BMCL_BASE + "/maven/";
        private const string QLU_MAVEN = "https://mirrors.qlu.edu.cn/bmclapi/maven/";
        private const string LITELOADER_MAVEN = "http://dl.liteloader.com/versions/";
        private const string MOJANG_LIBS = "https://libraries.minecraft.net/";
        private const string MAVEN_CENTRAL = "https://repo1.maven.org/maven2/";

        // ===================== 下载参数 =====================
        private const int RETRY_ROUNDS = 8;
        private const int BUFFER_SIZE = 256 * 1024;
        private const int HTTP_TIMEOUT_MS = 30000;
        private const int NORMAL_DELAY_MS = 1000;
        private const int RATE_LIMIT_DELAY_MS = 20000;
        private const int ROUND_DELAY_MS = 3000;

        private const string UA_STRING =
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 " +
            "(KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36";

        private static readonly object _consoleLock = new object();

        // ===================== 统一异常日志 =====================
        private static void LogEx(string context, Exception ex, LogLevel level = LogLevel.Error)
        {
            recordLog(level, context + " -> " + (ex == null ? "null" : ex.ToString()));
        }

        // ===================== 内部模型 =====================
        private class LiteLoaderLibrary
        {
            public string Name { get; set; }
            public string Url { get; set; }
        }

        private class LiteLoaderInfo
        {
            public string Version { get; set; }
            public string TweakClass { get; set; }
            public string FileName { get; set; }
            public string Md5 { get; set; }
            public List<LiteLoaderLibrary> Libraries = new List<LiteLoaderLibrary>();
        }

        private enum HttpErrorKind
        {
            None, NotFound, Forbidden, RateLimited, Other
        }

        // ===================== 公开入口 =====================

        /// <summary>独立安装 LiteLoader（不与 Forge 组合）。</summary>
        public static void InstallClient(string version, string minecraftDir, string loaderParam,
            TaskGroup group = null, CancellationToken ct = default(CancellationToken), InstallStages stages = null,
            ManualResetEventSlim vanillaClientJarReady = null, string vanillaVersionDir = null)
        {
            InstallClientInternal(version, minecraftDir, loaderParam, null, ct, vanillaClientJarReady, vanillaVersionDir);
        }

        /// <summary>提前解析独立 LiteLoader 的最终版本 ID，供原版 JSON / 主 jar 直接写入加载器目录。</summary>
        public static string ResolveInstallVersionId(string mcVersion, string loaderParam)
        {
            var info = GetLiteLoaderInfo(mcVersion, loaderParam);
            if (info == null || string.IsNullOrEmpty(info.Version))
                throw new Exception("未找到适用于 Minecraft " + mcVersion + " 的 LiteLoader");
            return mcVersion + "-LiteLoader" + info.Version;
        }

        /// <summary>
        /// 与 Forge 组合安装。inheritsFrom 指向 Forge 版本，
        /// minecraftArguments 使用 --tweakClass FMLTweaker --cascadedTweaks LiteLoaderTweaker。
        /// </summary>
        /// <returns>生成的 LiteLoader 版本 ID</returns>
        public static string InstallClientForForge(
            string version, string minecraftDir, string loaderParam, string forgeVersionId)
        {
            if (string.IsNullOrEmpty(forgeVersionId))
                throw new ArgumentException("forgeVersionId 不能为空", "forgeVersionId");

            return InstallClientInternal(version, minecraftDir, loaderParam, forgeVersionId);
        }

        // ===================== 服务端：不支持 =====================
        public static void InstallServer(string version, string serverDir, string loaderParam)
        {
            throw new NotSupportedException(
                "LiteLoader 是纯客户端模组加载器，没有独立的服务端。\n" +
                "如需服务端请改用 Forge / NeoForge / Fabric / Quilt。");
        }

        // ===================== 核心安装逻辑 =====================
        private static string InstallClientInternal(
            string version, string minecraftDir, string loaderParam, string forgeVersionId,
            CancellationToken ct = default(CancellationToken),
            ManualResetEventSlim vanillaClientJarReady = null,
            string vanillaVersionDir = null)
        {
            if (string.IsNullOrEmpty(version))
                throw new ArgumentException("版本号不能为空", "version");
            if (string.IsNullOrEmpty(minecraftDir))
                throw new ArgumentException(".minecraft 路径不能为空", "minecraftDir");

            minecraftDir = Path.GetFullPath(minecraftDir);

            bool withForge = !string.IsNullOrEmpty(forgeVersionId);

            recordLog(LogLevel.Info, $"[LiteLoader] 开始安装客户端 LiteLoader {version}"
                + (withForge ? $"（与 Forge 组合，继承 {forgeVersionId}）" : ""));

            var info = GetLiteLoaderInfo(version, loaderParam);
            if (info == null)
                throw new Exception(
                    $"未找到适用于 Minecraft {version} 的 LiteLoader。\n" +
                    "LiteLoader 只支持 1.5.2 ~ 1.12.2。");

            recordLog(LogLevel.Info, $"[LiteLoader] 使用版本: {info.Version}");
            recordLog(LogLevel.Info, $"[LiteLoader] TweakClass: {info.TweakClass}");

            // 父版本：Forge 存在则继承 Forge 版本
            string parentId = withForge ? forgeVersionId : version;

            // 版本 ID
            string versionId = withForge
                ? $"{forgeVersionId}-LiteLoader{info.Version}"
                : $"{version}-LiteLoader{info.Version}";

            string versionsDir = Path.Combine(minecraftDir, "versions");
            string versionDir = Path.Combine(versionsDir, versionId);
            string librariesDir = Path.Combine(minecraftDir, "libraries");

            Directory.CreateDirectory(versionDir);
            Directory.CreateDirectory(librariesDir);

            if (vanillaClientJarReady != null) vanillaClientJarReady.Wait(ct);
            // ★ 复制父版本核心 jar（Forge 版本目录或原版目录），失败必 throw
            if (!withForge && !string.IsNullOrEmpty(vanillaVersionDir))
            {
                string parentJarPath = Path.Combine(vanillaVersionDir, version + ".jar");
                if (!File.Exists(parentJarPath) || new FileInfo(parentJarPath).Length == 0)
                    throw new Exception("[LiteLoader] 原版 client.jar 缺失: " + parentJarPath);
                File.Copy(parentJarPath, Path.Combine(versionDir, versionId + ".jar"), true);
            }
            else
            {
                CopyParentJar(versionsDir, parentId, versionDir, versionId);
            }

            // 构造版本 JSON
            var versionJson = BuildVersionJson(parentId, versionId, info, withForge);

            // 合并父版本（父 JSON 缺失必 throw）
            string parentJsonPath = (!withForge && !string.IsNullOrEmpty(vanillaVersionDir))
                ? Path.Combine(vanillaVersionDir, version + ".json")
                : Path.Combine(versionsDir, parentId, parentId + ".json");
            if (!File.Exists(parentJsonPath))
            {
                throw new Exception(
                    $"[LiteLoader] 找不到父版本 JSON: {parentJsonPath}\n" +
                    (withForge
                        ? "Forge 安装可能未完成，请重新安装 Forge。"
                        : "请先执行 Vanilla.InstallClient 完成原版安装。"));
            }

            Dictionary<string, object> parentJson;
            try
            {
                parentJson = ParseJson(File.ReadAllText(parentJsonPath));
            }
            catch (Exception ex)
            {
                throw new Exception($"[LiteLoader] 读取父版本 JSON 失败: {parentJsonPath}", ex);
            }
            if (parentJson == null)
                throw new Exception($"[LiteLoader] 父版本 JSON 解析失败: {parentJsonPath}");

            versionJson = MergeParentJson(parentJson, versionJson, versionId);
            recordLog(LogLevel.Info, $"[LiteLoader] 已合并父版本 {parentId}（id/jar={versionId}）");

            // 保存版本 JSON
            string versionJsonPath = Path.Combine(versionDir, versionId + ".json");
            try
            {
                File.WriteAllText(versionJsonPath,
                    new JavaScriptSerializer().Serialize(versionJson),
                    new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                throw new Exception($"[LiteLoader] 写入版本 JSON 失败: {versionJsonPath}", ex);
            }
            recordLog(LogLevel.Info, $"[LiteLoader] 版本 JSON 已保存: {versionJsonPath}");

            // 下载 libraries
            var tasks = CollectLibraryTasks(info, librariesDir);
            recordLog(LogLevel.Info, $"[LiteLoader] Libraries 任务: {tasks.Count}");

            if (tasks.Count > 0)
                DownloadAllSerial(tasks);

            recordLog(LogLevel.Info, $"[LiteLoader] 客户端 LiteLoader {version} 安装完成");
            recordLog(LogLevel.Info, $"[LiteLoader] 版本 ID: {versionId}");
            return versionId;
        }

        // ===================== 元数据 =====================
        private static LiteLoaderInfo GetLiteLoaderInfo(string mcVersion, string loaderParam)
        {
            string url = $"{BMCL_BASE}/liteloader/list?mcversion={Uri.EscapeDataString(mcVersion)}";
            recordLog(LogLevel.Info, $"[LiteLoader] 获取版本信息: {url}");

            string json = DownloadString(url);
            if (string.IsNullOrEmpty(json))
            {
                recordLog(LogLevel.Error, $"[LiteLoader] BMCLAPI 返回为空");
                return null;
            }

            if (json.IndexOf("\"error\"", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                recordLog(LogLevel.Warn, $"[LiteLoader] BMCLAPI 返回 error（该版本无 LiteLoader）");
                return null;
            }

            var root = ParseJson(json);
            if (root == null || !root.ContainsKey("build"))
            {
                recordLog(LogLevel.Error, $"[LiteLoader] 返回数据缺少 build 字段");
                return null;
            }

            var build = root["build"] as Dictionary<string, object>;
            if (build == null) return null;

            var info = new LiteLoaderInfo
            {
                Version = build.ContainsKey("version") ? build["version"].ToString() : null,
                TweakClass = build.ContainsKey("tweakClass")
                    ? build["tweakClass"].ToString()
                    : "com.mumfrey.liteloader.launch.LiteLoaderTweaker",
                FileName = build.ContainsKey("file") ? build["file"].ToString() : null,
                Md5 = build.ContainsKey("md5") ? build["md5"].ToString() : null
            };

            if (string.IsNullOrEmpty(info.Version))
            {
                recordLog(LogLevel.Error, $"[LiteLoader] build 中缺少 version 字段");
                return null;
            }

            if (build.ContainsKey("libraries"))
            {
                var libs = build["libraries"] as ArrayList;
                if (libs != null)
                {
                    foreach (var item in libs)
                    {
                        var libStr = item as string;
                        if (libStr != null)
                        {
                            info.Libraries.Add(new LiteLoaderLibrary { Name = libStr, Url = BMCL_MAVEN });
                            continue;
                        }

                        var libObj = item as Dictionary<string, object>;
                        if (libObj != null && libObj.ContainsKey("name"))
                        {
                            info.Libraries.Add(new LiteLoaderLibrary
                            {
                                Name = libObj["name"].ToString(),
                                Url = BMCL_MAVEN
                            });
                        }
                    }
                }
            }

            EnsureLibrary(info, $"com.mumfrey:liteloader:{info.Version}");
            EnsureLibrary(info, "net.minecraft:launchwrapper:1.12");
            EnsureLibrary(info, "org.ow2.asm:asm-all:5.2");

            return info;
        }

        private static void EnsureLibrary(LiteLoaderInfo info, string coord)
        {
            foreach (var lib in info.Libraries)
            {
                if (string.Equals(lib.Name, coord, StringComparison.OrdinalIgnoreCase))
                    return;
            }

            info.Libraries.Add(new LiteLoaderLibrary
            {
                Name = coord,
                Url = BMCL_MAVEN
            });
        }

        // ===================== JSON 构造 =====================
        private static Dictionary<string, object> BuildVersionJson(
            string mcVersion, string versionId, LiteLoaderInfo info, bool withForge)
        {
            var libs = new List<object>();
            foreach (var lib in info.Libraries)
            {
                var libObj = new Dictionary<string, object> { { "name", lib.Name } };
                string url = string.IsNullOrEmpty(lib.Url) ? BMCL_MAVEN : lib.Url;
                libObj["url"] = url;
                libs.Add(libObj);
            }

            string tweakArgs = withForge
                ? $"--tweakClass net.minecraftforge.fml.common.launcher.FMLTweaker " +
                  $"--cascadedTweaks {info.TweakClass}"
                : $"--tweakClass {info.TweakClass}";

            string now = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss+00:00");

            return new Dictionary<string, object>
            {
                { "id", versionId },
                { "inheritsFrom", mcVersion },
                { "type", "release" },
                { "time", now },
                { "releaseTime", now },
                { "mainClass", "net.minecraft.launchwrapper.Launch" },
                { "minecraftArguments", tweakArgs },
                { "libraries", libs },
                { "minimumLauncherVersion", 18 },
                { "jar", versionId }
            };
        }

        // ===================== 合并父版本（id/jar 双重锁定） =====================
        private static Dictionary<string, object> MergeParentJson(
            Dictionary<string, object> parentRoot,
            Dictionary<string, object> childRoot,
            string versionId)
        {
            var merged = new Dictionary<string, object>();

            foreach (var kv in parentRoot)
                merged[kv.Key] = kv.Value;

            foreach (var kv in childRoot)
            {
                if (kv.Key == "inheritsFrom") continue;
                if (kv.Key == "libraries") continue;
                if (kv.Key == "arguments") continue;
                if (kv.Key == "minecraftArguments") continue;
                merged[kv.Key] = kv.Value;
            }

            // ★ 强制锁定 id / jar（父版本 JSON 若带 jar 字段指向父目录，会冲突）
            merged["id"] = versionId;
            merged["jar"] = versionId;

            merged["libraries"] = MergeLibraries(childRoot, parentRoot);

            // minecraftArguments：父 + 子 拼接
            string parentMcArgs = parentRoot.ContainsKey("minecraftArguments")
                ? parentRoot["minecraftArguments"].ToString() : null;
            string childMcArgs = childRoot.ContainsKey("minecraftArguments")
                ? childRoot["minecraftArguments"].ToString() : null;

            if (!string.IsNullOrEmpty(parentMcArgs) || !string.IsNullOrEmpty(childMcArgs))
            {
                var parts = new List<string>();
                if (!string.IsNullOrEmpty(parentMcArgs)) parts.Add(parentMcArgs);
                if (!string.IsNullOrEmpty(childMcArgs)) parts.Add(childMcArgs);
                merged["minecraftArguments"] = string.Join(" ", parts);
            }

            var mergedArgs = MergeArguments(childRoot, parentRoot);
            if (mergedArgs != null)
                merged["arguments"] = mergedArgs;

            return merged;
        }

        private static List<object> MergeLibraries(
            Dictionary<string, object> childRoot,
            Dictionary<string, object> parentRoot)
        {
            var result = new List<object>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (childRoot.ContainsKey("libraries"))
            {
                var libs = childRoot["libraries"] as IList;
                if (libs != null)
                {
                    foreach (var lib in libs)
                    {
                        var d = lib as Dictionary<string, object>;
                        if (d == null || !d.ContainsKey("name")) continue;
                        if (seen.Add(d["name"].ToString())) result.Add(lib);
                    }
                }
            }

            if (parentRoot.ContainsKey("libraries"))
            {
                var libs = parentRoot["libraries"] as IList;
                if (libs != null)
                {
                    foreach (var lib in libs)
                    {
                        var d = lib as Dictionary<string, object>;
                        if (d == null || !d.ContainsKey("name")) continue;
                        if (seen.Add(d["name"].ToString())) result.Add(lib);
                    }
                }
            }

            return result;
        }

        private static Dictionary<string, object> MergeArguments(
            Dictionary<string, object> childRoot,
            Dictionary<string, object> parentRoot)
        {
            var parentArgs = parentRoot.ContainsKey("arguments")
                ? parentRoot["arguments"] as Dictionary<string, object> : null;
            var childArgs = childRoot.ContainsKey("arguments")
                ? childRoot["arguments"] as Dictionary<string, object> : null;

            if (parentArgs == null && childArgs == null) return null;

            var mergedArgs = new Dictionary<string, object>();

            var jvmList = new List<object>();
            if (parentArgs != null && parentArgs.ContainsKey("jvm"))
            {
                var l = parentArgs["jvm"] as IList;
                if (l != null) foreach (var item in l) jvmList.Add(item);
            }
            if (childArgs != null && childArgs.ContainsKey("jvm"))
            {
                var l = childArgs["jvm"] as IList;
                if (l != null) foreach (var item in l) jvmList.Add(item);
            }
            if (jvmList.Count > 0) mergedArgs["jvm"] = jvmList;

            var gameList = new List<object>();
            if (parentArgs != null && parentArgs.ContainsKey("game"))
            {
                var l = parentArgs["game"] as IList;
                if (l != null) foreach (var item in l) gameList.Add(item);
            }
            if (childArgs != null && childArgs.ContainsKey("game"))
            {
                var l = childArgs["game"] as IList;
                if (l != null) foreach (var item in l) gameList.Add(item);
            }
            if (gameList.Count > 0) mergedArgs["game"] = gameList;

            return mergedArgs.Count > 0 ? mergedArgs : null;
        }

        // ===================== Libraries =====================
        private static List<DownloadTask> CollectLibraryTasks(
            LiteLoaderInfo info, string librariesDir)
        {
            var tasks = new List<DownloadTask>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var lib in info.Libraries)
            {
                if (string.IsNullOrEmpty(lib.Name)) continue;

                string relPath = MavenNameToPath(lib.Name);
                if (string.IsNullOrEmpty(relPath)) continue;

                if (!seen.Add(relPath)) continue;

                var urls = BuildCandidateUrls(lib.Name, relPath);
                if (urls.Length == 0) continue;

                tasks.Add(new DownloadTask
                {
                    Urls = urls,
                    Dest = Path.Combine(librariesDir, relPath),
                    Name = relPath
                });
            }

            return tasks;
        }

        private static string[] BuildCandidateUrls(string coord, string relPath)
        {
            var list = new List<string>();
            var parts = coord.Split(':');
            string group = parts.Length > 0 ? parts[0] : "";

            if (group.Equals("net.minecraft", StringComparison.OrdinalIgnoreCase))
            {
                // launchwrapper：Mojang 官方优先，BMCLAPI / QLU 兜底
                list.Add(MOJANG_LIBS + relPath);
                list.Add(BMCL_MAVEN + relPath);
                list.Add(QLU_MAVEN + relPath);
            }
            else if (group.Equals("org.ow2.asm", StringComparison.OrdinalIgnoreCase))
            {
                // ASM：Maven Central 优先，BMCLAPI / QLU 兜底
                list.Add(MAVEN_CENTRAL + relPath);
                list.Add(BMCL_MAVEN + relPath);
                list.Add(QLU_MAVEN + relPath);
            }
            else if (group.Equals("com.mumfrey", StringComparison.OrdinalIgnoreCase))
            {
                // LiteLoader 本体：QLU 优先（BMCLAPI 主站对 liteloader 常限流），BMCL 兜底
                list.Add(QLU_MAVEN + relPath);
                list.Add(BMCL_MAVEN + relPath);
            }
            else
            {
                list.Add(BMCL_MAVEN + relPath);
                list.Add(QLU_MAVEN + relPath);
                list.Add(MAVEN_CENTRAL + relPath);
            }

            return list.ToArray();
        }

        private static string MavenNameToPath(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            var parts = name.Split(':');
            if (parts.Length < 3) return null;

            string group = parts[0].Replace('.', '/');
            string artifact = parts[1];
            string version = parts[2];
            string classifier = parts.Length >= 4 ? parts[3] : null;
            string ext = ".jar";

            // 补 version 的 @extension 处理（Forge/NeoForge 都有，这里也补齐）
            if (!string.IsNullOrEmpty(version) && version.Contains("@"))
            {
                int at = version.IndexOf('@');
                ext = "." + version.Substring(at + 1);
                version = version.Substring(0, at);
            }

            if (!string.IsNullOrEmpty(classifier) && classifier.Contains("@"))
            {
                int at = classifier.IndexOf('@');
                ext = "." + classifier.Substring(at + 1);
                classifier = classifier.Substring(0, at);
            }

            string fileName = $"{artifact}-{version}";
            if (!string.IsNullOrEmpty(classifier)) fileName += "-" + classifier;
            fileName += ext;

            return $"{group}/{artifact}/{version}/{fileName}";
        }

        // ===================== 串行下载（带失败清单） =====================
        private static void DownloadAllSerial(List<DownloadTask> tasks)
        {
            int failed = 0, skipped = 0;
            int total = tasks.Count;
            var failures = new List<string>();

            recordLog(LogLevel.Info, $"[LiteLoader] 开始下载（共 {total} 个文件，串行）...");

            for (int i = 0; i < total; i++)
            {
                var task = tasks[i];

                lock (_consoleLock)
                {
                    Console.Write($"\r[LiteLoader] 进度 {i + 1}/{total} - {task.Name}   ");
                    try { Console.Out.Flush(); }
                    catch (Exception ex)
                    {
                        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(ex, "Java/Install Minecraft/LiteLoader.cs:567");

                        System.Diagnostics.Debug.WriteLine("[LiteLoader] Console.Flush 失败: " + ex.Message);
                    }
                }

                try
                {
                    bool wasSkipped = DownloadFileWithRetry(task);
                    if (wasSkipped) skipped++;
                    else recordLog(LogLevel.Info, $"[LiteLoader] 已下载: {task.Name}");
                }
                catch (Exception ex)
                {
                    failed++;
                    if (failures.Count < 20)
                        failures.Add($"{task.Name} <- {ex.Message}");
                    LogEx($"[LiteLoader] 下载失败: {task.Name}", ex);
                }
            }

            lock (_consoleLock)
            {
                Console.Write("\r" + new string(' ', 140) + "\r");
                try { Console.Out.Flush(); }
                catch (Exception ex)
                {
                    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(ex, "Java/Install Minecraft/LiteLoader.cs:592");

                    System.Diagnostics.Debug.WriteLine("[LiteLoader] Console.Flush 失败: " + ex.Message);
                }
            }

            recordLog(LogLevel.Info, $"[LiteLoader] 下载完成: 总计 {total}, 跳过 {skipped}, 失败 {failed}");

            // ★ 有失败就抛异常，且带失败清单
            if (failed > 0)
            {
                var sb = new StringBuilder();
                sb.Append($"[LiteLoader] 有 {failed}/{total} 个库下载失败");
                int n = Math.Min(failures.Count, 20);
                if (n > 0)
                {
                    sb.Append("\n失败清单（前 ").Append(n).Append(" 条）:");
                    for (int j = 0; j < n; j++)
                        sb.Append("\n  - ").Append(failures[j]);
                }
                throw new Exception(sb.ToString());
            }
        }

        // ===================== 精确 HTTP 错误分类 =====================
        private static HttpErrorKind ClassifyHttpError(Exception ex)
        {
            // 优先 WebException.Response.StatusCode 精确判断
            for (Exception cur = ex; cur != null; cur = cur.InnerException)
            {
                var wex = cur as WebException;
                if (wex != null)
                {
                    var resp = wex.Response as HttpWebResponse;
                    if (resp != null)
                    {
                        int code = (int)resp.StatusCode;
                        if (code == 404) return HttpErrorKind.NotFound;
                        if (code == 403) return HttpErrorKind.Forbidden;
                        if (code == 429) return HttpErrorKind.RateLimited;
                        return HttpErrorKind.Other;
                    }
                }
            }

            // 兜底字符串匹配：仅匹配明确模式，不再用 "404" / "403" / "429" 裸串
            string msg = ex?.Message ?? "";
            if (msg.IndexOf("404 Not Found", StringComparison.OrdinalIgnoreCase) >= 0 ||
                msg.IndexOf("(404)", StringComparison.Ordinal) >= 0)
                return HttpErrorKind.NotFound;
            if (msg.IndexOf("403 Forbidden", StringComparison.OrdinalIgnoreCase) >= 0 ||
                msg.IndexOf("(403)", StringComparison.Ordinal) >= 0)
                return HttpErrorKind.Forbidden;
            if (msg.IndexOf("429 Too Many", StringComparison.OrdinalIgnoreCase) >= 0 ||
                msg.IndexOf("(429)", StringComparison.Ordinal) >= 0)
                return HttpErrorKind.RateLimited;

            return HttpErrorKind.None;
        }

        private static bool DownloadFileWithRetry(DownloadTask task)
        {
            if (File.Exists(task.Dest) && new FileInfo(task.Dest).Length > 0)
            {
                // ★ jar 走完整校验
                bool isJar = task.Dest.EndsWith(".jar", StringComparison.OrdinalIgnoreCase) ||
                             task.Dest.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);
                if (isJar)
                {
                    try
                    {
                        ValidateJarFile(task.Dest);
                        return true;
                    }
                    catch (Exception ex)
                    {
                        LogEx($"[LiteLoader] 已有文件校验失败，删除重下: {task.Dest}", ex, LogLevel.Warn);
                        try { File.Delete(task.Dest); }
                        catch (Exception delEx) { LogEx($"[LiteLoader] 删除损坏文件失败: {task.Dest}", delEx, LogLevel.Warn); }
                    }
                }
                else
                {
                    return true;
                }
            }

            string dir = Path.GetDirectoryName(task.Dest);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                try { Directory.CreateDirectory(dir); }
                catch (Exception ex) { throw new Exception($"[LiteLoader] 创建目录失败: {dir}", ex); }
            }

            string tmpPath = task.Dest + "." + Guid.NewGuid().ToString("N") + ".tmp";
            Exception lastEx = null;
            var permanentFailures = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            bool isJarFile = task.Dest.EndsWith(".jar", StringComparison.OrdinalIgnoreCase) ||
                             task.Dest.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);

            for (int round = 0; round < RETRY_ROUNDS; round++)
            {
                if (round > 0)
                {
                    recordLog(LogLevel.Info, $"[LiteLoader] 第 {round + 1}/{RETRY_ROUNDS} 轮重试: {task.Name}");
                    Thread.Sleep(ROUND_DELAY_MS);
                }

                bool anyAttempted = false;

                foreach (string url in task.Urls)
                {
                    if (permanentFailures.Contains(url)) continue;
                    anyAttempted = true;

                    try
                    {
                        // 加载器库/安装器优先走 SmartDownloader（分段并行 + 重试），失败再回退旧单流
                        if (!SmartDownloader.DownloadSync(url, tmpPath, null, default(CancellationToken),
                                tempNamePrefix: "liteloader"))
                            SingleDownload(url, tmpPath, task.ShowProgress);

                        // ★ jar 校验（在 .tmp 上做，失败删 .tmp 换源/重试）
                        if (isJarFile)
                        {
                            try { ValidateJarFile(tmpPath); }
                            catch (Exception ex)
                            {
                                try { File.Delete(tmpPath); }
                                catch (Exception delEx) { LogEx($"[LiteLoader] 删除损坏 .tmp 失败: {tmpPath}", delEx, LogLevel.Warn); }
                                throw new Exception($"[LiteLoader] jar 校验失败: {tmpPath}", ex);
                            }
                        }

                        MoveOrReplace(tmpPath, task.Dest);
                        return false;
                    }
                    catch (Exception ex)
                    {
                        lastEx = ex;
                        try { if (File.Exists(tmpPath)) File.Delete(tmpPath); }
                        catch (Exception delEx) { LogEx($"[LiteLoader] 清理 .tmp 失败: {tmpPath}", delEx, LogLevel.Warn); }

                        // ★ 精确分类，不再字符串匹配
                        var kind = ClassifyHttpError(ex);

                        if (kind == HttpErrorKind.NotFound || kind == HttpErrorKind.Forbidden)
                        {
                            permanentFailures.Add(url);
                            recordLog(LogLevel.Warn, $"[LiteLoader] 源不可用({GetHostSafe(url)}) [{kind}]，切换备用源");
                            continue;
                        }

                        if (kind == HttpErrorKind.RateLimited)
                        {
                            recordLog(LogLevel.Info, $"[LiteLoader] 限流 [{kind}]，等待 {RATE_LIMIT_DELAY_MS / 1000} 秒: {GetHostSafe(url)}");
                            Thread.Sleep(RATE_LIMIT_DELAY_MS);
                        }
                        else
                        {
                            LogEx($"[LiteLoader] 下载失败({url})", ex, LogLevel.Warn);
                            Thread.Sleep(NORMAL_DELAY_MS);
                        }
                    }
                }

                if (!anyAttempted) break;
            }

            throw new Exception($"下载 {task.Name} 失败: {lastEx?.Message}", lastEx);
        }

        private static string GetHostSafe(string url)
        {
            try { return new Uri(url).Host; }
            catch (Exception ex)
            {
                LogEx($"[LiteLoader] 解析 URL host 失败: {url}", ex, LogLevel.Warn);
                return url;
            }
        }

        private static void SingleDownload(string url, string dest, bool showProgress)
        {
            using (var resp = SendRequest(url, HTTP_TIMEOUT_MS, HTTP_TIMEOUT_MS))
            using (var netStream = resp.GetResponseStream())
            using (var fs = new FileStream(dest, FileMode.Create, FileAccess.Write,
                                           FileShare.None, BUFFER_SIZE))
            {
                long total = resp.ContentLength;
                long received = 0;
                byte[] buffer = new byte[BUFFER_SIZE];
                int read;

                while ((read = netStream.Read(buffer, 0, buffer.Length)) > 0)
                {
                    fs.Write(buffer, 0, read);
                    received += read;
                }

                if (total > 0 && received != total)
                    throw new Exception($"下载不完整: {received}/{total}");
            }
        }

        private static string DownloadString(string url)
        {
            Exception lastEx = null;
            for (int retry = 0; retry < 3; retry++)
            {
                try
                {
                    using (var resp = SendRequest(url, HTTP_TIMEOUT_MS, HTTP_TIMEOUT_MS))
                    using (var stream = resp.GetResponseStream())
                    using (var reader = new StreamReader(stream, Encoding.UTF8))
                    {
                        return reader.ReadToEnd();
                    }
                }
                catch (Exception ex)
                {
                    lastEx = ex;
                    LogEx($"[LiteLoader] 请求失败({url})（第 {retry + 1}/3 次）", ex, LogLevel.Warn);
                    if (retry < 2) Thread.Sleep(2000 * (retry + 1));
                }
            }
            throw new Exception($"下载 {url} 失败: {lastEx?.Message}", lastEx);
        }

        private static HttpWebResponse SendRequest(
            string url, int timeoutMs, int readWriteTimeoutMs)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = "Mozilla/5.0";   // 简短版，避免被 BMCLAPI 的 WAF 拦
            req.AllowAutoRedirect = true;
            req.KeepAlive = false;
            req.Timeout = timeoutMs;
            req.ReadWriteTimeout = readWriteTimeoutMs;
            req.AutomaticDecompression = DecompressionMethods.None;

            return (HttpWebResponse)req.GetResponse();
        }

        // ===================== 原子替换（对齐 Forge/NeoForge） =====================
        private static void MoveOrReplace(string src, string dst)
        {
            if (File.Exists(dst))
            {
                try
                {
                    File.Replace(src, dst, null);
                    return;
                }
                catch (PlatformNotSupportedException ex)
                {
                    LogEx($"[LiteLoader] File.Replace 平台不支持，回退 Delete+Move: {dst}", ex, LogLevel.Warn);
                }
                catch (IOException ex)
                {
                    LogEx($"[LiteLoader] File.Replace 失败（可能被占用），回退 Delete+Move: {dst}", ex, LogLevel.Warn);
                }

                for (int attempt = 0; attempt < 3; attempt++)
                {
                    try { File.Delete(dst); break; }
                    catch (IOException ex)
                    {
                        if (attempt == 2)
                            throw new Exception($"[LiteLoader] 删除目标文件失败（可能被占用）: {dst}", ex);
                        LogEx($"[LiteLoader] 删除目标文件失败，重试 {attempt + 1}: {dst}", ex, LogLevel.Warn);
                        Thread.Sleep(200 * (attempt + 1));
                    }
                }
            }

            for (int attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    File.Move(src, dst);
                    return;
                }
                catch (IOException ex)
                {
                    if (attempt == 2)
                        throw new Exception($"[LiteLoader] 移动临时文件失败（可能被占用）: {src} -> {dst}", ex);
                    LogEx($"[LiteLoader] File.Move 失败，重试 {attempt + 1}: {dst}", ex, LogLevel.Warn);
                    Thread.Sleep(200 * (attempt + 1));
                }
            }
        }

        // ===================== 复制父版本核心（失败必 throw） =====================
        private static void CopyParentJar(
            string versionsDir, string parentId, string versionDir, string versionId)
        {
            string parentJar = Path.Combine(versionsDir, parentId, parentId + ".jar");
            string targetJar = Path.Combine(versionDir, versionId + ".jar");

            if (!File.Exists(parentJar) || new FileInfo(parentJar).Length == 0)
            {
                // ★ 强制失败：父版本 jar 缺失 → 版本目录无核心 → "找不到版本"
                throw new Exception(
                    $"[LiteLoader] 父版本核心 jar 缺失: {parentJar}\n" +
                    "请先完成父版本（原版或 Forge）的安装。");
            }

            try
            {
                if (File.Exists(targetJar) &&
                    new FileInfo(targetJar).Length == new FileInfo(parentJar).Length)
                {
                    recordLog(LogLevel.Info, $"[LiteLoader] 版本核心已存在: {targetJar}");
                    return;
                }

                File.Copy(parentJar, targetJar, true);
                recordLog(LogLevel.Info, $"[LiteLoader] 已复制父版本核心: {targetJar}");
            }
            catch (Exception ex)
            {
                // ★ 强制失败：核心 jar 复制不出来，版本目录不可用
                throw new Exception(
                    $"[LiteLoader] 复制父版本核心失败: {parentJar} -> {targetJar}", ex);
            }
        }

        // ===================== jar 校验（完整 Zip 遍历） =====================
        private static void ValidateJarFile(string path)
        {
            using (var fs = File.OpenRead(path))
            {
                if (fs.Length < 4)
                    throw new Exception($"文件太小，不是有效 zip/jar: {path}（{fs.Length} B）");

                byte[] header = new byte[4];
                int n = fs.Read(header, 0, 4);
                if (n < 4 || header[0] != 0x50 || header[1] != 0x4B)
                    throw new Exception($"不是有效的 zip/jar 文件（可能是 HTML 错误页）: {path}");

                fs.Seek(0, SeekOrigin.Begin);
                try
                {
                    using (var archive = new ZipArchive(fs, ZipArchiveMode.Read))
                    {
                        int count = 0;
                        foreach (var entry in archive.Entries)
                        {
                            count++;
                            if (count > 100000) break;
                        }
                        if (count == 0)
                            throw new Exception($"zip/jar 内无任何文件（可能是半截下载）: {path}");
                    }
                }
                catch (InvalidDataException ex)
                {
                    throw new Exception($"zip/jar 文件损坏: {path}", ex);
                }
            }
        }

        // ===================== 工具 =====================
        private static Dictionary<string, object> ParseJson(string json)
        {
            if (string.IsNullOrEmpty(json)) return null;
            try
            {
                return new JavaScriptSerializer()
                    .Deserialize<Dictionary<string, object>>(json);
            }
            catch (Exception ex)
            {
                LogEx("[LiteLoader] JSON 解析失败", ex);
                return null;
            }
        }

        private class DownloadTask
        {
            public string[] Urls { get; set; }
            public string Dest { get; set; }
            public string Name { get; set; }
            public bool ShowProgress { get; set; }
        }
    }
}
