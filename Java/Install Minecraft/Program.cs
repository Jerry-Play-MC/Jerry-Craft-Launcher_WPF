using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using static Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    public static class VersionInstaller
    {
        private class LoaderSpec
        {
            public bool HasVanilla;
            public bool HasForge;
            public string ForgeVersion;
            public bool HasNeoForge;
            public string NeoForgeVersion;
            public bool HasFabric;
            public string FabricVersion;
            public bool HasLegacyFabric;
            public string LegacyFabricVersion;
            public bool HasQuilt;
            public string QuiltVersion;
            public bool HasOptiFine;
            public string OptiFineVersion;
            public bool HasLiteLoader;
            public string LiteLoaderVersion;
            public bool HasLabyMod;

            public bool IsEmpty()
            {
                return !HasVanilla && !HasForge && !HasNeoForge
                    && !HasFabric && !HasLegacyFabric && !HasQuilt
                    && !HasOptiFine && !HasLiteLoader && !HasLabyMod;
            }
        }

        public static int Run(string minecraftType, string loaderType, string version,
                              string minecraftPath, string loaderVersionList)
        {
            try
            {
                try { Console.OutputEncoding = System.Text.Encoding.UTF8; }
                catch (Exception ex)
                {
                    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(ex, "Java/Install Minecraft/Program.cs:45");

                    System.Diagnostics.Debug.WriteLine("[Program] 设置 Console.OutputEncoding 失败: " + ex.Message);
                }

                ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;
                ServicePointManager.DefaultConnectionLimit = 64;
                ServicePointManager.Expect100Continue = false;
                ServicePointManager.UseNagleAlgorithm = false;

                if (string.IsNullOrEmpty(minecraftType))
                    throw new ArgumentException("minecraftType 不能为空");
                if (string.IsNullOrEmpty(loaderType))
                    throw new ArgumentException("loaderType 不能为空");
                if (string.IsNullOrEmpty(version))
                    throw new ArgumentException("version 不能为空");
                if (string.IsNullOrEmpty(minecraftPath))
                    throw new ArgumentException("minecraftPath 不能为空");
                if (string.IsNullOrEmpty(loaderVersionList))
                    loaderVersionList = "none";

                LoaderSpec spec = ParseLoaderSpec(loaderType);

                recordLog(LogLevel.Info, $"[参数] 类型={minecraftType} | 加载器={loaderType} | " +
                                  $"版本={version} | 路径={minecraftPath} | " +
                                  $"manifest={loaderVersionList}");
                recordLog(LogLevel.Info, $"[参数] 解析结果：");
                recordLog(LogLevel.Info, $"[参数]   Vanilla      = {spec.HasVanilla}");
                recordLog(LogLevel.Info, $"[参数]   Forge        = {spec.HasForge} ({spec.ForgeVersion ?? "latest"})");
                recordLog(LogLevel.Info, $"[参数]   NeoForge     = {spec.HasNeoForge} ({spec.NeoForgeVersion ?? "latest"})");
                recordLog(LogLevel.Info, $"[参数]   Fabric       = {spec.HasFabric} ({spec.FabricVersion ?? "latest"})");
                recordLog(LogLevel.Info, $"[参数]   LegacyFabric = {spec.HasLegacyFabric} ({spec.LegacyFabricVersion ?? "latest"})");
                recordLog(LogLevel.Info, $"[参数]   Quilt        = {spec.HasQuilt} ({spec.QuiltVersion ?? "latest"})");
                recordLog(LogLevel.Info, $"[参数]   LiteLoader   = {spec.HasLiteLoader} ({spec.LiteLoaderVersion ?? "latest"})");
                recordLog(LogLevel.Info, $"[参数]   OptiFine     = {spec.HasOptiFine} ({spec.OptiFineVersion ?? "latest"})");
                recordLog(LogLevel.Info, $"[参数]   LabyMod      = {spec.HasLabyMod}");

                if (spec.IsEmpty())
                    throw new ArgumentException($"无法识别任何加载器：{loaderType}");

                if (minecraftType == "client")
                    InstallVanilla.InstallClient(version, minecraftPath, loaderVersionList);
                else if (minecraftType == "server")
                    InstallVanilla.InstallServer(version, minecraftPath, loaderVersionList);
                else
                    throw new ArgumentException($"未知的游戏类型：{minecraftType}");

                if (minecraftType == "client")
                {
                    string forgeVersionId = null;

                    if (spec.HasForge)
                        forgeVersionId = InstallForge.InstallClient(version, minecraftPath,
                            spec.ForgeVersion ?? loaderVersionList);
                    else if (spec.HasNeoForge)
                        InstallNeoForge.InstallClient(version, minecraftPath,
                            spec.NeoForgeVersion ?? loaderVersionList);
                    else if (spec.HasFabric)
                        InstallFabric.InstallClient(version, minecraftPath,
                            spec.FabricVersion ?? loaderVersionList);
                    else if (spec.HasLegacyFabric)
                        InstallLegacyFabric.InstallClient(version, minecraftPath,
                            spec.LegacyFabricVersion ?? loaderVersionList);
                    else if (spec.HasQuilt)
                        InstallQuilt.InstallClient(version, minecraftPath,
                            spec.QuiltVersion ?? loaderVersionList);
                    else if (spec.HasLabyMod)
                        InstallLabyMod.InstallClient(version, minecraftPath, loaderVersionList);

                    if (spec.HasLiteLoader)
                    {
                        if (!string.IsNullOrEmpty(forgeVersionId))
                        {
                            Console.WriteLine($"[LiteLoader] 与 Forge 组合，继承版本 {forgeVersionId}");
                            InstallLiteLoader.InstallClientForForge(version, minecraftPath,
                                spec.LiteLoaderVersion ?? loaderVersionList, forgeVersionId);
                        }
                        else
                        {
                            InstallLiteLoader.InstallClient(version, minecraftPath,
                                spec.LiteLoaderVersion ?? loaderVersionList);
                        }
                    }

                    if (spec.HasOptiFine)
                    {
                        bool forForge = spec.HasForge || spec.HasNeoForge;
                        InstallOptiFine.InstallClient(version, minecraftPath,
                            spec.OptiFineVersion, forForge);
                    }
                }
                else if (minecraftType == "server")
                {
                    if (spec.HasForge)
                        InstallForge.InstallServer(version, minecraftPath,
                            spec.ForgeVersion ?? loaderVersionList);
                    else if (spec.HasNeoForge)
                        InstallNeoForge.InstallServer(version, minecraftPath,
                            spec.NeoForgeVersion ?? loaderVersionList);
                    else if (spec.HasFabric)
                        InstallFabric.InstallServer(version, minecraftPath,
                            spec.FabricVersion ?? loaderVersionList);
                    else if (spec.HasQuilt)
                        InstallQuilt.InstallServer(version, minecraftPath,
                            spec.QuiltVersion ?? loaderVersionList);

                    if (spec.HasOptiFine)
                        InstallOptiFine.InstallServer(version, minecraftPath, spec.OptiFineVersion);
                }

                recordLog(LogLevel.Info, "[完成] 全部安装完成");
                return 0;
            }
            catch (Exception ex)
            {
                recordLog(LogLevel.Error, "[致命] 安装流程异常终止: " + ex.ToString());
                try { Console.Error.WriteLine($"[错误] {ex.GetType().Name}: {ex.Message}"); }
                catch (Exception cerrEx)
                {
                    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(cerrEx, "Java/Install Minecraft/Program.cs:162");

                    System.Diagnostics.Debug.WriteLine("[Program] 写 stderr 失败: " + cerrEx.Message);
                }
                return 1;
            }
        }

        // ═══════════════════════════════════════════════════════
        //  新异步入口 —— 流程同 Run，但每步上报到 TaskGroup
        //  ClientInstallView 调用它（能显示阶段进度 / 支持多任务并发）
        // ═══════════════════════════════════════════════════════
        private static int _activeClientInstallCount;
        private static Task _pendingCleanup;

        public static async Task<int> RunAsync(string type, string loaderType, string mcVersion,
            string gameDir, string javaPath, Action<string> log = null, TaskGroup group = null, CancellationTokenSource cts = null)
        {
            if (_pendingCleanup != null && !_pendingCleanup.IsCompleted)
            {
                try { await _pendingCleanup; } catch { }
            }
            Interlocked.Increment(ref _activeClientInstallCount);
            try
            {
                return await RunAsyncCore(type, loaderType, mcVersion, gameDir, javaPath, log, group, cts);
            }
            finally
            {
                // 参考 FCL：只应按“明确删除某个版本时引用的文件”做深度清理，
                // 不能在安装后根据“不被 version.json 引用”自动删库——Forge 处理器生成的
                // -client.jar / -universal.jar / 中间补丁等本来就不会被 version.json 引用。
                if (Interlocked.Decrement(ref _activeClientInstallCount) == 0)
                    recordLog(LogLevel.Info, "[Cleanup] 已停用安装后自动清理未引用库（避免误删 Forge 处理器生成的运行时文件）");
            }
        }

        private static void TryCleanupBuildOnlyLibraries(string gameDir, Action<string> log)
        {
            try
            {
                var result = GameFileCleaner.CleanBuildOnlyLibraries(gameDir);
                recordLog(LogLevel.Info,
                    $"[Cleanup] 安装完成，已清理仅构建/处理器使用的库：删除 {result.DeletedFiles} 个，释放 {result.DeletedBytes} 字节");
                try { log?.Invoke($"[Cleanup] 已清理仅构建/处理器使用的库 {result.DeletedFiles} 个"); } catch { }
            }
            catch (Exception ex)
            {
                recordLog(LogLevel.Warn, "[Cleanup] 清理仅构建库失败（不影响已完成的安装）: " + ex);
                try { log?.Invoke("[Cleanup] 清理仅构建库失败（不影响安装）: " + ex.Message); } catch { }
            }
        }

        private static void CreateDirectoryJunction(string linkPath, string targetPath)
        {
            if (Directory.Exists(linkPath)) return;
            string args = "/C mklink /J \"" + linkPath + "\" \"" + targetPath + "\"";
            var psi = new System.Diagnostics.ProcessStartInfo("cmd.exe", args)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            using (var p = System.Diagnostics.Process.Start(psi))
            {
                string stdout = p.StandardOutput.ReadToEnd();
                string stderr = p.StandardError.ReadToEnd();
                p.WaitForExit();
                if (p.ExitCode != 0)
                    throw new IOException("创建临时目录联接失败: " + linkPath + " -> " + targetPath +
                        " | " + stdout + " " + stderr);
            }
        }

        private static void DeleteTreeSafe(string dir)
        {
            if (!Directory.Exists(dir)) return;
            var attr = File.GetAttributes(dir);
            if ((attr & FileAttributes.ReparsePoint) != 0)
            {
                Directory.Delete(dir, false);
                return;
            }
            foreach (var file in Directory.GetFiles(dir))
            {
                try { File.SetAttributes(file, FileAttributes.Normal); } catch { }
                File.Delete(file);
            }
            foreach (var sub in Directory.GetDirectories(dir))
                DeleteTreeSafe(sub);
            Directory.Delete(dir, true);
        }

        private static void CopyDirectoryRecursive(string sourceDir, string destDir)
        {
            Directory.CreateDirectory(destDir);
            foreach (var file in Directory.GetFiles(sourceDir))
                File.Copy(file, Path.Combine(destDir, Path.GetFileName(file)), true);
            foreach (var sub in Directory.GetDirectories(sourceDir))
            {
                var attr = File.GetAttributes(sub);
                if ((attr & FileAttributes.ReparsePoint) != 0) continue;
                CopyDirectoryRecursive(sub, Path.Combine(destDir, Path.GetFileName(sub)));
            }
        }

        private static void CleanupStageRoot(string stageRoot, string stageGameDir)
        {
            if (string.IsNullOrEmpty(stageRoot)) return;
            try
            {
                if (Directory.Exists(stageRoot))
                    DeleteTreeSafe(stageRoot);
            }
            catch (Exception ex)
            {
                recordLog(LogLevel.Warn, "[Installer] 清理临时原版目录失败: " + stageRoot + " -> " + ex);
            }
        }

        /// <summary>
        /// 把临时游戏目录里生成的加载器版本和附加文件（如 mods、labymod-neo）搬回真实 .minecraft。
        /// 原版版本文件夹永远不搬回；真实 .minecraft\versions\&lt;mcVersion&gt; 在整个流程中都不会被创建。
        /// </summary>
        private static void MoveStagedInstallOutputs(string stageGameDir, string realGameDir, string mcVersion,
            Action<string> log)
        {
            string stageVersions = Path.Combine(stageGameDir, "versions");
            string realVersions = Path.Combine(realGameDir, "versions");
            Directory.CreateDirectory(realVersions);

            int movedVersions = 0;
            string stageVanillaJar = Path.Combine(stageVersions, mcVersion, mcVersion + ".jar");
            if (Directory.Exists(stageVersions))
            {
                foreach (var dir in Directory.GetDirectories(stageVersions))
                {
                    string name = Path.GetFileName(dir);
                    if (string.Equals(name, mcVersion, StringComparison.OrdinalIgnoreCase))
                        continue; // 原版临时数据不搬回
                    string dest = Path.Combine(realVersions, name);
                    if (Directory.Exists(dest)) DeleteTreeSafe(dest);
                    CopyDirectoryRecursive(dir, dest);
                    movedVersions++;
                    recordLog(LogLevel.Info, "[Installer] 已保存加载器版本: " + dest);
                    try { log?.Invoke("[Installer] 已保存加载器版本: " + name); } catch { }
                }
            }
            // LabyMod 的原版 GameProvider 需要真实的 vanilla client jar 在 classpath 中。
            // 直接从本次安装临时原版中复制到 LabyMod 版本目录，避免启动时重新联网下载。
            if (File.Exists(stageVanillaJar) && Directory.Exists(realVersions))
            {
                try
                {
                    foreach (var dir in Directory.GetDirectories(realVersions))
                    {
                        string name = Path.GetFileName(dir);
                        if (!name.StartsWith("LabyMod-", StringComparison.OrdinalIgnoreCase)) continue;
                        string destJar = Path.Combine(dir, mcVersion + "-client.jar");
                        if (!File.Exists(destJar))
                            File.Copy(stageVanillaJar, destJar, true);
                        recordLog(LogLevel.Info, "[Installer] 已保留 LabyMod 原版客户端 jar: " + destJar);
                    }
                }
                catch (Exception ex)
                {
                    recordLog(LogLevel.Warn, "[Installer] 保留 LabyMod 原版客户端 jar 失败: " + ex.Message);
                }
            }

            foreach (var dir in Directory.GetDirectories(stageGameDir))
            {
                string name = Path.GetFileName(dir);
                if (string.Equals(name, "versions", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(name, "libraries", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(name, "assets", StringComparison.OrdinalIgnoreCase))
                    continue;
                CopyDirectoryRecursive(dir, Path.Combine(realGameDir, name));
            }
            foreach (var file in Directory.GetFiles(stageGameDir))
            {
                string name = Path.GetFileName(file);
                if (string.Equals(name, "launcher_profiles.json", StringComparison.OrdinalIgnoreCase))
                    continue;
                File.Copy(file, Path.Combine(realGameDir, name), true);
            }
            recordLog(LogLevel.Info, "[Installer] 临时原版安装完成：搬运加载器版本 " + movedVersions + " 个");
        }

        /// <summary>原版 JSON 与主 jar 直接下载在最终加载器目录；合并/复制完成后移除这两个原版临时命名的文件。</summary>
        private static void CleanupDirectVanillaFiles(string loaderDir, string mcVersion, string loaderId,
            Action<string> log)
        {
            if (string.Equals(mcVersion, loaderId, StringComparison.OrdinalIgnoreCase)) return;
            string finalJson = Path.Combine(loaderDir, loaderId + ".json");
            if (!File.Exists(finalJson))
                throw new IOException("[Installer] 加载器合并后的版本 JSON 不存在，拒绝清理原版临时文件: " + finalJson);
            foreach (var ext in new[] { ".json", ".jar" })
            {
                string tempParent = Path.Combine(loaderDir, mcVersion + ext);
                try
                {
                    if (File.Exists(tempParent))
                    {
                        File.Delete(tempParent);
                        recordLog(LogLevel.Info, "[Installer] 已从加载器目录清理原版临时文件: " + tempParent);
                        try { log?.Invoke("[Installer] 已清理加载器目录内的原版临时文件: " + Path.GetFileName(tempParent)); } catch { }
                    }
                }
                catch (Exception ex)
                {
                    recordLog(LogLevel.Warn, "[Installer] 清理加载器目录内原版临时文件失败: " + tempParent + " | " + ex);
                }
            }
        }

        private static async Task<int> RunAsyncCore(string type, string loaderType, string mcVersion,
            string gameDir, string javaPath, Action<string> log = null, TaskGroup group = null, CancellationTokenSource cts = null)
        {
            void L(string s)
            {
                if (!string.IsNullOrEmpty(s)) recordLog(LogLevel.Info, s);
                log?.Invoke(s);
            }
            cts = cts ?? new CancellationTokenSource();
            var ct = cts.Token;
            string stageRootToCleanup = null;
            string stageGameDirCleanup = null;

            try
            {
                ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;
                ServicePointManager.DefaultConnectionLimit = 64;
                ServicePointManager.SetTcpKeepAlive(true, 30000, 1000);
                ServicePointManager.Expect100Continue = false;
                ServicePointManager.UseNagleAlgorithm = false;

                var spec = ParseLoaderSpec(loaderType);
                if (spec.IsEmpty())
                    throw new ArgumentException("无法识别任何加载器：" + loaderType);

                L($"[Installer] 目标: {mcVersion} + {loaderType}");

                // ═══════════════════════════════════════════════════
                // ★ 第一步：一次性声明所有阶段（全部 Pending）
                // ═══════════════════════════════════════════════════
                var stages = new InstallStages();
                if (group != null)
                {
                    void AddStage(ref SubTaskItem field, string name, double weight)
                    {
                        field = group.AddStage(name, weight);
                    }

                    // Vanilla
                    AddStage(ref stages.Manifest, "Fetch version manifest", 1);
                    AddStage(ref stages.VersionJson, "Download version JSON", 2);
                    AddStage(ref stages.ClientJar, "Download client.jar", 20);
                    AddStage(ref stages.AssetIndex, "Download asset index", 3);
                    AddStage(ref stages.LogConfig, "Download log config", 1);
                    AddStage(ref stages.Libraries, "Download libraries", 50);
                    AddStage(ref stages.Assets, "Download assets", 100);
                    AddStage(ref stages.VirtualAssets, "Build virtual assets", 5);

                    // Forge / NeoForge
                    if (spec.HasForge || spec.HasNeoForge)
                    {
                        string prefix = spec.HasNeoForge ? "NeoForge" : "Forge";
                        AddStage(ref stages.ForgeInstaller, $"Download {prefix} installer", 10);
                        AddStage(ref stages.ForgeParse, $"Parse {prefix} installer", 2);
                        AddStage(ref stages.ForgeLibraries, $"Download {prefix} libraries", 20);
                        AddStage(ref stages.ForgeProcessors, $"Run {prefix} processors", 15);
                    }

                    // Fabric / Quilt / LegacyFabric
                    if (spec.HasFabric || spec.HasLegacyFabric || spec.HasQuilt)
                    {
                        AddStage(ref stages.FabricProfile, "Fetch loader profile", 2);
                        AddStage(ref stages.FabricLibraries, "Download loader libraries", 15);
                        AddStage(ref stages.FabricCore, "Copy client.jar", 3);
                    }

                    // LabyMod
                    if (spec.HasLabyMod)
                    {
                        AddStage(ref stages.LabyMeta, "Fetch LabyMod manifest", 5);
                        AddStage(ref stages.LabyCore, "Download LabyMod core", 30);
                        AddStage(ref stages.LabyLibraries, "Download LabyMod libraries", 40);
                        AddStage(ref stages.LabyAssets, "Download LabyMod assets", 20);
                    }

                    // OptiFine
                    if (spec.HasOptiFine)
                    {
                        AddStage(ref stages.OptifineInstaller, "Download OptiFine installer", 5);
                        AddStage(ref stages.OptifineLibraries, "Download OptiFine libraries", 8);
                        AddStage(ref stages.OptifineRun, "Run OptiFine installer", 10);
                    }

                    // LiteLoader
                    if (spec.HasLiteLoader)
                    {
                        AddStage(ref stages.LiteLoaderInstaller, "Install LiteLoader", 5);
                    }
                }

                // ═══════════════════════════════════════════════════
                // ★ 第二步：构建 DAG，节点内部负责推进自己的阶段
                // ═══════════════════════════════════════════════════
                var graph = new TaskGraph(group, L, cts);

                var vanillaMetadataReady = new ManualResetEventSlim(false);
                var vanillaClientJarReady = new ManualResetEventSlim(false);
                var coreDownloadsDone = new ManualResetEventSlim(false);

                bool hasLoader = spec.HasForge || spec.HasNeoForge || spec.HasFabric ||
                    spec.HasLegacyFabric || spec.HasQuilt || spec.HasLabyMod ||
                    spec.HasOptiFine || spec.HasLiteLoader;

                // 主加载器：原版 JSON / 主 jar 直接下载到最终加载器版本目录，安装器完成后再合并成最终 JSON。
                // 不再检查原版版本是否存在，也绝不创建 versions\<mcVersion> 或临时外部目录。
                string primaryLoaderId = null;
                string directLoaderDir = null;
                bool useDirect = false;
                // OptiFine / LabyMod / LiteLoader 的安装器自行决定版本 ID 或完全独立，
                // 无法提前把原版 JSON/主 jar 写入最终目录；它们也始终使用隔离临时目录，绝不检查/复用已有原版。
                bool useStaging = false;
                string installGameDir = gameDir;
                SubTaskItem resolveStage = null;
                if (hasLoader && group != null)
                {
                    resolveStage = group.AddStage("Resolve loader version", 0.1);
                    group.UpdateStage(resolveStage, 0.1, "正在解析加载器版本（需要联网，请稍候）...");
                    L("[Installer] 正在解析加载器版本...");
                }

                // 解析加载器版本 ID 可能请求版本列表（网络、重试、超时），临时目录联接也可能启动 cmd。
                // 这些必须在后台线程执行，否则 ClientInstallView 的 UI 线程会“卡一下”。
                await Task.Run(() =>
                {
                    if (spec.HasForge)
                        primaryLoaderId = InstallForge.ResolveInstallVersionId(mcVersion, spec.ForgeVersion ?? "none");
                    else if (spec.HasNeoForge)
                        primaryLoaderId = InstallNeoForge.ResolveInstallVersionId(mcVersion, spec.NeoForgeVersion ?? "none");
                    else if (spec.HasFabric)
                        primaryLoaderId = InstallFabric.ResolveInstallVersionId(mcVersion, spec.FabricVersion ?? "none");
                    else if (spec.HasQuilt)
                        primaryLoaderId = InstallQuilt.ResolveInstallVersionId(mcVersion, spec.QuiltVersion ?? "none");
                    else if (spec.HasLegacyFabric)
                        primaryLoaderId = InstallLegacyFabric.ResolveInstallVersionId(mcVersion, spec.LegacyFabricVersion ?? "none");
                    else if (spec.HasLiteLoader && !spec.HasForge)
                        primaryLoaderId = InstallLiteLoader.ResolveInstallVersionId(mcVersion, spec.LiteLoaderVersion ?? "none");

                    if (!string.IsNullOrEmpty(primaryLoaderId))
                    {
                        directLoaderDir = Path.Combine(gameDir, "versions", primaryLoaderId);
                        Directory.CreateDirectory(directLoaderDir);
                    }
                    useDirect = directLoaderDir != null;
                    useStaging = hasLoader && !useDirect;
                    if (useStaging)
                    {
                        // 使用系统短临时目录，避免 Release 位于很深的项目目录时 staging 资源路径超过 260 字符。
                        string stageRoot = Path.Combine(Path.GetTempPath(), "JCLStage_" + Guid.NewGuid().ToString("N"));
                        string stageGameDir = Path.Combine(stageRoot, ".minecraft");
                        Directory.CreateDirectory(Path.Combine(stageGameDir, "versions"));
                        Directory.CreateDirectory(Path.Combine(gameDir, "libraries"));
                        Directory.CreateDirectory(Path.Combine(gameDir, "assets"));
                        CreateDirectoryJunction(Path.Combine(stageGameDir, "libraries"), Path.Combine(gameDir, "libraries"));
                        CreateDirectoryJunction(Path.Combine(stageGameDir, "assets"), Path.Combine(gameDir, "assets"));
                        string realProfiles = Path.Combine(gameDir, "launcher_profiles.json");
                        if (File.Exists(realProfiles))
                            File.Copy(realProfiles, Path.Combine(stageGameDir, "launcher_profiles.json"), true);
                        installGameDir = stageGameDir;
                        stageRootToCleanup = stageRoot;
                        stageGameDirCleanup = stageGameDir;
                    }
                });
                if (resolveStage != null)
                    group.CompleteStage(resolveStage);
                if (useDirect)
                {
                    L("[Installer] 加载器隔离安装目录（原版 JSON/主 jar 直接写入此处）: " + directLoaderDir);
                }
                if (useStaging)
                {
                    L("[Installer] 该加载器安装器自行决定版本 ID：使用临时隔离原版数据，安装完成只保留加载器版本");
                }

                // 节点 1：Vanilla（内部把 client.jar / libraries / assets 三路并行下载）
                graph.Add("Install vanilla", 100,
                    work: c => Task.Run(() =>
                        InstallVanilla.InstallClient(
                            mcVersion, installGameDir, "none", group, c, stages,
                            coreDownloadsDone, vanillaMetadataReady, vanillaClientJarReady,
                            !hasLoader,
                            useDirect ? directLoaderDir : null,
                            useDirect ? Path.Combine(directLoaderDir, mcVersion + ".json") : null,
                            useDirect ? Path.Combine(directLoaderDir, mcVersion + ".jar") : null,
                            gameDir + "|" + mcVersion), c));

                // 节点 2a：先并行下载 Forge / NeoForge 安装器；在原版核心文件下载完成前失败会持续重试。
                if (spec.HasForge || spec.HasNeoForge)
                {
                    string loaderPrefix = spec.HasForge ? "Forge" : "NeoForge";
                    graph.Add("Download loader installer", 10,
                        work: async c =>
                        {
                            int attempt = 0;
                            while (true)
                            {
                                c.ThrowIfCancellationRequested();
                                attempt++;
                                try
                                {
                                    if (spec.HasForge)
                                        InstallForge.PreDownloadInstaller(mcVersion,
                                            spec.ForgeVersion ?? "none", group, stages.ForgeInstaller, c,
                                            primaryLoaderId);
                                    else
                                        InstallNeoForge.PreDownloadInstaller(mcVersion,
                                            spec.NeoForgeVersion ?? "none", group, stages.ForgeInstaller, c,
                                            primaryLoaderId);
                                    L($"[Installer] {loaderPrefix} 安装器下载完成，开始并行下载加载器依赖库");
                                    return;
                                }
                                catch (OperationCanceledException) { throw; }
                                catch (Exception ex)
                                {
                                    if (coreDownloadsDone.IsSet)
                                    {
                                        recordLog(LogLevel.Error,
                                            $"[Installer] {loaderPrefix} 安装器下载失败（原版主 jar/libraries/assets 已处理完）: {ex}");
                                        throw new Exception("下载 " + loaderPrefix + " 安装器失败: " + ex.Message, ex);
                                    }
                                    recordLog(LogLevel.Warn,
                                        $"[Installer] {loaderPrefix} 安装器下载失败（第 {attempt} 次），原版核心文件仍在下载，继续重试: {ex.Message}");
                                    L($"[Installer] {loaderPrefix} 安装器下载暂时失败，核心文件下载完成前持续重试（第 {attempt} 次）");
                                    await Task.Delay(Math.Min(5000, 800 + attempt * 400), c);
                                }
                            }
                        });

                    // 节点 2b：安装器下载完成后即可解析、下载加载器库、运行处理器，不再等原版完整安装。
                    // 解析版本 JSON 需要原版版本 JSON；处理器还需要原版主 jar，这两个信号提前满足。
                    graph.Add("Install Forge", 30,
                        work: c => Task.Run(() =>
                        {
                            vanillaMetadataReady.Wait(c);
                            if (spec.HasForge)
                                InstallForge.InstallClient(mcVersion, installGameDir,
                                    spec.ForgeVersion ?? "none", group, c, stages, vanillaClientJarReady,
                                    directLoaderDir, primaryLoaderId);
                            else
                                InstallNeoForge.InstallClient(mcVersion, installGameDir,
                                    spec.NeoForgeVersion ?? "none", group, c, stages, vanillaClientJarReady,
                                    directLoaderDir, primaryLoaderId);
                        }, c),
                        dependsOn: new[] { "Download loader installer" });
                }

                // 节点 3：Fabric
                if (spec.HasFabric)
                {
                    graph.Add("Install Fabric", 20,
                        work: c => Task.Run(() =>
                        {
                            vanillaMetadataReady.Wait(c);
                            InstallFabric.InstallClient(mcVersion, installGameDir, spec.FabricVersion ?? "none",
                                group, c, stages, vanillaClientJarReady, directLoaderDir, primaryLoaderId);
                        }, c));
                }

                // 节点 4：Quilt (★ 就是这里之前缺失了)
                if (spec.HasQuilt)
                {
                    graph.Add("Install Quilt", 20,
                        work: c => Task.Run(() =>
                        {
                            vanillaMetadataReady.Wait(c);
                            InstallQuilt.InstallClient(mcVersion, installGameDir, spec.QuiltVersion ?? "none",
                                group, c, stages, vanillaClientJarReady, directLoaderDir, primaryLoaderId);
                        }, c));
                }

                // 节点 5：LegacyFabric
                if (spec.HasLegacyFabric)
                {
                    graph.Add("Install LegacyFabric", 20,
                        work: c => Task.Run(() =>
                        {
                            vanillaMetadataReady.Wait(c);
                            InstallLegacyFabric.InstallClient(mcVersion, installGameDir,
                                spec.LegacyFabricVersion ?? "none", group, c, stages, vanillaClientJarReady,
                                directLoaderDir, primaryLoaderId);
                        }, c));
                }

                // 节点 6：LabyMod
                if (spec.HasLabyMod)
                {
                    graph.Add("Install LabyMod", 100,
                        work: c => Task.Run(() =>
                            InstallLabyMod.InstallClient(mcVersion, installGameDir, "none", "production", group, c, stages), c));
                }

                // 节点 7：OptiFine
                if (spec.HasOptiFine)
                {
                    var deps = new List<string>();
                    if (spec.HasForge || spec.HasNeoForge) deps.Add("Install Forge");
                    graph.Add("Install OptiFine", 15,
                        work: c => Task.Run(() =>
                            InstallOptiFine.InstallClient(
                                mcVersion, installGameDir, spec.OptiFineVersion,
                                spec.HasForge || spec.HasNeoForge, group, c, stages,
                                vanillaClientJarReady), c),
                        dependsOn: deps.ToArray());
                }

                // 节点 8：LiteLoader
                if (spec.HasLiteLoader)
                {
                    var deps = new List<string>();
                    if (spec.HasForge) deps.Add("Install Forge");
                    graph.Add("Install LiteLoader", 10,
                        work: c => Task.Run(() =>
                        {
                            if (spec.HasForge)
                            {
                                InstallLiteLoader.InstallClientForForge(
                                    mcVersion, installGameDir, spec.LiteLoaderVersion ?? "none", primaryLoaderId);
                            }
                            else
                            {
                                InstallLiteLoader.InstallClient(
                                    mcVersion, installGameDir, spec.LiteLoaderVersion ?? "none", group, c, stages,
                                    vanillaClientJarReady, directLoaderDir);
                            }
                        }, c),
                        dependsOn: deps.ToArray());
                }

                await graph.RunAsync();
                if (useStaging)
                {
                    string stagingGameDir = stageGameDirCleanup;
                    string stagingRoot = stageRootToCleanup;
                    await Task.Run(() =>
                    {
                        MoveStagedInstallOutputs(stagingGameDir, gameDir, mcVersion, L);
                        CleanupStageRoot(stagingRoot, stagingGameDir);
                    });
                    stageRootToCleanup = null;
                    stageGameDirCleanup = null;
                    L("[Installer] 临时原版数据已清理，未在原版 versions 目录创建版本文件夹");
                    if (spec.HasLabyMod)
                    {
                        try
                        {
                            string labyNeo = Path.Combine(gameDir, "labymod-neo");
                            Directory.CreateDirectory(labyNeo);
                            foreach (var dir in Directory.GetDirectories(Path.Combine(gameDir, "versions")))
                            {
                                if (Path.GetFileName(dir).StartsWith("LabyMod-", StringComparison.OrdinalIgnoreCase))
                                {
                                    InstallLabyMod.EnsureLabyModNeoLink(dir, labyNeo);
                                    L("[Installer] 已为隔离 LabyMod 实例创建 labymod-neo 目录联接: " + dir);
                                }
                            }
                        }
                        catch (Exception linkEx)
                        {
                            L("[Installer] 创建 LabyMod 隔离目录联接失败: " + linkEx.Message);
                        }
                    }
                }
                if (useDirect)
                {
                    string directDir = directLoaderDir;
                    await Task.Run(() => CleanupDirectVanillaFiles(directDir, mcVersion, primaryLoaderId, L));
                }
                L("[Installer] 全部阶段完成");
                return 0;
            }
            catch (OperationCanceledException __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Install Minecraft/Program.cs:350");
 L("[Installer] 已取消"); return -1; }
            catch (Exception ex) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(ex, "Java/Install Minecraft/Program.cs:351");
 L("[Installer] 失败: " + ex.Message); return -1; }
            finally
            {
                if (stageRootToCleanup != null)
                {
                    try
                    {
                        string stagingRoot = stageRootToCleanup;
                        string stagingGameDir = stageGameDirCleanup;
                        await Task.Run(() => CleanupStageRoot(stagingRoot, stagingGameDir));
                    }
                    catch (Exception cleanupEx)
                    {
                        recordLog(LogLevel.Warn, "[Installer] 清理临时原版数据失败（不影响安装）：" + cleanupEx);
                    }
                }
            }
        }

        // ═══════════════════════════════════════════════════════
        //  服务端安装（任务栏版）：把步骤挂到 TaskGroup 上
        // ═══════════════════════════════════════════════════════
        public static async Task<int> RunServerAsync(string loaderType, string mcVersion,
            string serverDir, Action<string> log = null, TaskGroup group = null,
            CancellationTokenSource cts = null)
        {
            void L(string s) { log?.Invoke(s); }

            cts = cts ?? new CancellationTokenSource();
            var ct = cts.Token;

            // 右键「取消」用：把同一个 cts 挂到任务组
            if (group != null) group.Cancellation = cts;

            try
            {
                ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;
                ServicePointManager.DefaultConnectionLimit = 64;
                ServicePointManager.Expect100Continue = false;
                ServicePointManager.UseNagleAlgorithm = false;

                var spec = ParseLoaderSpec(loaderType);
                if (spec.IsEmpty())
                    throw new ArgumentException("无法识别任何加载器：" + loaderType);

                L($"[Installer] 目标: {mcVersion} + {loaderType}");

                var stageVanilla = group?.AddStage(
                    TaskText.Get("Task.Stage.ServerVanilla", "安装原版服务端"), 50);

                var stageLoader = (spec.HasForge || spec.HasNeoForge ||
                                   spec.HasFabric || spec.HasQuilt)
                    ? group?.AddStage(TaskText.Get("Task.Stage.ServerLoader", "安装服务端加载器"), 50)
                    : null;

                await Task.Run(() => InstallVanilla.InstallServer(
                    mcVersion, serverDir, "none", ct, group, stageVanilla), ct);
                group?.CompleteStage(stageVanilla);

                if (stageLoader != null)
                {
                    group?.UpdateStage(stageLoader, 0.01, null);

                    await Task.Run(() =>
                    {
                        if (spec.HasForge)
                            InstallForge.InstallServer(mcVersion, serverDir, spec.ForgeVersion ?? "none", ct);
                        else if (spec.HasNeoForge)
                            InstallNeoForge.InstallServer(mcVersion, serverDir, spec.NeoForgeVersion ?? "none", ct);
                        else if (spec.HasFabric)
                            InstallFabric.InstallServer(mcVersion, serverDir, spec.FabricVersion ?? "none", ct);
                        else if (spec.HasQuilt)
                            InstallQuilt.InstallServer(mcVersion, serverDir, spec.QuiltVersion ?? "none", ct);
                    }, ct);

                    group?.CompleteStage(stageLoader);
                }

                if (spec.HasOptiFine)
                {
                    await Task.Run(() =>
                        InstallOptiFine.InstallServer(mcVersion, serverDir, spec.OptiFineVersion), ct);
                }

                L("[Installer] 服务端安装完成");
                return 0;
            }
            catch (OperationCanceledException __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Install Minecraft/Program.cs:421");

                L("[Installer] 已取消");
                return 1;
            }
            catch (Exception ex)
            {
                recordLog(LogLevel.Error, "[服务端] 安装失败: " + ex);
                L("[Installer] 失败: " + ex.Message);
                return 1;
            }
        }

        // 把 InstallXXX 内部的 Console.WriteLine 转发给 group 日志
        private class LogForwarder : System.IO.TextWriter
        {
            private readonly System.IO.TextWriter _inner;
            private readonly Action<string> _log;
            public LogForwarder(System.IO.TextWriter inner, Action<string> log)
            { _inner = inner; _log = log; }
            public override System.Text.Encoding Encoding => _inner?.Encoding ?? System.Text.Encoding.UTF8;
            public override void WriteLine(string value)
            {
                _log?.Invoke(value);
                _inner?.WriteLine(value);
            }
            public override void Write(string value) { _inner?.Write(value); }
            public override void WriteLine() { _inner?.WriteLine(); }
        }

        private static LoaderSpec ParseLoaderSpec(string spec)
        {
            var result = new LoaderSpec();
            if (string.IsNullOrEmpty(spec)) return result;

            string work = spec;

            work = TryExtract(work, "NeoForge", v =>
            {
                result.HasNeoForge = true;
                result.NeoForgeVersion = v;
            });

            work = TryExtract(work, "LiteLoader", v =>
            {
                result.HasLiteLoader = true;
                result.LiteLoaderVersion = v;
            });

            work = TryExtract(work, "LabyMod", v =>
            {
                result.HasLabyMod = true;
            });

            work = TryExtract(work, "OptiFine", v =>
            {
                result.HasOptiFine = true;
                result.OptiFineVersion = v;
            });

            // 必须在 Fabric 之前提取，否则 "Fabric" 会先吃掉 "LegacyFabric"
            work = TryExtract(work, "LegacyFabric", v =>
            {
                result.HasLegacyFabric = true;
                result.LegacyFabricVersion = v;
            });

            work = TryExtract(work, "Forge", v =>
            {
                result.HasForge = true;
                result.ForgeVersion = v;
            });

            work = TryExtract(work, "Fabric", v =>
            {
                result.HasFabric = true;
                result.FabricVersion = v;
            });

            work = TryExtract(work, "Quilt", v =>
            {
                result.HasQuilt = true;
                result.QuiltVersion = v;
            });

            work = TryExtract(work, "Vanilla", v =>
            {
                result.HasVanilla = true;
            });

            return result;
        }
        private static string TryExtract(string work, string name, Action<string> onFound)
        {
            if (string.IsNullOrEmpty(work)) return work;

            int idx = work.IndexOf(name, StringComparison.OrdinalIgnoreCase);
            if (idx < 0) return work;

            int end = idx + name.Length;
            string version = null;

            if (end < work.Length && work[end] == '[')
            {
                int close = work.IndexOf(']', end);
                if (close > end)
                {
                    string inside = work.Substring(end + 1, close - end - 1).Trim();
                    if (!string.IsNullOrEmpty(inside))
                        version = inside;
                    end = close + 1;
                }
            }

            onFound(version);
            return work.Remove(idx, end - idx);
        }
    }
}
