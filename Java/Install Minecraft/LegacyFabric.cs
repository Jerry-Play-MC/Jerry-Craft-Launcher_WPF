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
    internal class InstallLegacyFabric
    {
        // ===================== Legacy Fabric 官方源 =====================
        private const string LEGACY_META = "https://meta.legacyfabric.net";
        private const string LEGACY_MAVEN = "https://maven.legacyfabric.net";

        // ===================== BMCLAPI 镜像 =====================
        private const string BMCL_BASE = "https://bmclapi2.bangbang93.com";

        // ===================== 下载参数 =====================
        private const int MAX_CONCURRENCY = 24;
        private const int RETRY_COUNT = 3;
        private const int BUFFER_SIZE = 256 * 1024;
        private const int PROGRESS_REFRESH_MS = 100;
        private const int HTTP_TIMEOUT_MS = 15000;

        private const int FIRST_LAUNCH_TIMEOUT_MS = 15 * 60 * 1000;

        private const string UA_STRING =
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 " +
            "(KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36";

        private static readonly object _consoleLock = new object();
        private static int _lastProgressTick = 0;

        // ===================== 统一异常日志 =====================
        private static void LogEx(string context, Exception ex, LogLevel level = LogLevel.Error)
        {
            recordLog(level, context + " -> " + (ex == null ? "null" : ex.ToString()));
        }

        // ===================== 客户端 =====================
        public static string ResolveInstallVersionId(string mcVersion, string loaderParam)
        {
            return $"legacyfabric-loader-{ResolveLoaderVersion(mcVersion, loaderParam)}-{mcVersion}";
        }

        public static void InstallClient(string version, string minecraftDir, string loaderParam,
    TaskGroup group = null, CancellationToken ct = default(CancellationToken), InstallStages stages = null,
    ManualResetEventSlim vanillaClientJarReady = null, string vanillaVersionDir = null)
        {
            if (string.IsNullOrEmpty(version))
                throw new ArgumentException("版本号不能为空", "version");
            if (string.IsNullOrEmpty(minecraftDir))
                throw new ArgumentException(".minecraft 路径不能为空", "minecraftDir");

            // fallback：老调用没传 stages 但有 group
            if (stages == null && group != null)
            {
                stages = new InstallStages
                {
                    FabricProfile = group.AddStage("Fetch LegacyFabric profile", 2),
                    FabricLibraries = group.AddStage("Download LegacyFabric libraries", 15),
                    FabricCore = group.AddStage("Copy client.jar", 3),
                };
            }

            ct.ThrowIfCancellationRequested();
            recordLog(LogLevel.Info, $"[LegacyFabric] 开始安装客户端 Legacy Fabric {version}");

            string loaderVersion = ResolveLoaderVersion(version, loaderParam);
            if (string.IsNullOrEmpty(loaderVersion))
                throw new Exception("无法获取 Legacy Fabric Loader 版本");
            recordLog(LogLevel.Info, $"[LegacyFabric] 使用 Loader 版本: {loaderVersion}");

            string versionId = $"legacyfabric-loader-{loaderVersion}-{version}";

            // ═══ 阶段 1：拉 profile + 合并父 JSON + 写文件 ═══
            if (stages?.FabricProfile != null)
                group?.UpdateStage(stages.FabricProfile, 0, "Fetching profile");

            string profileUrl = $"{LEGACY_META}/v2/versions/loader/" +
                                $"{Uri.EscapeDataString(version)}/" +
                                $"{Uri.EscapeDataString(loaderVersion)}/profile/json";
            recordLog(LogLevel.Info, $"[LegacyFabric] 获取 profile: {profileUrl}");
            string profileJson = DownloadString(profileUrl);
            ct.ThrowIfCancellationRequested();

            string mergedJson = MergeParentJson(profileJson, minecraftDir, versionId, vanillaVersionDir);
            ct.ThrowIfCancellationRequested();

            string versionsDir = Path.Combine(minecraftDir, "versions");
            string versionDir = Path.Combine(versionsDir, versionId);
            Directory.CreateDirectory(versionDir);
            string versionJsonPath = Path.Combine(versionDir, versionId + ".json");
            try
            {
                File.WriteAllText(versionJsonPath, mergedJson, new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                throw new Exception($"[LegacyFabric] 写入版本 JSON 失败: {versionJsonPath}", ex);
            }
            recordLog(LogLevel.Info, $"[LegacyFabric] 版本 JSON 已保存: {versionJsonPath}");

            group?.CompleteStage(stages?.FabricProfile);

            // ═══ 阶段 2：复制原版 client.jar ═══
            if (stages?.FabricCore != null)
                group?.UpdateStage(stages.FabricCore, 0, "Copying client.jar");
            if (vanillaClientJarReady != null) vanillaClientJarReady.Wait(ct);
            CopyClientJar(versionsDir, version, versionDir, versionId, vanillaVersionDir);
            group?.CompleteStage(stages?.FabricCore);

            // ═══ 阶段 3：下载 libraries ═══
            var root = ParseJson(mergedJson);
            if (root == null || !root.ContainsKey("libraries"))
                throw new Exception("[LegacyFabric] profile JSON 缺少 libraries");

            string librariesDir = Path.Combine(minecraftDir, "libraries");
            var tasks = CollectLibraryTasks(root, librariesDir, "client");
            recordLog(LogLevel.Info, $"[LegacyFabric] Libraries 任务: {tasks.Count}");

            if (tasks.Count > 0)
                ParallelDownload(tasks, MAX_CONCURRENCY, group, stages?.FabricLibraries, ct);
            group?.CompleteStage(stages?.FabricLibraries);

            recordLog(LogLevel.Info, $"[LegacyFabric] 客户端 Legacy Fabric {version} 安装完成");
        }

        // ===================== 服务端：不支持 =====================
        public static void InstallServer(string version, string serverDir, string loaderParam,
    CancellationToken ct = default(CancellationToken))
        {
            throw new NotSupportedException(
                "Legacy Fabric 服务端需要通过官方安装器手动部署，本启动器暂不支持。\n" +
                "如需服务端请改用 Forge / Fabric（现代版）。");
        }

        // ===================== 版本解析 =====================
        private static string ResolveLoaderVersion(string gameVersion, string loaderParam)
        {
            if (!string.IsNullOrEmpty(loaderParam))
            {
                string first = loaderParam.Split(',')[0].Trim();
                if (!string.IsNullOrEmpty(first) &&
                    !first.Equals("none", StringComparison.OrdinalIgnoreCase) &&
                    first != "不选择")
                    return first;
            }
            return GetLatestLoaderVersion(gameVersion);
        }

        private static string GetLatestLoaderVersion(string gameVersion)
        {
            try
            {
                string url = $"{LEGACY_META}/v2/versions/loader/{Uri.EscapeDataString(gameVersion)}";
                string json = DownloadString(url);
                if (string.IsNullOrEmpty(json)) return null;

                var arr = new JavaScriptSerializer().Deserialize<ArrayList>(json);
                if (arr == null || arr.Count == 0) return null;

                var first = arr[0] as Dictionary<string, object>;
                if (first != null && first.ContainsKey("loader"))
                {
                    var loader = first["loader"] as Dictionary<string, object>;
                    if (loader != null && loader.ContainsKey("version"))
                        return loader["version"].ToString();
                }
            }
            catch (Exception ex)
            {
                LogEx($"[LegacyFabric] 获取最新 Loader 版本失败: {gameVersion}", ex);
            }
            return null;
        }

        // ===================== libraries 收集 =====================
        private static List<DownloadTask> CollectLibraryTasks(
            Dictionary<string, object> root, string librariesDir, string type)
        {
            var tasks = new List<DownloadTask>();
            var libraries = root["libraries"] as ArrayList;
            if (libraries == null) return tasks;

            foreach (var libObj in libraries)
            {
                var lib = libObj as Dictionary<string, object>;
                if (lib == null) continue;

                string name = lib.ContainsKey("name") ? lib["name"].ToString() : null;
                if (string.IsNullOrEmpty(name)) continue;

                // ============================================================
                // 情况 A：库带 downloads 字段
                // ============================================================
                if (lib.ContainsKey("downloads"))
                {
                    var downloads = lib["downloads"] as Dictionary<string, object>;
                    if (downloads == null) continue;

                    bool hasClassifiers = downloads.ContainsKey("classifiers");

                    bool isNativesOnly = hasClassifiers
                                      || lib.ContainsKey("natives")
                                      || name.IndexOf("-platform",
                                             StringComparison.OrdinalIgnoreCase) >= 0;

                    // A1. 主 artifact
                    if (downloads.ContainsKey("artifact"))
                    {
                        var artifact = downloads["artifact"] as Dictionary<string, object>;
                        if (artifact != null &&
                            artifact.ContainsKey("url") && artifact.ContainsKey("path"))
                        {
                            string relPath = artifact["path"].ToString();
                            string url = artifact["url"].ToString();
                            if (!string.IsNullOrEmpty(url))
                            {
                                tasks.Add(new DownloadTask
                                {
                                    Url = url,
                                    Dest = Path.Combine(librariesDir, relPath),
                                    Name = relPath,
                                    Type = type,
                                    ShowProgress = false,
                                    SkipIfNotFound = isNativesOnly
                                });
                            }
                        }
                    }

                    // A2. natives-windows
                    if (downloads.ContainsKey("classifiers"))
                    {
                        var classifiers = downloads["classifiers"] as Dictionary<string, object>;
                        if (classifiers != null && classifiers.ContainsKey("natives-windows"))
                        {
                            var nat = classifiers["natives-windows"] as Dictionary<string, object>;
                            if (nat != null &&
                                nat.ContainsKey("url") && nat.ContainsKey("path"))
                            {
                                string relPath = nat["path"].ToString();
                                string url = nat["url"].ToString();
                                if (!string.IsNullOrEmpty(url))
                                {
                                    tasks.Add(new DownloadTask
                                    {
                                        Url = url,
                                        Dest = Path.Combine(librariesDir, relPath),
                                        Name = relPath,
                                        Type = type,
                                        ShowProgress = false,
                                        SkipIfNotFound = false
                                    });
                                }
                            }
                        }
                    }

                    continue;
                }

                // ============================================================
                // 情况 B：无 downloads，按 name + url 拼路径
                // ============================================================
                string baseUrl = lib.ContainsKey("url") ? lib["url"].ToString() : LEGACY_MAVEN;
                if (string.IsNullOrEmpty(baseUrl)) baseUrl = LEGACY_MAVEN;
                if (!baseUrl.EndsWith("/")) baseUrl += "/";

                string rel = MavenNameToPath(name);
                if (string.IsNullOrEmpty(rel)) continue;

                // 情况 B 也要判断 natives-only
                bool isNativesOnlyB = lib.ContainsKey("natives")
                                   || name.IndexOf("-platform",
                                          StringComparison.OrdinalIgnoreCase) >= 0;

                tasks.Add(new DownloadTask
                {
                    Url = baseUrl + rel,
                    Dest = Path.Combine(librariesDir, rel),
                    Name = rel,
                    Type = type,
                    ShowProgress = false,
                    SkipIfNotFound = isNativesOnlyB
                });
            }

            return tasks;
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

            // ★ 补 version 字段的 @extension 处理（Forge/NeoForge 都有，这里之前漏了）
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

        // ===================== 并行下载 =====================
        private static void ParallelDownload(
    List<DownloadTask> tasks, int maxConcurrency,
    TaskGroup group = null, SubTaskItem stage = null,
    CancellationToken ct = default(CancellationToken))
        {
            if (tasks.Count == 0)
            {
                group?.CompleteStage(stage);
                return;
            }

            int failed = 0, skipped = 0;
            int completed = 0;
            int total = tasks.Count;

            int nextIndex = 0;
            object queueLock = new object();
            object statLock = new object();
            var failures = new List<string>();

            recordLog(LogLevel.Info, $"[LegacyFabric] 开始并行下载（{maxConcurrency} 线程，共 {total} 个任务）...");

            if (stage != null) stage.State = TaskState.Running;

            var threads = new List<Thread>();
            for (int i = 0; i < maxConcurrency; i++)
            {
                var worker = new Thread(() =>
                {
                    while (true)
                    {
                        if (ct.IsCancellationRequested) return;

                        DownloadTask task;
                        lock (queueLock)
                        {
                            if (nextIndex >= tasks.Count) return;
                            task = tasks[nextIndex++];
                        }

                        try
                        {
                            bool wasSkipped = DownloadFile(task, ct);
                            int n;
                            lock (statLock)
                            {
                                if (wasSkipped) skipped++;
                                n = ++completed;
                            }

                            // 每 5 个或最后一个刷新
                            if (stage != null)
                                group?.UpdateStage(stage, (double)n / total, $"{n}/{total}");
                        }
                        catch (OperationCanceledException __jclEx) {
                            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Install Minecraft/LegacyFabric.cs:380");
 return; }
                        catch (Exception ex)
                        {
                            lock (statLock)
                            {
                                failed++;
                                completed++;
                                if (failures.Count < 50)
                                    failures.Add($"{task.Name} <- {ex.Message}");
                            }
                            LogEx($"[LegacyFabric] 下载失败: {task.Name}", ex);
                        }
                    }
                });
                worker.IsBackground = true;
                worker.Name = "LegacyFabricDownloader-" + i;
                worker.Start();
                threads.Add(worker);
            }

            foreach (var t in threads) t.Join();

            ct.ThrowIfCancellationRequested();

            if (failed > 0)
            {
                var sb = new StringBuilder();
                sb.Append($"[LegacyFabric] 有 {failed}/{total} 个库下载失败");
                int n = Math.Min(failures.Count, 20);
                if (n > 0)
                {
                    sb.Append("\n失败清单（前 ").Append(n).Append(" 条）:");
                    for (int i = 0; i < n; i++)
                        sb.Append("\n  - ").Append(failures[i]);
                }
                group?.FailStage(stage, $"{failed} failed");
                throw new Exception(sb.ToString());
            }

            group?.CompleteStage(stage);
        }

        private static void PrintProgressLine(int skipped, int failed, int completed, int total)
        {
            double pct = total == 0 ? 100 : (completed * 100.0 / total);
            Console.Write($"\r[LegacyFabric] 跳过 {skipped} | 失败 {failed} | " +
                          $"总进度 {pct:F1}% ({completed}/{total})  ");
            try { Console.Out.Flush(); }
            catch (Exception ex)
            {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(ex, "Java/Install Minecraft/LegacyFabric.cs:428");

                System.Diagnostics.Debug.WriteLine("[LegacyFabric] Console.Flush 失败: " + ex.Message);
            }
        }

        // ===================== 底层下载（.tmp + jar 校验） =====================
        private static bool DownloadFile(DownloadTask task,
                                   CancellationToken ct = default(CancellationToken))
        {
            string url = task.Url;
            string dest = task.Dest;

            if (File.Exists(dest) && new FileInfo(dest).Length > 0)
            {
                bool isJar = dest.EndsWith(".jar", StringComparison.OrdinalIgnoreCase) ||
                             dest.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);

                if (isJar)
                {
                    try
                    {
                        ValidateJarFile(dest);
                        return true;
                    }
                    catch (Exception ex)
                    {
                        LogEx($"[LegacyFabric] 已有文件校验失败，删除重下: {dest}", ex, LogLevel.Warn);
                        try { File.Delete(dest); }
                        catch (Exception delEx) { LogEx($"[LegacyFabric] 删除损坏文件失败: {dest}", delEx, LogLevel.Warn); }
                    }
                }
                else
                {
                    return true;
                }
            }

            string dir = Path.GetDirectoryName(dest);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                try { Directory.CreateDirectory(dir); }
                catch (Exception ex) { throw new Exception($"[LegacyFabric] 创建目录失败: {dir}", ex); }
            }

            string tmpPath = dest + "." + Guid.NewGuid().ToString("N") + ".tmp";
            Exception lastEx = null;

            for (int retry = 0; retry < RETRY_COUNT; retry++)
            {
                ct.ThrowIfCancellationRequested();

                try
                {
                    if (!SmartDownloader.DownloadSync(url, tmpPath, null, ct, tempNamePrefix: "legacyfabric"))
                        SingleDownload(url, tmpPath, task.ShowProgress, ct);

                    bool isJar = dest.EndsWith(".jar", StringComparison.OrdinalIgnoreCase) ||
                                 dest.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);
                    if (isJar)
                    {
                        try { ValidateJarFile(tmpPath); }
                        catch (Exception ex)
                        {
                            try { File.Delete(tmpPath); } catch (Exception __jclEx) {
    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Install Minecraft/LegacyFabric.cs:492");
 }
                            throw new Exception($"[LegacyFabric] jar 校验失败: {tmpPath}", ex);
                        }
                    }

                    MoveOrReplace(tmpPath, dest);
                    return false;
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                {
                    lastEx = ex;
                    try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch (Exception __jclEx) {
    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Install Minecraft/LegacyFabric.cs:504");
 }

                    bool is404 = Is404Exception(ex);

                    if (task.SkipIfNotFound && is404)
                    {
                        recordLog(LogLevel.Info, $"[LegacyFabric] 404 跳过（natives-only 库）: {task.Name}");
                        return true;
                    }

                    LogEx($"[LegacyFabric] 下载失败({url})（第 {retry + 1}/{RETRY_COUNT} 次）", ex, LogLevel.Warn);
                    if (retry < RETRY_COUNT - 1)
                    {
                        if (ct.WaitHandle.WaitOne(500 * (retry + 1)))
                            ct.ThrowIfCancellationRequested();
                    }
                }
            }

            throw new Exception($"下载 {dest} 失败: {lastEx?.Message}", lastEx);
        }

        /// <summary>
        /// 精确识别 HTTP 404。之前用 msg.IndexOf("404") 字符串匹配，
        /// 会把 "下载 404 字节"、"路径含 404 的 URL" 也误判为 404 → 静默跳过。
        /// 优先用 WebException.Response.StatusCode；抛不出 WebException 时才字符串兜底。
        /// </summary>
        private static bool Is404Exception(Exception ex)
        {
            // 递归检查 InnerException（有时候被包了两层）
            for (Exception cur = ex; cur != null; cur = cur.InnerException)
            {
                var wex = cur as WebException;
                if (wex != null)
                {
                    var resp = wex.Response as HttpWebResponse;
                    if (resp != null && resp.StatusCode == HttpStatusCode.NotFound)
                        return true;
                }
            }

            // 兜底字符串匹配（仅作为最后手段）
            string msg = ex?.Message ?? "";
            return msg.IndexOf("404 Not Found", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   msg.IndexOf("(404)", StringComparison.Ordinal) >= 0;
        }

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
                    LogEx($"[LegacyFabric] File.Replace 平台不支持，回退 Delete+Move: {dst}", ex, LogLevel.Warn);
                }
                catch (IOException ex)
                {
                    LogEx($"[LegacyFabric] File.Replace 失败（可能被占用），回退 Delete+Move: {dst}", ex, LogLevel.Warn);
                }

                for (int attempt = 0; attempt < 3; attempt++)
                {
                    try { File.Delete(dst); break; }
                    catch (IOException ex)
                    {
                        if (attempt == 2)
                            throw new Exception($"[LegacyFabric] 删除目标文件失败（可能被占用）: {dst}", ex);
                        LogEx($"[LegacyFabric] 删除目标文件失败，重试 {attempt + 1}: {dst}", ex, LogLevel.Warn);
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
                        throw new Exception($"[LegacyFabric] 移动临时文件失败（可能被占用）: {src} -> {dst}", ex);
                    LogEx($"[LegacyFabric] File.Move 失败，重试 {attempt + 1}: {dst}", ex, LogLevel.Warn);
                    Thread.Sleep(200 * (attempt + 1));
                }
            }
        }

        private static void SingleDownload(string url, string dest, bool showProgress,
                                     CancellationToken ct = default(CancellationToken))
        {
            ct.ThrowIfCancellationRequested();

            // ★ 全局下载许可
            DownloadGate.Global.Wait(ct);
            try
            {
                using (var resp = SendRequest(url, HTTP_TIMEOUT_MS, 60000))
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
                        ct.ThrowIfCancellationRequested();
                        fs.Write(buffer, 0, read);
                        received += read;
                    }

                    if (total > 0 && received != total)
                        throw new Exception($"下载不完整: {received}/{total}");
                }
            }
            finally
            {
                DownloadGate.Global.Release();
            }
        }

        private static string DownloadString(string url)
        {
            Exception lastEx = null;
            for (int retry = 0; retry < RETRY_COUNT; retry++)
            {
                try
                {
                    using (var resp = SendRequest(url, HTTP_TIMEOUT_MS, HTTP_TIMEOUT_MS))
                    using (var stream = resp.GetResponseStream())
                    using (var reader = new StreamReader(stream, Encoding.UTF8))
                        return reader.ReadToEnd();
                }
                catch (Exception ex)
                {
                    lastEx = ex;
                    LogEx($"[LegacyFabric] 请求失败({url})（第 {retry + 1}/{RETRY_COUNT} 次）", ex, LogLevel.Warn);
                    if (retry < RETRY_COUNT - 1) Thread.Sleep(500 * (retry + 1));
                }
            }
            throw new Exception($"下载 {url} 失败: {lastEx?.Message}", lastEx);
        }

        private static HttpWebResponse SendRequest(string url, int timeoutMs, int readWriteTimeoutMs)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = UA_STRING;
            req.AllowAutoRedirect = true;
            req.KeepAlive = false;
            req.Timeout = timeoutMs;
            req.ReadWriteTimeout = readWriteTimeoutMs;
            req.AutomaticDecompression = DecompressionMethods.None;
            return (HttpWebResponse)req.GetResponse();
        }

        // ===================== jar 校验 =====================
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

        // ===================== 复制原版核心（失败必 throw） =====================
        private static void CopyClientJar(string versionsDir, string originalVersion,
                                           string versionDir, string versionId,
                                           string vanillaVersionDir = null)
        {
            string originalClientJar = !string.IsNullOrEmpty(vanillaVersionDir)
                ? Path.Combine(vanillaVersionDir, originalVersion + ".jar")
                : Path.Combine(versionsDir, originalVersion, originalVersion + ".jar");
            string fabricVersionJar = Path.Combine(versionDir, versionId + ".jar");

            if (!File.Exists(originalClientJar) || new FileInfo(originalClientJar).Length == 0)
            {
                // ★ 强制失败：原版 jar 缺失意味着 Vanilla 安装未完成
                throw new Exception(
                    $"[LegacyFabric] 原版 client.jar 缺失: {originalClientJar}\n" +
                    "请先执行 Vanilla.InstallClient 完成原版安装。");
            }

            try
            {
                long srcLen = new FileInfo(originalClientJar).Length;
                if (File.Exists(fabricVersionJar) &&
                    new FileInfo(fabricVersionJar).Length == srcLen)
                {
                    recordLog(LogLevel.Info, $"[LegacyFabric] 版本核心已存在: {fabricVersionJar}");
                    return;
                }

                File.Copy(originalClientJar, fabricVersionJar, true);
                recordLog(LogLevel.Info, $"[LegacyFabric] 已复制原版核心到: {fabricVersionJar}");
            }
            catch (Exception ex)
            {
                // ★ 强制失败：核心 jar 复制不出来，版本目录不可用
                throw new Exception(
                    $"[LegacyFabric] 复制原版核心失败: {originalClientJar} -> {fabricVersionJar}", ex);
            }
        }

        // ===================== 合并父版本 JSON（id/jar 双重锁定） =====================
        private static string MergeParentJson(string fabricJson, string minecraftDir, string versionId,
                                              string vanillaVersionDir = null)
        {
            var fabricRoot = ParseJson(fabricJson);
            if (fabricRoot == null)
                throw new Exception("[LegacyFabric] profile JSON 解析失败，无法继续安装");

            // ★ 无论是否有 inheritsFrom，都强制把 id 和 jar 改成我们的 versionId
            fabricRoot["id"] = versionId;
            fabricRoot["jar"] = versionId;

            if (!fabricRoot.ContainsKey("inheritsFrom"))
            {
                recordLog(LogLevel.Info, $"[LegacyFabric] profile JSON 无 inheritsFrom，仅改写 id/jar={versionId}");
                try
                {
                    return new JavaScriptSerializer().Serialize(fabricRoot);
                }
                catch (Exception ex)
                {
                    throw new Exception("[LegacyFabric] 序列化 profile JSON 失败", ex);
                }
            }

            string parentId = fabricRoot["inheritsFrom"].ToString();
            string parentPath = !string.IsNullOrEmpty(vanillaVersionDir)
                ? Path.Combine(vanillaVersionDir, parentId + ".json")
                : Path.Combine(minecraftDir, "versions", parentId, parentId + ".json");

            // ★ 父版本 JSON 缺失必须 throw，不能再"返回原 JSON 继续"
            if (!File.Exists(parentPath))
            {
                throw new Exception(
                    $"[LegacyFabric] 找不到父版本 JSON: {parentPath}\n" +
                    "请先执行 Vanilla.InstallClient 完成原版安装。");
            }

            Dictionary<string, object> parentRoot;
            try
            {
                parentRoot = ParseJson(File.ReadAllText(parentPath));
            }
            catch (Exception ex)
            {
                throw new Exception($"[LegacyFabric] 读取父版本 JSON 失败: {parentPath}", ex);
            }
            if (parentRoot == null)
                throw new Exception($"[LegacyFabric] 父版本 JSON 解析失败: {parentPath}");

            recordLog(LogLevel.Info, $"[LegacyFabric] 合并父版本 {parentId} 到 {versionId}");

            var merged = new Dictionary<string, object>();

            foreach (var kv in parentRoot)
                merged[kv.Key] = kv.Value;

            foreach (var kv in fabricRoot)
            {
                if (kv.Key == "inheritsFrom") continue;
                if (kv.Key == "libraries") continue;
                merged[kv.Key] = kv.Value;
            }

            // ★ 显式保证 id 和 jar 指向本目录
            merged["id"] = versionId;
            merged["jar"] = versionId;

            merged["libraries"] = MergeLibraries(fabricRoot, parentRoot);

            var mergedArgs = MergeArguments(fabricRoot, parentRoot);
            if (mergedArgs != null)
                merged["arguments"] = mergedArgs;

            try
            {
                string result = new JavaScriptSerializer().Serialize(merged);
                recordLog(LogLevel.Info, $"[LegacyFabric] 合并完成，JSON 长度: {result.Length}");
                return result;
            }
            catch (Exception ex)
            {
                throw new Exception("[LegacyFabric] 序列化合并结果失败", ex);
            }
        }

        private static List<object> MergeLibraries(Dictionary<string, object> fabricRoot,
                                                    Dictionary<string, object> parentRoot)
        {
            var result = new List<object>();
            var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (fabricRoot.ContainsKey("libraries"))
            {
                var libs = fabricRoot["libraries"] as IList;
                if (libs != null)
                {
                    foreach (var lib in libs)
                    {
                        var dict = lib as Dictionary<string, object>;
                        if (dict == null || !dict.ContainsKey("name")) continue;
                        string name = dict["name"].ToString();
                        if (seenNames.Add(name))
                            result.Add(lib);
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
                        var dict = lib as Dictionary<string, object>;
                        if (dict == null || !dict.ContainsKey("name")) continue;
                        string name = dict["name"].ToString();
                        if (seenNames.Add(name))
                            result.Add(lib);
                    }
                }
            }

            return result;
        }

        private static Dictionary<string, object> MergeArguments(
            Dictionary<string, object> fabricRoot,
            Dictionary<string, object> parentRoot)
        {
            var parentArgs = parentRoot.ContainsKey("arguments")
                ? parentRoot["arguments"] as Dictionary<string, object> : null;
            var fabricArgs = fabricRoot.ContainsKey("arguments")
                ? fabricRoot["arguments"] as Dictionary<string, object> : null;

            if (parentArgs == null && fabricArgs == null)
                return null;

            var mergedArgs = new Dictionary<string, object>();

            var jvmList = new List<object>();
            if (parentArgs != null && parentArgs.ContainsKey("jvm"))
            {
                var l = parentArgs["jvm"] as IList;
                if (l != null) foreach (var item in l) jvmList.Add(item);
            }
            if (fabricArgs != null && fabricArgs.ContainsKey("jvm"))
            {
                var l = fabricArgs["jvm"] as IList;
                if (l != null) foreach (var item in l) jvmList.Add(item);
            }
            if (jvmList.Count > 0)
                mergedArgs["jvm"] = jvmList;

            var gameList = new List<object>();
            if (parentArgs != null && parentArgs.ContainsKey("game"))
            {
                var l = parentArgs["game"] as IList;
                if (l != null) foreach (var item in l) gameList.Add(item);
            }
            if (fabricArgs != null && fabricArgs.ContainsKey("game"))
            {
                var l = fabricArgs["game"] as IList;
                if (l != null) foreach (var item in l) gameList.Add(item);
            }
            if (gameList.Count > 0)
                mergedArgs["game"] = gameList;

            return mergedArgs.Count > 0 ? mergedArgs : null;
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
                LogEx("[LegacyFabric] JSON 解析失败", ex);
                return null;
            }
        }

        // ===================== 内部类 =====================
        private class DownloadTask
        {
            public string Url { get; set; }
            public string Dest { get; set; }
            public string Name { get; set; }
            public string Type { get; set; }
            public bool ShowProgress { get; set; }

            /// <summary>
            /// 若为 true，遇到 HTTP 404 时视为"已跳过"而非失败。
            /// 用于 natives-only 库（同时有 artifact 和 classifiers，
            /// 但主 jar 在 Maven 上不存在）。
            /// </summary>
            public bool SkipIfNotFound { get; set; }
        }
    }
}
