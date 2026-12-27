using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Xml;
using static Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    internal class InstallNeoForge
    {
        // ===================== NeoForge 源 =====================
        private const string NEOFORGE_MAVEN = "https://maven.neoforged.net/releases/";
        private const string NEOFORGE_METADATA = NEOFORGE_MAVEN + "net/neoforged/neoforge/maven-metadata.xml";
        private const string BMCL_BASE = "https://bmclapi2.bangbang93.com";
        private const string SERVER_STARTER_URL =
            "https://github.com/NeoForged/serverstarterjar/releases/latest/download/server.jar";

        // ===================== 下载参数 =====================
        private const int MAX_CONCURRENCY = 16;
        private const int PER_HOST_CONCURRENCY = 8;
        private const int RETRY_COUNT = 5;
        private const int BUFFER_SIZE = 256 * 1024;
        private const int PROGRESS_REFRESH_MS = 100;

        private const int BMCLAPI_TIMEOUT_MS = 10000;
        private const int OFFICIAL_TIMEOUT_MS = 10000;
        private const int READ_WRITE_TIMEOUT_MS = 10000;
        private const int PROCESSOR_TIMEOUT_MS = 15 * 60 * 1000;
        private const int INSTALLER_CHUNKS = 8;

        private const int STALL_THRESHOLD_SECONDS = 10;

        private const int INSTALLER_ROUNDS = 3;
        private const int LIBRARY_ROUNDS = 3;

        private const string UA_STRING =
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 " +
            "(KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36";

        private static readonly object _consoleLock = new object();
        private static int _lastProgressTick = 0;

        private static readonly Dictionary<string, SemaphoreSlim> _hostSems =
            new Dictionary<string, SemaphoreSlim>(StringComparer.OrdinalIgnoreCase);
        private static readonly object _hostSemsLock = new object();

        // ===================== 统一异常日志 =====================
        private static void LogEx(string context, Exception ex, LogLevel level = LogLevel.Error)
        {
            recordLog(level, context + " -> " + (ex == null ? "null" : ex.ToString()));
        }

        // ===================== 错误分类 =====================
        private enum DownloadErrorKind
        {
            Unknown, NotFound, Forbidden, RateLimited,
            Timeout, ConnectionReset, ContentType, ServerError,
        }

        private class DownloadException : Exception
        {
            public DownloadErrorKind Kind { get; private set; }
            public DownloadException(DownloadErrorKind kind, string msg, Exception inner = null)
                : base(msg, inner) { Kind = kind; }
        }

        private static DownloadException ClassifyException(Exception ex)
        {
            var dex = ex as DownloadException;
            if (dex != null) return dex;

            var wex = ex as WebException;
            if (wex != null)
            {
                var resp = wex.Response as HttpWebResponse;
                if (resp != null)
                {
                    int code = (int)resp.StatusCode;
                    if (code == 404) return new DownloadException(DownloadErrorKind.NotFound, wex.Message, wex);
                    if (code == 403) return new DownloadException(DownloadErrorKind.Forbidden, wex.Message, wex);
                    if (code == 429) return new DownloadException(DownloadErrorKind.RateLimited, wex.Message, wex);
                    if (code >= 500) return new DownloadException(DownloadErrorKind.ServerError, wex.Message, wex);
                }
                if (wex.Status == WebExceptionStatus.Timeout ||
                    wex.Status == WebExceptionStatus.NameResolutionFailure ||
                    wex.Status == WebExceptionStatus.ConnectFailure)
                    return new DownloadException(DownloadErrorKind.Timeout, wex.Message, wex);
                if (wex.Status == WebExceptionStatus.ConnectionClosed ||
                    wex.Status == WebExceptionStatus.KeepAliveFailure)
                    return new DownloadException(DownloadErrorKind.ConnectionReset, wex.Message, wex);
            }

            string msg = ex.Message ?? "";
            if (msg.Contains("远程主机") || msg.Contains("连接被意外关闭") ||
                msg.Contains("连接被强制关闭") || msg.Contains("基础连接已经关闭") ||
                msg.Contains("发送时发生错误"))
                return new DownloadException(DownloadErrorKind.ConnectionReset, msg, ex);
            if (msg.Contains("超时") || msg.Contains("timed out"))
                return new DownloadException(DownloadErrorKind.Timeout, msg, ex);
            return new DownloadException(DownloadErrorKind.Unknown, msg, ex);
        }

        private static bool IsRetryable(DownloadErrorKind kind)
        {
            switch (kind)
            {
                case DownloadErrorKind.Timeout:
                case DownloadErrorKind.ConnectionReset:
                case DownloadErrorKind.ServerError:
                case DownloadErrorKind.RateLimited:
                case DownloadErrorKind.Unknown:
                    return true;
                default: return false;
            }
        }

        private static SemaphoreSlim GetHostSemaphore(string url)
        {
            string host;
            try { host = new Uri(url).Host; }
            catch (Exception ex)
            {
                LogEx($"[NeoForge] 解析 URL host 失败: {url}", ex, LogLevel.Warn);
                host = "unknown";
            }

            lock (_hostSemsLock)
            {
                SemaphoreSlim sem;
                if (!_hostSems.TryGetValue(host, out sem))
                {
                    sem = new SemaphoreSlim(PER_HOST_CONCURRENCY, PER_HOST_CONCURRENCY);
                    _hostSems[host] = sem;
                }
                return sem;
            }
        }

        private static int GetTimeoutForUrl(string url)
        {
            if (!string.IsNullOrEmpty(url) &&
                url.StartsWith(BMCL_BASE, StringComparison.OrdinalIgnoreCase))
                return BMCLAPI_TIMEOUT_MS;
            return OFFICIAL_TIMEOUT_MS;
        }

        // ===================== 进度追踪 =====================
        private class ProgressTracker
        {
            private readonly string _label;
            private readonly string _fileName;
            private readonly long _total;
            private readonly object _lock = new object();
            private long _received;
            private bool _done;
            private long _lastSnapshot = -1;
            private DateTime _lastChangeTime = DateTime.Now;
            private bool _stall;
            private Thread _watcher;
            private bool _started;

            public ProgressTracker(string label, string fileName, long total)
            {
                _label = label; _fileName = fileName; _total = total;
            }

            public void Start()
            {
                if (_started) return;
                _started = true;
                _watcher = new Thread(Loop);
                _watcher.IsBackground = true;
                _watcher.Name = "ProgressWatcher";
                _watcher.Start();
            }

            private void Loop()
            {
                while (true)
                {
                    Thread.Sleep(1000);
                    long current;
                    bool done;
                    lock (_lock) { current = _received; done = _done; }

                    if (current != _lastSnapshot)
                    {
                        _lastSnapshot = current;
                        _lastChangeTime = DateTime.Now;
                        if (_stall) _stall = false;
                    }
                    else if (!_stall &&
                             (DateTime.Now - _lastChangeTime).TotalSeconds >= STALL_THRESHOLD_SECONDS)
                    {
                        _stall = true;
                    }

                    Print(current, _stall);
                    if (done) break;
                }
                long finalCurrent;
                lock (_lock) { finalCurrent = _received; }
                Print(finalCurrent, _stall);
            }

            public void Update(long received) { lock (_lock) { _received = received; } }

            public void Stop()
            {
                lock (_lock) { _done = true; }
                if (_watcher != null && _watcher.IsAlive)
                    _watcher.Join(2000);

                lock (_consoleLock)
                {
                    Console.Write("\r" + new string(' ', 160) + "\r");
                    try { Console.Out.Flush(); }
                    catch (Exception ex)
                    {
                        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(ex, "Java/Install Minecraft/NeoForge.cs:227");

                        // Console 本身出问题时，只写 Debug 不写日志，避免循环
                        System.Diagnostics.Debug.WriteLine("[NeoForge] Console.Flush 失败: " + ex.Message);
                    }
                }
            }

            private void Print(long received, bool stall)
            {
                string sizeText;
                if (stall)
                    sizeText = _total > 0 ? $"{received} B / {_total} B" : $"{received} B";
                else
                    sizeText = _total > 0
                        ? $"{FormatSize(received)} / {FormatSize(_total)}"
                        : FormatSize(received);

                int pct = _total > 0 ? (int)(received * 100 / _total) : 0;
                string tail = "";
                if (stall)
                {
                    double stallSecs = (DateTime.Now - _lastChangeTime).TotalSeconds;
                    tail = $"  [卡住 {stallSecs:F0}s]";
                }

                lock (_consoleLock)
                {
                    Console.Write($"\r[{_label}] {_fileName} - {pct}% ({sizeText}){tail}   ");
                    try { Console.Out.Flush(); }
                    catch (Exception ex)
                    {
                        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(ex, "Java/Install Minecraft/NeoForge.cs:257");

                        System.Diagnostics.Debug.WriteLine("[NeoForge] Console.Flush 失败: " + ex.Message);
                    }
                }
            }
        }

        // ===================== 客户端 =====================
        /// <summary>提前解析最终加载器版本 ID，供原版版本 JSON / 主 jar 直接写入加载器目录使用。</summary>
        public static string ResolveInstallVersionId(string mcVersion, string loaderParam)
        {
            return ResolveNeoForgeVersion(mcVersion, loaderParam);
        }

        public static void InstallClient(string version, string minecraftDir, string loaderParam,
    TaskGroup group = null, CancellationToken ct = default(CancellationToken), InstallStages stages = null,
    ManualResetEventSlim vanillaClientJarReady = null, string vanillaVersionDir = null,
    string resolvedNeoForgeVersion = null)
        {
            if (string.IsNullOrEmpty(version))
                throw new ArgumentException("版本号不能为空", "version");
            if (string.IsNullOrEmpty(minecraftDir))
                throw new ArgumentException(".minecraft 路径不能为空", "minecraftDir");

            // fallback
            if (stages == null && group != null)
            {
                stages = new InstallStages
                {
                    ForgeInstaller = group.AddStage("Download NeoForge installer", 10),
                    ForgeParse = group.AddStage("Parse NeoForge installer", 2),
                    ForgeLibraries = group.AddStage("Download NeoForge libraries", 20),
                    ForgeProcessors = group.AddStage("Run NeoForge processors", 15),
                };
            }

            ct.ThrowIfCancellationRequested();
            minecraftDir = Path.GetFullPath(minecraftDir);
            recordLog(LogLevel.Info, $"[NeoForge] 开始安装客户端 NeoForge {version}");

            string neoVersion = !string.IsNullOrEmpty(resolvedNeoForgeVersion)
                ? resolvedNeoForgeVersion
                : ResolveNeoForgeVersion(version, loaderParam);
            if (string.IsNullOrEmpty(neoVersion))
                throw new Exception($"无法找到 NeoForge {version} 的版本");
            recordLog(LogLevel.Info, $"[NeoForge] 使用 NeoForge 版本: {neoVersion}");

            string versionId = $"{neoVersion}";
            string versionsDir = Path.Combine(minecraftDir, "versions");
            string versionDir = Path.Combine(versionsDir, versionId);
            string librariesDir = Path.Combine(minecraftDir, "libraries");

            Directory.CreateDirectory(versionDir);
            Directory.CreateDirectory(librariesDir);

            // ═══ 阶段 1：下载安装器 ═══
            string installerPath = DownloadInstaller(neoVersion, group, stages?.ForgeInstaller, ct);
            group?.CompleteStage(stages?.ForgeInstaller);

            string tempDir = CreateLoaderTempDir("neoforge");

            try
            {
                // ═══ 阶段 2：解析安装器 ═══
                if (stages?.ForgeParse != null)
                    group?.UpdateStage(stages.ForgeParse, 0, "Parsing");

                ExtractInstaller(installerPath, tempDir);
                ct.ThrowIfCancellationRequested();

                string profilePath = Path.Combine(tempDir, "install_profile.json");
                if (!File.Exists(profilePath))
                    throw new Exception($"[NeoForge] installer 中缺少 install_profile.json: {profilePath}");

                var profile = ParseJson(File.ReadAllText(profilePath));
                if (profile == null) throw new Exception($"[NeoForge] install_profile.json 解析失败: {profilePath}");

                Dictionary<string, object> versionJson = null;
                if (profile.ContainsKey("spec"))
                {
                    string vjPath = Path.Combine(tempDir, "version.json");
                    if (File.Exists(vjPath))
                        versionJson = ParseJson(File.ReadAllText(vjPath));
                }
                else if (profile.ContainsKey("versionInfo"))
                {
                    versionJson = profile["versionInfo"] as Dictionary<string, object>;
                }

                if (versionJson == null) throw new Exception("[NeoForge] installer 中缺少 version.json（或 versionInfo）");

                string mavenSrc = Path.Combine(tempDir, "maven");
                if (Directory.Exists(mavenSrc))
                    CopyDirectory(mavenSrc, librariesDir, skipExisting: true);

                group?.CompleteStage(stages?.ForgeParse);

                // ═══ 阶段 3：下载 libraries ═══
                var tasks = new List<DownloadTask>();
                CollectLibraryTasks(versionJson, librariesDir, tasks, "client");
                if (profile.ContainsKey("libraries"))
                    CollectLibraryTasks(profile, librariesDir, tasks, "client");
                tasks = DeduplicateTasks(tasks);

                recordLog(LogLevel.Info, $"[NeoForge] Libraries 任务: {tasks.Count}");
                if (tasks.Count > 0)
                    ParallelDownload(tasks, MAX_CONCURRENCY, group, stages?.ForgeLibraries, ct);
                group?.CompleteStage(stages?.ForgeLibraries);

                // ═══ 合并父版本 JSON ═══
                if (versionJson.ContainsKey("inheritsFrom"))
                {
                    string parentId = versionJson["inheritsFrom"].ToString();
                    string parentJsonPath = !string.IsNullOrEmpty(vanillaVersionDir)
                        ? Path.Combine(vanillaVersionDir, parentId + ".json")
                        : Path.Combine(versionsDir, parentId, parentId + ".json");

                    if (!File.Exists(parentJsonPath))
                        throw new Exception(
                            $"[NeoForge] 找不到父版本 JSON: {parentJsonPath}\n" +
                            "请先执行 Vanilla.InstallClient 完成原版安装。");

                    var parentJson = ParseJson(File.ReadAllText(parentJsonPath));
                    if (parentJson == null)
                        throw new Exception($"[NeoForge] 父版本 JSON 解析失败: {parentJsonPath}");

                    versionJson = MergeParentJson(parentJson, versionJson, versionId);
                    recordLog(LogLevel.Info, $"[NeoForge] 已合并父版本 {parentId}");
                }
                else
                {
                    versionJson["id"] = versionId;
                    versionJson["jar"] = versionId;
                }

                // profile.libraries 里包含 version.json 没有的运行库（例如 net.neoforged:neoforge:...:universal）。
                // 它们虽然安装时会被下载到 libraries，但如果不写进版本 JSON，启动 classpath 不会包含它，
                // 深度清理也会把它当成“无引用”文件删掉。这里把非 processor 专用库补进版本 JSON。
                MergeProfileRuntimeLibraries(profile, versionJson);

                string targetJson = Path.Combine(versionDir, versionId + ".json");
                try
                {
                    File.WriteAllText(targetJson,
                        new JavaScriptSerializer().Serialize(versionJson),
                        new UTF8Encoding(false));
                }
                catch (Exception ex)
                {
                    throw new Exception($"[NeoForge] 写入版本 JSON 失败: {targetJson}", ex);
                }

                // ═══ 阶段 4：运行 processors ═══
                if (profile.ContainsKey("processors"))
                {
                    if (stages?.ForgeProcessors != null)
                        group?.UpdateStage(stages.ForgeProcessors, 0, "Running processors");

                    // 处理器需要 {MINECRAFT_JAR} 作为输入：只等主 jar 下载完成，不等原版 libraries/assets 全部结束。
                    if (vanillaClientJarReady != null)
                    {
                        try { vanillaClientJarReady.Wait(ct); }
                        catch (OperationCanceledException) { throw; }
                    }

                    RunProcessors(profile, minecraftDir, tempDir, "client", installerPath,
                                  group, stages?.ForgeProcessors, ct, GetProcessorJavaMajor(versionJson),
                                  !string.IsNullOrEmpty(vanillaVersionDir)
                                      ? Path.Combine(vanillaVersionDir, version + ".jar") : null);

                    group?.CompleteStage(stages?.ForgeProcessors);
                }
                else
                {
                    group?.CompleteStage(stages?.ForgeProcessors);
                }

                CopyOriginalJarOrThrow(versionsDir, version, versionDir, versionId,
                    !string.IsNullOrEmpty(vanillaVersionDir)
                        ? Path.Combine(vanillaVersionDir, version + ".jar") : null);
                recordLog(LogLevel.Info, $"[NeoForge] 客户端 NeoForge {version} 安装完成");
            }
            finally
            {
                try
                {
                    if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
                }
                catch (Exception ex)
                {
                    LogEx($"[NeoForge] 清理临时目录失败(不致命): {tempDir}", ex, LogLevel.Warn);
                }
            }
        }

        // ===================== 服务端 =====================
        /// <summary>
        /// 只解析 NeoForge 版本并下载安装器到缓存（用于安装流程中与原版主 jar/libraries/assets 并行）。
        /// 安装器通过缓存路径复用，Installer 安装时不会重复下载。
        /// </summary>
        public static string PreDownloadInstaller(string mcVersion, string loaderParam,
            TaskGroup group = null, SubTaskItem stage = null, CancellationToken ct = default(CancellationToken),
            string resolvedNeoForgeVersion = null)
        {
            ct.ThrowIfCancellationRequested();
            string neoVersion = !string.IsNullOrEmpty(resolvedNeoForgeVersion)
                ? resolvedNeoForgeVersion
                : ResolveNeoForgeVersion(mcVersion, loaderParam);
            if (string.IsNullOrEmpty(neoVersion))
                throw new Exception("无法找到 NeoForge " + mcVersion + " 的版本");
            return DownloadInstaller(neoVersion, group, stage, ct);
        }

        public static void InstallServer(string version, string serverDir, string loaderParam,
    CancellationToken ct = default(CancellationToken))
        {
            if (string.IsNullOrEmpty(version))
                throw new ArgumentException("版本号不能为空", "version");
            if (string.IsNullOrEmpty(serverDir))
                throw new ArgumentException("服务端路径不能为空", "serverDir");

            ct.ThrowIfCancellationRequested();
            serverDir = Path.GetFullPath(serverDir);
            recordLog(LogLevel.Info, $"[NeoForge] 开始安装服务端 NeoForge {version}");

            string neoVersion = ResolveNeoForgeVersion(version, loaderParam);
            if (string.IsNullOrEmpty(neoVersion))
                throw new Exception($"无法找到 NeoForge {version} 的版本");
            recordLog(LogLevel.Info, $"[NeoForge] 使用 NeoForge 版本: {neoVersion}");

            Directory.CreateDirectory(serverDir);
            string librariesDir = Path.Combine(serverDir, "libraries");
            Directory.CreateDirectory(librariesDir);

            string installerPath = DownloadInstaller(neoVersion, null, null, ct);

            string tempDir = CreateLoaderTempDir("neoforge");

            try
            {
                ExtractInstaller(installerPath, tempDir);
                ct.ThrowIfCancellationRequested();

                string profilePath = Path.Combine(tempDir, "install_profile.json");
                if (!File.Exists(profilePath))
                    throw new Exception($"[NeoForge] installer 中缺少 install_profile.json: {profilePath}");

                var profile = ParseJson(File.ReadAllText(profilePath));
                if (profile == null) throw new Exception($"[NeoForge] install_profile.json 解析失败: {profilePath}");

                Dictionary<string, object> versionJson = null;
                if (profile.ContainsKey("spec"))
                {
                    string vjPath = Path.Combine(tempDir, "version.json");
                    if (File.Exists(vjPath))
                        versionJson = ParseJson(File.ReadAllText(vjPath));
                }
                else if (profile.ContainsKey("versionInfo"))
                {
                    versionJson = profile["versionInfo"] as Dictionary<string, object>;
                }

                if (versionJson == null) throw new Exception("[NeoForge] installer 中缺少 version.json（或 versionInfo）");

                string mavenSrc = Path.Combine(tempDir, "maven");
                if (Directory.Exists(mavenSrc))
                    CopyDirectory(mavenSrc, librariesDir, skipExisting: true);

                var tasks = new List<DownloadTask>();
                CollectLibraryTasks(versionJson, librariesDir, tasks, "server");
                if (profile.ContainsKey("libraries"))
                    CollectLibraryTasks(profile, librariesDir, tasks, "server");
                tasks = DeduplicateTasks(tasks);

                recordLog(LogLevel.Info, $"[NeoForge] Libraries 任务: {tasks.Count}");
                if (tasks.Count > 0)
                    ParallelDownload(tasks, MAX_CONCURRENCY, null, null, ct);

                if (profile.ContainsKey("processors"))
                {
                    recordLog(LogLevel.Info, $"[NeoForge] 执行 processor（打补丁）...");
                    RunProcessors(profile, serverDir, tempDir, "server", installerPath, null, null, ct,
                                  GetProcessorJavaMajor(versionJson));
                }

                string starterJar = Path.Combine(serverDir, "server.jar");
                try
                {
                    recordLog(LogLevel.Info, $"[NeoForge] 下载 ServerStarterJar: {SERVER_STARTER_URL}");
                    DownloadFile(SERVER_STARTER_URL, starterJar, false, ct);
                    recordLog(LogLevel.Info, $"[NeoForge] ServerStarterJar 已就绪: {starterJar}");
                }
                catch (Exception ex)
                {
                    throw new Exception(
                        $"[NeoForge] ServerStarterJar 下载失败（这是服务端启动必需项）: {SERVER_STARTER_URL}", ex);
                }

                string runBat = Path.Combine(serverDir, "run.bat");
                string jvmArgs = Path.Combine(serverDir, "user_jvm_args.txt");

                if (File.Exists(runBat))
                    recordLog(LogLevel.Info, $"[NeoForge] run.bat 已就绪: {runBat}");
                else
                    throw new Exception(
                        $"[NeoForge] 安装失败：未找到 run.bat: {runBat}\n" +
                        "processor 1（WriteArgs/generateRuntimeConfig）可能未成功。");

                if (File.Exists(jvmArgs))
                    recordLog(LogLevel.Info, $"[NeoForge] user_jvm_args.txt 已就绪，可在此文件里修改内存等 JVM 参数");
                else
                    recordLog(LogLevel.Warn, $"[NeoForge] 警告: 未找到 user_jvm_args.txt（可能已被 processor 使用默认值）");

                recordLog(LogLevel.Info, $"[NeoForge] 服务端 NeoForge {version} 安装完成");
            }
            finally
            {
                try
                {
                    if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
                }
                catch (Exception ex)
                {
                    LogEx($"[NeoForge] 清理临时目录失败(不致命): {tempDir}", ex, LogLevel.Warn);
                }
            }
        }

        // ===================== 版本解析 =====================
        private static string McVersionToNeoPrefix(string mcVersion)
        {
            // 1.21.1 → 21.1；1.20.1 → 20.1
            if (mcVersion.StartsWith("1."))
                return mcVersion.Substring(2);
            return mcVersion;
        }

        private static string ResolveNeoForgeVersion(string mcVersion, string loaderParam)
        {
            string param = null;
            if (!string.IsNullOrEmpty(loaderParam))
            {
                string first = loaderParam.Split(',')[0].Trim();
                if (!string.IsNullOrEmpty(first) &&
                    !first.Equals("none", StringComparison.OrdinalIgnoreCase) &&
                    first != "不选择")
                {
                    param = first;
                }
            }
            if (!string.IsNullOrEmpty(param))
            {
                // 形如 "21.1.0" / "1.20.1-47.2.0" 都视为完整 NeoForge 版本
                if (Regex.IsMatch(param, @"^\d+\.\d+"))
                    return param;
            }
            return GetLatestNeoForgeVersion(mcVersion);
        }

        private static string GetLatestNeoForgeVersion(string mcVersion)
        {
            string mode = VersionSourceHelper.PowerFor(VersionSourceHelper.CategoryLoaderVersion);

            // 1. 优先使用 BMCLAPI 的专用 JSON 接口（官方/自动模式跳过，自动模式走官方优先）
            if (mode == VersionSourceHelper.Mirror)
            try
            {
                recordLog(LogLevel.Info, $"[NeoForge] 尝试从 BMCLAPI 获取版本列表...");
                string bmclUrl = $"{BMCL_BASE}/neoforge/list/{mcVersion}";
                string json = DownloadString(bmclUrl);

                if (!string.IsNullOrEmpty(json))
                {
                    var arr = new JavaScriptSerializer().Deserialize<ArrayList>(json);
                    var candidates = new List<string>();

                    if (arr != null)
                    {
                        foreach (var item in arr)
                        {
                            var dict = item as Dictionary<string, object>;
                            if (dict == null || !dict.ContainsKey("version")) continue;

                            string v = Convert.ToString(dict["version"]); // e.g. "21.11.48"
                            if (!string.IsNullOrEmpty(v) && !v.Contains("-pre") && !v.Contains("-alpha"))
                                candidates.Add(v);
                        }
                    }

                    if (candidates.Count > 0)
                    {
                        // 降序排序
                        candidates.Sort((a, b) =>
                        {
                            bool aBeta = a.Contains("-beta");
                            bool bBeta = b.Contains("-beta");
                            if (aBeta != bBeta) return aBeta ? 1 : -1;
                            return CompareVersions(b.Split('-')[0], a.Split('-')[0]);
                        });

                        recordLog(LogLevel.Info, $"[NeoForge] BMCLAPI 获取成功，最新版本: {candidates[0]}");
                        return candidates[0];
                    }
                }
            }
            catch (Exception ex)
            {
                LogEx($"[NeoForge] BMCLAPI 获取版本失败，将回退官方源", ex, LogLevel.Warn);
            }

            // 2. 回退：从官方 Maven 获取 XML（用户强制镜像源时跳过）
            if (mode != VersionSourceHelper.Mirror)
            try
            {
                recordLog(LogLevel.Info, $"[NeoForge] 从官方 Maven 获取版本列表...");
                string xml = DownloadString(NEOFORGE_METADATA);
                if (string.IsNullOrEmpty(xml)) return null;

                var doc = new XmlDocument();
                doc.LoadXml(xml);
                var nodes = doc.SelectNodes("//metadata/versioning/versions/version");
                if (nodes == null) return null;

                // 注意：官方 XML 里的版本是带 mc 前缀的，如 1.21.11-21.11.48
                string prefix = mcVersion + "-";
                var candidates = new List<string>();
                foreach (XmlNode node in nodes)
                {
                    string v = node.InnerText.Trim();
                    if (v.StartsWith(prefix) && !v.Contains("-pre") && !v.Contains("-alpha"))
                    {
                        // 去掉 mc 前缀，只保留 21.11.48
                        candidates.Add(v.Substring(prefix.Length));
                    }
                }

                if (candidates.Count == 0) return null;

                candidates.Sort((a, b) =>
                {
                    bool aBeta = a.Contains("-beta");
                    bool bBeta = b.Contains("-beta");
                    if (aBeta != bBeta) return aBeta ? 1 : -1;
                    return CompareVersions(b.Split('-')[0], a.Split('-')[0]);
                });

                recordLog(LogLevel.Info, $"[NeoForge] 官方源获取成功，最新版本: {candidates[0]}");
                return candidates[0];
            }
            catch (Exception ex)
            {
                LogEx($"[NeoForge] 官方源获取版本列表失败: {mcVersion}", ex);
                return null;
            }

            // 镜像模式：BMCL 失败后不会再走官方回退，这里显式兜底
            return null;
        }

        private static int CompareVersions(string a, string b)
        {
            try { return new Version(a).CompareTo(new Version(b)); }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Install Minecraft/NeoForge.cs:679");
 return string.Compare(a, b, StringComparison.Ordinal); }
        }

        // ===================== 下载安装器（多轮重试） =====================
        private static string DownloadInstaller(string neoVersion, TaskGroup group, SubTaskItem stage, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();

            string launcherDir = AppDomain.CurrentDomain.BaseDirectory;
            string cacheDir = Path.Combine(App.cachePath, "Mode Loader Installer");
            if (!Directory.Exists(cacheDir)) Directory.CreateDirectory(cacheDir);

            string fileName = $"neoforge-{neoVersion}-installer.jar";
            string installerPath = Path.Combine(cacheDir, fileName);

            if (File.Exists(installerPath) && new FileInfo(installerPath).Length > 0)
            {
                try { ValidateJarFile(installerPath); }
                catch (Exception ex)
                {
                    LogEx($"[NeoForge] 已有安装器校验失败，删除重下: {installerPath}", ex, LogLevel.Warn);
                    try { File.Delete(installerPath); }
                    catch (Exception delEx) { LogEx($"[NeoForge] 删除损坏安装器失败: {installerPath}", delEx, LogLevel.Warn); }
                }

                if (File.Exists(installerPath))
                {
                    recordLog(LogLevel.Info, $"[NeoForge] 安装器已存在: {installerPath}");
                    if (stage != null) group?.UpdateStage(stage, 1, "Cached");
                    return installerPath;
                }
            }

            string[] mirrors = VersionSourceHelper.Build(
                new[]
                {
                    $"{NEOFORGE_MAVEN}net/neoforged/neoforge/{neoVersion}/{fileName}",
                    $"https://neoforged.forgecdn.net/releases/net/neoforged/neoforge/{neoVersion}/{fileName}",
                },
                new[]
                {
                    $"{BMCL_BASE}/maven/net/neoforged/neoforge/{neoVersion}/{fileName}",
                }, VersionSourceHelper.CategoryLoaderInstaller);

            recordLog(LogLevel.Info, $"[NeoForge] 下载安装器（{INSTALLER_CHUNKS} 段并行，最多 {INSTALLER_ROUNDS} 轮）: {fileName}");

            string lastError = null;

            for (int round = 1; round <= INSTALLER_ROUNDS; round++)
            {
                if (round > 1)
                {
                    recordLog(LogLevel.Info, $"[NeoForge] 第 {round}/{INSTALLER_ROUNDS} 轮尝试...");
                    if (ct.WaitHandle.WaitOne(round * 3000))
                        ct.ThrowIfCancellationRequested();
                }

                foreach (var url in mirrors)
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        try { if (File.Exists(installerPath)) File.Delete(installerPath); } catch (Exception __jclEx) {
    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Install Minecraft/NeoForge.cs:741");
 }

                        // 在任务栏里显示当前尝试的源，避免"没文字"
                        string source = url.IndexOf("bmclapi", StringComparison.OrdinalIgnoreCase) >= 0
                            ? "BMCL 镜像"
                            : (url.IndexOf("forgecdn", StringComparison.OrdinalIgnoreCase) >= 0
                                ? "ForgeCDN" : "官方源");
                        group?.UpdateStage(stage, 0, source);

                        DownloadLargeFile(url, installerPath, INSTALLER_CHUNKS, group, stage, ct);
                        recordLog(LogLevel.Info, $"[NeoForge] 安装器已下载: {installerPath}");
                        return installerPath;
                    }
                    catch (Exception ex)
                    {
                        lastError = ex.Message;
                        LogEx($"[NeoForge] 第 {round} 轮源失败({url})", ex);
                        try { if (File.Exists(installerPath)) File.Delete(installerPath); } catch (Exception __jclEx) {
    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Install Minecraft/NeoForge.cs:758");
 }
                    }
                }
            }

            throw new Exception($"下载 NeoForge 安装器失败（所有源均失败）: {lastError}");
        }

        // ===================== 大文件分段下载 =====================
        private static void DownloadLargeFile(string url, string dest, int chunks,
                                      TaskGroup group, SubTaskItem stage, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();

            // 先走统一的多线程分段引擎（慢速中断 + 分段重试），失败再走下面的旧分段逻辑
            try
            {
                bool smartOk = SmartDownloader.DownloadSync(url, dest,
                    frac => group?.UpdateStage(stage, frac, (int)(frac * 100) + "%"), ct,
                    tempNamePrefix: "neoforge");

                if (smartOk)
                {
                    group?.UpdateStage(stage, 1, "100%");
                    return;
                }

                try { if (File.Exists(dest)) File.Delete(dest); } catch (Exception __jclEx) {
    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Install Minecraft/NeoForge.cs:785");
 }
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Install Minecraft/NeoForge.cs:788");
 }

            long totalSize = GetContentLength(url);

            if (totalSize <= 0)
            {
                recordLog(LogLevel.Info, $"[NeoForge] 服务器不返回大小，退化为单线程下载");
                SingleDownloadWithProgress(url, dest, true, GetTimeoutForUrl(url), ct);
                if (stage != null) group?.UpdateStage(stage, 1, "Done");
                return;
            }

            try
            {
                using (var fs = File.Create(dest))
                    fs.SetLength(totalSize);
            }
            catch (Exception ex)
            {
                try { if (File.Exists(dest)) File.Delete(dest); } catch (Exception __jclEx) {
    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Install Minecraft/NeoForge.cs:807");
 }
                throw new Exception($"[NeoForge] 预分配安装器文件失败（可能磁盘空间不足）: {dest}", ex);
            }

            long chunkSize = totalSize / chunks;
            var threads = new List<Thread>();
            var errors = new List<Exception>();
            var progress = new long[chunks];
            object progressLock = new object();
            long totalReceived = 0;
            long displayedReceived = 0;
            string fileName = Path.GetFileName(dest);
            int reporterStop = 0;

            var sw = Stopwatch.StartNew();
            var reporter = new Thread(() =>
            {
                while (Volatile.Read(ref reporterStop) == 0)
                {
                    if (ct.WaitHandle.WaitOne(500)) break;

                    long snapshot;
                    bool complete;
                    lock (progressLock)
                    {
                        snapshot = displayedReceived;
                        complete = (totalReceived >= totalSize);
                    }
                    if (complete) break;

                    double secs = sw.Elapsed.TotalSeconds;
                    double speed = secs > 0 ? snapshot / secs : 0;
                    int pct = (int)(snapshot * 100 / totalSize);

                    // ★ 进度上报
                    if (stage != null && totalSize > 0)
                    {
                        group?.UpdateStage(stage, (double)snapshot / totalSize,
                            $"{FormatSize(snapshot)}/{FormatSize(totalSize)}");
                    }

                    lock (_consoleLock)
                    {
                        Console.Write($"\r[下载中] {fileName} - {pct}% " +
                                      $"({FormatSize(snapshot)}/{FormatSize(totalSize)}, " +
                                      $"{FormatSize((long)speed)}/s)   ");
                        try { Console.Out.Flush(); }
                        catch (Exception __jclEx) {
                            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Install Minecraft/NeoForge.cs:854");
 }
                    }
                }
            });
            reporter.IsBackground = true;
            reporter.Start();

            for (int i = 0; i < chunks; i++)
            {
                long start = i * chunkSize;
                long end = (i == chunks - 1) ? totalSize - 1 : (start + chunkSize - 1);
                int segIndex = i;

                var th = new Thread(() =>
                {
                    Exception lastEx = null;
                    for (int retry = 0; retry < RETRY_COUNT; retry++)
                    {
                        if (ct.IsCancellationRequested) return;
                        try
                        {
                            DownloadRangeSegment(url, dest, start, end, segIndex,
                                progress, progressLock, ref totalReceived, ref displayedReceived, ct);
                            return;
                        }
                        catch (OperationCanceledException __jclEx) {
                            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Install Minecraft/NeoForge.cs:879");
 return; }
                        catch (Exception ex)
                        {
                            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(ex, "Java/Install Minecraft/NeoForge.cs:880");

                            lastEx = ex;
                            lock (progressLock)
                            {
                                totalReceived -= progress[segIndex];
                                progress[segIndex] = 0;
                            }
                            if (retry < RETRY_COUNT - 1)
                            {
                                if (ct.WaitHandle.WaitOne(800 * (retry + 1)))
                                    ct.ThrowIfCancellationRequested();
                            }
                        }
                    }
                    lock (progressLock) errors.Add(lastEx);
                });
                th.IsBackground = true;
                th.Name = "NeoForgeInstallerChunk-" + i;
                th.Start();
                threads.Add(th);
            }

            foreach (var t in threads) t.Join();

            Volatile.Write(ref reporterStop, 1);
            reporter.Join(2000);
            ct.ThrowIfCancellationRequested();

            if (errors.Count > 0)
            {
                try { if (File.Exists(dest)) File.Delete(dest); } catch (Exception __jclEx) {
    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Install Minecraft/NeoForge.cs:911");
 }
                SingleDownloadWithProgress(url, dest, true, GetTimeoutForUrl(url), ct);
                return;
            }

            try
            {
                ValidateJarFile(dest);
            }
            catch (Exception ex)
            {
                try { if (File.Exists(dest)) File.Delete(dest); } catch (Exception __jclEx) {
    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Install Minecraft/NeoForge.cs:922");
 }
                throw new Exception($"安装器文件校验失败: {dest}", ex);
            }
        }

        private static long GetContentLength(string url)
        {
            try
            {
                var req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "HEAD";
                req.UserAgent = UA_STRING;
                req.AllowAutoRedirect = true;
                req.KeepAlive = false;
                req.Timeout = GetTimeoutForUrl(url);

                using (var resp = (HttpWebResponse)req.GetResponse())
                {
                    if (resp.ContentLength > 0) return resp.ContentLength;
                }
            }
            catch (Exception ex)
            {
                LogEx($"[NeoForge] HEAD 探测大小失败，尝试 Range: {url}", ex, LogLevel.Info);
            }

            try
            {
                var req = (HttpWebRequest)WebRequest.Create(url);
                req.UserAgent = UA_STRING;
                req.AddRange(0, 0);
                req.AllowAutoRedirect = true;
                req.KeepAlive = false;
                req.Timeout = GetTimeoutForUrl(url);

                using (var resp = (HttpWebResponse)req.GetResponse())
                {
                    long total = ParseContentRangeTotal(resp.Headers["Content-Range"]);
                    if (total > 0) return total;
                }
            }
            catch (Exception ex)
            {
                LogEx($"[NeoForge] Range 探测大小失败: {url}", ex, LogLevel.Info);
            }

            return -1;
        }

        private static long ParseContentRangeTotal(string contentRange)
        {
            if (string.IsNullOrEmpty(contentRange)) return -1;
            int slash = contentRange.LastIndexOf('/');
            if (slash < 0) return -1;
            long total;
            if (long.TryParse(contentRange.Substring(slash + 1).Trim(), out total))
                return total;
            return -1;
        }

        private static void DownloadRangeSegment(
    string url, string dest, long start, long end, int segmentIndex,
    long[] progress, object progressLock,
    ref long totalReceived, ref long displayedReceived,
    CancellationToken ct)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = UA_STRING;
            req.AddRange(start, end);
            req.AllowAutoRedirect = true;
            req.KeepAlive = false;
            req.Timeout = GetTimeoutForUrl(url);
            req.ReadWriteTimeout = READ_WRITE_TIMEOUT_MS;

            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var netStream = resp.GetResponseStream())
            using (var fs = new FileStream(dest, FileMode.Open, FileAccess.Write,
                                           FileShare.Write, BUFFER_SIZE))
            {
                fs.Seek(start, SeekOrigin.Begin);
                byte[] buffer = new byte[BUFFER_SIZE];
                int read;
                long received = 0;

                while ((read = netStream.Read(buffer, 0, buffer.Length)) > 0)
                {
                    ct.ThrowIfCancellationRequested();
                    fs.Write(buffer, 0, read);
                    received += read;

                    lock (progressLock)
                    {
                        long delta = received - progress[segmentIndex];
                        progress[segmentIndex] = received;
                        totalReceived += delta;
                        if (totalReceived > displayedReceived)
                            displayedReceived = totalReceived;
                    }
                }

                long expected = end - start + 1;
                if (received != expected)
                    throw new DownloadException(DownloadErrorKind.ConnectionReset,
                        $"段 {segmentIndex} 不完整: {received}/{expected}");
            }
        }

        // ===================== 解压安装器 =====================
        /// <summary>
        /// 创建加载器解压用的临时目录：{loader}yymmddhhmmss（年份取后两位）。
        /// 同一秒内重复创建时追加 _1、_2… 避免两个安装任务共用同一个目录。
        /// </summary>
        private static string CreateLoaderTempDir(string loader)
        {
            return LoaderTempDirectory.Create(loader);
        }

        private static void ExtractInstaller(string installerPath, string destDir)
        {
            try
            {
                using (var fs = File.OpenRead(installerPath))
                using (var archive = new ZipArchive(fs, ZipArchiveMode.Read))
                {
                    foreach (var entry in archive.Entries)
                    {
                        if (string.IsNullOrEmpty(entry.Name)) continue;

                        string relative = entry.FullName.Replace('/', Path.DirectorySeparatorChar).TrimStart('\\');
                        string target = Path.Combine(destDir, relative);

                        try
                        {
                            string targetDir = Path.GetDirectoryName(target);
                            if (!string.IsNullOrEmpty(targetDir))
                            {
                                string dirLong = ToLongPathIfNeeded(targetDir);
                                if (!Directory.Exists(dirLong)) Directory.CreateDirectory(dirLong);
                            }

                            using (var entryStream = entry.Open())
                            using (var outStream = new FileStream(ToLongPathIfNeeded(target),
                                FileMode.Create, FileAccess.Write, FileShare.None))
                            {
                                entryStream.CopyTo(outStream);
                            }
                        }
                        catch (Exception ex)
                        {
                            // 单个 entry 失败记录，由下游验证 install_profile.json / version.json 完整性
                            LogEx($"[NeoForge] 解压条目失败: {entry.FullName} -> {target}", ex, LogLevel.Warn);
                        }
                    }
                }
                recordLog(LogLevel.Info, $"[NeoForge] 安装器已解压到: {destDir}");
            }
            catch (Exception ex)
            {
                throw new Exception($"解压安装器失败: {installerPath} -> {destDir}", ex);
            }
        }

        /// <summary>
        /// 安装器内有些条目路径很长（例如 gson 的类文件），临时目录又位于启动器目录下时会超过
        /// MAX_PATH（260）。超过阈值时加 \\?\ 长路径前缀，避免解压时报 PathTooLongException。
        /// </summary>
        private static string ToLongPathIfNeeded(string path)
        {
            try
            {
                string full = Path.GetFullPath(path);
                if (full.StartsWith(@"\\?\", StringComparison.Ordinal)) return full;
                if (full.Length < 240) return full;
                if (full.StartsWith(@"\\", StringComparison.Ordinal))
                    return @"\\?\UNC\" + full.Substring(2);
                return @"\\?\" + full;
            }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Install Minecraft/NeoForge.cs:1099");
 return path; }
        }

        private static void CopyDirectory(string src, string dest, bool skipExisting)
        {
            string[] files;
            try
            {
                files = Directory.GetFiles(src, "*", SearchOption.AllDirectories);
            }
            catch (Exception ex)
            {
                throw new Exception($"[NeoForge] 枚举目录失败: {src}", ex);
            }

            foreach (var file in files)
            {
                try
                {
                    string rel = file.Substring(src.Length).TrimStart('\\', '/');
                    string target = Path.Combine(dest, rel);
                    string targetDir = Path.GetDirectoryName(target);
                    if (!string.IsNullOrEmpty(targetDir) && !Directory.Exists(targetDir))
                        Directory.CreateDirectory(targetDir);

                    if (skipExisting && File.Exists(target) &&
                        new FileInfo(target).Length == new FileInfo(file).Length)
                        continue;

                    File.Copy(file, target, true);
                }
                catch (Exception ex)
                {
                    LogEx($"[NeoForge] 复制文件失败: {file} -> {dest}", ex);
                }
            }
        }

        // ===================== ★ 复制原版核心 jar（失败必 throw） =====================
        private static void CopyOriginalJarOrThrow(string versionsDir, string originalVersion,
                                                     string versionDir, string versionId,
                                                     string originalClientJarOverride = null)
        {
            string originalClientJar = !string.IsNullOrEmpty(originalClientJarOverride)
                ? originalClientJarOverride
                : Path.Combine(versionsDir, originalVersion, originalVersion + ".jar");
            string neoVersionJar = Path.Combine(versionDir, versionId + ".jar");

            if (!File.Exists(originalClientJar) || new FileInfo(originalClientJar).Length == 0)
            {
                throw new Exception(
                    $"[NeoForge] 原版 client.jar 缺失: {originalClientJar}\n" +
                    "请先执行 Vanilla.InstallClient 完成原版安装。");
            }

            try
            {
                long srcLen = new FileInfo(originalClientJar).Length;
                if (File.Exists(neoVersionJar) &&
                    new FileInfo(neoVersionJar).Length == srcLen)
                {
                    recordLog(LogLevel.Info, $"[NeoForge] 版本核心已存在: {neoVersionJar}");
                    return;
                }

                File.Copy(originalClientJar, neoVersionJar, true);
                recordLog(LogLevel.Info, $"[NeoForge] 已复制原版核心到: {neoVersionJar}");
            }
            catch (Exception ex)
            {
                throw new Exception(
                    $"[NeoForge] 复制原版核心失败: {originalClientJar} -> {neoVersionJar}", ex);
            }
        }

        // ===================== ★ 合并父版本 JSON（id / jar 双重锁定） =====================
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
                merged[kv.Key] = kv.Value;
            }

            // ★ id 和 jar 必须与目录名一致
            merged["id"] = versionId;
            merged["jar"] = versionId;

            merged["libraries"] = MergeLibrariesForge(childRoot, parentRoot);

            var mergedArgs = MergeArgumentsForge(childRoot, parentRoot);
            if (mergedArgs != null)
                merged["arguments"] = mergedArgs;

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

            return merged;
        }

        /// <summary>
        /// 把 install_profile.json 中属于运行时、但 installer 的 version.json 没写的 libraries
        /// （典型：net.neoforged:neoforge:...:universal）合并进版本 JSON。
        /// processor 自己 classpath 上的安装工具库不加入运行 classpath。
        /// </summary>
        private static void MergeProfileRuntimeLibraries(
            Dictionary<string, object> profile, Dictionary<string, object> versionJson)
        {
            if (profile == null || versionJson == null) return;

            var profileLibs = profile.ContainsKey("libraries") ? profile["libraries"] as ArrayList : null;
            if (profileLibs == null || profileLibs.Count == 0) return;

            var processorOnly = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var processors = profile.ContainsKey("processors") ? profile["processors"] as ArrayList : null;
            if (processors != null)
            {
                foreach (var it in processors)
                {
                    var pd = it as Dictionary<string, object>;
                    if (pd == null) continue;

                    string jar = pd.ContainsKey("jar") ? pd["jar"] as string : null;
                    if (!string.IsNullOrEmpty(jar)) processorOnly.Add(jar);

                    var cp = pd.ContainsKey("classpath") ? pd["classpath"] as ArrayList : null;
                    if (cp != null)
                    {
                        foreach (var c in cp)
                        {
                            string s = c as string;
                            if (!string.IsNullOrEmpty(s)) processorOnly.Add(s);
                        }
                    }
                }
            }

            ArrayList target = versionJson.ContainsKey("libraries")
                ? versionJson["libraries"] as ArrayList : null;
            if (target == null)
            {
                // MergeLibrariesForge 返回的是 List<object>，转换成 ArrayList 与 JSON 反序列化结构一致
                target = new ArrayList();
                var existing = versionJson.ContainsKey("libraries")
                    ? versionJson["libraries"] as System.Collections.IEnumerable : null;
                if (existing != null)
                {
                    foreach (var lib in existing) target.Add(lib);
                }
                versionJson["libraries"] = target;
            }

            var existingNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var it in target)
            {
                var d = it as Dictionary<string, object>;
                if (d != null && d.ContainsKey("name"))
                {
                    string n = d["name"] as string;
                    if (!string.IsNullOrEmpty(n)) existingNames.Add(n);
                }
            }

            foreach (var it in profileLibs)
            {
                var d = it as Dictionary<string, object>;
                if (d == null || !d.ContainsKey("name")) continue;

                string name = d["name"] as string;
                if (string.IsNullOrEmpty(name)) continue;
                if (existingNames.Contains(name) || processorOnly.Contains(name)) continue;

                target.Add(d);
                existingNames.Add(name);
                recordLog(LogLevel.Info, $"[NeoForge] 合并安装配置中的运行库: {name}");
            }

            // 除了 profile 自带的库，processor 的 --output 还会生成运行时 jar（例如 PATCHED =
            // net.neoforged:minecraft-client-patched:26.4.1.3-beta）。这些不是下载来的库，但同样
            // 必须写进版本 JSON，否则启动 classpath 缺失、清理时也会被当成无引用文件删掉。
            MergeProcessorOutputLibraries(profile, target, existingNames);
        }

        private static void MergeProcessorOutputLibraries(Dictionary<string, object> profile,
            ArrayList target, HashSet<string> existingNames)
        {
            var processors = profile.ContainsKey("processors") ? profile["processors"] as ArrayList : null;
            if (processors == null) return;

            var data = profile.ContainsKey("data")
                ? profile["data"] as Dictionary<string, object> : null;

            foreach (var it in processors)
            {
                var pd = it as Dictionary<string, object>;
                if (pd == null) continue;

                var args = pd.ContainsKey("args") ? pd["args"] as ArrayList : null;
                if (args != null)
                {
                    for (int i = 0; i < args.Count; i++)
                    {
                        string raw = args[i] as string;
                        if (string.IsNullOrEmpty(raw)) continue;

                        string outputArg = null;
                        if (string.Equals(raw, "--output", StringComparison.OrdinalIgnoreCase))
                        {
                            if (i + 1 < args.Count) outputArg = args[i + 1] as string;
                        }
                        else if (raw.StartsWith("--output=", StringComparison.OrdinalIgnoreCase))
                        {
                            outputArg = raw.Substring("--output=".Length);
                        }

                        if (string.IsNullOrEmpty(outputArg)) continue;

                        string coord = ResolveProcessorOutputCoordinate(outputArg, data);
                        AddGeneratedLibrary(target, existingNames, coord);
                    }
                }

                // Forge 风格 install_profile 用 processors[].outputs 的 key（相对 libraries 的路径）
                // 标记生成文件；若是 maven 路径则推导坐标补进 libraries。
                var outputs = pd.ContainsKey("outputs") ? pd["outputs"] as Dictionary<string, object> : null;
                if (outputs != null)
                {
                    foreach (var kv in outputs)
                    {
                        AddGeneratedLibrary(target, existingNames,
                            CoordinateFromLibraryRelativePath(kv.Key));
                    }
                }
            }
        }

        private static string ResolveProcessorOutputCoordinate(string token,
            Dictionary<string, object> data)
        {
            if (string.IsNullOrEmpty(token)) return null;
            token = token.Trim().Trim('"');

            if (token.StartsWith("{") && token.EndsWith("}") && data != null)
            {
                string key = token.Substring(1, token.Length - 2);
                var val = data.ContainsKey(key) ? data[key] as Dictionary<string, object> : null;
                if (val == null) return null;

                string raw = val.ContainsKey("client") && val["client"] != null
                    ? val["client"].ToString() : null;
                if (string.IsNullOrEmpty(raw)) return null;

                raw = raw.Trim();
                if (raw.StartsWith("[") && raw.EndsWith("]"))
                    raw = raw.Substring(1, raw.Length - 2).Trim();
                return IsMavenCoordinate(raw) ? raw : null;
            }

            if (token.StartsWith("[") && token.EndsWith("]"))
                token = token.Substring(1, token.Length - 2).Trim();
            return IsMavenCoordinate(token) ? token : null;
        }

        private static bool IsMavenCoordinate(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            if (s.IndexOf('/') >= 0 || s.IndexOf('\\') >= 0) return false;
            var parts = s.Split(':');
            if (parts.Length < 3) return false;
            return !string.IsNullOrEmpty(parts[0]) && !string.IsNullOrEmpty(parts[1])
                && !string.IsNullOrEmpty(parts[2]);
        }

        private static string CoordinateFromLibraryRelativePath(string relativePath)
        {
            if (string.IsNullOrEmpty(relativePath)) return null;
            string[] p = relativePath.Replace('\\', '/').Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
            // group/artifact/version/file.jar：group 可能包含多个路径段，需找到 artifact-version 文件名匹配处
            if (p.Length < 4) return null;
            string file = p[p.Length - 1];
            if (!file.EndsWith(".jar", StringComparison.OrdinalIgnoreCase)) return null;
            string stem = file.Substring(0, file.Length - 4);

            for (int versionIdx = p.Length - 2; versionIdx >= 2; versionIdx--)
            {
                string artifact = p[versionIdx - 1];
                string version = p[versionIdx];
                string expected = artifact + "-" + version;
                if (!stem.StartsWith(expected, StringComparison.OrdinalIgnoreCase)) continue;
                string classifier = stem.Length > expected.Length + 1 ? stem.Substring(expected.Length + 1) : null;
                string group = string.Join(".", p, 0, versionIdx - 1);
                if (string.IsNullOrEmpty(group)) continue;
                return group + ":" + artifact + ":" + version
                    + (string.IsNullOrEmpty(classifier) ? "" : ":" + classifier);
            }
            return null;
        }

        private static void AddGeneratedLibrary(ArrayList target, HashSet<string> existingNames,
            string coordinate)
        {
            if (string.IsNullOrEmpty(coordinate) || existingNames.Contains(coordinate)) return;

            var entry = new Dictionary<string, object>
            {
                { "name", coordinate },
                { "jclGenerated", true },
            };
            target.Add(entry);
            existingNames.Add(coordinate);
            recordLog(LogLevel.Info, $"[NeoForge] 合并 processor 生成的运行库: {coordinate}");
        }

        private static List<object> MergeLibrariesForge(
            Dictionary<string, object> childRoot,
            Dictionary<string, object> parentRoot)
        {
            var result = new List<object>();
            var indexByName = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            Action<Dictionary<string, object>> addLibrary = d =>
            {
                if (!d.ContainsKey("name")) return;
                string name = d["name"].ToString();
                int index;
                if (!indexByName.TryGetValue(name, out index))
                {
                    indexByName[name] = result.Count;
                    result.Add(d);
                    return;
                }
                // 同一个 LWJGL 坐标有普通 artifact 与带 natives classifiers 两条时，
                // 必须保留带 classifiers 的条目，否则启动时无法解压 natives。
                var existing = result[index] as Dictionary<string, object>;
                if (existing != null && HasNativeClassifiers(d) && !HasNativeClassifiers(existing))
                    result[index] = d;
            };

            if (childRoot.ContainsKey("libraries"))
            {
                var libs = childRoot["libraries"] as ArrayList;
                if (libs != null)
                {
                    foreach (var lib in libs)
                    {
                        var d = lib as Dictionary<string, object>;
                        if (d != null) addLibrary(d);
                    }
                }
            }

            if (parentRoot.ContainsKey("libraries"))
            {
                var libs = parentRoot["libraries"] as ArrayList;
                if (libs != null)
                {
                    foreach (var lib in libs)
                    {
                        var d = lib as Dictionary<string, object>;
                        if (d != null) addLibrary(d);
                    }
                }
            }

            return result;
        }

        private static bool HasNativeClassifiers(Dictionary<string, object> lib)
        {
            if (lib == null || !lib.ContainsKey("downloads")) return false;
            var downloads = lib["downloads"] as Dictionary<string, object>;
            return downloads != null && downloads.ContainsKey("classifiers");
        }

        private static Dictionary<string, object> MergeArgumentsForge(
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
                var l = parentArgs["jvm"] as ArrayList;
                if (l != null) foreach (var item in l) jvmList.Add(item);
            }
            if (childArgs != null && childArgs.ContainsKey("jvm"))
            {
                var l = childArgs["jvm"] as ArrayList;
                if (l != null) foreach (var item in l) jvmList.Add(item);
            }
            if (jvmList.Count > 0) mergedArgs["jvm"] = jvmList;

            var gameList = new List<object>();
            if (parentArgs != null && parentArgs.ContainsKey("game"))
            {
                var l = parentArgs["game"] as ArrayList;
                if (l != null) foreach (var item in l) gameList.Add(item);
            }
            if (childArgs != null && childArgs.ContainsKey("game"))
            {
                var l = childArgs["game"] as ArrayList;
                if (l != null) foreach (var item in l) gameList.Add(item);
            }
            if (gameList.Count > 0) mergedArgs["game"] = gameList;

            return mergedArgs;
        }

        // ===================== libraries 收集 =====================
        private static void CollectLibraryTasks(
            Dictionary<string, object> root, string librariesDir,
            List<DownloadTask> tasks, string side)
        {
            var libraries = root.ContainsKey("libraries")
                ? root["libraries"] as ArrayList : null;
            if (libraries == null) return;

            foreach (var libObj in libraries)
            {
                var lib = libObj as Dictionary<string, object>;
                if (lib == null) continue;
                if (!IsLibraryAllowedForSide(lib, side)) continue;

                string name = lib.ContainsKey("name") ? lib["name"].ToString() : null;
                if (string.IsNullOrEmpty(name)) continue;
                // processor 运行时生成的 jar（jclGenerated）不是下载任务，由 processor 自己产出
                if (lib.ContainsKey("jclGenerated")) continue;

                string relPath = MavenNameToPath(name);
                if (string.IsNullOrEmpty(relPath)) continue;

                string url = null;
                if (lib.ContainsKey("downloads"))
                {
                    var downloads = lib["downloads"] as Dictionary<string, object>;
                    if (downloads != null && downloads.ContainsKey("artifact"))
                    {
                        var artifact = downloads["artifact"] as Dictionary<string, object>;
                        if (artifact != null && artifact.ContainsKey("url"))
                            url = artifact["url"].ToString();
                    }
                }
                if (string.IsNullOrEmpty(url) && lib.ContainsKey("url"))
                {
                    string baseUrl = lib["url"].ToString();
                    if (!string.IsNullOrEmpty(baseUrl))
                    {
                        if (!baseUrl.EndsWith("/")) baseUrl += "/";
                        url = baseUrl + relPath;
                    }
                }
                if (string.IsNullOrEmpty(url))
                {
                    string existingPath = Path.Combine(librariesDir, relPath);
                    if (File.Exists(existingPath) && new FileInfo(existingPath).Length > 0)
                        recordLog(LogLevel.Info, $"[NeoForge] 库已由安装器自带 maven 目录提供，无需下载: {name}");
                    else
                        recordLog(LogLevel.Warn, $"[NeoForge] 库无 url 字段且本地不存在: {name}（side={side}）");
                    continue;
                }

                tasks.Add(new DownloadTask
                {
                    Url = url,
                    Dest = Path.Combine(librariesDir, relPath),
                    Name = relPath,
                    Type = "libraries",
                    ShowProgress = false
                });
            }
        }

        private static bool IsLibraryAllowedForSide(Dictionary<string, object> lib, string side)
        {
            if (!lib.ContainsKey("rules")) return true;
            var rules = lib["rules"] as ArrayList;
            if (rules == null || rules.Count == 0) return true;

            bool allowed = false;
            foreach (var ruleObj in rules)
            {
                var rule = ruleObj as Dictionary<string, object>;
                if (rule == null) continue;
                string action = rule.ContainsKey("action") ? rule["action"].ToString() : "allow";

                if (rule.ContainsKey("sides"))
                {
                    var sides = rule["sides"] as ArrayList;
                    if (sides != null)
                    {
                        foreach (var s in sides)
                        {
                            if (s.ToString().Equals(side, StringComparison.OrdinalIgnoreCase))
                            {
                                allowed = (action == "allow");
                                break;
                            }
                        }
                    }
                }
                else { allowed = (action == "allow"); }
            }
            return allowed;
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

            if (version.Contains("@"))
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

        private static List<DownloadTask> DeduplicateTasks(List<DownloadTask> tasks)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var result = new List<DownloadTask>(tasks.Count);
            foreach (var t in tasks)
            {
                if (string.IsNullOrEmpty(t.Dest)) continue;
                string key;
                try { key = Path.GetFullPath(t.Dest); }
                catch (Exception __jclEx) {
                    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Install Minecraft/NeoForge.cs:1646");
 key = t.Dest; }
                if (seen.Add(key)) result.Add(t);
                else recordLog(LogLevel.Info, $"[NeoForge] 去重丢弃重复目标: {t.Dest} (URL: {t.Url})");
            }
            if (result.Count != tasks.Count)
                recordLog(LogLevel.Info, $"[NeoForge] 去重: {tasks.Count} -> {result.Count}");
            return result;
        }

        // ===================== ★ 运行 processors（失败必须 throw） =====================
        private static void RunProcessors(
    Dictionary<string, object> profile, string rootDir,
    string installerDir, string side, string installerPathArg,
    TaskGroup group = null, SubTaskItem stage = null,
    CancellationToken ct = default(CancellationToken), int preferredJavaMajor = 0,
    string vanillaClientJarPathOverride = null)
        {
            string binPatchFile = Path.Combine(installerDir, "data",
                side == "client" ? "client.lzma" : "server.lzma");
            recordLog(LogLevel.Info, $"[NeoForge] 预期 BINPATCH 文件: {binPatchFile} (存在={File.Exists(binPatchFile)})");

            var processors = profile["processors"] as ArrayList;
            if (processors == null) return;

            var dataMap = BuildDataMap(profile, rootDir, side);
            string librariesDir = Path.Combine(rootDir, "libraries");

            string installerPath = null;
            if (profile.ContainsKey("installer_path") && profile["installer_path"] != null)
                installerPath = profile["installer_path"].ToString();
            if (string.IsNullOrEmpty(installerPath) || !File.Exists(installerPath))
            {
                if (string.IsNullOrEmpty(installerPathArg) || !File.Exists(installerPathArg))
                    throw new Exception("[NeoForge] processors 需要 {INSTALLER}，但路径为空或不存在");
                installerPath = installerPathArg;
            }

            string mcVersion = GetMinecraftVersion(profile);
            string mcJar = side == "client"
                ? (!string.IsNullOrEmpty(vanillaClientJarPathOverride)
                    ? vanillaClientJarPathOverride
                    : Path.Combine(rootDir, "versions", mcVersion, mcVersion + ".jar"))
                : Path.Combine(rootDir, "server.jar");

            int total = processors.Count;
            int idx = 0;

            foreach (var procObj in processors)
            {
                ct.ThrowIfCancellationRequested();
                idx++;

                var proc = procObj as Dictionary<string, object>;
                if (proc == null)
                    throw new Exception($"[NeoForge] processor {idx} 结构错误（不是 JSON 对象）");

                // ---- 正常跳过 1：sides 不匹配 ----
                if (proc.ContainsKey("sides"))
                {
                    var sides = proc["sides"] as ArrayList;
                    if (sides != null && sides.Count > 0)
                    {
                        bool matched = false;
                        foreach (var s in sides)
                        {
                            if (s != null && s.ToString().Equals(side, StringComparison.OrdinalIgnoreCase))
                            { matched = true; break; }
                        }
                        if (!matched)
                        {
                            recordLog(LogLevel.Info, $"[NeoForge] 跳过 processor {idx}（不适用 {side}）");
                            if (stage != null) group?.UpdateStage(stage, (double)idx / total, $"skip {idx}/{total}");
                            continue;
                        }
                    }
                }

                // ---- 正常跳过 2：outputs 已存在 ----
                if (proc.ContainsKey("outputs"))
                {
                    var outputs = proc["outputs"] as Dictionary<string, object>;
                    if (outputs != null && outputs.Count > 0)
                    {
                        bool allExist = true;
                        foreach (var kv in outputs)
                        {
                            string outPath = kv.Key.Replace('/', Path.DirectorySeparatorChar);
                            string fullPath = Path.Combine(librariesDir, outPath);
                            if (!File.Exists(fullPath) || new FileInfo(fullPath).Length == 0)
                            { allExist = false; break; }
                        }
                        if (allExist)
                        {
                            recordLog(LogLevel.Info, $"[NeoForge] processor {idx} 输出已存在，跳过");
                            if (stage != null) group?.UpdateStage(stage, (double)idx / total, $"skip {idx}/{total}");
                            continue;
                        }
                    }
                }

                string jarCoord = (proc.ContainsKey("jar") && proc["jar"] != null)
                    ? proc["jar"].ToString() : null;
                if (string.IsNullOrEmpty(jarCoord))
                    throw new Exception($"[NeoForge] processor {idx} 缺少 jar 字段");

                string procJarRel = MavenNameToPath(jarCoord);
                if (string.IsNullOrEmpty(procJarRel))
                    throw new Exception($"[NeoForge] processor {idx} jar 坐标无法解析: {jarCoord}");

                string procJar = Path.Combine(librariesDir, procJarRel);
                if (!File.Exists(procJar))
                    throw new Exception($"[NeoForge] processor {idx} 的 jar 缺失: {procJar}");

                try { ValidateJarFile(procJar); }
                catch (Exception ex) { throw new Exception($"[NeoForge] processor {idx} 的 jar 损坏: {procJar}", ex); }

                string mainClass = (proc.ContainsKey("mainClass") && proc["mainClass"] != null)
                    ? proc["mainClass"].ToString() : null;
                if (string.IsNullOrEmpty(mainClass))
                    mainClass = GetMainClassFromJar(procJar);
                if (string.IsNullOrEmpty(mainClass))
                    throw new Exception($"[NeoForge] processor {idx} 无法确定 mainClass: {procJar}");

                var cpList = new List<string> { procJar };
                if (proc.ContainsKey("classpath"))
                {
                    var cps = proc["classpath"] as ArrayList;
                    if (cps != null)
                    {
                        foreach (var cp in cps)
                        {
                            if (cp == null) continue;
                            string cpRel = MavenNameToPath(cp.ToString());
                            if (string.IsNullOrEmpty(cpRel)) continue;
                            string cpPath = Path.Combine(librariesDir, cpRel);
                            if (File.Exists(cpPath) && !cpList.Contains(cpPath))
                                cpList.Add(cpPath);
                        }
                    }
                }

                var argList = new List<string>();
                if (proc.ContainsKey("args"))
                {
                    var args = proc["args"] as ArrayList;
                    if (args != null)
                    {
                        foreach (var a in args)
                        {
                            string raw = a?.ToString() ?? "";
                            string resolved = ResolveProcessorArg(raw, dataMap, rootDir,
                                librariesDir, mcJar, installerPath, side, installerDir);
                            argList.Add(resolved);
                        }
                    }
                }

                if (stage != null)
                    group?.UpdateStage(stage, (double)(idx - 1) / total, $"processor {idx}/{total}");

                RunJavaProcess(cpList, mainClass, argList, rootDir, preferredJavaMajor);
            }
        }

        private static Dictionary<string, string> BuildDataMap(
            Dictionary<string, object> profile, string rootDir, string side)
        {
            var map = new Dictionary<string, string>();
            if (!profile.ContainsKey("data")) return map;

            var data = profile["data"] as Dictionary<string, object>;
            if (data == null) return map;

            foreach (var kv in data)
            {
                var val = kv.Value as Dictionary<string, object>;
                if (val == null) continue;

                string sideVal = null;
                if (val.ContainsKey(side) && val[side] != null)
                    sideVal = val[side].ToString();
                else if (val.ContainsKey("client") && val["client"] != null)
                    sideVal = val["client"].ToString();

                if (!string.IsNullOrEmpty(sideVal))
                    map[kv.Key] = sideVal;
            }
            return map;
        }

        private static string ResolveProcessorArg(
            string arg, Dictionary<string, string> dataMap,
            string rootDir, string librariesDir, string mcJar,
            string installerPath, string side, string installerDir)
        {
            if (string.IsNullOrEmpty(arg)) return arg;
            string result = arg;

            result = Regex.Replace(result, @"\[([^\]]+)\]", m =>
            {
                string coord = m.Groups[1].Value;
                string rel = MavenNameToPath(coord);
                if (string.IsNullOrEmpty(rel)) return m.Value;
                return Path.Combine(librariesDir, rel);
            });

            result = Regex.Replace(result, @"\{([^\}]+)\}", m =>
            {
                string key = m.Groups[1].Value;

                switch (key)
                {
                    case "SIDE": return side;
                    case "MINECRAFT_JAR": return mcJar;
                    case "ROOT": return rootDir;
                    case "LIBRARY_DIR": return librariesDir;
                    case "INSTALLER":
                        if (string.IsNullOrEmpty(installerPath))
                            throw new Exception("processors 需要 {INSTALLER}，但 installerPath 为空。");
                        return installerPath;
                }

                if (dataMap.ContainsKey(key))
                {
                    string v = dataMap[key];
                    if (v.StartsWith("[") && v.EndsWith("]"))
                    {
                        string rel = MavenNameToPath(v.Trim('[', ']'));
                        if (!string.IsNullOrEmpty(rel))
                            return Path.Combine(librariesDir, rel);
                    }
                    if (v.StartsWith("/") || v.StartsWith("\\"))
                    {
                        string rel = v.TrimStart('/', '\\')
                                      .Replace('/', Path.DirectorySeparatorChar);
                        return Path.Combine(installerDir, rel);
                    }
                    return v;
                }
                return m.Value;
            });

            return result;
        }

        private static string GetMainClassFromJar(string jarPath)
        {
            try
            {
                using (var fs = File.OpenRead(jarPath))
                using (var archive = new ZipArchive(fs, ZipArchiveMode.Read))
                {
                    var entry = archive.GetEntry("META-INF/MANIFEST.MF");
                    if (entry == null) return null;

                    using (var stream = entry.Open())
                    using (var reader = new StreamReader(stream))
                    {
                        string content = reader.ReadToEnd();
                        var m = Regex.Match(content, @"Main-Class:\s*(\S+)");
                        return m.Success ? m.Groups[1].Value : null;
                    }
                }
            }
            catch (Exception ex)
            {
                LogEx($"[NeoForge] 读取 jar MANIFEST 失败: {jarPath}", ex, LogLevel.Warn);
            }
            return null;
        }

        // ===================== 运行 Java Processor =====================
        private static void RunJavaProcess(
            List<string> classpath, string mainClass,
            List<string> args, string workingDir, int preferredJavaMajor = 0)
        {
            string javaPath = FindJavaForServer(preferredJavaMajor);
            if (string.IsNullOrEmpty(javaPath))
                throw new Exception("未找到 Java 运行时");

            for (int i = 0; i < args.Count; i++)
            {
                if (args[i] == null || args[i].Length == 0)
                    throw new Exception(
                        $"Processor 参数 [{i}] 为空字符串，会导致 --from/--to 解析错位。");
            }

            var absClasspath = new List<string>(classpath.Count);
            foreach (var p in classpath)
            {
                try { absClasspath.Add(Path.GetFullPath(p)); }
                catch (Exception ex)
                {
                    LogEx($"[NeoForge] 解析 classpath 绝对路径失败，使用原值: {p}", ex, LogLevel.Warn);
                    absClasspath.Add(p);
                }
            }
            try { workingDir = Path.GetFullPath(workingDir); }
            catch (Exception ex) { LogEx($"[NeoForge] 解析 WorkingDir 绝对路径失败: {workingDir}", ex, LogLevel.Warn); }

            string cp = string.Join(";", absClasspath.ToArray());
            string fullArgs =
                "-Dfile.encoding=UTF-8 -Dsun.stdout.encoding=UTF-8 -Dsun.stderr.encoding=UTF-8 " +
                $"-cp \"{cp}\" {mainClass} " +
                string.Join(" ", args.ConvertAll(a =>
                    a.Contains(" ") ? "\"" + a + "\"" : a).ToArray());

            recordLog(LogLevel.Info, $"[NeoForge-Processor] Java: {javaPath}");
            recordLog(LogLevel.Info, $"[NeoForge-Processor] WorkingDir: {workingDir}");
            recordLog(LogLevel.Info, $"[NeoForge-Processor] MainClass: {mainClass}");
            recordLog(LogLevel.Info, $"[NeoForge-Processor] Classpath ({absClasspath.Count} 条):");
            foreach (var p in absClasspath)
            {
                bool exists = false;
                try { exists = File.Exists(p); }
                catch (Exception ex) { LogEx($"[NeoForge] 检查 classpath 文件失败: {p}", ex, LogLevel.Warn); }
                recordLog(LogLevel.Info, $"[NeoForge-Processor]   {(exists ? "√" : "×")} {p}");
            }
            recordLog(LogLevel.Info, $"[NeoForge-Processor] 完整命令行: {fullArgs}");

            var psi = new ProcessStartInfo
            {
                FileName = javaPath,
                Arguments = fullArgs,
                WorkingDirectory = workingDir,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };

            using (var process = new Process { StartInfo = psi })
            {
                process.OutputDataReceived += (s, e) =>
                {
                    if (!string.IsNullOrEmpty(e.Data))
                        recordLog(LogLevel.Info, "[NeoForge-Processor] " + e.Data);
                };
                process.ErrorDataReceived += (s, e) =>
                {
                    if (!string.IsNullOrEmpty(e.Data))
                        recordLog(LogLevel.Info, "[NeoForge-Processor ERR] " + e.Data);
                };

                try
                {
                    process.Start();
                }
                catch (Exception ex)
                {
                    throw new Exception($"[NeoForge] 启动 processor java 进程失败: {javaPath}", ex);
                }

                process.BeginOutputReadLine();
                process.BeginErrorReadLine();

                bool exited = process.WaitForExit(PROCESSOR_TIMEOUT_MS);
                if (!exited)
                {
                    try { process.Kill(); }
                    catch (Exception ex) { LogEx($"[NeoForge] Kill 超时 processor 进程失败", ex, LogLevel.Warn); }
                    process.WaitForExit(5000);
                    throw new Exception($"Processor 超时（>{PROCESSOR_TIMEOUT_MS / 60000} 分钟）: {mainClass}");
                }

                process.WaitForExit();

                if (process.ExitCode != 0)
                    throw new Exception(
                        $"Processor 失败（退出码 {process.ExitCode}）: {mainClass}\n" +
                        "请查看上方 [NeoForge-Processor] / [NeoForge-Processor ERR] 日志定位具体原因。");
            }
        }

        private static string GetMinecraftVersion(Dictionary<string, object> profile)
        {
            if (profile.ContainsKey("minecraft") && profile["minecraft"] != null)
            {
                string v = profile["minecraft"].ToString();
                if (!string.IsNullOrEmpty(v)) return v;
            }
            if (profile.ContainsKey("install"))
            {
                var install = profile["install"] as Dictionary<string, object>;
                if (install != null && install.ContainsKey("minecraft") && install["minecraft"] != null)
                    return install["minecraft"].ToString();
            }
            if (profile.ContainsKey("version") && profile["version"] != null)
                return profile["version"].ToString();
            return "";
        }

        // ===================== 并行下载（多轮重试） =====================
        private static void ParallelDownload(List<DownloadTask> tasks, int maxConcurrency,
    TaskGroup group = null, SubTaskItem stage = null, CancellationToken ct = default(CancellationToken))
        {
            if (tasks.Count == 0)
            {
                group?.CompleteStage(stage);
                return;
            }

            if (stage != null) stage.State = TaskState.Running;
            var pending = new List<DownloadTask>(tasks);
            int originalTotal = tasks.Count;

            for (int round = 1; round <= LIBRARY_ROUNDS; round++)
            {
                if (pending.Count == 0) break;
                ct.ThrowIfCancellationRequested();

                if (round > 1)
                {
                    recordLog(LogLevel.Info, $"[NeoForge] 第 {round}/{LIBRARY_ROUNDS} 轮：{pending.Count} 个失败库，重试...");
                    if (ct.WaitHandle.WaitOne((round - 1) * 3000))
                        ct.ThrowIfCancellationRequested();
                }

                int failed = 0, skipped = 0;
                int completed = 0;
                int total = pending.Count;
                int nextIndex = 0;
                object queueLock = new object();
                object statLock = new object();
                var roundFailures = new List<DownloadTask>();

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
                                if (nextIndex >= pending.Count) return;
                            task = pending[nextIndex++];
                            if (pending.Count - nextIndex <= 5) SmartDownloader.SetTailMode(true);
                            }

                            try
                            {
                                bool wasSkipped = DownloadFile(task.Url, task.Dest, task.ShowProgress, ct);
                                int n;
                                lock (statLock)
                                {
                                    if (wasSkipped) skipped++;
                                    n = ++completed;
                                }

                                if (stage != null)
                                {
                                    // ★ 每次完成一个文件就更新，并在状态里显示"当前多少文件在跑"
                                    int current = originalTotal - pending.Count + n;
                                    int running = total - n;  // 本轮剩余（未完成）
                                    group?.UpdateStage(stage, (double)current / originalTotal,
                                        $"{current}/{originalTotal}  (running: {running})");
                                }
                            }
                            catch (OperationCanceledException __jclEx) {
                                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Install Minecraft/NeoForge.cs:2105");
 return; }
                            catch (Exception ex)
                            {
                                task.LastError = ex.Message;
                                lock (statLock)
                                {
                                    failed++;
                                    completed++;
                                    roundFailures.Add(task);
                                }
                                LogEx($"[NeoForge] 第 {round} 轮下载失败: {task.Name}", ex);
                            }
                        }
                    });
                    worker.IsBackground = true;
                    worker.Name = "NeoForgeDownloader-" + i;
                    worker.Start();
                    threads.Add(worker);
                }

                foreach (var t in threads) t.Join();
                pending = roundFailures;
            }

            ct.ThrowIfCancellationRequested();

            if (pending.Count > 0)
            {
                var sb = new StringBuilder();
                sb.AppendLine($"[NeoForge] 有 {pending.Count}/{originalTotal} 个库下载失败：");
                int n = Math.Min(pending.Count, 30);
                for (int i = 0; i < n; i++)
                {
                    sb.AppendLine($"  - {pending[i].Name}");
                    sb.AppendLine($"    URL: {pending[i].Url}");
                    if (!string.IsNullOrEmpty(pending[i].LastError))
                        sb.AppendLine($"    Err: {pending[i].LastError}");
                }
                if (pending.Count > 30)
                    sb.AppendLine($"  ... 还有 {pending.Count - 30} 个未显示");

                group?.FailStage(stage, $"{pending.Count} failed");
                throw new Exception(sb.ToString());
            }

            recordLog(LogLevel.Info,
                $"[NeoForge] 依赖库并行下载完成: 共 {originalTotal} 个，失败 0 个");
            group?.CompleteStage(stage);
        }

        private static void PrintProgressLine(int skipped, int failed, int completed, int total)
        {
            double pct = total == 0 ? 100 : (completed * 100.0 / total);
            Console.Write($"\r[NeoForge] 跳过 {skipped} | 失败 {failed} | " +
                          $"总进度 {pct:F1}% ({completed}/{total})  ");
            try { Console.Out.Flush(); }
            catch (Exception ex)
            {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(ex, "Java/Install Minecraft/NeoForge.cs:2159");

                System.Diagnostics.Debug.WriteLine("[NeoForge] Console.Flush 失败: " + ex.Message);
            }
        }

        // ===================== 底层下载 =====================
        private static bool DownloadFile(string url, string dest, bool showProgress,
                                 CancellationToken ct = default(CancellationToken))
        {
            if (File.Exists(dest) && new FileInfo(dest).Length > 0)
            {
                bool isJar = dest.EndsWith(".jar", StringComparison.OrdinalIgnoreCase) ||
                             dest.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);
                if (isJar)
                {
                    try { ValidateJarFile(dest); return true; }
                    catch (Exception __jclEx) {
                        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Install Minecraft/NeoForge.cs:2176");
 try { File.Delete(dest); } catch (Exception __jclInnerEx) {
    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclInnerEx, "Java/Install Minecraft/NeoForge.cs:2176");
 } }
                }
                else return true;
            }

            string dir = Path.GetDirectoryName(dest);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            string tmpPath = DownloadTempPath.Create(dest);
            string[] urls = BuildUrlCandidates(url);
            var urlErrors = new Dictionary<string, DownloadErrorKind>(StringComparer.OrdinalIgnoreCase);
            bool isJarFile = dest.EndsWith(".jar", StringComparison.OrdinalIgnoreCase) ||
                             dest.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);

            for (int retry = 0; retry < RETRY_COUNT; retry++)
            {
                ct.ThrowIfCancellationRequested();
                bool anyRetryable = false;
                int startOffset = retry % urls.Length;

                for (int k = 0; k < urls.Length; k++)
                {
                    int idx = (startOffset + k) % urls.Length;
                    string u = urls[idx];

                    DownloadErrorKind prevKind;
                    if (urlErrors.TryGetValue(u, out prevKind) && !IsRetryable(prevKind))
                        continue;

                    int timeoutMs = GetTimeoutForUrl(u);
                    var sem = GetHostSemaphore(u);
                    sem.Wait(ct);
                    try
                    {
                        // 加载器库优先走 SmartDownloader（分段并行 + 重试），失败再回退旧单流
                        if (!SmartDownloader.DownloadSync(u, tmpPath, null, ct, tempNamePrefix: "neoforge"))
                            SingleDownloadWithProgress(u, tmpPath, showProgress, timeoutMs, ct);

                        if (isJarFile)
                        {
                            try { ValidateJarFile(tmpPath); }
                            catch (Exception ex)
                            {
                                try { File.Delete(tmpPath); } catch (Exception __jclEx) {
    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Install Minecraft/NeoForge.cs:2220");
 }
                                throw new DownloadException(DownloadErrorKind.ContentType, "文件校验失败", ex);
                            }
                        }

                        MoveOrReplace(tmpPath, dest);
                        recordLog(LogLevel.Info,
                            $"[NeoForge] 下载完成: {dest}（{new FileInfo(dest).Length} 字节，来源 {u}）");
                        return false;
                    }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception ex)
                    {
                        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(ex, "Java/Install Minecraft/NeoForge.cs:2229");

                        var dex = ClassifyException(ex);
                        urlErrors[u] = dex.Kind;
                        if (!IsRetryable(dex.Kind)) continue;
                        anyRetryable = true;
                    }
                    finally { sem.Release(); }
                }

                if (!anyRetryable) break;
                if (ct.WaitHandle.WaitOne(600 + retry * 300))
                    ct.ThrowIfCancellationRequested();
            }

            var sb = new StringBuilder();
            sb.Append("下载 ").Append(Path.GetFileName(dest)).Append(" 失败");
            throw new DownloadException(DownloadErrorKind.Unknown, sb.ToString());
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
                    LogEx($"[NeoForge] File.Replace 平台不支持，回退 Delete+Move: {dst}", ex, LogLevel.Warn);
                }
                catch (IOException ex)
                {
                    LogEx($"[NeoForge] File.Replace 失败（可能被占用），回退 Delete+Move: {dst}", ex, LogLevel.Warn);
                }

                for (int attempt = 0; attempt < 3; attempt++)
                {
                    try { File.Delete(dst); break; }
                    catch (IOException ex)
                    {
                        if (attempt == 2)
                            throw new Exception($"[NeoForge] 删除目标文件失败（可能被占用）: {dst}", ex);
                        LogEx($"[NeoForge] 删除目标文件失败，重试 {attempt + 1}: {dst}", ex, LogLevel.Warn);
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
                        throw new Exception($"[NeoForge] 移动临时文件失败（可能被占用）: {src} -> {dst}", ex);
                    LogEx($"[NeoForge] File.Move 失败，重试 {attempt + 1}: {dst}", ex, LogLevel.Warn);
                    Thread.Sleep(200 * (attempt + 1));
                }
            }
        }

        private static string[] BuildUrlCandidates(string url)
        {
            if (string.IsNullOrEmpty(url)) return new string[0];

            // NeoForge Maven 的库：按「版本列表数据源」设置决定官方/镜像顺序
            if (url.StartsWith(NEOFORGE_MAVEN, StringComparison.OrdinalIgnoreCase))
            {
                string rest = url.Substring(NEOFORGE_MAVEN.Length);
                return VersionSourceHelper.Build(
                    new[]
                    {
                        url,
                        "https://neoforged.forgecdn.net/releases/" + rest,
                    },
                    new[]
                    {
                        BMCL_BASE + "/maven/" + rest,
                    }, VersionSourceHelper.CategoryLoaderLibrary);
            }
            if (url.StartsWith(BMCL_BASE + "/maven/", StringComparison.OrdinalIgnoreCase))
            {
                string rest = url.Substring((BMCL_BASE + "/maven/").Length);
                return VersionSourceHelper.Build(
                    new[]
                    {
                        NEOFORGE_MAVEN + rest,
                        "https://neoforged.forgecdn.net/releases/" + rest,
                    },
                    new[] { url }, VersionSourceHelper.CategoryLoaderLibrary);
            }

            return new[] { url };
        }

        // ===================== 单流下载 + 断点续传 + 卡顿检测 =====================
        private static void SingleDownloadWithProgress(string url, string dest,
                                                bool showProgress, int timeoutMs,
                                                CancellationToken ct = default(CancellationToken))
        {
            ct.ThrowIfCancellationRequested();
            DownloadGate.Global.Wait(ct);
            try
            {
                long existingLength = 0;
                if (File.Exists(dest))
                {
                    try { existingLength = new FileInfo(dest).Length; }
                    catch (Exception __jclEx) {
                        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Install Minecraft/NeoForge.cs:2333");
 }
                }

                if (existingLength > 0)
                {
                    if (TryResumeDownload(url, dest, existingLength, showProgress, timeoutMs, ct))
                        return;
                    try { File.Delete(dest); } catch (Exception __jclEx) {
    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Install Minecraft/NeoForge.cs:2340");
 }
                    existingLength = 0;
                }

                ProgressTracker tracker = null;
                HttpWebResponse resp = null;
                try
                {
                    resp = SendRequestIPv4First(url, timeoutMs, READ_WRITE_TIMEOUT_MS);
                    using (var netStream = resp.GetResponseStream())
                    using (var fs = new FileStream(dest, FileMode.Create, FileAccess.Write, FileShare.None, BUFFER_SIZE))
                    {
                        long total = resp.ContentLength;
                        long received = 0;
                        byte[] buffer = new byte[BUFFER_SIZE];
                        int read;

                        bool displayProgress = showProgress && total > 1024 * 1024;
                        if (displayProgress)
                        {
                            tracker = new ProgressTracker("下载中", Path.GetFileName(dest), total);
                            tracker.Start();
                        }

                        // ═══════════════════════════════════════════════════
                        // ★ Watchdog：10 秒没有新数据就 Close 掉连接
                        //   HttpWebResponse.Close() 会释放底层 socket，
                        //   让主线程阻塞的 netStream.Read() 立即抛异常
                        // ═══════════════════════════════════════════════════
                        var lastActivityTicks = DateTime.UtcNow.Ticks;
                        var watchdogStop = new CancellationTokenSource();
                        var watchdog = new Thread(() =>
                        {
                            while (!watchdogStop.Token.IsCancellationRequested)
                            {
                                try { Thread.Sleep(500); } catch (Exception __jclEx) {
    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Install Minecraft/NeoForge.cs:2375");
 break; }
                                if (watchdogStop.Token.IsCancellationRequested) break;

                                long elapsedMs = (DateTime.UtcNow.Ticks - Interlocked.Read(ref lastActivityTicks))
                                                 / TimeSpan.TicksPerMillisecond;
                                if (elapsedMs >= 10000)
                                {
                                    recordLog(LogLevel.Warn,
                                        $"[NeoForge] Watchdog: {Path.GetFileName(dest)} 已 {elapsedMs / 1000}s 无数据，强制中止");
                                    try { resp.Close(); } catch (Exception __jclEx) {
    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Install Minecraft/NeoForge.cs:2384");
 }
                                    break;
                                }
                            }
                        });
                        watchdog.IsBackground = true;
                        watchdog.Name = "Watchdog-" + Path.GetFileName(dest);
                        watchdog.Start();

                        try
                        {
                            while ((read = netStream.Read(buffer, 0, buffer.Length)) > 0)
                            {
                                ct.ThrowIfCancellationRequested();
                                fs.Write(buffer, 0, read);
                                received += read;

                                // ★ 每读到数据就重置计时器
                                Interlocked.Exchange(ref lastActivityTicks, DateTime.UtcNow.Ticks);

                                if (displayProgress && tracker != null)
                                    tracker.Update(received);
                            }

                            if (total > 0 && received != total)
                                throw new DownloadException(DownloadErrorKind.ConnectionReset,
                                    $"下载不完整: {received}/{total}");
                        }
                        finally
                        {
                            try { watchdogStop.Cancel(); } catch (Exception __jclEx) {
    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Install Minecraft/NeoForge.cs:2414");
 }
                            try { watchdog.Join(1500); } catch (Exception __jclEx) {
    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Install Minecraft/NeoForge.cs:2415");
 }
                        }
                    }
                }
                finally
                {
                    if (tracker != null) tracker.Stop();
                    if (resp != null) { try { resp.Close(); } catch (Exception __jclEx) {
    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Install Minecraft/NeoForge.cs:2422");
 } }
                }
            }
            finally
            {
                DownloadGate.Global.Release();
            }
        }

        private static bool TryResumeDownload(string url, string tmpPath, long existingLength,
                                       bool showProgress, int timeoutMs,
                                       CancellationToken ct = default(CancellationToken))
        {
            ProgressTracker tracker = null;

            try
            {
                ct.ThrowIfCancellationRequested();

                var req = (HttpWebRequest)WebRequest.Create(url);
                req.UserAgent = UA_STRING;
                req.AddRange(existingLength);
                req.AllowAutoRedirect = true;
                req.KeepAlive = false;
                req.Timeout = timeoutMs;
                req.ReadWriteTimeout = READ_WRITE_TIMEOUT_MS;

                using (var resp = (HttpWebResponse)req.GetResponse())
                {
                    if (resp.StatusCode != HttpStatusCode.PartialContent)
                        return false;

                    long totalBytes = ParseContentRangeTotal(resp.Headers["Content-Range"]);
                    if (totalBytes <= 0) return false;
                    if (existingLength >= totalBytes) return true;

                    bool displayProgress = showProgress && totalBytes > 1024 * 1024;
                    if (displayProgress)
                    {
                        tracker = new ProgressTracker("续传中",
                            Path.GetFileName(tmpPath), totalBytes);
                        tracker.Start();
                        tracker.Update(existingLength);
                    }

                    using (var netStream = resp.GetResponseStream())
                    using (var fs = new FileStream(tmpPath, FileMode.Append, FileAccess.Write,
                                                   FileShare.None, BUFFER_SIZE))
                    {
                        long received = existingLength;
                        byte[] buffer = new byte[BUFFER_SIZE];
                        int read;

                        while ((read = netStream.Read(buffer, 0, buffer.Length)) > 0)
                        {
                            ct.ThrowIfCancellationRequested(); // ★ 加入取消检查
                            fs.Write(buffer, 0, read);
                            received += read;

                            if (displayProgress && tracker != null)
                                tracker.Update(received);
                        }

                        if (received != totalBytes)
                            throw new DownloadException(DownloadErrorKind.ConnectionReset,
                                $"续传不完整: {received}/{totalBytes}");
                    }
                    return true;
                }
            }
            catch (OperationCanceledException)
            {
                throw; // 取消异常直接向上抛，不吞掉
            }
            catch (WebException wex)
            {
                var httpResp = wex.Response as HttpWebResponse;
                if (httpResp != null && (int)httpResp.StatusCode == 416)
                {
                    try { httpResp.Close(); }
                    catch (Exception closeEx) { LogEx($"[NeoForge] 关闭 416 响应失败: {tmpPath}", closeEx, LogLevel.Warn); }
                    LogEx($"[NeoForge] 断点续传 416（.tmp 可能已完整或过期），将从头下载: {tmpPath}", wex, LogLevel.Warn);
                    return false;
                }
                LogEx($"[NeoForge] 断点续传失败，将从头下载: {tmpPath}", wex, LogLevel.Warn);
                return false;
            }
            catch (Exception ex)
            {
                LogEx($"[NeoForge] 断点续传异常，将从头下载: {tmpPath}", ex, LogLevel.Warn);
                return false;
            }
            finally
            {
                if (tracker != null) tracker.Stop();
            }
        }

        private static string DownloadString(string url)
        {
            Exception lastEx = null;
            for (int retry = 0; retry < RETRY_COUNT; retry++)
            {
                try
                {
                    using (var resp = SendRequestIPv4First(url, GetTimeoutForUrl(url), READ_WRITE_TIMEOUT_MS))
                    using (var stream = resp.GetResponseStream())
                    using (var reader = new StreamReader(stream, Encoding.UTF8))
                    {
                        return reader.ReadToEnd();
                    }
                }
                catch (Exception ex)
                {
                    lastEx = ex;
                    LogEx($"[NeoForge] 请求失败({url})（第 {retry + 1}/{RETRY_COUNT} 次）", ex, LogLevel.Warn);
                    if (retry < RETRY_COUNT - 1) Thread.Sleep(500 * (retry + 1));
                }
            }
            throw new Exception($"下载 {url} 失败: {lastEx?.Message}", lastEx);
        }

        private static HttpWebResponse SendRequestIPv4First(string url, int timeoutMs, int readWriteTimeoutMs)
        {
            Uri uri = new Uri(url);

            if (IPAddress.TryParse(uri.Host, out _))
                return SendRaw(url, null, timeoutMs, readWriteTimeoutMs);

            var ipv4List = new List<IPAddress>();
            try
            {
                foreach (var a in Dns.GetHostAddresses(uri.Host))
                {
                    if (a.AddressFamily == AddressFamily.InterNetwork)
                        ipv4List.Add(a);
                }
            }
            catch (Exception ex)
            {
                LogEx($"[NeoForge] DNS 解析失败: {uri.Host}", ex, LogLevel.Warn);
            }

            if (ipv4List.Count == 0)
            {
                recordLog(LogLevel.Warn, $"[NeoForge] 未解析到 IPv4，退回原 URL: {url}");
                return SendRaw(url, null, timeoutMs, readWriteTimeoutMs);
            }

            Exception lastEx = null;
            foreach (var ip in ipv4List)
            {
                try
                {
                    string ipUrl = $"{uri.Scheme}://{ip}{uri.PathAndQuery}";
                    return SendRaw(ipUrl, uri.Host, timeoutMs, readWriteTimeoutMs);
                }
                catch (DownloadException dex)
                {
                    if (!IsRetryable(dex.Kind)) throw;
                    lastEx = dex;
                }
                catch (Exception ex) {
                    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(ex, "Java/Install Minecraft/NeoForge.cs:2584");
 lastEx = ex; }
            }

            throw new Exception($"IPv4 都失败（{ipv4List.Count} 个）: {lastEx?.Message}", lastEx);
        }

        private static HttpWebResponse SendRaw(string url, string hostHeader,
                                               int timeoutMs, int readWriteTimeoutMs)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = UA_STRING;
            req.AllowAutoRedirect = true;
            req.KeepAlive = true;
            req.Timeout = timeoutMs;
            req.ReadWriteTimeout = readWriteTimeoutMs;
            req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;

            if (!string.IsNullOrEmpty(hostHeader)) req.Host = hostHeader;

            try
            {
                var resp = (HttpWebResponse)req.GetResponse();

                string path = req.RequestUri.AbsolutePath;
                bool expectBinary =
                    path.EndsWith(".jar", StringComparison.OrdinalIgnoreCase) ||
                    path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ||
                    path.EndsWith(".lzma", StringComparison.OrdinalIgnoreCase) ||
                    path.EndsWith(".gz", StringComparison.OrdinalIgnoreCase) ||
                    path.EndsWith(".bin", StringComparison.OrdinalIgnoreCase);

                // ★ 只拒 text/html，不再拒 application/json
                if (expectBinary)
                {
                    string contentType = resp.ContentType ?? "";
                    if (contentType.IndexOf("text/html", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        resp.Close();
                        throw new DownloadException(DownloadErrorKind.ContentType,
                            "服务器返回 HTML（可能是错误页）: " + url);
                    }
                }
                return resp;
            }
            catch (WebException wex) { throw ClassifyException(wex); }
        }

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

        // ===================== 查找 Java =====================
        private static int GetProcessorJavaMajor(Dictionary<string, object> versionJson)
        {
            try
            {
                if (versionJson != null && versionJson.ContainsKey("javaVersion"))
                {
                    var jv = versionJson["javaVersion"] as Dictionary<string, object>;
                    if (jv != null && jv.ContainsKey("majorVersion"))
                    {
                        int major;
                        if (int.TryParse(Convert.ToString(jv["majorVersion"]), out major) && major > 0)
                            return major;
                    }
                }
            }
            catch (Exception ex) { LogEx("[NeoForge] 读取 processor Java 版本失败", ex, LogLevel.Warn); }
            return 0;
        }

        private static string FindJavaForServer(int preferredMajor = 0)
        {
            // 优先寻找启动器自己下载/管理的 Java（全新系统上通常只有这里存在 Java）。
            try
            {
                string builtInRoot = App.javaPath;
                if (Directory.Exists(builtInRoot))
                {
                    if (preferredMajor > 0)
                    {
                        string exact = Path.Combine(builtInRoot, preferredMajor.ToString(), "bin", "java.exe");
                        if (File.Exists(exact))
                        {
                            recordLog(LogLevel.Info, $"[NeoForge] processor 使用内置 Java {preferredMajor}: {exact}");
                            return exact;
                        }
                        foreach (string sub in Directory.GetDirectories(builtInRoot))
                        {
                            string exe = Path.Combine(sub, "bin", "java.exe");
                            if (!File.Exists(exe)) continue;
                            string name = Path.GetFileName(sub);
                            if (name == preferredMajor.ToString() ||
                                name.StartsWith(preferredMajor + ".", StringComparison.OrdinalIgnoreCase) ||
                                name.StartsWith("jdk-", StringComparison.OrdinalIgnoreCase) && name.Substring(4).StartsWith(preferredMajor.ToString(), StringComparison.OrdinalIgnoreCase) ||
                                name.StartsWith("jdk", StringComparison.OrdinalIgnoreCase) && name.Substring(3).StartsWith(preferredMajor.ToString(), StringComparison.OrdinalIgnoreCase) ||
                                name.StartsWith("java-" + preferredMajor, StringComparison.OrdinalIgnoreCase))
                            {
                                recordLog(LogLevel.Info, $"[NeoForge] processor 使用内置 Java {preferredMajor}: {exe}");
                                return exe;
                            }
                        }
                    }
                    if (preferredMajor <= 0)
                    foreach (string sub in Directory.GetDirectories(builtInRoot))
                    {
                        string exe = Path.Combine(sub, "bin", "java.exe");
                        if (File.Exists(exe))
                        {
                            recordLog(LogLevel.Info, $"[NeoForge] processor 使用内置 Java: {exe}");
                            return exe;
                        }
                    }
                }
            }
            catch (Exception ex) { LogEx("[NeoForge] 查找启动器内置 Java 失败", ex, LogLevel.Warn); }

            string javaHome = Environment.GetEnvironmentVariable("JAVA_HOME");
            if (!string.IsNullOrEmpty(javaHome))
            {
                javaHome = javaHome.Trim().Trim('"');
                string exe = Path.Combine(javaHome, "bin", "java.exe");
                if (File.Exists(exe)) return exe;
            }

            string pathEnv = Environment.GetEnvironmentVariable("PATH");
            if (!string.IsNullOrEmpty(pathEnv))
            {
                foreach (string dir in pathEnv.Split(';'))
                {
                    if (string.IsNullOrEmpty(dir)) continue;
                    string d = dir.Trim().Trim('"');
                    if (string.IsNullOrEmpty(d)) continue;
                    string exe = Path.Combine(d, "java.exe");
                    if (File.Exists(exe)) return exe;
                }
            }

            string[] roots =
            {
                @"C:\Program Files\Java",
                @"C:\Program Files\Eclipse Adoptium",
                @"C:\Program Files\Microsoft\jdk",
                @"C:\Program Files\Amazon Corretto",
                @"C:\Program Files\Zulu",
                @"C:\Program Files\BellSoft",
                @"D:\Program\Java JDK",
                @"D:\Program\Java",
                @"D:\Java",
                @"E:\Program\Java JDK",
                @"E:\Program\Java",
                @"E:\Java",
            };
            foreach (string root in roots)
            {
                if (!Directory.Exists(root)) continue;
                try
                {
                    foreach (string sub in Directory.GetDirectories(root))
                    {
                        string exe = Path.Combine(sub, "bin", "java.exe");
                        if (File.Exists(exe)) return exe;
                    }
                }
                catch (Exception ex)
                {
                    LogEx($"[NeoForge] 枚举 Java 目录失败: {root}", ex, LogLevel.Warn);
                }
            }
            return "java";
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
                LogEx("[NeoForge] JSON 解析失败", ex);
                return null;
            }
        }

        private static string FormatSize(long bytes)
        {
            if (bytes < 1024) return bytes + " B";
            if (bytes < 1024 * 1024) return (bytes / 1024.0).ToString("F1") + " KB";
            if (bytes < 1024L * 1024 * 1024) return (bytes / 1024.0 / 1024).ToString("F1") + " MB";
            return (bytes / 1024.0 / 1024 / 1024).ToString("F2") + " GB";
        }

        // ===================== 内部类 =====================
        private class DownloadTask
        {
            public string Url { get; set; }
            public string Dest { get; set; }
            public string Name { get; set; }
            public string Type { get; set; }
            public bool ShowProgress { get; set; }
            public string LastError { get; set; }
        }
    }
}
