using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using Microsoft.Win32;
using static Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    // ============================================================
    //   启动阶段 / 进度
    // ============================================================
    public enum LaunchPhase
    {
        Preparing,
        CheckingFiles,
        StartingProcess,
        WaitingWindow,
        Running,
        Stopped,
        Failed,
        LogOutput
    }

    public class LaunchProgress
    {
        public LaunchPhase Phase;
        public string Message;
        public int? ExitCode;
    }

    public class LaunchContext
    {
        public string MinecraftDir { get; set; }
        public string VersionName { get; set; }
        public bool IsServer { get; set; }
        public bool IsVersionIsolated { get; set; }
        public bool IsModernNativeLayout { get; set; }

        public string JavaPath { get; set; }
        public string JavaBaseDir { get; set; }

        public string Username { get; set; }
        public string Uuid { get; set; }
        public string AccessToken { get; set; }
        public string UserType { get; set; }

        public int Width { get; set; }
        public int Height { get; set; }
        public string InitMemory { get; set; }
        public string MaxMemory { get; set; }

        /// <summary>用户在设置中填写的附加 JVM 参数（空格分隔）。</summary>
        public string ExtraJvmArgs { get; set; }
        /// <summary>游戏 Java 进程优先级：idle / belownormal / normal / abovenormal / high。</summary>
        public string ProcessPriority { get; set; }
        /// <summary>Java 进程的实际退出码；进程尚未退出时为 null。</summary>
        public int? ExitCode { get; set; }

        public Action<LaunchProgress> OnProgress { get; set; }

        public LaunchContext()
        {
            Username = "Player";
            Uuid = "00000000-0000-0000-0000-000000000000";
            AccessToken = "0";
            UserType = "legacy";
            Width = 854;
            Height = 480;
            InitMemory = "1G";
            MaxMemory = "4G";
        }

        public string GetGameDir()
        {
            if (IsServer) return MinecraftDir;
            if (IsVersionIsolated)
                return Path.Combine(Path.Combine(MinecraftDir, "versions"), VersionName);
            return MinecraftDir;
        }

        public string GetNativesDir()
        {
            if (IsVersionIsolated)
                return Path.Combine(Path.Combine(MinecraftDir, "versions"), VersionName, "natives");
            return Path.Combine(MinecraftDir, "natives");
        }
    }

    public abstract class BaseLoaderLauncher
    {
        public abstract string LoaderName { get; }

        protected static LaunchContext CreateClientContext(
            string minecraftDir, string versionName, bool isolated,
            string javaBaseDir = null,
            string username = null, string uuid = null,
            string accessToken = null, string userType = null,
            Action<LaunchProgress> onProgress = null)
        {
            var ctx = new LaunchContext
            {
                MinecraftDir = Path.GetFullPath(minecraftDir),
                VersionName = versionName,
                IsServer = false,
                IsVersionIsolated = isolated,
                JavaBaseDir = javaBaseDir,
            };

            if (!string.IsNullOrEmpty(username)) ctx.Username = username;
            if (!string.IsNullOrEmpty(uuid)) ctx.Uuid = uuid;
            if (!string.IsNullOrEmpty(accessToken)) ctx.AccessToken = accessToken;
            if (!string.IsNullOrEmpty(userType)) ctx.UserType = userType;
            if (onProgress != null) ctx.OnProgress = onProgress;

            // 游戏启动设置：附加 JVM 参数 / 进程优先级 / 窗口大小
            try
            {
                ctx.ExtraJvmArgs = SettingsManager.GetExtraJvmArgs();
                ctx.ProcessPriority = SettingsManager.GetProcessPriority();
                int w = SettingsManager.GetWindowWidth();
                int h = SettingsManager.GetWindowHeight();
                if (w > 0) ctx.Width = w;
                if (h > 0) ctx.Height = h;
            }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Launch Minecraft/LoaderLauncher.cs:133");
 }

            return ctx;
        }

        protected static LaunchContext CreateServerContext(
            string serverDir, string versionName, string javaBaseDir = null)
        {
            return new LaunchContext
            {
                MinecraftDir = Path.GetFullPath(serverDir),
                VersionName = versionName,
                IsServer = true,
                IsVersionIsolated = false,
                JavaBaseDir = javaBaseDir,
            };
        }

        public void Launch(LaunchContext context)
        {
            try
            {
                Report(context, LaunchPhase.Preparing, "准备启动...");

                recordLog(LogLevel.Info, $"[{LoaderName}] 开始构建启动命令...");
                recordLog(LogLevel.Info, $"[{LoaderName}] 目录: {context.MinecraftDir}");
                recordLog(LogLevel.Info, $"[{LoaderName}] 版本: {context.VersionName}");
                recordLog(LogLevel.Info, $"[{LoaderName}] 账号: {context.Username} ({context.UserType})");

                var cmd = new List<string>();

                var root = LoadRootJson(context);
                if (root == null)
                    throw new Exception($"[{LoaderName}] 无法加载版本 JSON：{context.VersionName}");

                context.IsModernNativeLayout = HasModernNativeLayout(root);
                recordLog(LogLevel.Info, $"[{LoaderName}] natives 布局: {(context.IsModernNativeLayout ? "modern (1.19+)" : "legacy (1.18-)")}");

                int requiredJava = GetRequiredJavaMajorVersion(root, context.VersionName);
                recordLog(LogLevel.Info, $"[{LoaderName}] 版本要求 Java 主版本: {requiredJava}");

                // 如果调用方没显式指定，读 Settings.json 的 Java.use
                if (string.IsNullOrEmpty(context.JavaPath) && !context.IsServer)
                {
                    string useJava = "auto";
                    try { useJava = SettingsManager.GetJavaUse(); }
                    catch (Exception __jclEx) {
                        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Launch Minecraft/LoaderLauncher.cs:179");
 }

                    if (!string.IsNullOrEmpty(useJava) &&
                        !string.Equals(useJava, "auto", StringComparison.OrdinalIgnoreCase))
                    {
                        string exe = Path.Combine(useJava.TrimEnd('\\'), "bin", "javaw.exe");
                        if (File.Exists(exe))
                        {
                            context.JavaPath = exe;
                            recordLog(LogLevel.Info,
                                $"[{LoaderName}] 使用设置中指定的 Java: {exe}");
                        }
                        else
                        {
                            recordLog(LogLevel.Warn,
                                $"[{LoaderName}] 设置中指定的 Java 不存在，回退自动选择: {exe}");
                        }
                    }
                }

                string javaPath = context.JavaPath;
                if (string.IsNullOrEmpty(javaPath) || !File.Exists(javaPath))
                    javaPath = ResolveJavaWithDownload(requiredJava, context.JavaBaseDir);
                context.JavaPath = javaPath;
                cmd.Add(javaPath);

                PreLaunchFix(context, root);

                string os = GetOsName();
                var libs = CollectLibraries(root, context, os);
                libs = FilterLibraries(libs, context);
                recordLog(LogLevel.Info, $"[{LoaderName}] 库数量: {libs.Count}");

                // Forge 现代版本（如 1.16.5）的 version.json 不引用 universal jar，
                // 但 FML 启动时固定检查它。旧版安装器曾把它当构建库误删，这里自动补齐。
                EnsureForgeRuntimeLibraries(context, libs);

                string assetIndexId = GetAssetIndexId(root, context.MinecraftDir);
                bool skipFileIntegrityCheck = false;
                try { skipFileIntegrityCheck = SettingsManager.GetSkipFileIntegrityCheck(); }
                catch (Exception ex) { App.AppLog.RecordCaught(ex, "读取设置 Game.SkipFileIntegrityCheck 失败"); }

                if (skipFileIntegrityCheck)
                {
                    recordLog(LogLevel.Info, $"[{LoaderName}] 已按设置跳过启动时的文件资源完整性检查（libraries/assets）");
                    Report(context, LaunchPhase.CheckingFiles, "已跳过文件资源完整性检查（设置）");
                }
                else
                {
                    CheckAndDownloadFiles(context, os, libs, assetIndexId);
                }

                string nativesDir = null;
                if (!context.IsServer)
                {
                    nativesDir = context.GetNativesDir();
                    PrepareNatives(libs, context.MinecraftDir, nativesDir);
                }

                var entries = BuildClasspathEntries(libs, context);
                string mainClass = GetMainClass(root);
                entries = ReorderClasspath(entries, context, root, mainClass);

                cmd.Add($"-Xms{context.InitMemory}");
                cmd.Add($"-Xmx{context.MaxMemory}");
                cmd.Add("-Dfile.encoding=GBK");
                cmd.Add("-Dstdout.encoding=GBK");
                cmd.Add("-Dstderr.encoding=GBK");

                AppendLoaderJvmArgs(cmd, context, root);
                AddJvmArgsFromJson(cmd, root, context, nativesDir);
                AppendUserJvmArgs(cmd, context);
                AppendJavaAgentJvmArgs(cmd, context);

                if (!string.IsNullOrEmpty(nativesDir))
                    cmd.Add($"-Djava.library.path={nativesDir}");

                cmd.Add("-cp");
                cmd.Add(string.Join(";", entries));
                cmd.Add(mainClass);

                if (context.IsServer)
                    AppendServerGameArgs(cmd, context, root);
                else if (UseLaunchWrapperArgs(root))
                    AppendLaunchWrapperArgs(cmd, context, root);
                else
                    AddGameArgs(cmd, context, root);

                PostProcessCommand(cmd, context, root);

                cmd.RemoveAll(a => a == "--demo");
                RemoveQuickPlayArgs(cmd);

                string maskedCommandLine = MaskSensitiveCommandLine(cmd, context);
                string commandLineLog = $"[{LoaderName}] 完整命令行: {maskedCommandLine}";
                Console.WriteLine(commandLineLog);
                recordLog(LogLevel.Info, commandLineLog);
                Report(context, LaunchPhase.LogOutput, "[启动] 完整命令行: " + maskedCommandLine);

                EnsureAutoLanguage(context);
                StartProcess(cmd, context);
            }
            catch (Exception ex)
            {
                App.AppLog.RecordCaught(ex,
                    "BaseLoaderLauncher.Launch failed: loader=" + LoaderName +
                    ", version=" + context.VersionName + ", gameDir=" + context.GetGameDir());
                Report(context, LaunchPhase.Failed, "启动失败：" + ex.Message);
                throw;
            }
        }

        // ============================================================
        //   文件资源完整性检查（Libraries + Assets）
        // ============================================================
        private void EnsureForgeRuntimeLibraries(LaunchContext context,
            List<Dictionary<string, object>> libs)
        {
            if (!string.Equals(LoaderName, "Forge", StringComparison.OrdinalIgnoreCase)) return;
            if (libs == null) return;
            bool hasModLauncher = false;
            string forgeVersion = null;
            foreach (var lib in libs)
            {
                string name = JsonHelper.GetString(lib, "name");
                if (string.IsNullOrEmpty(name)) continue;
                if (name.StartsWith("cpw.mods:modlauncher:", StringComparison.OrdinalIgnoreCase))
                    hasModLauncher = true;
                var parts = name.Split(':');
                if (parts.Length >= 3 &&
                    string.Equals(parts[0], "net.minecraftforge", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(parts[1], "forge", StringComparison.OrdinalIgnoreCase))
                    forgeVersion = parts[2];
            }
            if (!hasModLauncher || string.IsNullOrEmpty(forgeVersion)) return;

            string rel = "net/minecraftforge/forge/" + forgeVersion +
                         "/forge-" + forgeVersion + "-universal.jar";
            string full = Path.Combine(context.MinecraftDir, "libraries",
                rel.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(full) && new FileInfo(full).Length > 0)
            {
                EnsureForgeClientJar(context, forgeVersion);
                return;
            }

            string official = "https://maven.minecraftforge.net/" + rel;
            string mirror = "https://bmclapi2.bangbang93.com/maven/" + rel;
            string[] urls = VersionSourceHelper.Build(new[] { official }, new[] { mirror },
                VersionSourceHelper.CategoryLibrary);
            Exception lastEx = null;
            recordLog(LogLevel.Warn, $"[Forge] 缺少运行库，自动补全: {rel}");
            foreach (var url in urls)
            {
                try
                {
                    DownloadFileSimple(url, full);
                    if (!File.Exists(full) || new FileInfo(full).Length == 0)
                        throw new IOException("下载结果为空");
                    // 简单确认得到的是可用 jar，而不是错误页面。
                    using (var fs = File.OpenRead(full))
                    {
                        int b1 = fs.ReadByte(), b2 = fs.ReadByte();
                        if (b1 != 0x50 || b2 != 0x4b)
                            throw new InvalidDataException("下载内容不是有效 jar");
                    }
                    recordLog(LogLevel.Info, $"[Forge] 已自动补全 Forge universal jar: {full}");
                    EnsureForgeClientJar(context, forgeVersion);
                    return;
                }
                catch (Exception ex)
                {
                    lastEx = ex;
                    try { if (File.Exists(full)) File.Delete(full); }
                    catch (Exception delEx) { App.AppLog.RecordCaught(delEx, "Forge universal jar 下载失败清理: " + full); }
                    recordLog(LogLevel.Warn, $"[Forge] 自动补全失败（{url}）: {ex.Message}");
                }
            }
            throw new Exception("[Forge] 缺少运行库且自动补全失败: " + rel, lastEx);
        }

        private static void EnsureForgeClientJar(LaunchContext context, string forgeVersion)
        {
            string rel = "net/minecraftforge/forge/" + forgeVersion +
                         "/forge-" + forgeVersion + "-client.jar";
            string full = Path.Combine(context.MinecraftDir, "libraries",
                rel.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(full) && new FileInfo(full).Length > 0) return;
            throw new Exception("[Forge] 缺少运行时补丁 jar: " + full +
                "。它由 Forge 安装器处理器生成，不在 Maven 上；旧版本的文件清理曾误删它。" +
                "请在版本管理中重新安装同版本 Forge（更新启动器后不会再被清理）。");
        }

        protected void CheckAndDownloadFiles(
            LaunchContext context, string os, List<Dictionary<string, object>> libs, string assetIndexId)
        {
            Report(context, LaunchPhase.CheckingFiles, "检查文件资源完整性...");
            recordLog(LogLevel.Info, $"[{LoaderName}] 检查文件资源完整性...");
            bool skipSha1 = false;
            try { skipSha1 = SettingsManager.GetSkipFileSha1Check(); }
            catch (Exception ex) { App.AppLog.RecordCaught(ex, "读取设置 Game.SkipFileSha1Check 失败"); }
            if (skipSha1)
                recordLog(LogLevel.Info, $"[{LoaderName}] 已按设置跳过已有 library 文件的 SHA-1 校验（仅检查存在与大小）");

            // ────────────────────────────────────────────────────────
            // 1. 检查 Libraries（原有的逻辑）
            // ────────────────────────────────────────────────────────
            string libDir = Path.Combine(context.MinecraftDir, "libraries");
            int missing = 0, downloaded = 0, skippedNoUrl = 0, skippedNatives = 0, failed = 0;
            var failedNames = new List<string>();

            foreach (var lib in libs)
            {
                string relPath = ResolveLibraryPath(lib);
                if (string.IsNullOrEmpty(relPath)) continue;

                string expectedLibSha1 = null;
                long expectedLibSize = -1;
                try
                {
                    if (lib.ContainsKey("downloads"))
                    {
                        var dlMeta = lib["downloads"] as Dictionary<string, object>;
                        if (dlMeta != null && dlMeta.ContainsKey("artifact"))
                        {
                            var artMeta = dlMeta["artifact"] as Dictionary<string, object>;
                            if (artMeta != null)
                            {
                                expectedLibSha1 = JsonHelper.GetString(artMeta, "sha1");
                                expectedLibSize = JsonHelper.GetLong(artMeta, "size", -1);
                            }
                        }
                    }
                    if (string.IsNullOrEmpty(expectedLibSha1) && lib.ContainsKey("sha1"))
                        expectedLibSha1 = Convert.ToString(lib["sha1"]);
                }
                catch (Exception ex) { App.AppLog.RecordCaught(ex, "读取 library SHA-1/大小字段失败: " + relPath); }

                string url = null;
                if (lib.ContainsKey("downloads"))
                {
                    var dl = lib["downloads"] as Dictionary<string, object>;
                    if (dl != null && dl.ContainsKey("artifact"))
                    {
                        var art = dl["artifact"] as Dictionary<string, object>;
                        if (art != null && art.ContainsKey("url"))
                            url = Convert.ToString(art["url"]);
                    }
                }
                if (string.IsNullOrEmpty(url) && lib.ContainsKey("url"))
                {
                    string baseUrl = Convert.ToString(lib["url"]);
                    if (!string.IsNullOrEmpty(baseUrl))
                    {
                        if (!baseUrl.EndsWith("/")) baseUrl += "/";
                        url = baseUrl + relPath;
                    }
                }

                string full = Path.Combine(libDir, relPath);
                bool exists = false;
                try
                {
                    if (File.Exists(full))
                    {
                        long actualSize = new FileInfo(full).Length;
                        if (actualSize > 0 && !string.IsNullOrEmpty(expectedLibSha1))
                        {
                            // SHA-1 是内容身份依据；LabyMod 等接口的 size 元数据可能滞后，不能因 size 不符直接重下。
                            if (skipSha1 && expectedLibSize > 0 && actualSize == expectedLibSize)
                                exists = true;
                            else
                            {
                                string actualSha1 = ComputeFileSha1(full);
                                if (string.Equals(actualSha1, expectedLibSha1, StringComparison.OrdinalIgnoreCase))
                                {
                                    exists = true;
                                    if (expectedLibSize > 0 && actualSize != expectedLibSize)
                                        recordLog(LogLevel.Warn,
                                            $"[{LoaderName}] [Files] 大小元数据不一致但 SHA-1 一致，视为完整: {relPath}（{actualSize}/{expectedLibSize}）");
                                }
                                else
                                    recordLog(LogLevel.Warn,
                                        $"[{LoaderName}] [Files] SHA-1 不符，重新下载: {relPath}（期望 {expectedLibSha1}，实际 {actualSha1}）");
                            }
                        }
                        else
                        {
                            bool sizeOk = actualSize > 0 && (expectedLibSize <= 0 || actualSize == expectedLibSize);
                            if (sizeOk) exists = true;
                            else if (actualSize > 0)
                                recordLog(LogLevel.Warn,
                                    $"[{LoaderName}] [Files] 大小不符，重新检查/下载: {relPath}（{actualSize}/{expectedLibSize}）");
                        }
                    }
                }
                catch (Exception __jclEx) {
                    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Launch Minecraft/LoaderLauncher.cs:320");
 }

                if (exists) continue;

                missing++;

                bool isNativesOnly =
                    lib.ContainsKey("natives") ||
                    (lib.ContainsKey("name") &&
                     Convert.ToString(lib["name"])
                           .IndexOf("-platform", StringComparison.OrdinalIgnoreCase) >= 0);

                if (isNativesOnly)
                {
                    skippedNatives++;
                    continue;
                }

                if (string.IsNullOrEmpty(url))
                {
                    skippedNoUrl++;
                    continue;
                }

                try
                {
                    recordLog(LogLevel.Info, $"[{LoaderName}] [Files] 补全 Lib：{relPath}");
                    DownloadFileSimple(url, full);
                    if (!string.IsNullOrEmpty(expectedLibSha1) || expectedLibSize > 0)
                    {
                        long actualSize = new FileInfo(full).Length;
                        string actualSha1 = ComputeFileSha1(full);
                        bool invalid;
                        if (!string.IsNullOrEmpty(expectedLibSha1))
                        {
                            invalid = !string.Equals(actualSha1, expectedLibSha1, StringComparison.OrdinalIgnoreCase);
                            if (!invalid && expectedLibSize > 0 && actualSize != expectedLibSize)
                                recordLog(LogLevel.Warn,
                                    $"[{LoaderName}] [Files] 下载内容 SHA-1 一致但大小元数据不符，视为完整: {relPath}（{actualSize}/{expectedLibSize}）");
                        }
                        else invalid = expectedLibSize > 0 && actualSize != expectedLibSize;
                        if (invalid)
                        {
                            try { File.Delete(full); } catch (Exception delEx) { App.AppLog.RecordCaught(delEx, "删除校验失败的 library 失败: " + full); }
                            throw new Exception($"SHA1/大小校验失败：期望 {expectedLibSha1}/{expectedLibSize}，实际 {actualSha1}/{actualSize}");
                        }
                    }
                    downloaded++;
                }
                catch (Exception ex)
                {
                    recordLog(LogLevel.Error, $"[{LoaderName}] [Files] 下载失败：{url} - {ex.Message}");
                    failedNames.Add(relPath);
                    failed++;
                }
            }

            if (failed > 0)
            {
                int show = Math.Min(3, failedNames.Count);
                string names = string.Join("、", failedNames.GetRange(0, show).ToArray());
                throw new Exception(
                    $"有 {failed} 个文件下载失败（网络原因），请检查网络后重试。\n例如：{names}");
            }

            // ────────────────────────────────────────────────────────
            // 2. ★ 新增：检查 Assets（语言、音效、贴图）
            // ────────────────────────────────────────────────────────
            CheckAndDownloadAssets(context, assetIndexId);
        }

        /// <summary>
        /// 检查并补全 assets 资源文件（贴图、音效、语言文件等）
        /// </summary>
        private void CheckAndDownloadAssets(LaunchContext context, string assetIndexId)
        {
            if (string.IsNullOrEmpty(assetIndexId) || assetIndexId == "legacy")
                return;

            string assetsDir = Path.Combine(context.MinecraftDir, "assets");
            string indexFile = Path.Combine(assetsDir, "indexes", assetIndexId + ".json");

            if (!File.Exists(indexFile))
            {
                recordLog(LogLevel.Warn, $"[{LoaderName}] [Assets] 找不到资源索引文件，跳过 Assets 检查：{indexFile}");
                return;
            }

            bool skipSha1 = false;
            try { skipSha1 = SettingsManager.GetSkipFileSha1Check(); }
            catch (Exception ex) { App.AppLog.RecordCaught(ex, "读取设置 Game.SkipFileSha1Check 失败"); }
            if (skipSha1)
                recordLog(LogLevel.Info, $"[{LoaderName}] [Assets] 已按设置跳过已有资源的 SHA-1 校验（仅检查存在与大小）");

            // 压缩游戏开启时，补全资源前先重新应用一次同名资源优化
            if (GameAssetCompressor.IsEnabled())
            {
                try
                {
                    var cr = GameAssetCompressor.OptimizeForAssetIndex(context.MinecraftDir, assetIndexId);
                    if (cr.UpdatedIndexes > 0 || cr.RemappedObjects > 0)
                        recordLog(LogLevel.Info,
                            $"[{LoaderName}] [Assets] 压缩游戏：重映射 {cr.RemappedObjects} 项，更新 {cr.UpdatedIndexes} 个索引");
                }
                catch (Exception ex)
                {
                    recordLog(LogLevel.Warn, $"[{LoaderName}] [Assets] 压缩游戏优化失败: {ex.Message}");
                }
            }

            Dictionary<string, object> root;
            try
            {
                string json = File.ReadAllText(indexFile, Encoding.UTF8);
                root = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json);
            }
            catch (Exception ex)
            {
                recordLog(LogLevel.Warn, $"[{LoaderName}] [Assets] 解析资源索引失败，跳过检查：{ex.Message}");
                return;
            }

            if (root == null || !root.ContainsKey("objects")) return;
            var objects = root["objects"] as Dictionary<string, object>;
            if (objects == null) return;

            string objectsDir = Path.Combine(assetsDir, "objects");
            int missing = 0, downloaded = 0, failed = 0;
            var missingAssets = new List<Tuple<string, string, string, string, long>>();
            object statLock = new object();

            foreach (var kv in objects)
            {
                var obj = kv.Value as Dictionary<string, object>;
                if (obj == null || !obj.ContainsKey("hash")) continue;

                string hash = Convert.ToString(obj["hash"]);
                if (hash.Length < 2) continue;

                string subDir = hash.Substring(0, 2);
                string full = Path.Combine(objectsDir, subDir, hash);
                long expectedSize = JsonHelper.GetLong(obj, "size", -1);

                // 检查文件存在、大小与 assetIndex 一致；大小不符说明下载被截断或文件损坏，
                // 必须删除重下，否则语言文件等会一直报 JSON 解析失败。
                bool exists = false;
                try
                {
                    if (File.Exists(full))
                    {
                        long actualSize = new FileInfo(full).Length;
                        if (actualSize > 0)
                        {
                            if (skipSha1 && (expectedSize <= 0 || actualSize == expectedSize))
                            {
                                exists = true;
                            }
                            else
                            {
                                string actualSha1 = ComputeFileSha1(full);
                                if (!string.Equals(actualSha1, hash, StringComparison.OrdinalIgnoreCase))
                                    recordLog(LogLevel.Warn,
                                        $"[{LoaderName}] [Assets] SHA-1 不符，重新下载: {kv.Key}（期望 {hash}，实际 {actualSha1}）");
                                else
                                {
                                    exists = true;
                                    if (expectedSize > 0 && actualSize != expectedSize)
                                        recordLog(LogLevel.Warn,
                                            $"[{LoaderName}] [Assets] 大小元数据不一致但 SHA-1 一致，视为完整: {kv.Key}（{actualSize}/{expectedSize}）");
                                }
                            }
                        }
                    }
                }
                catch (Exception __jclEx) {
                    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Launch Minecraft/LoaderLauncher.cs:451");
 }

                if (exists) continue;
                missing++;

                string url = $"https://resources.download.minecraft.net/{subDir}/{hash}";
                if (File.Exists(full))
                {
                    try { File.Delete(full); } catch (Exception __jclEx) {
    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Launch Minecraft/LoaderLauncher.cs:461");
                    }
                }
                missingAssets.Add(Tuple.Create(full, url, hash, kv.Key, expectedSize));
            }

            if (missingAssets.Count > 0)
            {
                int nextAsset = 0;
                object assetQueueLock = new object();
                var assetThreads = new List<Thread>();
                int workers = Math.Min(12, missingAssets.Count);
                for (int wi = 0; wi < workers; wi++)
                {
                    var t = new Thread(() =>
                    {
                        while (true)
                        {
                            Tuple<string, string, string, string, long> item;
                            lock (assetQueueLock)
                            {
                                if (nextAsset >= missingAssets.Count) return;
                                item = missingAssets[nextAsset++];
                            }
                            try
                            {
                                string official = item.Item2;
                                string mirror = "https://bmclapi2.bangbang93.com/assets/" +
                                                item.Item3.Substring(0, 2) + "/" + item.Item3;
                                Exception last = null;
                                bool done = false;
                                foreach (var url in VersionSourceHelper.Build(
                                    new[] { official }, new[] { mirror },
                                    VersionSourceHelper.CategoryAsset))
                                {
                                    try
                                    {
                                        DownloadFileSimple(url, item.Item1);
                                        long actualSize = new FileInfo(item.Item1).Length;
                                        string actualSha1 = ComputeFileSha1(item.Item1);
                                        if (!string.Equals(actualSha1, item.Item3, StringComparison.OrdinalIgnoreCase))
                                            throw new Exception($"SHA1/大小校验失败：期望 {item.Item3}/{item.Item5}，实际 {actualSha1}/{actualSize}");
                                        if (item.Item5 > 0 && actualSize != item.Item5)
                                            recordLog(LogLevel.Warn,
                                                $"[{LoaderName}] [Assets] 下载内容 SHA-1 一致但大小元数据不符，视为完整: {item.Item3}（{actualSize}/{item.Item5}）");
                                        done = true;
                                        break;
                                    }
                                    catch (Exception ex)
                                    {
                                        last = ex;
                                        try { if (File.Exists(item.Item1)) File.Delete(item.Item1); } catch { }
                                    }
                                }
                                if (!done) throw last ?? new Exception("所有源均失败");
                                lock (statLock) { downloaded++; }
                            }
                            catch (Exception ex)
                            {
                                // Assets 缺失通常不致命（游戏能跑，只是没声音/没中文），不抛异常阻断启动
                                recordLog(LogLevel.Warn, $"[{LoaderName}] [Assets] 补全失败：{item.Item3} - {ex.Message}");
                                lock (statLock) { failed++; }
                            }
                        }
                    });
                    t.IsBackground = true;
                    t.Name = "LaunchAssetRepair-" + wi;
                    t.Start();
                    assetThreads.Add(t);
                }
                foreach (var t in assetThreads) t.Join();
            }

            if (missing > 0)
            {
                recordLog(LogLevel.Info, $"[{LoaderName}] [Assets] 检查完成：缺失 {missing}，补全 {downloaded}，失败 {failed}");
            }
        }

        private static string ComputeFileSha1(string path)
        {
            using (var sha = SHA1.Create())
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                byte[] hash = sha.ComputeHash(fs);
                var sb = new StringBuilder(hash.Length * 2);
                foreach (var b in hash) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }

        private static void DownloadFileSimple(string url, string dest)
        {
            string dir = Path.GetDirectoryName(dest);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = "Mozilla/5.0";
            req.Timeout = 30000;
            req.ReadWriteTimeout = 60000;
            req.AllowAutoRedirect = true;

            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var netStream = resp.GetResponseStream())
            using (var fs = File.Create(dest))
            {
                long total = resp.ContentLength;
                long received = 0;
                byte[] buf = new byte[81920];
                int read;
                while ((read = netStream.Read(buf, 0, buf.Length)) > 0)
                {
                    fs.Write(buf, 0, read);
                    received += read;
                }

                if (total > 0 && received != total)
                    throw new IOException($"下载不完整: {received}/{total}");
            }
        }

        private void Report(LaunchContext ctx, LaunchPhase phase, string message)
        {
            try { Console.WriteLine($"[{LoaderName}] [{phase}] {message}"); }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Launch Minecraft/LoaderLauncher.cs:538");
 }

            if (phase == LaunchPhase.Failed)
                GameLauncher.LastLaunchFailed = true;

            var h = ctx != null ? ctx.OnProgress : null;
            if (h == null) return;
            try
            {
                h(new LaunchProgress
                {
                    Phase = phase,
                    Message = message,
                    ExitCode = ctx != null ? ctx.ExitCode : null
                });
            }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Launch Minecraft/LoaderLauncher.cs:554");
 }
        }

        private static bool IsRunningSignal(string line)
        {
            if (string.IsNullOrEmpty(line)) return false;

            string[] keys = {
                "Backend library:",
                "LWJGL Version:",
                "Created window using",
                "Reloading ResourceManager",
                "Sound engine started",
            };

            foreach (var k in keys)
            {
                if (line.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }
            return false;
        }

        private static bool HasModernNativeLayout(Dictionary<string, object> root)
        {
            if (!root.ContainsKey("arguments")) return false;
            var argsObj = root["arguments"] as Dictionary<string, object>;
            if (argsObj == null || !argsObj.ContainsKey("jvm")) return false;
            var jvmList = argsObj["jvm"] as ArrayList;
            if (jvmList == null) return false;

            foreach (var item in jvmList)
            {
                string s = item as string;
                if (s != null)
                {
                    if (s.IndexOf("${natives_directory}/java", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        s.IndexOf("${natives_directory}/lwjgl", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        s.IndexOf("-Djna.tmpdir", StringComparison.OrdinalIgnoreCase) >= 0)
                        return true;
                }
                else if (item is Dictionary<string, object> dict && dict.ContainsKey("value"))
                {
                    string vs = dict["value"] as string;
                    if (vs != null)
                    {
                        if (vs.IndexOf("${natives_directory}/java", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            vs.IndexOf("${natives_directory}/lwjgl", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            vs.IndexOf("-Djna.tmpdir", StringComparison.OrdinalIgnoreCase) >= 0)
                            return true;
                    }
                }
            }
            return false;
        }

        protected static int GetRequiredJavaMajorVersion(
            Dictionary<string, object> root, string fallbackVersionName)
        {
            if (root.ContainsKey("javaVersion"))
            {
                var jv = root["javaVersion"] as Dictionary<string, object>;
                if (jv != null && jv.ContainsKey("majorVersion"))
                {
                    int m;
                    if (int.TryParse(Convert.ToString(jv["majorVersion"]), out m) && m > 0)
                        return m;
                }
            }

            string gameVersion = null;
            if (root.ContainsKey("minecraftVersion"))
                gameVersion = Convert.ToString(root["minecraftVersion"]);
            else if (root.ContainsKey("inheritsFrom"))
                gameVersion = Convert.ToString(root["inheritsFrom"]);
            else if (root.ContainsKey("id"))
                gameVersion = Convert.ToString(root["id"]);

            if (string.IsNullOrEmpty(gameVersion))
                gameVersion = fallbackVersionName;

            return InferJavaMajorFromGameVersion(gameVersion);
        }

        internal static int InferJavaMajorFromGameVersion(string version)
        {
            if (string.IsNullOrEmpty(version)) return 8;

            var m = Regex.Match(version, @"^(\d+)\.(\d+)(?:\.(\d+))?");
            if (!m.Success) return 8;

            int major = int.Parse(m.Groups[1].Value);
            int minor = int.Parse(m.Groups[2].Value);
            int patch = m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : 0;

            if (major != 1) return 21;

            if (minor <= 16) return 8;
            if (minor == 17) return 16;
            if (minor == 18) return 17;
            if (minor == 19) return 17;
            if (minor == 20)
            {
                if (patch >= 5) return 21;
                return 17;
            }
            return 21;
        }

        protected virtual void PreLaunchFix(LaunchContext context, Dictionary<string, object> root) { }

        protected virtual Dictionary<string, object> LoadRootJson(LaunchContext context)
        {
            return LoadVersionJsonWithInheritance(context.VersionName, context.MinecraftDir);
        }

        protected virtual List<Dictionary<string, object>> FilterLibraries(
            List<Dictionary<string, object>> libs, LaunchContext context)
        {
            return libs;
        }

        protected virtual void AppendLoaderJvmArgs(
            List<string> cmd, LaunchContext context, Dictionary<string, object> root)
        { }

        protected virtual List<string> ReorderClasspath(
            List<string> entries, LaunchContext context,
            Dictionary<string, object> root, string mainClass)
        {
            string coreJar = Path.Combine(
                Path.Combine(Path.Combine(context.MinecraftDir, "versions"), context.VersionName),
                context.VersionName + ".jar");

            if (File.Exists(coreJar))
            {
                entries.RemoveAll(e => string.Equals(e, coreJar, StringComparison.OrdinalIgnoreCase));
                entries.Insert(0, coreJar);
            }

            return entries;
        }

        protected virtual bool UseLaunchWrapperArgs(Dictionary<string, object> root)
        {
            return false;
        }

        protected virtual void AppendLaunchWrapperArgs(
            List<string> cmd, LaunchContext context, Dictionary<string, object> root)
        {
            cmd.Add("--username"); cmd.Add(context.Username);
            cmd.Add("--version"); cmd.Add(context.VersionName);
            cmd.Add("--gameDir"); cmd.Add(context.GetGameDir());
            cmd.Add("--assetsDir"); cmd.Add(Path.Combine(context.MinecraftDir, "assets"));
            cmd.Add("--assetIndex"); cmd.Add(GetAssetIndexId(root, context.MinecraftDir));
            cmd.Add("--uuid"); cmd.Add(context.Uuid);
            cmd.Add("--accessToken"); cmd.Add(context.AccessToken);
            cmd.Add("--userType"); cmd.Add(context.UserType);
        }

        protected virtual void PostProcessCommand(
            List<string> cmd, LaunchContext context, Dictionary<string, object> root)
        { }

        protected static List<Dictionary<string, object>> DeduplicateLibrariesByGA(
            List<Dictionary<string, object>> libs)
        {
            var byName = new Dictionary<string, Dictionary<string, object>>(
                StringComparer.OrdinalIgnoreCase);

            foreach (var lib in libs)
            {
                string name = lib.ContainsKey("name")
                    ? Convert.ToString(lib["name"]) : null;
                if (string.IsNullOrEmpty(name)) continue;

                if (!byName.ContainsKey(name))
                {
                    byName[name] = lib;
                }
                else
                {
                    bool hasCls = HasClassifiers(lib);
                    bool existingHasCls = HasClassifiers(byName[name]);
                    if (hasCls && !existingHasCls)
                        byName[name] = lib;
                }
            }

            var log4jBest = new Dictionary<string, Dictionary<string, object>>(
                StringComparer.OrdinalIgnoreCase);
            var others = new List<Dictionary<string, object>>();

            foreach (var lib in byName.Values)
            {
                string name = Convert.ToString(lib["name"]);
                string[] parts = name.Split(':');
                if (parts.Length < 3) { others.Add(lib); continue; }

                string group = parts[0];
                string artifact = parts[1];

                if (group.Equals("org.apache.logging.log4j", StringComparison.OrdinalIgnoreCase) &&
                    (artifact.Equals("log4j-api", StringComparison.OrdinalIgnoreCase) ||
                     artifact.Equals("log4j-core", StringComparison.OrdinalIgnoreCase)))
                {
                    string key = group + ":" + artifact;
                    string version = parts[2];
                    int at = version.IndexOf('@');
                    if (at >= 0) version = version.Substring(0, at);

                    if (!log4jBest.ContainsKey(key))
                    {
                        log4jBest[key] = lib;
                    }
                    else
                    {
                        string existingVer = Convert.ToString(log4jBest[key]["name"]).Split(':')[2];
                        int eAt = existingVer.IndexOf('@');
                        if (eAt >= 0) existingVer = existingVer.Substring(0, eAt);
                        if (CompareVersionStrings(version, existingVer) > 0)
                            log4jBest[key] = lib;
                    }
                }
                else
                {
                    others.Add(lib);
                }
            }

            var result = new List<Dictionary<string, object>>(others);
            result.AddRange(log4jBest.Values);
            return result;
        }

        protected static bool HasClassifiers(Dictionary<string, object> lib)
        {
            if (!lib.ContainsKey("downloads")) return false;
            var dl = lib["downloads"] as Dictionary<string, object>;
            return dl != null && dl.ContainsKey("classifiers");
        }

        protected static int CompareVersionStrings(string v1, string v2)
        {
            try { return new Version(v1).CompareTo(new Version(v2)); }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Launch Minecraft/LoaderLauncher.cs:800");
 return string.Compare(v1, v2, StringComparison.Ordinal); }
        }

        protected Dictionary<string, object> LoadVersionJsonWithInheritance(
            string versionId, string minecraftDir)
        {
            return LoadVersionJsonWithInheritance(versionId, minecraftDir,
                new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        }

        private Dictionary<string, object> LoadVersionJsonWithInheritance(
            string versionId, string minecraftDir, HashSet<string> visited)
        {
            if (!visited.Add(versionId)) return null;

            string jsonPath = Path.Combine(
                Path.Combine(Path.Combine(minecraftDir, "versions"), versionId),
                versionId + ".json");

            if (!File.Exists(jsonPath))
                throw new FileNotFoundException($"版本 JSON 不存在：{jsonPath}");

            Dictionary<string, object> root;
            try
            {
                string json = File.ReadAllText(jsonPath, Encoding.UTF8);
                root = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json);
            }
            catch (Exception ex)
            {
                throw new Exception($"解析版本 JSON 失败：{jsonPath} - {ex.Message}");
            }

            if (root == null) return null;

            if (root.ContainsKey("inheritsFrom"))
            {
                string parentId = Convert.ToString(root["inheritsFrom"]);
                var parent = LoadVersionJsonWithInheritance(parentId, minecraftDir, visited);
                if (parent != null)
                    root = MergeVersionJson(parent, root);
            }

            return root;
        }

        private static Dictionary<string, object> MergeVersionJson(
            Dictionary<string, object> parent, Dictionary<string, object> child)
        {
            var result = new Dictionary<string, object>(parent);

            foreach (var kv in child)
            {
                if (kv.Key == "libraries")
                {
                    var parentLibs = parent.ContainsKey("libraries")
                        ? parent["libraries"] as ArrayList : null;
                    var childLibs = kv.Value as ArrayList;

                    var merged = new ArrayList();
                    var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                    if (childLibs != null)
                    {
                        foreach (var l in childLibs)
                        {
                            var d = l as Dictionary<string, object>;
                            string n = d != null && d.ContainsKey("name")
                                ? Convert.ToString(d["name"]) : null;
                            if (n != null && seen.Add(n)) merged.Add(l);
                        }
                    }
                    if (parentLibs != null)
                    {
                        foreach (var l in parentLibs)
                        {
                            var d = l as Dictionary<string, object>;
                            string n = d != null && d.ContainsKey("name")
                                ? Convert.ToString(d["name"]) : null;
                            if (n != null && seen.Add(n)) merged.Add(l);
                        }
                    }
                    result["libraries"] = merged;
                }
                else if (kv.Key == "arguments")
                {
                    var parentArgs = parent.ContainsKey("arguments")
                        ? parent["arguments"] as Dictionary<string, object> : null;
                    var childArgs = kv.Value as Dictionary<string, object>;

                    var mergedArgs = new Dictionary<string, object>();

                    var jvmList = new ArrayList();
                    if (parentArgs != null && parentArgs.ContainsKey("jvm"))
                    {
                        var l = parentArgs["jvm"] as ArrayList;
                        if (l != null) foreach (var x in l) jvmList.Add(x);
                    }
                    if (childArgs != null && childArgs.ContainsKey("jvm"))
                    {
                        var l = childArgs["jvm"] as ArrayList;
                        if (l != null) foreach (var x in l) jvmList.Add(x);
                    }
                    if (jvmList.Count > 0) mergedArgs["jvm"] = jvmList;

                    var gameList = new ArrayList();
                    if (parentArgs != null && parentArgs.ContainsKey("game"))
                    {
                        var l = parentArgs["game"] as ArrayList;
                        if (l != null) foreach (var x in l) gameList.Add(x);
                    }
                    if (childArgs != null && childArgs.ContainsKey("game"))
                    {
                        var l = childArgs["game"] as ArrayList;
                        if (l != null) foreach (var x in l) gameList.Add(x);
                    }
                    if (gameList.Count > 0) mergedArgs["game"] = gameList;

                    result["arguments"] = mergedArgs;
                }
                else
                {
                    result[kv.Key] = kv.Value;
                }
            }

            return result;
        }

        protected List<Dictionary<string, object>> CollectLibraries(
            Dictionary<string, object> root, LaunchContext context, string os)
        {
            var result = new List<Dictionary<string, object>>();
            var libs = root.ContainsKey("libraries")
                ? root["libraries"] as ArrayList : null;
            if (libs == null) return result;

            string side = context.IsServer ? "server" : "client";
            string arch = GetHostArch();

            foreach (var libObj in libs)
            {
                var lib = libObj as Dictionary<string, object>;
                if (lib == null) continue;
                if (!IsLibraryAllowed(lib, side, os, arch)) continue;
                result.Add(lib);
            }
            return result;
        }

        protected static bool IsLibraryAllowed(
            Dictionary<string, object> lib, string side, string os, string arch)
        {
            // ★ 过滤掉 Legacy Fabric 提供的 LWJGL 补丁版
            if (lib.ContainsKey("name"))
            {
                string n = Convert.ToString(lib["name"]);
                if (!string.IsNullOrEmpty(n) &&
                    n.StartsWith("org.lwjgl.lwjgl:", StringComparison.OrdinalIgnoreCase) &&
                    n.IndexOf("+legacyfabric", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return false;
                }
            }

            if (!lib.ContainsKey("rules")) return true;
            var rules = lib["rules"] as ArrayList;
            if (rules == null || rules.Count == 0) return true;

            bool allowed = false;
            foreach (var r in rules)
            {
                var rule = r as Dictionary<string, object>;
                if (rule == null) continue;
                string action = rule.ContainsKey("action")
                    ? Convert.ToString(rule["action"]) : "allow";

                bool applies = true;

                if (rule.ContainsKey("os"))
                {
                    var osRule = rule["os"] as Dictionary<string, object>;
                    if (osRule != null)
                    {
                        if (osRule.ContainsKey("name"))
                        {
                            string ruleOs = Convert.ToString(osRule["name"]);
                            if (!ruleOs.Equals(os, StringComparison.OrdinalIgnoreCase))
                                applies = false;
                        }
                        if (applies && osRule.ContainsKey("arch"))
                        {
                            string ruleArch = Convert.ToString(osRule["arch"]);
                            if (!ruleArch.Equals(arch, StringComparison.OrdinalIgnoreCase))
                                applies = false;
                        }
                    }
                }

                if (rule.ContainsKey("sides"))
                {
                    var sides = rule["sides"] as ArrayList;
                    if (sides != null)
                    {
                        bool hit = false;
                        foreach (var s in sides)
                            if (Convert.ToString(s).Equals(side, StringComparison.OrdinalIgnoreCase))
                                hit = true;
                        if (!hit) applies = false;
                    }
                }

                if (applies) allowed = (action == "allow");
            }

            return allowed;
        }

        protected static string GetHostArch()
        {
            string pa = Environment.GetEnvironmentVariable("PROCESSOR_ARCHITECTURE") ?? "";
            switch (pa.ToUpperInvariant())
            {
                case "AMD64": return "x86_64";
                case "X86": return "x86";
                case "ARM64": return "arm64";
                default: return pa.ToLowerInvariant();
            }
        }

        protected List<string> BuildClasspathEntries(
            List<Dictionary<string, object>> libs, LaunchContext context)
        {
            var entries = new List<string>();
            string libDir = Path.Combine(context.MinecraftDir, "libraries");

            foreach (var lib in libs)
            {
                if (!context.IsModernNativeLayout && IsNativeLibrary(lib))
                    continue;

                string relPath = ResolveLibraryPath(lib);
                if (string.IsNullOrEmpty(relPath)) continue;

                string full = Path.Combine(libDir, relPath);
                if (File.Exists(full)) entries.Add(full);
            }

            return entries;
        }

        protected static bool IsNativeLibrary(Dictionary<string, object> lib)
        {
            if (!lib.ContainsKey("name")) return false;
            string name = Convert.ToString(lib["name"]);
            if (string.IsNullOrEmpty(name)) return false;

            string[] parts = name.Split(':');
            if (parts.Length >= 4 && parts[3].StartsWith("natives-", StringComparison.OrdinalIgnoreCase))
                return true;

            return false;
        }

        protected static string ResolveLibraryPath(Dictionary<string, object> lib)
        {
            if (lib.ContainsKey("downloads"))
            {
                var dl = lib["downloads"] as Dictionary<string, object>;
                if (dl != null && dl.ContainsKey("artifact"))
                {
                    var art = dl["artifact"] as Dictionary<string, object>;
                    if (art != null && art.ContainsKey("path"))
                        return Convert.ToString(art["path"]);
                }
            }

            if (!lib.ContainsKey("name")) return null;
            string name = Convert.ToString(lib["name"]);
            if (string.IsNullOrEmpty(name)) return null;

            string[] parts = name.Split(':');
            if (parts.Length < 3) return null;

            string group = parts[0].Replace('.', '/');
            string artifact = parts[1];
            string version = parts[2];
            string classifier = parts.Length >= 4 ? parts[3] : null;
            string ext = ".jar";

            int at = version.IndexOf('@');
            if (at >= 0) { ext = "." + version.Substring(at + 1); version = version.Substring(0, at); }

            if (!string.IsNullOrEmpty(classifier) && classifier.Contains("@"))
            {
                int a2 = classifier.IndexOf('@');
                ext = "." + classifier.Substring(a2 + 1);
                classifier = classifier.Substring(0, a2);
            }

            string fileName = $"{artifact}-{version}";
            if (!string.IsNullOrEmpty(classifier)) fileName += "-" + classifier;
            fileName += ext;

            return $"{group}/{artifact}/{version}/{fileName}";
        }

        protected void PrepareNatives(
            List<Dictionary<string, object>> libs, string minecraftDir, string nativesDir)
        {
            if (Directory.Exists(nativesDir))
            {
                try { Directory.Delete(nativesDir, true); }
                catch (Exception ex)
                {
                    App.AppLog.RecordCaught(ex, "PrepareNatives 清理旧 natives 目录失败: " + nativesDir);
                    recordLog(LogLevel.Warn,
                        $"[Natives] 无法清理旧 natives 目录（可能文件被占用），将继续尝试覆盖解压：{nativesDir}");
                }
            }
            try
            {
                Directory.CreateDirectory(nativesDir);
                Directory.CreateDirectory(Path.Combine(nativesDir, "java"));
                Directory.CreateDirectory(Path.Combine(nativesDir, "jna"));
                Directory.CreateDirectory(Path.Combine(nativesDir, "lwjgl"));
                Directory.CreateDirectory(Path.Combine(nativesDir, "netty"));
            }
            catch (Exception ex)
            {
                App.AppLog.RecordCaught(ex, "PrepareNatives 创建 natives 目录失败: " + nativesDir);
                throw new IOException("创建 natives 目录失败：" + nativesDir + " — " + ex.Message, ex);
            }

            int extracted = 0;
            string libDir = Path.Combine(minecraftDir, "libraries");

            foreach (var lib in libs)
            {
                string libName = lib.ContainsKey("name") ? Convert.ToString(lib["name"]) : "(未命名库)";
                try
                {
                if (lib.ContainsKey("downloads"))
                {
                    var dl = lib["downloads"] as Dictionary<string, object>;
                    if (dl != null && dl.ContainsKey("classifiers"))
                    {
                        var classifiers = dl["classifiers"] as Dictionary<string, object>;
                        if (classifiers != null)
                        {
                            foreach (var kv in classifiers)
                            {
                                string key = kv.Key;
                                if (!key.Contains("windows")) continue;

                                var native = kv.Value as Dictionary<string, object>;
                                if (native == null || !native.ContainsKey("path")) continue;

                                string full = Path.Combine(libDir, Convert.ToString(native["path"]));
                                extracted += ExtractNativeJar(full, nativesDir);
                            }
                        }
                        continue;
                    }
                }

                if (IsNativeLibrary(lib))
                {
                    var dl = lib.ContainsKey("downloads")
                        ? lib["downloads"] as Dictionary<string, object>
                        : null;
                    var art = dl != null && dl.ContainsKey("artifact")
                        ? dl["artifact"] as Dictionary<string, object>
                        : null;

                    if (art != null && art.ContainsKey("path"))
                    {
                        string full = Path.Combine(libDir, Convert.ToString(art["path"]));
                        extracted += ExtractNativeJar(full, nativesDir);
                    }
                }
                }
                catch (Exception ex)
                {
                    App.AppLog.RecordCaught(ex, "PrepareNatives 处理库失败: " + libName);
                    throw new IOException("解压 natives 失败（库: " + libName + "）：" + ex.Message, ex);
                }
            }
            if (extracted == 0)
            {
                recordLog(LogLevel.Warn,
                    "[Natives] 当前版本 JSON 未提供可用的 Windows native classifiers，尝试从其他已安装版本的 JSON 恢复 native 库...");
                try { extracted = ExtractFallbackNatives(libs, minecraftDir, nativesDir); }
                catch (Exception ex) { RecordCaught(ex, "PrepareNatives 恢复 native 库失败"); }
            }
            recordLog(LogLevel.Info, $"[Natives] 已解压 {extracted} 个文件到 {nativesDir}");
            if (extracted == 0)
            {
                string message = "没有从任何 native 库中解压出文件（natives 为空）：" + nativesDir;
                recordLog(LogLevel.Error, "[Natives] " + message);
                throw new InvalidOperationException(message + "。请检查版本 JSON 的 native 库和 libraries 文件是否完整。");
            }
        }

        /// <summary>
        /// 兼容旧版 Forge/NeoForge 合并 JSON 丢失 LWJGL native classifiers 的存档：
        /// 从其他已安装版本（一般是同版本原版 JSON）中查找同名库的 Windows native classifiers 并解压。
        /// 不修改版本 JSON，仅作为启动时的自动恢复。
        /// </summary>
        private int ExtractFallbackNatives(List<Dictionary<string, object>> libs, string minecraftDir, string nativesDir)
        {
            int extracted = 0;
            try
            {
                string versionsDir = Path.Combine(minecraftDir, "versions");
                if (!Directory.Exists(versionsDir)) return 0;
                var wanted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var lib in libs)
                {
                    if (lib == null || !lib.ContainsKey("name")) continue;
                    string n = Convert.ToString(lib["name"]);
                    if (!string.IsNullOrEmpty(n)) wanted.Add(n);
                }
                if (wanted.Count == 0) return 0;

                var usedJars = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var serializer = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
                foreach (var dir in Directory.GetDirectories(versionsDir))
                {
                    string versionId = Path.GetFileName(dir);
                    string jsonPath = Path.Combine(dir, versionId + ".json");
                    if (!File.Exists(jsonPath)) continue;
                    try
                    {
                        var root = serializer.Deserialize<Dictionary<string, object>>(File.ReadAllText(jsonPath));
                        if (root == null) continue;
                        var libraries = root.ContainsKey("libraries") ? root["libraries"] as ArrayList : null;
                        if (libraries == null) continue;
                        foreach (var item in libraries)
                        {
                            var lib = item as Dictionary<string, object>;
                            if (lib == null || !lib.ContainsKey("name")) continue;
                            string name = Convert.ToString(lib["name"]);
                            if (string.IsNullOrEmpty(name) || !wanted.Contains(name)) continue;
                            var downloads = lib.ContainsKey("downloads")
                                ? lib["downloads"] as Dictionary<string, object> : null;
                            if (downloads == null) continue;
                            var classifiers = downloads.ContainsKey("classifiers")
                                ? downloads["classifiers"] as Dictionary<string, object> : null;
                            if (classifiers == null) continue;
                            foreach (var kv in classifiers)
                            {
                                if (kv.Key.IndexOf("windows", StringComparison.OrdinalIgnoreCase) < 0) continue;
                                var native = kv.Value as Dictionary<string, object>;
                                if (native == null || !native.ContainsKey("path")) continue;
                                string relative = Convert.ToString(native["path"]);
                                if (string.IsNullOrEmpty(relative)) continue;
                                string full = Path.Combine(minecraftDir, "libraries", relative.Replace('/', '\\'));
                                if (!File.Exists(full) || !usedJars.Add(Path.GetFullPath(full))) continue;
                                try
                                {
                                    int count = ExtractNativeJar(full, nativesDir);
                                    if (count > 0)
                                    {
                                        extracted += count;
                                        recordLog(LogLevel.Info,
                                            $"[Natives] 已从版本 {versionId} 的 JSON 恢复 native 库: {name} [{kv.Key}] -> {count} 个文件");
                                    }
                                }
                                catch (Exception ex)
                                {
                                    RecordCaught(ex, "PrepareNatives 解压备用 native 库失败: " + full);
                                }
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        RecordCaught(ex, "PrepareNatives 读取备用版本 JSON 失败: " + jsonPath);
                    }
                }
            }
            catch (Exception ex)
            {
                RecordCaught(ex, "PrepareNatives 扫描备用版本目录失败");
            }
            return extracted;
        }

        private int ExtractNativeJar(string jarPath, string nativesDir)
        {
            if (!File.Exists(jarPath))
            {
                recordLog(LogLevel.Warn, "[Natives] native 库文件不存在，跳过: " + jarPath);
                return 0;
            }

            int count = 0;
            try
            {
                using (var fs = File.OpenRead(jarPath))
                using (var zip = new ZipArchive(fs, ZipArchiveMode.Read))
                {
                    foreach (var entry in zip.Entries)
                    {
                        if (string.IsNullOrEmpty(entry.Name)) continue;
                        if (entry.FullName.StartsWith("META-INF")) continue;

                        string dest = Path.Combine(nativesDir,
                            entry.FullName.Replace('/', Path.DirectorySeparatorChar));
                        string destDir = Path.GetDirectoryName(dest);
                        if (!Directory.Exists(destDir))
                            Directory.CreateDirectory(destDir);

                        entry.ExtractToFile(dest, true);
                        count++;
                    }
                }
            }
            catch (Exception ex)
            {
                App.AppLog.RecordCaught(ex, "ExtractNativeJar 解压失败: " + jarPath + " -> " + nativesDir);
                throw new IOException("解压 native 库失败：" + jarPath + " — " + ex.Message, ex);
            }
            return count;
        }

        protected string GetMainClass(Dictionary<string, object> root)
        {
            if (root.ContainsKey("mainClass"))
            {
                string mc = Convert.ToString(root["mainClass"]);
                if (!string.IsNullOrEmpty(mc)) return mc;
            }
            throw new Exception("版本 JSON 缺少 mainClass");
        }

        protected string GetAssetIndexId(Dictionary<string, object> root, string minecraftDir)
        {
            if (root.ContainsKey("assetIndex"))
            {
                var ai = root["assetIndex"] as Dictionary<string, object>;
                if (ai != null && ai.ContainsKey("id"))
                    return Convert.ToString(ai["id"]);
            }
            return "legacy";
        }

        protected void AddJvmArgsFromJson(
    List<string> cmd, Dictionary<string, object> root,
    LaunchContext context, string nativesDir)
        {
            if (!root.ContainsKey("arguments")) return;
            var argsObj = root["arguments"] as Dictionary<string, object>;
            if (argsObj == null || !argsObj.ContainsKey("jvm")) return;

            var jvmList = argsObj["jvm"] as ArrayList;
            if (jvmList == null) return;

            string libDir = Path.Combine(context.MinecraftDir, "libraries");
            string classpathSep = ";";

            for (int i = 0; i < jvmList.Count; i++)
            {
                var item = jvmList[i];

                string arg = null;
                if (item is string s)
                    arg = s;
                else if (item is Dictionary<string, object> dict)
                {
                    if (!ShouldIncludeJvmArg(dict)) continue;
                    if (dict.ContainsKey("value"))
                    {
                        var val = dict["value"];
                        if (val is string vs)
                            arg = vs;
                        else if (val is ArrayList list)
                        {
                            foreach (var sub in list)
                            {
                                if (sub is string subStr)
                                    cmd.Add(ReplaceJvmPlaceholders(subStr,
                                        context, root, libDir, nativesDir, classpathSep));
                            }
                            continue;
                        }
                    }
                }

                if (string.IsNullOrEmpty(arg)) continue;

                // -cp / -classpath / --class-path：由 BuildClasspathEntries 统一处理，
                // 这里跳过它及后面紧跟的路径参数
                if (arg == "-cp" || arg == "-classpath" || arg == "--class-path")
                {
                    if (i + 1 < jvmList.Count && jvmList[i + 1] is string next
                        && !next.StartsWith("-"))
                        i++;
                    continue;
                }

                // java.library.path 由外部统一追加，避免重复
                if (arg.StartsWith("-Djava.library.path", StringComparison.OrdinalIgnoreCase))
                    continue;

                cmd.Add(ReplaceJvmPlaceholders(arg, context, root, libDir, nativesDir, classpathSep));
            }
        }

        protected static bool ShouldIncludeJvmArg(Dictionary<string, object> dict)
        {
            if (!dict.ContainsKey("rules")) return true;
            var rules = dict["rules"] as ArrayList;
            if (rules == null) return true;

            bool allowed = false;
            foreach (var r in rules)
            {
                var rule = r as Dictionary<string, object>;
                if (rule == null) continue;
                string action = rule.ContainsKey("action")
                    ? Convert.ToString(rule["action"]) : "allow";

                bool applies = true;
                if (rule.ContainsKey("os"))
                {
                    var osRule = rule["os"] as Dictionary<string, object>;
                    if (osRule != null && osRule.ContainsKey("name"))
                    {
                        string ruleOs = Convert.ToString(osRule["name"]);
                        bool isWin = Environment.OSVersion.Platform == PlatformID.Win32NT;
                        bool match = (ruleOs == "windows" && isWin) ||
                                     (ruleOs != "windows" && !isWin);
                        if (!match) applies = false;
                    }
                }
                if (applies) allowed = (action == "allow");
            }
            return allowed;
        }

        protected string ReplaceJvmPlaceholders(
    string s, LaunchContext context, Dictionary<string, object> root,
    string libDir, string nativesDir, string cpSep)
        {
            if (string.IsNullOrEmpty(s)) return s;

            string assetsRoot = Path.Combine(context.MinecraftDir, "assets");
            string assetIndexId = GetAssetIndexId(root, context.MinecraftDir);

            return s
                .Replace("${library_directory}", libDir)
                .Replace("${libraries_directory}", libDir)
                .Replace("${natives_directory}", nativesDir ?? "")
                .Replace("${launcher_name}", "LaunchMinecraft")
                .Replace("${launcher_version}", "1.0")
                .Replace("${classpath_separator}", cpSep)
                .Replace("${version_name}", context.VersionName)
                .Replace("${game_directory}", context.GetGameDir())
                .Replace("${assets_root}", assetsRoot)
                .Replace("${assets_index_name}", assetIndexId)
                .Replace("${auth_player_name}", context.Username)
                .Replace("${auth_uuid}", context.Uuid)
                .Replace("${auth_access_token}", context.AccessToken)
                .Replace("${auth_session}", context.AccessToken)
                .Replace("${user_type}", context.UserType)
                .Replace("${user_properties}", "{}")
                .Replace("${version_type}", "release")
                .Replace("${clientid}", "0")
                .Replace("${auth_xuid}", "")
                .Replace("${resolution_width}", context.Width.ToString())
                .Replace("${resolution_height}", context.Height.ToString());
        }

        protected void AppendServerGameArgs(
            List<string> cmd, LaunchContext context, Dictionary<string, object> root)
        {
            cmd.Add("nogui");
        }

        protected void AddGameArgs(
            List<string> cmd, LaunchContext context, Dictionary<string, object> root)
        {
            string assetIndexId = GetAssetIndexId(root, context.MinecraftDir);

            if (root.ContainsKey("arguments"))
            {
                var argsObj = root["arguments"] as Dictionary<string, object>;
                if (argsObj != null && argsObj.ContainsKey("game"))
                {
                    var gameList = argsObj["game"] as ArrayList;
                    if (gameList != null)
                    {
                        foreach (var item in gameList)
                        {
                            if (item is string s)
                            {
                                cmd.Add(ReplaceGamePlaceholders(s, context, assetIndexId));
                            }
                            else if (item is Dictionary<string, object> dict)
                            {
                                if (!ShouldIncludeJvmArg(dict)) continue;
                                if (dict.ContainsKey("value"))
                                {
                                    var val = dict["value"];
                                    if (val is string vs)
                                        cmd.Add(ReplaceGamePlaceholders(vs, context, assetIndexId));
                                    else if (val is ArrayList list)
                                    {
                                        foreach (var sub in list)
                                            if (sub is string subStr)
                                                cmd.Add(ReplaceGamePlaceholders(subStr, context, assetIndexId));
                                    }
                                }
                            }
                        }
                        return;
                    }
                }
            }

            if (root.ContainsKey("minecraftArguments"))
            {
                string mcArgs = Convert.ToString(root["minecraftArguments"]);
                foreach (var raw in mcArgs.Split(' '))
                {
                    string s = raw.Trim();
                    if (s.Length == 0) continue;
                    cmd.Add(ReplaceGamePlaceholders(s, context, assetIndexId));
                }
                if (!mcArgs.Contains("--width"))
                {
                    cmd.Add("--width"); cmd.Add(context.Width.ToString());
                    cmd.Add("--height"); cmd.Add(context.Height.ToString());
                }
                return;
            }

            AppendFallbackGameArgs(cmd, context, assetIndexId);
        }

        private void AppendFallbackGameArgs(
            List<string> cmd, LaunchContext context, string assetIndexId)
        {
            cmd.Add("--username"); cmd.Add(context.Username);
            cmd.Add("--version"); cmd.Add(context.VersionName);
            cmd.Add("--gameDir"); cmd.Add(context.GetGameDir());
            cmd.Add("--assetsDir"); cmd.Add(Path.Combine(context.MinecraftDir, "assets"));
            cmd.Add("--assetIndex"); cmd.Add(assetIndexId);
            cmd.Add("--uuid"); cmd.Add(context.Uuid);
            cmd.Add("--accessToken"); cmd.Add(context.AccessToken);
            cmd.Add("--userType"); cmd.Add(context.UserType);
            cmd.Add("--width"); cmd.Add(context.Width.ToString());
            cmd.Add("--height"); cmd.Add(context.Height.ToString());
        }

        protected string ReplaceGamePlaceholders(
            string s, LaunchContext context, string assetIndexId)
        {
            if (string.IsNullOrEmpty(s)) return s;
            return s
                .Replace("${auth_player_name}", context.Username)
                .Replace("${version_name}", context.VersionName)
                .Replace("${game_directory}", context.GetGameDir())
                .Replace("${assets_root}", Path.Combine(context.MinecraftDir, "assets"))
                .Replace("${assets_index_name}", assetIndexId)
                .Replace("${auth_uuid}", context.Uuid)
                .Replace("${auth_access_token}", context.AccessToken)
                .Replace("${auth_session}", context.AccessToken)
                .Replace("${user_type}", context.UserType)
                .Replace("${user_properties}", "{}")
                .Replace("${version_type}", "release")
                .Replace("${launcher_name}", "LaunchMinecraft")
                .Replace("${launcher_version}", "1.0")
                .Replace("${natives_directory}", context.GetNativesDir())
                .Replace("${library_directory}", Path.Combine(context.MinecraftDir, "libraries"))
                .Replace("${resolution_width}", context.Width.ToString())
                .Replace("${resolution_height}", context.Height.ToString())
                .Replace("${quickPlayPath}", "")
                .Replace("${quickPlaySingleplayer}", "")
                .Replace("${quickPlayMultiplayer}", "")
                .Replace("${quickPlayRealms}", "")
                .Replace("${clientid}", "0")
                .Replace("${auth_xuid}", "")
                .Replace("${classpath}", "");
        }

        protected static string GetOsName()
        {
            var p = Environment.OSVersion.Platform;
            if (p == PlatformID.Win32NT || p == PlatformID.Win32Windows)
                return "windows";
            return "linux";
        }

        /// <summary>把用户在设置里填写的附加 JVM 参数追加到 Java 命令行。</summary>
        private static void AppendUserJvmArgs(List<string> cmd, LaunchContext context)
        {
            if (cmd == null || context == null || string.IsNullOrWhiteSpace(context.ExtraJvmArgs)) return;

            var tokens = SplitCommandLine(context.ExtraJvmArgs);
            foreach (var token in tokens)
            {
                if (string.IsNullOrEmpty(token)) continue;
                // 自动管理离线皮肤 Agent 后，旧的 Settings.json 手动 -javaagent 参数
                // 若继续保留会和自动注入重复加载同一个 JAR，因此只过滤指向 skin-agent.jar 的项。
                if (!context.IsServer && IsManagedSkinAgentArgument(token))
                {
                    recordLog(LogLevel.Info,
                        "[JavaAgent] 忽略手动配置的旧皮肤 Agent 参数，改由启动器自动管理注入");
                    continue;
                }
                cmd.Add(token);
            }
        }

        private static bool IsManagedSkinAgentArgument(string token)
        {
            return !string.IsNullOrEmpty(token)
                && token.StartsWith("-javaagent:", StringComparison.OrdinalIgnoreCase)
                && token.IndexOf("skin-agent.jar", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>
        /// 强制为所有 Java 客户端启动注入离线皮肤 Agent。下载失败且没有本地可用 JAR 时取消启动。
        /// </summary>
        private static void AppendJavaAgentJvmArgs(List<string> cmd, LaunchContext context)
        {
            if (cmd == null || context == null || context.IsServer) return;

            try
            {
                string jarPath = JavaAgentService.EnsureReadyForLaunch(context.JavaPath);
                if (string.IsNullOrEmpty(jarPath))
                    throw new InvalidOperationException("Java Agent 不可用");

                Role role = JavaAgentService.FindRoleForAccount(context.Uuid);
                string skinPath = JavaAgentService.ResolveRoleSkinPath(role);
                string capePath = JavaAgentService.ResolveRoleCapePath(role);
                string argument = JavaAgentService.BuildAgentJvmArgument(
                    jarPath, JavaAgentService.RuntimeCacheDirectory, skinPath, capePath);
                cmd.Add(argument);

                recordLog(LogLevel.Info,
                    "[JavaAgent] 已自动注入离线皮肤 Agent；缓存目录: "
                    + JavaAgentService.RuntimeCacheDirectory
                    + "；皮肤: " + (skinPath ?? "(未提供)")
                    + "；披风: " + (capePath ?? "(未提供)"));
            }
            catch (Exception ex)
            {
                recordLog(LogLevel.Warn, "[JavaAgent] 自动注入失败，已取消启动: " + ex.Message);
                throw new InvalidOperationException(
                    "强制离线皮肤 Agent 不可用，已取消 Java 客户端启动：" + ex.Message, ex);
            }
        }

        private static List<string> SplitCommandLine(string line)
        {
            var args = new List<string>();
            if (string.IsNullOrEmpty(line)) return args;

            var current = new StringBuilder();
            bool inQuotes = false;
            bool hasToken = false;

            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];

                if (c == '"')
                {
                    inQuotes = !inQuotes;
                    hasToken = true;
                    continue;
                }

                if (char.IsWhiteSpace(c) && !inQuotes)
                {
                    if (hasToken || current.Length > 0)
                    {
                        args.Add(current.ToString());
                        current.Clear();
                        hasToken = false;
                    }
                    continue;
                }

                current.Append(c);
                hasToken = true;
            }

            if (hasToken || current.Length > 0) args.Add(current.ToString());
            return args;
        }

        /// <summary>
        /// 自动设置游戏语言：开启时若游戏目录下没有 options.txt，则新建并写入
        /// lang:&lt;启动器当前语言&gt;（zh-CN → zh_cn）；已有 options.txt 不会改动。
        /// </summary>
        private void EnsureAutoLanguage(LaunchContext context)
        {
            try
            {
                if (context == null || context.IsServer) return;
                if (!SettingsManager.GetAutoSetLanguage()) return;

                string gameDir = context.GetGameDir();
                if (string.IsNullOrEmpty(gameDir)) return;

                Directory.CreateDirectory(gameDir);
                string optionsPath = Path.Combine(gameDir, "options.txt");
                if (File.Exists(optionsPath)) return;

                string lang = Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Current ?? "zh-CN";
                lang = lang.Replace('-', '_').ToLowerInvariant();

                File.WriteAllText(optionsPath, "lang:" + lang + Environment.NewLine, new UTF8Encoding(false));
                recordLog(LogLevel.Info, $"[语言] 未找到 options.txt，已创建并写入 lang:{lang}: {optionsPath}");
            }
            catch (Exception ex)
            {
                recordLog(LogLevel.Warn, "[语言] 自动写入 options.txt 失败: " + ex.Message);
            }
        }

        private void ApplyProcessPriority(Process proc, string priority)
        {
            if (proc == null || string.IsNullOrEmpty(priority)) return;

            ProcessPriorityClass pc;
            switch (priority.Trim().ToLowerInvariant())
            {
                case "idle":
                case "low":
                    pc = ProcessPriorityClass.Idle;
                    break;
                case "belownormal":
                    pc = ProcessPriorityClass.BelowNormal;
                    break;
                case "normal":
                    return; // 系统默认，无需额外设置
                case "abovenormal":
                    pc = ProcessPriorityClass.AboveNormal;
                    break;
                case "high":
                    pc = ProcessPriorityClass.High;
                    break;
                default:
                    return;
            }

            try
            {
                proc.PriorityClass = pc;
                recordLog(LogLevel.Info, $"[{LoaderName}] 已设置游戏进程优先级: {pc}");
            }
            catch (Exception ex)
            {
                recordLog(LogLevel.Warn, $"[{LoaderName}] 设置游戏进程优先级失败: {ex.Message}");
            }
        }

        protected void StartProcess(List<string> cmd, LaunchContext context)
        {
            string argsStr = BuildArgumentString(cmd);

            var psi = new ProcessStartInfo
            {
                FileName = cmd[0],
                Arguments = argsStr,
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = context.GetGameDir(),

                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = GetGameOutputEncoding(),
                StandardErrorEncoding = GetGameOutputEncoding(),
            };

            var proc = new Process { StartInfo = psi };

            bool windowReported = false;
            bool runningReported = false;

            proc.OutputDataReceived += (s, e) =>
            {
                if (e.Data == null) return;
                Console.WriteLine(e.Data);
                Report(context, LaunchPhase.LogOutput, e.Data);

                if (!windowReported)
                {
                    windowReported = true;
                    Report(context, LaunchPhase.WaitingWindow, "等待游戏窗口出现...");
                }

                if (!runningReported && IsRunningSignal(e.Data))
                {
                    runningReported = true;
                    Report(context, LaunchPhase.Running, "正在运行");
                }
            };
            proc.ErrorDataReceived += (s, e) =>
            {
                if (e.Data != null) Console.Error.WriteLine(e.Data);
                Report(context, LaunchPhase.LogOutput, e.Data);
            };

            try
            {
                Report(context, LaunchPhase.StartingProcess, "启动进程...");

                proc.Start();
                proc.StandardInput.Close();
                proc.BeginOutputReadLine();
                proc.BeginErrorReadLine();

                ApplyProcessPriority(proc, context.ProcessPriority);

                recordLog(LogLevel.Info, $"[{LoaderName}] 进程已启动，PID = {proc.Id}");
                recordLog(LogLevel.Info, $"[{LoaderName}] 等待 Java 退出...");

                proc.WaitForExit();
                proc.WaitForExit(int.MaxValue);

                recordLog(LogLevel.Info, $"[{LoaderName}] Java 进程已退出，退出码 {proc.ExitCode}");
                context.ExitCode = proc.ExitCode;
                GameLauncher.LastExitCode = proc.ExitCode;

                if (!runningReported && proc.ExitCode != 0)
                {
                    Report(context, LaunchPhase.Failed,
                        $"启动失败（退出码 {proc.ExitCode}）");
                }
                else if (!runningReported)
                {
                    // 用户在加载界面出现前主动关闭窗口，Java 正常退出（退出码 0），不是启动失败。
                    Report(context, LaunchPhase.Stopped, "游戏已退出");
                }
                else
                {
                    Report(context, LaunchPhase.Stopped, "游戏已退出");
                }
            }
            catch (Exception ex)
            {
                App.AppLog.RecordCaught(ex, "StartProcess failed: loader=" + LoaderName +
                    ", java=" + (cmd != null && cmd.Count > 0 ? cmd[0] : "(none)") +
                    ", gameDir=" + context.GetGameDir());
                Report(context, LaunchPhase.Failed, "启动失败：" + ex.Message);
                throw new Exception($"启动进程失败：{ex.Message}", ex);
            }
        }

        private static string BuildArgumentString(List<string> cmd)
        {
            var sb = new StringBuilder();
            for (int i = 1; i < cmd.Count; i++)
            {
                if (sb.Length > 0) sb.Append(' ');
                string a = cmd[i];
                if (a.Contains(" ") && !a.StartsWith("\""))
                    a = "\"" + a + "\"";
                sb.Append(a);
            }
            return sb.ToString();
        }

        /// <summary>游戏输出按 GBK 解码；系统缺少 936 代码页时回退 UTF-8 并记录异常，不能因此启动失败。</summary>
        private static Encoding GetGameOutputEncoding()
        {
            try { return Encoding.GetEncoding(936); }
            catch (Exception ex)
            {
                App.AppLog.RecordCaught(ex, "GetGameOutputEncoding: 无法获取 GBK(936) 编码，回退 UTF-8");
                return Encoding.UTF8;
            }
        }

        /// <summary>
        /// 生成可写入日志的完整命令行。正版（Microsoft/msa）账号的 --uuid 与 --accessToken
        /// 的值替换为 xxx；accessToken 无论何种账号都替换，避免意外泄露登录令牌。
        /// </summary>
        private static string MaskSensitiveCommandLine(List<string> cmd, LaunchContext context)
        {
            if (cmd == null) return "";
            bool licensed = context != null && !string.IsNullOrEmpty(context.UserType) &&
                (string.Equals(context.UserType, "msa", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(context.UserType, "microsoft", StringComparison.OrdinalIgnoreCase));
            var masked = new List<string>(cmd.Count);
            for (int i = 0; i < cmd.Count; i++)
            {
                string a = cmd[i] ?? "";
                bool isUuid = string.Equals(a, "--uuid", StringComparison.OrdinalIgnoreCase);
                bool isToken = string.Equals(a, "--accessToken", StringComparison.OrdinalIgnoreCase);
                if ((isUuid && licensed) || isToken)
                {
                    masked.Add(a);
                    if (i + 1 < cmd.Count) { masked.Add("xxx"); i++; }
                    else masked.Add("xxx");
                    continue;
                }
                if (licensed && a.StartsWith("--uuid=", StringComparison.OrdinalIgnoreCase))
                {
                    masked.Add("--uuid=xxx");
                    continue;
                }
                if (a.StartsWith("--accessToken=", StringComparison.OrdinalIgnoreCase))
                {
                    masked.Add("--accessToken=xxx");
                    continue;
                }
                masked.Add(a.Contains(" ") ? "\"" + a + "\"" : a);
            }
            return string.Join(" ", masked.ToArray());
        }

        protected static void RemoveQuickPlayArgs(List<string> cmd)
        {
            string[] keys = {
                "--quickPlayPath",
                "--quickPlaySingleplayer",
                "--quickPlayMultiplayer",
                "--quickPlayRealms"
            };

            for (int i = 0; i < cmd.Count; i++)
            {
                bool hit = false;
                foreach (var k in keys)
                {
                    if (cmd[i] == k) { hit = true; break; }
                }
                if (!hit) continue;

                if (i + 1 < cmd.Count) cmd.RemoveAt(i + 1);
                cmd.RemoveAt(i);
                i--;
            }
        }

        protected static void RunBatHidden(
            string workingDir, string batPath, string javaBaseDir = null)
        {
            var psi = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = "/c \"" + batPath + "\"",
                WorkingDirectory = workingDir,
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
                RedirectStandardOutput = false,
                RedirectStandardError = false,
                RedirectStandardInput = false,
            };

            string javaBin = ResolveJavaBinDir(javaBaseDir);
            if (!string.IsNullOrEmpty(javaBin))
            {
                string oldPath = psi.EnvironmentVariables.ContainsKey("PATH")
                    ? psi.EnvironmentVariables["PATH"]
                    : (Environment.GetEnvironmentVariable("PATH") ?? "");

                psi.EnvironmentVariables["PATH"] = javaBin + ";" + oldPath;

                string javaHome = Path.GetDirectoryName(javaBin);
                if (!string.IsNullOrEmpty(javaHome))
                    psi.EnvironmentVariables["JAVA_HOME"] = javaHome;

                recordLog(LogLevel.Info, $"[Java] run.bat 使用 Java bin: {javaBin}");
            }

            try
            {
                var proc = Process.Start(psi);
                recordLog(LogLevel.Info, $"[run.bat] 已启动 PID = {proc?.Id}，脚本: {batPath}");
            }
            catch (Exception ex)
            {
                throw new Exception($"运行启动脚本失败：{batPath} - {ex.Message}", ex);
            }
        }

        private static string ResolveJavaBinDir(string javaBaseDir)
        {
            if (string.IsNullOrEmpty(javaBaseDir) || !Directory.Exists(javaBaseDir))
                return null;

            if (File.Exists(Path.Combine(javaBaseDir, "bin", "javaw.exe")))
                return Path.Combine(javaBaseDir, "bin");

            try
            {
                foreach (var sub in Directory.GetDirectories(javaBaseDir))
                {
                    if (File.Exists(Path.Combine(sub, "bin", "javaw.exe")))
                        return Path.Combine(sub, "bin");
                }
            }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Launch Minecraft/LoaderLauncher.cs:1808");
 }

            return null;
        }

        protected static bool IsForgeOrNeoForgeRunBat(string batPath)
        {
            if (string.IsNullOrEmpty(batPath) || !File.Exists(batPath))
                return false;

            try
            {
                string content = File.ReadAllText(batPath);

                bool hasUserJvm =
                    content.IndexOf("user_jvm_args.txt", StringComparison.OrdinalIgnoreCase) >= 0;

                bool hasForgeOrNeo =
                    content.IndexOf("minecraftforge", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    content.IndexOf("neoforged", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    content.IndexOf("forge-", StringComparison.OrdinalIgnoreCase) >= 0;

                return hasUserJvm && hasForgeOrNeo;
            }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Launch Minecraft/LoaderLauncher.cs:1832");

                return false;
            }
        }

        // ============================================================
        //   Java 解析 + 自动下载决策
        //   ⚠ 注意：本方法可能阻塞（弹窗等待 / 下载安装），
        //     调用 Launch() 时应放在后台线程，避免冻结 UI。
        // ============================================================
        private string ResolveJavaWithDownload(int requiredMajor, string javaBaseDir)
        {
            var result = JavaLocator.FindOrNull(requiredMajor, javaBaseDir);

            // ── 情况 1：一个 Java 都没有 → 静默直接下载 ──
            if (result == null)
            {
                recordLog(LogLevel.Warn,
                    $"[Java] 未找到任何 Java，自动下载 Java {requiredMajor}...");
                DownloadJavaRuntime(requiredMajor);
                return JavaLocator.Find(requiredMajor, javaBaseDir);
            }

            // ── 情况 2：精确匹配 → 直接用 ──
            if (result.IsExact)
            {
                recordLog(LogLevel.Info,
                    $"[Java] 精确匹配 Java {requiredMajor}: {result.Path}");
                return result.Path;
            }

            // ── 情况 3：有 Java 但版本不精确 → 弹窗询问 ──
            recordLog(LogLevel.Warn,
                $"[Java] 未找到 Java {requiredMajor}，" +
                $"发现 Java {result.ActualMajor}: {result.Path}");

            bool wantDownload = ShowJavaMismatchDialog(requiredMajor, result.ActualMajor);
            if (wantDownload)
            {
                DownloadJavaRuntime(requiredMajor);
                return JavaLocator.Find(requiredMajor, javaBaseDir);
            }

            recordLog(LogLevel.Warn,
                $"[Java] 用户选择继续使用 Java {result.ActualMajor}（可能不稳定）");
            return result.Path;
        }

        /// <summary>
        /// 调用 JavaDownloader 下载指定大版本 Java 到 App.javaPath。
        /// 同步阻塞，调用方需确保在非 UI 线程执行。
        /// </summary>
        private void DownloadJavaRuntime(int major)
        {
            string installPath = null;
            try { installPath = App.javaPath; } catch (Exception __jclEx) {
    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Launch Minecraft/LoaderLauncher.cs:1888");
 }
            if (string.IsNullOrEmpty(installPath))
                installPath = App.javaPath;

            recordLog(LogLevel.Info, $"[Java] 开始下载 Java {major} → {installPath}");

            int rc = JavaDownloader.Run(major, installPath);
            if (rc != 0)
                throw new Exception(
                    $"Java {major} 下载/安装失败（返回码 {rc}），请检查网络后重试");

            recordLog(LogLevel.Info, $"[Java] Java {major} 下载/安装完成");
        }

        /// <summary>
        /// Java 版本不匹配弹窗。
        /// 内部会切到 UI 线程执行 MessageBox，调用方无需关心线程。
        /// 无 Application 上下文时默认返回 true（下载）。
        /// </summary>
        private bool ShowJavaMismatchDialog(int requiredMajor, int actualMajor)
        {
            string msg;
            if (actualMajor > requiredMajor)
            {
                msg = $"启动该版本至少需要 Java {requiredMajor}，\n" +
                      $"虽然你安装了 Java {actualMajor}，但是仍有可能出现未知的错误。\n\n" +
                      $"是否为您下载 Java {requiredMajor}？";
            }
            else if (actualMajor == requiredMajor)
            {
                // 理论不会进来，防御性写法
                return true;
            }
            else
            {
                msg = $"启动该版本至少需要 Java {requiredMajor}，\n" +
                      $"但你目前只安装了 Java {actualMajor}，很可能无法正常启动。\n\n" +
                      $"是否为您下载 Java {requiredMajor}？";
            }

            try
            {
                var app = System.Windows.Application.Current;
                if (app != null && app.Dispatcher != null)
                {
                    return app.Dispatcher.Invoke(() =>
                        EmbeddedDialogHost.Confirm("Java 版本提示", msg));
                }

                // 没有 Application（例如控制台单元测试）→ 默认下载
                recordLog(LogLevel.Warn, "[Java] 无 UI 上下文，默认自动下载");
                return true;
            }
            catch (Exception ex)
            {
                recordLog(LogLevel.Warn, $"[Java] 弹窗失败，默认自动下载: {ex.Message}");
                return true;
            }
        }
    }

    // ============================================================
    //   Java 探测结果（供 ResolveJavaWithDownload 使用）
    // ============================================================
    internal class JavaSearchResult
    {
        public string Path;                  // 选中的 javaw.exe
        public int ActualMajor;              // 实际主版本
        public bool IsExact;                 // 是否精确匹配 requiredMajor
        public List<int> AllMajors = new List<int>();  // 探测到的所有版本（去重由候选去重保证）
    }

    internal static class JavaLocator
    {
        public class JavaCandidate
        {
            public string Path;
            public int Major;
        }

        private static List<string> LoadImportedJavaHomes()
        {
            try { return SettingsManager.GetJavaPaths(); }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Launch Minecraft/LoaderLauncher.cs:1971");
 return new List<string>(); }
        }

        /// <summary>
        /// 返回所有可用的 Java 候选（javaw.exe 路径 + 主版本），用于设置页展示。
        /// 来源：内置目录 + 用户指定目录（可选）+ 注册表。
        /// </summary>
        public static List<JavaCandidate> GetAllCandidates(string javaBaseDir = null)
        {
            var candidates = new List<JavaCandidate>();

            // 1) 内置 Java：Launcher Setting\Java\{任意子目录}\bin\javaw.exe
            try
            {
                string root = App.javaPath;
                if (Directory.Exists(root))
                {
                    foreach (var sub in Directory.GetDirectories(root))
                    {
                        string exe = Path.Combine(sub, "bin", "javaw.exe");
                        if (!File.Exists(exe)) continue;
                        int major = GetJavaMajorVersion(exe);
                        if (major > 0)
                            candidates.Add(new JavaCandidate { Path = exe, Major = major });
                    }
                }
            }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Launch Minecraft/LoaderLauncher.cs:1998");
 }

            // 2) 用户指定目录
            if (!string.IsNullOrEmpty(javaBaseDir) && Directory.Exists(javaBaseDir))
                ScanJavaBaseDir(javaBaseDir, candidates);

            // 3) 注册表
            ScanAllRegistryPaths(candidates);

            // 去重
            var result = new List<JavaCandidate>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in candidates)
                if (seen.Add(c.Path)) result.Add(c);

            return result;
        }

        /// <summary>
        /// 查找 Java。
        /// 优先级：
        ///   1) 启动器内置：Launcher Setting\Java\{requiredMajor}\bin\javaw.exe
        ///   2) 用户指定 javaBaseDir 及它的一级子目录
        ///   3) 注册表（各种 JDK 发行版）
        /// 都找不到就抛异常，由 UI 层捕获后引导下载。
        /// </summary>
        public static string Find(int requiredMajor, string javaBaseDir)
        {
            var candidates = new List<JavaCandidate>();

            // 1) 内置 Java：先查 {requiredMajor} 子目录，再遍历其他子目录
            string builtInRoot = App.javaPath;
            string builtIn = Path.Combine(builtInRoot,
                                          requiredMajor.ToString(), "bin", "javaw.exe");
            if (File.Exists(builtIn) && GetJavaMajorVersion(builtIn) == requiredMajor)
            {
                recordLog(LogLevel.Info, $"[Java] 使用内置 Java {requiredMajor}: {builtIn}");
                return builtIn;
            }

            if (Directory.Exists(builtInRoot))
            {
                try
                {
                    foreach (var sub in Directory.GetDirectories(builtInRoot))
                    {
                        string exe = Path.Combine(sub, "bin", "javaw.exe");
                        if (!File.Exists(exe)) continue;
                        if (GetJavaMajorVersion(exe) != requiredMajor) continue;
                        recordLog(LogLevel.Info, $"[Java] 使用内置 Java {requiredMajor}: {exe}");
                        return exe;
                    }
                }
                catch (Exception __jclEx) {
                    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Launch Minecraft/LoaderLauncher.cs:2051");
 }
            }

            // 2) Settings.json 导入的
            foreach (var root in LoadImportedJavaHomes())
            {
                string exe = Path.Combine(root.TrimEnd('\\'), "bin", "javaw.exe");
                if (!File.Exists(exe)) continue;
                if (GetJavaMajorVersion(exe) != requiredMajor) continue;
                recordLog(LogLevel.Info, $"[Java] 使用导入的 Java {requiredMajor}: {exe}");
                return exe;
            }

            // 3) 用户指定目录
            if (!string.IsNullOrEmpty(javaBaseDir))
            {
                if (Directory.Exists(javaBaseDir))
                {
                    recordLog(LogLevel.Info, $"[Java] 从用户指定目录扫描: {javaBaseDir}");
                    ScanJavaBaseDir(javaBaseDir, candidates);

                    if (candidates.Count > 0)
                        recordLog(LogLevel.Info, $"[Java] 从指定目录找到 {candidates.Count} 个 Java");
                    else
                        recordLog(LogLevel.Info, $"[Java] 指定目录中未找到任何 Java，继续扫描注册表");
                }
                else
                {
                    recordLog(LogLevel.Info,
                        $"[Java] 警告: 指定目录不存在: {javaBaseDir}，继续扫描注册表");
                }
            }

            // 4) 注册表
            ScanAllRegistryPaths(candidates);

            if (candidates.Count == 0)
                throw new Exception(
                    $"未找到任何 Java 运行时（已扫描内置目录 + 指定目录 + 注册表）。\n" +
                    $"请通过启动器下载 Java {requiredMajor}（启动前会弹出提示），\n" +
                    $"或手动放置到：\n" +
                    $"  {Path.Combine(App.javaPath, requiredMajor.ToString())}\\bin\\javaw.exe");

            return PickBest(candidates, requiredMajor);
        }

        /// <summary>
        /// 只判断是否存在精确匹配 requiredMajor 的 Java（不返回路径）。
        /// 用于 UI 预检，避免"有 Java 8 但版本不精确"时误报。
        /// </summary>
        public static bool HasExact(int requiredMajor, string javaBaseDir)
        {
            try
            {
                // 1) 内置 Java：先查 {requiredMajor} 子目录，再遍历其他子目录
                string builtInRoot = App.javaPath;
                string builtIn = Path.Combine(builtInRoot,
                                              requiredMajor.ToString(), "bin", "javaw.exe");
                if (File.Exists(builtIn) && GetJavaMajorVersion(builtIn) == requiredMajor)
                    return true;

                if (Directory.Exists(builtInRoot))
                {
                    try
                    {
                        foreach (var sub in Directory.GetDirectories(builtInRoot))
                        {
                            string exe = Path.Combine(sub, "bin", "javaw.exe");
                            if (!File.Exists(exe)) continue;
                            if (GetJavaMajorVersion(exe) == requiredMajor) return true;
                        }
                    }
                    catch (Exception __jclEx) {
                        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Launch Minecraft/LoaderLauncher.cs:2123");
 }
                }

                // 2) Settings.json 导入的
                foreach (var root in LoadImportedJavaHomes())
                {
                    string exe = Path.Combine(root.TrimEnd('\\'), "bin", "javaw.exe");
                    if (File.Exists(exe) && GetJavaMajorVersion(exe) == requiredMajor)
                        return true;
                }

                // 3) 用户指定目录 + 注册表
                var candidates = new List<JavaCandidate>();

                if (!string.IsNullOrEmpty(javaBaseDir) && Directory.Exists(javaBaseDir))
                    ScanJavaBaseDir(javaBaseDir, candidates);

                ScanAllRegistryPaths(candidates);

                foreach (var c in candidates)
                    if (c.Major == requiredMajor) return true;

                return false;
            }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Launch Minecraft/LoaderLauncher.cs:2147");
 return false; }
        }

        /// <summary>
        /// 探测 Java（不抛异常）。供 BaseLoaderLauncher.ResolveJavaWithDownload 使用。
        /// 返回 null         → 完全没有可用 Java
        /// IsExact = true    → 有精确匹配 requiredMajor
        /// IsExact = false   → 只有其它版本（ActualMajor 为选中版本）
        /// </summary>
        public static JavaSearchResult FindOrNull(int requiredMajor, string javaBaseDir)
        {
            try
            {
                var candidates = new List<JavaCandidate>();

                // 1) 内置 Java：{requiredMajor} 子目录 + 其他子目录
                string builtInRoot = App.javaPath;
                string builtIn = Path.Combine(builtInRoot,
                                              requiredMajor.ToString(), "bin", "javaw.exe");
                if (File.Exists(builtIn))
                {
                    int actual = GetJavaMajorVersion(builtIn);
                    if (actual > 0)
                        candidates.Add(new JavaCandidate { Path = builtIn, Major = actual });
                }

                if (Directory.Exists(builtInRoot))
                {
                    try
                    {
                        foreach (var sub in Directory.GetDirectories(builtInRoot))
                        {
                            string exe = Path.Combine(sub, "bin", "javaw.exe");
                            if (!File.Exists(exe)) continue;
                            int actual = GetJavaMajorVersion(exe);
                            if (actual > 0)
                                candidates.Add(new JavaCandidate { Path = exe, Major = actual });
                        }
                    }
                    catch (Exception __jclEx) {
                        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Launch Minecraft/LoaderLauncher.cs:2186");
 }
                }

                // 1.5) Settings.json 导入的
                foreach (var root in LoadImportedJavaHomes())
                    TryAddCandidate(candidates, root);

                // 2) 用户指定目录
                if (!string.IsNullOrEmpty(javaBaseDir) && Directory.Exists(javaBaseDir))
                    ScanJavaBaseDir(javaBaseDir, candidates);

                // 3) 注册表
                ScanAllRegistryPaths(candidates);

                if (candidates.Count == 0) return null;

                var allMajors = new List<int>();
                foreach (var c in candidates) allMajors.Add(c.Major);
                allMajors.Sort();

                // 精确匹配优先
                foreach (var c in candidates)
                {
                    if (c.Major == requiredMajor)
                    {
                        return new JavaSearchResult
                        {
                            Path = c.Path,
                            ActualMajor = c.Major,
                            IsExact = true,
                            AllMajors = allMajors,
                        };
                    }
                }

                // 无精确匹配：优先"最小的更高版本"，否则"最接近的"
                JavaCandidate bestGreater = null;
                JavaCandidate bestClosest = null;
                foreach (var c in candidates)
                {
                    if (c.Major >= requiredMajor)
                        if (bestGreater == null || c.Major < bestGreater.Major)
                            bestGreater = c;

                    if (bestClosest == null ||
                        Math.Abs(c.Major - requiredMajor) <
                        Math.Abs(bestClosest.Major - requiredMajor))
                        bestClosest = c;
                }

                var chosen = bestGreater ?? bestClosest;
                if (chosen == null) return null;

                return new JavaSearchResult
                {
                    Path = chosen.Path,
                    ActualMajor = chosen.Major,
                    IsExact = false,
                    AllMajors = allMajors,
                };
            }
            catch (Exception ex)
            {
                recordLog(LogLevel.Warn, $"[Java] FindOrNull 异常: {ex.Message}");
                return null;
            }
        }

        // ============================================================
        //   用户指定目录扫描
        // ============================================================
        private static void ScanJavaBaseDir(string baseDir, List<JavaCandidate> list)
        {
            TryAddCandidate(list, baseDir);

            try
            {
                foreach (var subDir in Directory.GetDirectories(baseDir))
                    TryAddCandidate(list, subDir);
            }
            catch (Exception ex)
            {
                recordLog(LogLevel.Info, $"[Java] 扫描 {baseDir} 失败: {ex.Message}");
            }
        }

        // ============================================================
        //   注册表扫描
        // ============================================================
        private static void ScanAllRegistryPaths(List<JavaCandidate> list)
        {
            recordLog(LogLevel.Info, "[Java] 开始扫描注册表...");

            string[] javaSoftBasePaths = {
            @"SOFTWARE\JavaSoft\Java Development Kit",
            @"SOFTWARE\JavaSoft\Java Runtime Environment",
            @"SOFTWARE\JavaSoft\JDK",
            @"SOFTWARE\JavaSoft\JRE",
            @"SOFTWARE\JavaSoft\Java SE Development Kit",
            @"SOFTWARE\JavaSoft\Java SE Runtime Environment",
        };

            foreach (var basePath in javaSoftBasePaths)
                ScanRegistryKey(basePath, list, "JavaHome");

            string[] adoptiumPaths = {
            @"SOFTWARE\Eclipse Adoptium\JDK",
            @"SOFTWARE\Eclipse Adoptium\JRE",
            @"SOFTWARE\AdoptOpenJDK\JDK",
            @"SOFTWARE\AdoptOpenJDK\JRE",
            @"SOFTWARE\Eclipse Foundation\JDK",
            @"SOFTWARE\Eclipse Foundation\JRE",
        };

            foreach (var basePath in adoptiumPaths)
                ScanRegistryKeyWithMsiPath(basePath, list);

            string[] correttoPaths = {
            @"SOFTWARE\Amazon Corretto\JDK",
            @"SOFTWARE\Amazon Corretto\JRE",
            @"SOFTWARE\Amazon\Corretto\JDK",
            @"SOFTWARE\Amazon\Corretto\JRE",
        };

            foreach (var basePath in correttoPaths)
                ScanRegistryKeyWithMsiPath(basePath, list);

            ScanRegistryKey(@"SOFTWARE\Azul Systems\Zulu", list, "JavaHome");

            string[] libericaPaths = {
            @"SOFTWARE\BellSoft\LibericaJDK",
            @"SOFTWARE\BellSoft\LibericaJRE",
        };

            foreach (var basePath in libericaPaths)
                ScanRegistryKey(basePath, list, "JavaHome");

            string[] ibmPaths = {
            @"SOFTWARE\IBM\Java Development Kit",
            @"SOFTWARE\IBM\Java Runtime Environment",
            @"SOFTWARE\IBM\Java2 Runtime Environment",
            @"SOFTWARE\IBM\Semeru",
            @"SOFTWARE\Semeru\SemeruJDK",
        };

            foreach (var basePath in ibmPaths)
                ScanRegistryKey(basePath, list, "JavaHome");

            string[] microsoftPaths = {
            @"SOFTWARE\Microsoft\JDK",
            @"SOFTWARE\Microsoft\OpenJDK",
        };

            foreach (var basePath in microsoftPaths)
                ScanRegistryKey(basePath, list, "JavaHome");

            recordLog(LogLevel.Info, $"[Java] 注册表扫描完成，累计 {list.Count} 个候选");
        }

        private static void ScanRegistryKey(
    string basePath, List<JavaCandidate> list, string javaHomeValueName)
        {
            // HKLM 64 位视图：regedit 里的 HKEY_LOCAL_MACHINE\SOFTWARE\...
            try
            {
                using (var baseKey = RegistryKey.OpenBaseKey(
                    RegistryHive.LocalMachine, RegistryView.Registry64))
                using (var rootKey = baseKey.OpenSubKey(basePath))
                {
                    if (rootKey != null)
                        ScanSubKeysForJavaHome(rootKey, list, javaHomeValueName,
                            @"HKEY_LOCAL_MACHINE\" + basePath);
                }
            }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Launch Minecraft/LoaderLauncher.cs:2360");
 }

            // HKLM 32 位视图：regedit 里显示为 HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\...
            try
            {
                using (var baseKey = RegistryKey.OpenBaseKey(
                    RegistryHive.LocalMachine, RegistryView.Registry32))
                using (var rootKey = baseKey.OpenSubKey(basePath))
                {
                    if (rootKey != null)
                        ScanSubKeysForJavaHome(rootKey, list, javaHomeValueName,
                            @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\" + StripSoftwarePrefix(basePath));
                }
            }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Launch Minecraft/LoaderLauncher.cs:2374");
 }

            // HKCU
            try
            {
                using (var rootKey = Registry.CurrentUser.OpenSubKey(basePath))
                {
                    if (rootKey != null)
                        ScanSubKeysForJavaHome(rootKey, list, javaHomeValueName,
                            @"HKEY_CURRENT_USER\" + basePath);
                }
            }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Launch Minecraft/LoaderLauncher.cs:2386");
 }
        }

        private static void ScanSubKeysForJavaHome(
    RegistryKey rootKey, List<JavaCandidate> list, string valueName, string displayPath)
        {
            try
            {
                string javaHome = rootKey.GetValue(valueName) as string;
                if (!string.IsNullOrEmpty(javaHome))
                {
                    TryAddCandidate(list, javaHome, displayPath, valueName);
                    return;
                }
            }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Launch Minecraft/LoaderLauncher.cs:2401");
 }

            foreach (var subName in rootKey.GetSubKeyNames())
            {
                try
                {
                    using (var subKey = rootKey.OpenSubKey(subName))
                    {
                        if (subKey == null) continue;
                        ScanSubKeysForJavaHome(subKey, list, valueName,
                            displayPath + "\\" + subName);
                    }
                }
                catch (Exception __jclEx) {
                    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Launch Minecraft/LoaderLauncher.cs:2414");
 }
            }
        }

        private static void ScanRegistryKeyWithMsiPath(
    string basePath, List<JavaCandidate> list)
        {
            // HKLM 64
            try
            {
                using (var baseKey = RegistryKey.OpenBaseKey(
                    RegistryHive.LocalMachine, RegistryView.Registry64))
                using (var rootKey = baseKey.OpenSubKey(basePath))
                {
                    if (rootKey != null)
                        ScanMsiSubKeys(rootKey, list, @"HKEY_LOCAL_MACHINE\" + basePath);
                }
            }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Launch Minecraft/LoaderLauncher.cs:2432");
 }

            // HKLM 32 → WOW6432Node
            try
            {
                using (var baseKey = RegistryKey.OpenBaseKey(
                    RegistryHive.LocalMachine, RegistryView.Registry32))
                using (var rootKey = baseKey.OpenSubKey(basePath))
                {
                    if (rootKey != null)
                        ScanMsiSubKeys(rootKey, list,
                            @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\" + StripSoftwarePrefix(basePath));
                }
            }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Launch Minecraft/LoaderLauncher.cs:2446");
 }

            // HKCU
            try
            {
                using (var rootKey = Registry.CurrentUser.OpenSubKey(basePath))
                {
                    if (rootKey != null)
                        ScanMsiSubKeys(rootKey, list, @"HKEY_CURRENT_USER\" + basePath);
                }
            }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Launch Minecraft/LoaderLauncher.cs:2457");
 }
        }

        private static void ScanMsiSubKeys(
    RegistryKey rootKey, List<JavaCandidate> list, string displayPath)
        {
            foreach (var versionName in rootKey.GetSubKeyNames())
            {
                try
                {
                    using (var versionKey = rootKey.OpenSubKey(versionName))
                    {
                        if (versionKey == null) continue;

                        string versionDisplayPath = displayPath + "\\" + versionName;

                        string[] possibleSubPaths = {
                    @"hotspot\MSI",
                    @"MSI",
                    @"hotspot",
                    "",
                };

                        foreach (var subPath in possibleSubPaths)
                        {
                            RegistryKey keyToRead = versionKey;
                            string subDisplayPath = versionDisplayPath;

                            if (!string.IsNullOrEmpty(subPath))
                            {
                                keyToRead = versionKey.OpenSubKey(subPath);
                                subDisplayPath = versionDisplayPath + "\\" + subPath;
                            }

                            if (keyToRead == null) continue;

                            try
                            {
                                string valueName = "Path";
                                string path = keyToRead.GetValue(valueName) as string;
                                if (string.IsNullOrEmpty(path))
                                {
                                    valueName = "JavaHome";
                                    path = keyToRead.GetValue(valueName) as string;
                                }

                                if (!string.IsNullOrEmpty(path))
                                {
                                    TryAddCandidate(list, path, subDisplayPath, valueName);
                                    break;
                                }
                            }
                            finally
                            {
                                if (keyToRead != versionKey)
                                    keyToRead.Close();
                            }
                        }
                    }
                }
                catch (Exception __jclEx) {
                    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Launch Minecraft/LoaderLauncher.cs:2517");
 }
            }
        }

        // ============================================================
        //   候选管理
        // ============================================================
        private static void TryAddCandidate(
    List<JavaCandidate> list, string javaHome,
    string registryDisplayPath = null, string registryValueName = null)
        {
            if (string.IsNullOrEmpty(javaHome)) return;
            javaHome = javaHome.Trim().Trim('"');

            string exe;
            if (Path.GetFileName(javaHome).Equals("bin", StringComparison.OrdinalIgnoreCase))
                exe = Path.Combine(javaHome, "javaw.exe");
            else
                exe = Path.Combine(javaHome, "bin", "javaw.exe");

            if (!File.Exists(exe)) return;

            string full;
            try { full = Path.GetFullPath(exe); }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Launch Minecraft/LoaderLauncher.cs:2541");
 return; }

            foreach (var c in list)
                if (string.Equals(c.Path, full, StringComparison.OrdinalIgnoreCase))
                    return;

            int major = GetJavaMajorVersion(full);
            if (major <= 0) return;

            list.Add(new JavaCandidate { Path = full, Major = major });

            // 固定输出，不设开关、不判断级别
            if (!string.IsNullOrEmpty(registryDisplayPath))
            {
                recordLog(LogLevel.Info,
                    $"[Java] 在注册表 {registryDisplayPath} 的 {registryValueName} 发现: Java {major} -> {full}");
            }
            else
            {
                recordLog(LogLevel.Info, $"[Java] 发现: Java {major} -> {full}");
            }
        }

        private static string PickBest(List<JavaCandidate> candidates, int requiredMajor)
        {
            foreach (var c in candidates)
                if (c.Major == requiredMajor)
                {
                    recordLog(LogLevel.Info,
                        $"[Java] 精确匹配到 Java {requiredMajor}: {c.Path}");
                    return c.Path;
                }

            JavaCandidate bestGreater = null;
            JavaCandidate bestClosest = null;

            foreach (var c in candidates)
            {
                if (c.Major >= requiredMajor)
                    if (bestGreater == null || c.Major < bestGreater.Major)
                        bestGreater = c;

                if (bestClosest == null ||
                    Math.Abs(c.Major - requiredMajor) <
                    Math.Abs(bestClosest.Major - requiredMajor))
                    bestClosest = c;
            }

            JavaCandidate chosen = bestGreater ?? bestClosest;
            if (chosen == null)
                throw new Exception("没有可用的 Java 候选");

            recordLog(LogLevel.Warn,
                $"[Java] 警告: 未找到 Java {requiredMajor}，改用 Java {chosen.Major}: {chosen.Path}");
            recordLog(LogLevel.Info, $"[Java] 已检测到的 Java 版本: " +
                string.Join(", ", candidates.ConvertAll(c => c.Major.ToString()).ToArray()));

            return chosen.Path;
        }

        private static int GetJavaMajorVersion(string javaExePath)
        {
            try
            {
                string javaHome = Path.GetDirectoryName(Path.GetDirectoryName(javaExePath));
                string releaseFile = Path.Combine(javaHome, "release");
                if (File.Exists(releaseFile))
                {
                    foreach (var line in File.ReadAllLines(releaseFile))
                    {
                        if (line.StartsWith("JAVA_VERSION="))
                        {
                            string v = line.Substring("JAVA_VERSION=".Length).Trim('"');
                            var m = Regex.Match(v, @"^(\d+)(?:\.(\d+))?");
                            if (m.Success)
                            {
                                int major = int.Parse(m.Groups[1].Value);
                                if (major == 1 && m.Groups[2].Success)
                                    major = int.Parse(m.Groups[2].Value);
                                return major;
                            }
                        }
                    }
                }
            }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Launch Minecraft/LoaderLauncher.cs:2626");
 }

            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = javaExePath,
                    Arguments = "-version",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardError = true,
                    RedirectStandardOutput = true
                };
                using (var p = Process.Start(psi))
                {
                    string output = p.StandardError.ReadToEnd() + p.StandardOutput.ReadToEnd();
                    p.WaitForExit(5000);

                    var m = Regex.Match(output, "version\\s+\"(\\d+)(?:\\.(\\d+))?");
                    if (m.Success)
                    {
                        int major = int.Parse(m.Groups[1].Value);
                        if (major == 1 && m.Groups[2].Success)
                            major = int.Parse(m.Groups[2].Value);
                        return major;
                    }
                }
            }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Launch Minecraft/LoaderLauncher.cs:2654");
 }
            return 0;
        }

        private static string StripSoftwarePrefix(string path)
        {
            const string prefix = @"SOFTWARE\";
            if (path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return path.Substring(prefix.Length);
            return path;
        }
    }
}
