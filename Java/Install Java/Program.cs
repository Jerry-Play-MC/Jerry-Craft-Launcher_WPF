using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using static Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    public static class JavaDownloader
    {
        // ===================== Mojang 官方源 =====================
        private const string ALL_JSON_URL =
            "https://launchermeta.mojang.com/v1/products/java-runtime/" +
            "2ec0cc96c44e5a76b9c8b7c39df7210883d12871/all.json";

        private const int MAX_CONCURRENCY = 24;
        private const int RETRY_COUNT = 3;
        private const int BUFFER_SIZE = 256 * 1024;

        // ===================== 本地清单缓存 =====================
        // 位置：<exe>\Launcher Setting\Cache\Java\
        //   all.json              Mojang 运行时总清单（平台 → 组件 → manifest 地址）
        //   {major}.manifest.json 某个大版本的文件清单（含每个文件的 sha1 / size）
        //   {major}.meta.json     组件名、manifest 来源、缓存时间（排查用）
        private static string CacheDir
        {
            get { return Path.Combine(App.cachePath, "Java"); }
        }

        private static string CachedAllJsonPath
        {
            get { return Path.Combine(CacheDir, "all.json"); }
        }

        private static string ManifestCachePath(int javaMajor)
        {
            return Path.Combine(CacheDir, javaMajor + ".manifest.json");
        }

        private static string MetaCachePath(int javaMajor)
        {
            return Path.Combine(CacheDir, javaMajor + ".meta.json");
        }

        private static readonly object _consoleLock = new object();

        /// <summary>最近一次下载失败的原因（成功时清空）。UI 用它给用户看具体错误。</summary>
        public static string LastError { get; private set; }

        private static readonly Dictionary<int, string[]> JAVA_VERSION_TO_COMPONENT =
            new Dictionary<int, string[]>
        {
            { 8,  new[] { "jre-legacy" } },
            { 16, new[] { "java-runtime-alpha" } },
            { 17, new[] { "java-runtime-gamma", "java-runtime-gamma-snapshot", "java-runtime-beta" } },
            { 21, new[] { "java-runtime-delta" } },
            { 25, new[] { "java-runtime-epsilon" } },
        };

        // ============================================================
        //   新的公开入口：替代原来的 Main
        // ============================================================
        /// <summary>支持提前下载的大版本列表（升序），来自组件映射表。</summary>
        public static IList<int> SupportedMajors
        {
            get
            {
                var list = new List<int>(JAVA_VERSION_TO_COMPONENT.Keys);
                list.Sort();
                return list;
            }
        }

        /// <summary>大版本对应的 Mojang 运行时组件名（取映射里的第一个候选），没有映射返回 null。</summary>
        public static string GetComponentName(int javaMajor)
        {
            string[] names;
            if (JAVA_VERSION_TO_COMPONENT.TryGetValue(javaMajor, out names) &&
                names != null && names.Length > 0)
                return names[0];
            return null;
        }

        /// <summary>
        /// 下载并安装 Java 运行时（联网刷新官方清单后校验补全）。
        /// </summary>
        /// <param name="javaMajor">Java 大版本号，如 8 / 17 / 21</param>
        /// <param name="installPath">安装根目录，最终会装到 installPath\javaMajor\</param>
        /// <param name="onProgress">下载进度回调（已完成文件数, 总文件数），可能来自后台线程；
        /// 传 null 表示不需要进度。</param>
        /// <returns>0 = 成功，1 = 失败</returns>
        public static int Run(int javaMajor, string installPath,
                              Action<int, int> onProgress = null)
        {
            return Execute(javaMajor, installPath, onProgress,
                           preferCachedManifest: false).Success ? 0 : 1;
        }

        /// <summary>
        /// 校验并补全：优先用本地缓存的官方清单逐个文件比对 size / sha1，
        /// 只下载缺失或损坏的文件（离线也能校验，缓存不在时才联网拉清单）。
        /// </summary>
        public static JavaInstallResult Repair(int javaMajor, string installPath,
                                               Action<int, int> onProgress = null)
        {
            return Execute(javaMajor, installPath, onProgress,
                           preferCachedManifest: true);
        }

        private static JavaInstallResult Execute(int javaMajor, string installPath,
                                                 Action<int, int> onProgress,
                                                 bool preferCachedManifest)
        {
            var result = new JavaInstallResult();
            LastError = null;

            try
            {
                try { Console.OutputEncoding = Encoding.GetEncoding(936); } catch (Exception __jclEx) {
    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Install Java/Program.cs:124");
 }

                ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;
                ServicePointManager.DefaultConnectionLimit = 64;
                ServicePointManager.Expect100Continue = false;
                ServicePointManager.UseNagleAlgorithm = false;

                if (javaMajor <= 0)
                    throw new ArgumentException($"无效的 Java 大版本号: {javaMajor}");

                installPath = (installPath ?? "").Trim().Trim('"');
                if (string.IsNullOrEmpty(installPath))
                    throw new ArgumentException("安装路径不能为空");
                installPath = Path.GetFullPath(installPath);

                string targetDir = Path.Combine(installPath, javaMajor.ToString());

                recordLog(LogLevel.Info, $"[Java] 目标 Java 大版本: {javaMajor}");
                recordLog(LogLevel.Info, $"[Java] 安装路径       : {targetDir}");
                recordLog(LogLevel.Info, $"[Java] 清单来源       : "
                    + (preferCachedManifest ? "本地缓存优先" : "联网刷新"));

                DownloadAndInstallJava(javaMajor, targetDir, onProgress,
                                       preferCachedManifest, result);

                string javaExe = Path.Combine(targetDir, "bin", "java.exe");
                if (!File.Exists(javaExe))
                    throw new Exception($"安装完成但未找到 java.exe: {javaExe}");

                result.Success = true;
                recordLog(LogLevel.Info,
                    $"[Java] ✅ 完成：清单 {result.TotalFiles} 个文件，本次下载/修复 {result.DownloadedFiles} 个");
                return result;
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                result.Error = ex.Message;
                result.Success = false;
                try { recordLog(LogLevel.Error, $"[错误] {ex.GetType().Name}: {ex.Message}"); }
                catch (Exception __jclEx) {
                    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Install Java/Program.cs:164");
 }
                return result;
            }
        }

        // ============================================================
        //   以下全部保持原样，只是把类名从 Program 改成 JavaDownloader
        // ============================================================
        private static void DownloadAndInstallJava(int javaMajor, string targetDir,
                                                   Action<int, int> onProgress,
                                                   bool preferCachedManifest,
                                                   JavaInstallResult result)
        {
            Dictionary<string, object> manifestRoot = null;

            // 1) 校验模式：优先用本地缓存的组件清单，离线也能逐个文件比对
            if (preferCachedManifest)
            {
                manifestRoot = ParseJson(TryReadText(ManifestCachePath(javaMajor)));
                if (manifestRoot != null && manifestRoot.ContainsKey("files"))
                {
                    // 清单是按平台区分的：换机器/换架构后旧缓存会把错误架构的文件塞进来
                    string cachedPlatform = ReadMetaField(javaMajor, "platform");
                    string currentPlatform = GetPlatformKey();

                    if (!string.IsNullOrEmpty(cachedPlatform) &&
                        !string.Equals(cachedPlatform, currentPlatform,
                                       StringComparison.OrdinalIgnoreCase))
                    {
                        recordLog(LogLevel.Warn,
                            $"[Java] 清单缓存来自 {cachedPlatform}，当前平台 {currentPlatform}，改为联网获取");
                        manifestRoot = null;
                    }
                    else
                    {
                        recordLog(LogLevel.Info,
                            "[Java] 使用本地清单缓存: " + ManifestCachePath(javaMajor));
                    }
                }
                else
                {
                    manifestRoot = null;
                    recordLog(LogLevel.Warn, "[Java] 本地清单缓存不可用，改为联网获取");
                }
            }

            // 2) 缓存不存在（或下载模式）：联网刷新 all.json + manifest，并写回缓存
            if (manifestRoot == null)
            {
                string platformKey = GetPlatformKey();
                recordLog(LogLevel.Info, $"[Java] 检测平台: {platformKey}");

                var allRoot = LoadAllRoot(preferCachedManifest);
                var component = FindComponent(allRoot, platformKey, javaMajor);
                if (component == null)
                    throw new Exception(
                        $"未在 all.json 中找到 Java {javaMajor} 对应的运行时组件（平台 {platformKey}）");

                recordLog(LogLevel.Info, $"[Java] 使用组件: {component.Name}");

                if (component.Info.ContainsKey("version"))
                {
                    var ver = component.Info["version"] as Dictionary<string, object>;
                    if (ver != null && ver.ContainsKey("name"))
                        recordLog(LogLevel.Info, $"[Java] 组件版本: {ver["name"]}");
                }

                manifestRoot = LoadAndCacheManifest(javaMajor, component);
            }

            if (!manifestRoot.ContainsKey("files"))
                throw new Exception("manifest 缺少 files 字段");

            var files = manifestRoot["files"] as Dictionary<string, object>;
            if (files == null)
                throw new Exception("manifest files 格式错误");

            Console.WriteLine($"[Java] manifest 包含 {files.Count} 项");

            Directory.CreateDirectory(targetDir);

            var tasks = new List<FileTask>();
            foreach (var kv in files)
            {
                string relPath = kv.Key;
                var fileInfo = kv.Value as Dictionary<string, object>;
                if (fileInfo == null) continue;

                string type = fileInfo.ContainsKey("type")
                    ? fileInfo["type"].ToString()
                    : "file";

                string winRelPath = relPath.Replace('/', Path.DirectorySeparatorChar);
                string dest = Path.Combine(targetDir, winRelPath);

                if (type == "directory")
                {
                    try { Directory.CreateDirectory(dest); } catch (Exception __jclEx) {
    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Install Java/Program.cs:261");
 }
                    continue;
                }

                if (type == "link") continue;

                if (fileInfo.ContainsKey("downloads"))
                {
                    var downloads = fileInfo["downloads"] as Dictionary<string, object>;
                    if (downloads != null && downloads.ContainsKey("raw"))
                    {
                        var raw = downloads["raw"] as Dictionary<string, object>;
                        if (raw != null && raw.ContainsKey("url"))
                        {
                            tasks.Add(new FileTask
                            {
                                Url = raw["url"].ToString(),
                                Dest = dest,
                                Sha1 = raw.ContainsKey("sha1") ? raw["sha1"].ToString() : null,
                                Size = raw.ContainsKey("size") ? ParseLong(raw["size"]) : null,
                                Name = relPath
                            });
                        }
                    }
                }
            }

            recordLog(LogLevel.Info,
                $"[Java] 清单共 {tasks.Count} 个文件，开始按清单校验（缺失/损坏才下载）");

            var stats = ParallelDownload(tasks, MAX_CONCURRENCY, onProgress);

            result.TotalFiles = stats.Total;
            result.DownloadedFiles = stats.Downloaded;
            result.FailedFiles = stats.Failed;

            if (stats.Failed > 0)
                throw new Exception($"有 {stats.Failed}/{stats.Total} 个文件下载失败");
        }

        // ===================== 清单缓存读写 =====================

        private static Dictionary<string, object> LoadAllRoot(bool preferCache)
        {
            if (preferCache)
            {
                var cached = ParseJson(TryReadText(CachedAllJsonPath));
                if (cached != null)
                {
                    recordLog(LogLevel.Info, "[Java] 使用本地 all.json 缓存");
                    return cached;
                }
            }

            recordLog(LogLevel.Info, "[Java] 获取 Mojang Java 运行时列表...");
            string json = DownloadString(ALL_JSON_URL);
            var root = ParseJson(json);
            if (root == null)
                throw new Exception("all.json 解析失败");

            TryWriteText(CachedAllJsonPath, json);
            return root;
        }

        private static Dictionary<string, object> LoadAndCacheManifest(
            int javaMajor, ComponentResult component)
        {
            string manifestUrl = null;
            string manifestSha1 = null;

            if (component.Info.ContainsKey("manifest"))
            {
                var mf = component.Info["manifest"] as Dictionary<string, object>;
                if (mf != null)
                {
                    if (mf.ContainsKey("url")) manifestUrl = mf["url"].ToString();
                    if (mf.ContainsKey("sha1")) manifestSha1 = mf["sha1"].ToString();
                }
            }

            if (string.IsNullOrEmpty(manifestUrl))
                throw new Exception($"组件 {component.Name} 缺少 manifest.url");

            recordLog(LogLevel.Info, "[Java] 获取 manifest...");
            string manifestJson = DownloadString(manifestUrl);

            var root = ParseJson(manifestJson);
            if (root == null)
                throw new Exception("manifest.json 解析失败");

            // 顺手校验 manifest 自身（Mojang 给了 sha1 就比一下，对不上说明缓存源有问题）
            if (!string.IsNullOrEmpty(manifestSha1))
            {
                try
                {
                    string actual = ComputeSha1OfText(manifestJson);
                    if (!actual.Equals(manifestSha1, StringComparison.OrdinalIgnoreCase))
                        recordLog(LogLevel.Warn,
                            $"[Java] manifest sha1 不一致（期望 {manifestSha1}，实际 {actual}），仍继续使用");
                }
                catch (Exception __jclEx) {
                    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Install Java/Program.cs:361");
 }
            }

            TryWriteText(ManifestCachePath(javaMajor), manifestJson);
            WriteMeta(javaMajor, component, manifestUrl);
            return root;
        }

        private static void WriteMeta(int javaMajor, ComponentResult component, string manifestUrl)
        {
            try
            {
                var meta = new Dictionary<string, object>
                {
                    { "component", component.Name },
                    { "manifestUrl", manifestUrl },
                    { "platform", GetPlatformKey() },
                    { "cachedAtUtc", DateTime.UtcNow.ToString("o") },
                };

                if (component.Info.ContainsKey("version"))
                {
                    var ver = component.Info["version"] as Dictionary<string, object>;
                    if (ver != null && ver.ContainsKey("name"))
                        meta["version"] = ver["name"].ToString();
                }

                TryWriteText(MetaCachePath(javaMajor),
                    new JavaScriptSerializer().Serialize(meta));
            }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Install Java/Program.cs:391");
 }
        }

        private static string TryReadText(string path)
        {
            try { return File.Exists(path) ? File.ReadAllText(path, Encoding.UTF8) : null; }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Install Java/Program.cs:397");
 return null; }
        }

        private static string ReadMetaField(int javaMajor, string key)
        {
            var meta = ParseJson(TryReadText(MetaCachePath(javaMajor)));
            if (meta == null || !meta.ContainsKey(key)) return null;
            object v = meta[key];
            return v == null ? null : v.ToString();
        }

        private static void TryWriteText(string path, string text)
        {
            if (string.IsNullOrEmpty(text)) return;

            try
            {
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

                string tmp = path + ".tmp";
                File.WriteAllText(tmp, text, new UTF8Encoding(false));

                if (File.Exists(path))
                {
                    try { File.Delete(path); } catch (Exception __jclEx) {
    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Install Java/Program.cs:422");
 }
                }
                File.Move(tmp, path);
            }
            catch (Exception ex)
            {
                recordLog(LogLevel.Warn, "[Java] 写清单缓存失败: " + path + " → " + ex.Message);
                try { if (File.Exists(path + ".tmp")) File.Delete(path + ".tmp"); } catch (Exception __jclEx) {
    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Install Java/Program.cs:429");
 }
            }
        }

        private static long? ParseLong(object value)
        {
            if (value == null) return null;
            try { return Convert.ToInt64(value); }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Install Java/Program.cs:437");
 return null; }
        }

        private static string ComputeSha1OfText(string text)
        {
            using (var sha = SHA1.Create())
            {
                byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(text));
                return BitConverter.ToString(hash).Replace("-", "").ToLowerInvariant();
            }
        }


        private class ComponentResult
        {
            public string Name;
            public Dictionary<string, object> Info;
        }

        private static ComponentResult FindComponent(
            Dictionary<string, object> allRoot, string platformKey, int javaMajor)
        {
            if (!allRoot.ContainsKey(platformKey))
                throw new Exception($"all.json 中没有平台 {platformKey}");

            var platformData = allRoot[platformKey] as Dictionary<string, object>;
            if (platformData == null)
                throw new Exception($"平台 {platformKey} 数据结构异常");

            if (JAVA_VERSION_TO_COMPONENT.ContainsKey(javaMajor))
            {
                string[] candidates = JAVA_VERSION_TO_COMPONENT[javaMajor];
                foreach (var name in candidates)
                {
                    if (!platformData.ContainsKey(name)) continue;
                    var list = platformData[name] as ArrayList;
                    if (list == null || list.Count == 0) continue;

                    var first = list[0] as Dictionary<string, object>;
                    if (first == null) continue;

                    return new ComponentResult { Name = name, Info = first };
                }
            }

            recordLog(LogLevel.Info, $"[Java] 映射未命中 Java {javaMajor}，改用版本号匹配");
            foreach (var kv in platformData)
            {
                var list = kv.Value as ArrayList;
                if (list == null || list.Count == 0) continue;

                var first = list[0] as Dictionary<string, object>;
                if (first == null) continue;

                if (first.ContainsKey("version"))
                {
                    var ver = first["version"] as Dictionary<string, object>;
                    if (ver != null && ver.ContainsKey("name"))
                    {
                        string verName = ver["name"].ToString();
                        string firstPart = verName.Split(new[] { '.', 'u' })[0];
                        int major;
                        if (int.TryParse(firstPart, out major) && major == javaMajor)
                        {
                            return new ComponentResult { Name = kv.Key, Info = first };
                        }
                    }
                }
            }

            return null;
        }

        private static string GetPlatformKey()
        {
            string arch = Environment.GetEnvironmentVariable("PROCESSOR_ARCHITECTURE") ?? "";
            string archW6432 = Environment.GetEnvironmentVariable("PROCESSOR_ARCHITEW6432") ?? "";

            if (!string.IsNullOrEmpty(archW6432))
                arch = archW6432;

            switch (arch.ToUpperInvariant())
            {
                case "AMD64": return "windows-x64";
                case "X86": return "windows-x86";
                case "ARM64": return "windows-arm64";
                default: return "windows-x64";
            }
        }

        private static DownloadStats ParallelDownload(List<FileTask> tasks, int maxConcurrency,
                                                      Action<int, int> onProgress)
        {
            var stats = new DownloadStats { Total = tasks.Count };

            int completed = 0;
            int skipped = 0;
            int downloaded = 0;
            int failed = 0;
            int total = tasks.Count;

            int nextIndex = 0;
            object queueLock = new object();
            object statLock = new object();
            var failures = new List<string>();

            if (total == 0)
            {
                recordLog(LogLevel.Info, "[Java] 清单中没有需要下载的文件");
                if (onProgress != null) { try { onProgress(0, 0); } catch (Exception __jclEx) {
    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Install Java/Program.cs:546");
 } }
                return stats;
            }

            // 进度回调节流：最多约 10 次/秒，省得把 UI 线程打爆
            var throttle = System.Diagnostics.Stopwatch.StartNew();
            long lastReportMs = -1000;
            Action reportProgress = () =>
            {
                if (onProgress == null) return;

                int done, tot;
                lock (statLock) { done = completed; tot = total; }

                long now = throttle.ElapsedMilliseconds;
                if (done < tot && now - lastReportMs < 100) return;

                lastReportMs = now;
                try { onProgress(done, tot); } catch (Exception __jclEx) {
    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Install Java/Program.cs:564");
 }   // UI 回调异常不能拖垮下载
            };

            reportProgress();

            var threads = new List<Thread>();
            for (int i = 0; i < maxConcurrency; i++)
            {
                var worker = new Thread(() =>
                {
                    while (true)
                    {
                        FileTask task;
                        lock (queueLock)
                        {
                            if (nextIndex >= tasks.Count) return;
                            task = tasks[nextIndex++];
                        }

                        try
                        {
                            bool wasSkipped = DownloadFile(task);
                            lock (statLock)
                            {
                                if (wasSkipped) skipped++;
                                else downloaded++;
                                completed++;
                            }
                        }
                        catch (Exception ex)
                        {
                            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(ex, "Java/Install Java/Program.cs:593");

                            lock (statLock)
                            {
                                failed++;
                                completed++;
                                if (failures.Count < 50)
                                    failures.Add($"{task.Name} <- {ex.Message}");
                            }
                        }

                        reportProgress();

                        lock (_consoleLock)
                        {
                            recordLog(LogLevel.Info, $"\r[Java] 进度 {completed}/{total} | 跳过 {skipped} | 失败 {failed}   ");
                            try { Console.Out.Flush(); } catch (Exception __jclEx) {
    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Install Java/Program.cs:609");
 }
                        }
                    }
                });
                worker.IsBackground = true;
                worker.Name = "JavaDownloader-" + i;
                worker.Start();
                threads.Add(worker);
            }

            foreach (var t in threads) t.Join();

            lock (_consoleLock)
            {
                recordLog(LogLevel.Info, $"[Java] 下载完成: 总计 {total}, 跳过 {skipped}, 失败 {failed}");
                if (failed > 0)
                {
                    int n = Math.Min(failures.Count, 20);
                    recordLog(LogLevel.Warn, $"[Java] 失败清单（前 {n} 条）:");
                    for (int i = 0; i < n; i++)
                        recordLog(LogLevel.Warn, $"  - {failures[i]}");
                }
            }

            if (onProgress != null) { try { onProgress(total, total); } catch (Exception __jclEx) {
    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Install Java/Program.cs:633");
 } }

            stats.Downloaded = downloaded;
            stats.Skipped = skipped;
            stats.Failed = failed;
            return stats;
        }

        private static bool DownloadFile(FileTask task)
        {
            if (File.Exists(task.Dest))
            {
                try
                {
                    long length = new FileInfo(task.Dest).Length;

                    // 先比大小：对不上就完全没必要算 sha1，直接重下
                    bool sizeOk = length > 0 &&
                                  (task.Size == null || task.Size.Value <= 0 ||
                                   length == task.Size.Value);

                    if (sizeOk)
                    {
                        if (string.IsNullOrEmpty(task.Sha1)) return true;
                        if (ComputeSha1(task.Dest).Equals(
                            task.Sha1, StringComparison.OrdinalIgnoreCase))
                            return true;
                    }
                }
                catch (Exception __jclEx) {
                    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Install Java/Program.cs:662");
 }
            }

            string dir = Path.GetDirectoryName(task.Dest);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            string tmpPath = task.Dest + ".tmp";
            Exception lastEx = null;

            for (int retry = 0; retry < RETRY_COUNT; retry++)
            {
                try
                {
                    SingleDownload(task.Url, tmpPath);

                    if (!string.IsNullOrEmpty(task.Sha1))
                    {
                        string actual = ComputeSha1(tmpPath);
                        if (!actual.Equals(task.Sha1, StringComparison.OrdinalIgnoreCase))
                            throw new Exception(
                                $"SHA1 校验失败: 期望 {task.Sha1}, 实际 {actual}");
                    }

                    if (File.Exists(task.Dest))
                    {
                        try { File.Delete(task.Dest); } catch (Exception __jclEx) {
    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Install Java/Program.cs:688");
 }
                    }
                    File.Move(tmpPath, task.Dest);
                    return false;
                }
                catch (Exception ex)
                {
                    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(ex, "Java/Install Java/Program.cs:693");

                    lastEx = ex;
                    try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch (Exception __jclEx) {
    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Install Java/Program.cs:696");
 }
                    if (retry < RETRY_COUNT - 1)
                        Thread.Sleep(500 * (retry + 1));
                }
            }

            throw new Exception($"下载失败: {lastEx?.Message}", lastEx);
        }

        private static void SingleDownload(string url, string dest)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64)";
            req.Timeout = 60000;
            req.ReadWriteTimeout = 60000;
            req.AllowAutoRedirect = true;
            req.KeepAlive = false;

            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var netStream = resp.GetResponseStream())
            using (var fs = new FileStream(dest, FileMode.Create, FileAccess.Write,
                                            FileShare.None, BUFFER_SIZE))
            {
                byte[] buffer = new byte[BUFFER_SIZE];
                int read;
                while ((read = netStream.Read(buffer, 0, buffer.Length)) > 0)
                    fs.Write(buffer, 0, read);
            }
        }

        private static string DownloadString(string url)
        {
            Exception lastEx = null;
            for (int i = 0; i < RETRY_COUNT; i++)
            {
                try
                {
                    var req = (HttpWebRequest)WebRequest.Create(url);
                    req.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64)";
                    req.Timeout = 30000;
                    req.AllowAutoRedirect = true;
                    req.KeepAlive = false;

                    using (var resp = (HttpWebResponse)req.GetResponse())
                    using (var stream = resp.GetResponseStream())
                    using (var reader = new StreamReader(stream, Encoding.UTF8))
                    {
                        return reader.ReadToEnd();
                    }
                }
                catch (Exception ex)
                {
                    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(ex, "Java/Install Java/Program.cs:746");

                    lastEx = ex;
                    if (i < RETRY_COUNT - 1)
                        Thread.Sleep(500 * (i + 1));
                }
            }
            throw new Exception($"下载 {url} 失败: {lastEx?.Message}", lastEx);
        }

        private static string ComputeSha1(string path)
        {
            using (var fs = File.OpenRead(path))
            using (var sha = SHA1.Create())
            {
                byte[] hash = sha.ComputeHash(fs);
                return BitConverter.ToString(hash).Replace("-", "").ToLowerInvariant();
            }
        }

        private static Dictionary<string, object> ParseJson(string json)
        {
            if (string.IsNullOrEmpty(json)) return null;
            try
            {
                return new JavaScriptSerializer()
                    .Deserialize<Dictionary<string, object>>(json);
            }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Install Java/Program.cs:774");
 return null; }
        }

        private class FileTask
        {
            public string Url { get; set; }
            public string Dest { get; set; }
            public string Sha1 { get; set; }
            public long? Size { get; set; }
            public string Name { get; set; }
        }

        private class DownloadStats
        {
            public int Total;
            public int Downloaded;
            public int Skipped;
            public int Failed;
        }
    }

    /// <summary>一次 Java 下载 / 校验补全的结果统计。</summary>
    public class JavaInstallResult
    {
        public bool Success { get; set; }

        /// <summary>清单里一共有多少个文件。</summary>
        public int TotalFiles { get; set; }

        /// <summary>本次真正下载/修复的文件数。0 表示原本就完整。</summary>
        public int DownloadedFiles { get; set; }

        /// <summary>下载失败的文件数。</summary>
        public int FailedFiles { get; set; }

        public string Error { get; set; }
    }
}