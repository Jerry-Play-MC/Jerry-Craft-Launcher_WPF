using System;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Xml;

namespace JerryCraft.Bedrock.Gdk
{
    /// <summary>
    /// 一个已安装到磁盘的基岩版实例（GDK）。信息尽量从实例自身读取，
    /// 与 Portal 的 BedrockHelper.GetInstanceConfig 保持同样的判定方式：
    ///   - 有 MicrosoftGame.config → GDK，否则按 UWP 处理；
    ///   - 包名含 preview/beta → 预览版通道。
    /// </summary>
    public sealed class BedrockInstance
    {
        private BedrockInstance() { }

        public string InstancePath { get; private set; }
        public string Name { get; private set; }
        public string PackageName { get; private set; }
        public string PackageVersion { get; private set; }
        public BedrockBuildType BuildType { get; private set; }
        public BedrockReleaseType ReleaseType { get; private set; }

        public string ExecutablePath
        {
            get { return Path.Combine(InstancePath, BedrockConstants.GameExecutableName); }
        }

        public bool IsInstalled
        {
            get { return File.Exists(ExecutablePath); }
        }

        public static BedrockInstance Load(string instancePath)
        {
            if (string.IsNullOrEmpty(instancePath)) throw new ArgumentException("instancePath 不能为空", "instancePath");
            string full = Path.GetFullPath(instancePath);
            if (!Directory.Exists(full)) throw new DirectoryNotFoundException("实例目录不存在：" + full);

            var instance = new BedrockInstance
            {
                InstancePath = full,
                Name = Path.GetFileName(full.TrimEnd(Path.DirectorySeparatorChar)),
                BuildType = File.Exists(Path.Combine(full, "MicrosoftGame.config"))
                    ? BedrockBuildType.GDK
                    : BedrockBuildType.UWP,
                ReleaseType = BedrockReleaseType.Release,
                PackageVersion = string.Empty,
                PackageName = string.Empty
            };

            string manifestPath = FindManifest(full);
            if (manifestPath != null)
            {
                try
                {
                    var document = new XmlDocument();
                    document.Load(manifestPath);
                    var identity = document.SelectSingleNode(
                        "/*[local-name()='Package']/*[local-name()='Identity']") as XmlElement;
                    if (identity != null)
                    {
                        instance.PackageName = identity.GetAttribute("Name");
                        instance.PackageVersion = identity.GetAttribute("Version");
                        if (instance.ReleaseType == BedrockReleaseType.Release)
                            instance.ReleaseType = GuessReleaseType(instance.PackageName);
                    }
                }
                catch (XmlException)
                {
                    // 清单损坏不影响启动，忽略。
                }
            }

            return instance;
        }

        private static string FindManifest(string directory)
        {
            try
            {
                foreach (string path in Directory.EnumerateFiles(directory, "*.xml", SearchOption.TopDirectoryOnly))
                {
                    if (string.Equals(Path.GetFileName(path), "AppxManifest.xml", StringComparison.OrdinalIgnoreCase))
                        return path;
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }

            return null;
        }

        private static BedrockReleaseType GuessReleaseType(string packageName)
        {
            if (string.IsNullOrEmpty(packageName)) return BedrockReleaseType.Release;
            if (packageName.IndexOf("preview", StringComparison.OrdinalIgnoreCase) >= 0 ||
                packageName.IndexOf("beta", StringComparison.OrdinalIgnoreCase) >= 0)
                return BedrockReleaseType.Preview;
            return BedrockReleaseType.Release;
        }

        public override string ToString()
        {
            return Name + " [" + BuildType + "/" + ReleaseType + " " + PackageVersion + "] " + InstancePath;
        }
    }

    public sealed class LaunchOptions
    {
        /// <summary>附加命令行参数（可为 null）。</summary>
        public string Arguments { get; set; }

        /// <summary>启动后是否等待进程退出。</summary>
        public bool WaitForExit { get; set; }

        /// <summary>是否把原版 exe 备份成 Minecraft.Windows.portal-original.exe。</summary>
        public bool BackupOriginalExecutable { get; set; }

        public bool EnableCreatorEditor { get; set; }

        /// <summary>启动前把 Portal 兼容的 config.json 写进实例（供将来的预加载组件读取）。</summary>
        public bool WritePortalConfig { get; set; }

        /// <summary>
        /// 数据隔离。为 null 或 Policy=Native 时直接启动；
        /// 其它策略会：写 preload 配置 → 挂起创建进程 → 注入 Portal.Preload.dll 并调 Load → 恢复。
        /// </summary>
        public IsolationOptions Isolation { get; set; }

        /// <summary>账号会话载荷（RefXbox 生成的 session.json）；给了就顺手把 Portal.XUserHook.dll 部署进 preload 并注入。</summary>
        public string AccountSessionPath { get; set; }

        /// <summary>
        /// 内存中的账号会话载荷。设置后优先于 AccountSessionPath，避免把令牌落盘。
        /// </summary>
        public byte[] AccountSessionPayload { get; set; }

        /// <summary>Portal.XUserHook.dll 路径；为 null 时自动查找。</summary>
        public string XUserHookDllPath { get; set; }
    }

    /// <summary>
    /// GDK 启动器。
    ///
    /// 这里刻意只做"能跑起来"的最小集：校验实例 → 可选备份 exe → 写配置 → 起进程。
    /// Portal 在起进程之前还会做一整套 Prepare（改导入表、释放 Bootstrap/Preload、数据隔离配置），
    /// 那部分需要原生组件，本工程暂不包含，见 README「未实现项」。
    /// </summary>
    public static class GdkLauncher
    {
        public static Process Launch(BedrockInstance instance, LaunchOptions options, ILog log = null)
        {
            if (instance == null) throw new ArgumentNullException("instance");
            if (options == null) options = new LaunchOptions();
            log = log ?? NullLog.Instance;

            if (instance.BuildType != BedrockBuildType.GDK)
                throw new NotSupportedException("本工程只支持 GDK 构建，当前实例是 " + instance.BuildType);

            if (!instance.IsInstalled)
                throw new FileNotFoundException("找不到游戏可执行文件", instance.ExecutablePath);

            if (!OperatingSystemChecks.IsWindows10OrNewer())
                log.Warn("当前系统低于 Windows 10 1809（17763），GDK 版可能无法启动。");

            if (!OperatingSystemChecks.HasGamingServices())
                log.Warn("未检测到 Microsoft.GamingServices 包，GDK 游戏通常需要它才能启动。");

            if (options.BackupOriginalExecutable)
                BackupOriginal(instance, log);

            if (options.WritePortalConfig)
                PortalConfigWriter.Write(instance, log);

            string arguments = options.Arguments ?? string.Empty;
            if (options.EnableCreatorEditor)
            {
                arguments = string.IsNullOrWhiteSpace(arguments)
                    ? "minecraft://creator/?Editor=true"
                    : arguments + " minecraft://creator/?Editor=true";
            }

            log.Info("启动：" + instance.ExecutablePath +
                     (string.IsNullOrEmpty(arguments) ? string.Empty : " " + arguments));

            var startInfo = new ProcessStartInfo
            {
                FileName = instance.ExecutablePath,
                WorkingDirectory = instance.InstancePath,
                UseShellExecute = false,
                Arguments = arguments
            };

            Process process;
            bool isolate = options.Isolation != null && options.Isolation.Policy != BedrockFolderPolicy.Native;
            bool injectAccount = options.AccountSessionPayload != null ||
                                 !string.IsNullOrEmpty(options.AccountSessionPath);

            if (isolate || injectAccount)
            {
                string preloadPath;
                if (isolate)
                {
                    var prepared = DataIsolation.Prepare(instance, options.Isolation, log);
                    preloadPath = prepared.PreloadDllPath;
                    log.Info("数据隔离策略：" + options.Isolation.Policy + "，数据根目录：" + prepared.DataRoot);
                }
                else
                {
                    preloadPath = DataIsolation.Prepare(instance,
                        new IsolationOptions { Policy = BedrockFolderPolicy.Native, PreloadDllPath = null }, log)
                        .PreloadDllPath;
                }

                byte[] sessionPayload = null;
                if (injectAccount)
                {
                    sessionPayload = options.AccountSessionPayload ??
                                     File.ReadAllBytes(options.AccountSessionPath);
                    string hookPath = DeployXUserHook(instance, options.XUserHookDllPath, log);
                    log.Info("已部署账号钩子：" + hookPath + "（会话载荷 " + sessionPayload.Length + " 字节）");
                }

                var suspended = SuspendedProcess.Start(instance.ExecutablePath, arguments, instance.InstancePath);
                XUserPipeServer pipeServer = null;
                Task pipeTask = null;
                try
                {
                    if (sessionPayload != null)
                    {
                        pipeServer = new XUserPipeServer(suspended.ProcessId, sessionPayload, TimeSpan.FromSeconds(30));
                        pipeTask = pipeServer.StartAsync();
                    }

                    // 关键：管道先就位，再调 Load —— Preload 的 worker 会去加载 preload\Portal.XUserHook.dll 并调 HookInit
                    NativeInjector.LoadAndCallExport(suspended.ProcessId, preloadPath, "Load", TimeSpan.FromSeconds(30));
                    suspended.Resume();
                    process = Process.GetProcessById(suspended.ProcessId);
                    log.Info("已注入并恢复进程，PID=" + process.Id);

                    if (pipeTask != null)
                    {
                        if (!pipeTask.Wait(TimeSpan.FromSeconds(35)))
                            log.Warn("账号会话管道在超时前没有被游戏侧连接（可能 HookInit 未执行）");
                        else if (pipeTask.IsFaulted)
                            log.Error("账号会话管道出错：" + (pipeTask.Exception == null ? "未知" : pipeTask.Exception.GetBaseException().Message));
                        else
                            log.Info("账号会话已通过命名管道交给游戏进程");
                    }
                }
                catch
                {
                    suspended.Terminate();
                    throw;
                }
                finally
                {
                    if (pipeServer != null) pipeServer.Dispose();
                    suspended.Dispose();
                }
            }
            else
            {
                process = Process.Start(startInfo);
                if (process == null) throw new InvalidOperationException("CreateProcess 失败");
                log.Info("已启动，PID=" + process.Id);
            }

            if (options.WaitForExit)
            {
                process.WaitForExit();
                // 注入路径下的 Process 是 GetProcessById 拿到的，读 ExitCode 会抛 InvalidOperationException。
                int? exitCode = null;
                try { exitCode = process.ExitCode; }
                catch (InvalidOperationException) { }
                log.Info("游戏退出" + (exitCode.HasValue ? "，ExitCode=" + exitCode.Value : string.Empty));
            }

            return process;
        }

        private const string XUserHookDllName = "Portal.XUserHook.dll";

        /// <summary>把 Portal.XUserHook.dll 部署到 &lt;实例&gt;\preload\，供 Portal.Preload.dll 自动加载。</summary>
        private static string DeployXUserHook(BedrockInstance instance, string explicitPath, ILog log)
        {
            string source = null;
            if (!string.IsNullOrWhiteSpace(explicitPath))
            {
                if (!File.Exists(explicitPath)) throw new FileNotFoundException("指定的账号钩子不存在", explicitPath);
                source = explicitPath;
            }
            else
            {
                foreach (string candidate in EnumerateHookCandidates(instance.InstancePath))
                {
                    if (File.Exists(candidate)) { source = candidate; break; }
                }
            }

            if (source == null)
                throw new FileNotFoundException("找不到 " + XUserHookDllName + "，请用 --hook 指定路径");

            string preloadDir = Path.Combine(instance.InstancePath, "preload");
            Directory.CreateDirectory(preloadDir);
            string destination = Path.Combine(preloadDir, XUserHookDllName);
            try
            {
                File.Copy(source, destination, true);
            }
            catch (IOException)
            {
                // 目标被占用（上一轮的游戏进程还没退干净）时，只要已有同名文件就继续用。
                if (!File.Exists(destination)) throw;
            }
            return destination;
        }

        private static System.Collections.Generic.IEnumerable<string> EnumerateHookCandidates(string instancePath)
        {
            yield return Path.Combine(instancePath, "preload", XUserHookDllName);
            string baseDirectory = AppDomain.CurrentDomain.BaseDirectory;
            if (!string.IsNullOrEmpty(baseDirectory))
            {
                yield return Path.Combine(baseDirectory, XUserHookDllName);
            }
        }

        private static void BackupOriginal(BedrockInstance instance, ILog log)
        {
            string backupDirectory = Path.Combine(instance.InstancePath, BedrockConstants.PortalConfigFolder);
            Directory.CreateDirectory(backupDirectory);
            string backupPath = Path.Combine(backupDirectory, BedrockConstants.OriginalExecutableName);

            if (File.Exists(backupPath)) return;
            File.Copy(instance.ExecutablePath, backupPath, true);
            log.Info("已备份原版可执行文件：" + backupPath);
        }
    }

    /// <summary>
    /// 生成 Portal 兼容的实例配置，方便将来把这份试做代码直接接进主项目 / 复用 Portal 的原生预加载组件。
    ///
    /// 字段名与 Portal 的 BedrockInstanceConfig（JsonPropertyName）完全一致；
    /// 注意 buildType / type 在 Portal 里是枚举，System.Text.Json 默认序列化成数字：
    ///   buildType: 0 = GDK, 1 = UWP
    ///   type:      0 = Release, 1 = Preview
    /// </summary>
    public static class PortalConfigWriter
    {
        public static void Write(BedrockInstance instance, ILog log = null)
        {
            log = log ?? NullLog.Instance;
            string configDirectory = Path.Combine(instance.InstancePath, BedrockConstants.PortalConfigFolder);
            Directory.CreateDirectory(configDirectory);

            string instanceConfigPath = Path.Combine(configDirectory, "instance.json");
            var builder = new StringBuilder();
            builder.Append("{\n");
            builder.Append("  \"name\": ").Append(Quote(instance.Name)).Append(",\n");
            builder.Append("  \"version\": ").Append(Quote(instance.PackageVersion)).Append(",\n");
            builder.Append("  \"description\": \"\",\n");
            builder.Append("  \"buildType\": ").Append((int)instance.BuildType).Append(",\n");
            builder.Append("  \"type\": ").Append((int)instance.ReleaseType).Append(",\n");
            builder.Append("  \"enableIndependentInstance\": false,\n");
            builder.Append("  \"enableLauncherSharedData\": false,\n");
            builder.Append("  \"enableMouseLock\": false,\n");
            builder.Append("  \"enableMouseLockForGdk\": false,\n");
            builder.Append("  \"mouseLockInset\": 2,\n");
            builder.Append("  \"mouseLockHotkey\": \"Ctrl+Alt\",\n");
            builder.Append("  \"launchArguments\": \"\",\n");
            builder.Append("  \"enableCreatorEditor\": false,\n");
            builder.Append("  \"enableLaunchInfo\": true\n");
            builder.Append("}\n");

            File.WriteAllText(instanceConfigPath, builder.ToString(), new UTF8Encoding(false));
            log.Info("已写入实例配置：" + instanceConfigPath);
        }

        private static string Quote(string value)
        {
            if (value == null) return "\"\"";
            return "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        }
    }

    internal static class OperatingSystemChecks
    {
        public static bool IsWindows10OrNewer()
        {
            // .NET Framework 4.5 的 Environment.OSVersion 没有 Win10 兼容清单时会谎报 6.2，
            // 所以直接读注册表里的真实版本号。
            try
            {
                using (var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                    @"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                {
                    if (key != null)
                    {
                        object major = key.GetValue("CurrentMajorVersionNumber");
                        if (major is int value && value >= 10) return true;

                        string build = key.GetValue("CurrentBuildNumber") as string;
                        int buildNumber;
                        if (build != null && int.TryParse(build, out buildNumber) && buildNumber >= 10240)
                            return true;
                    }
                }
            }
            catch (Exception)
            {
                // 读不到就退化为按 OSVersion 判断。
            }

            var version = Environment.OSVersion.Version;
            return version.Major >= 10;
        }

        /// <summary>用 PowerShell 查 Microsoft.GamingServices 包（.NET 4.5 没有 PackageManager 托管封装）。</summary>
        public static bool HasGamingServices()
        {
            try
            {
                var startInfo = new ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    Arguments = "-NoProfile -NonInteractive -Command \"(Get-AppxPackage -Name Microsoft.GamingServices).Count\""
                };
                using (var process = Process.Start(startInfo))
                {
                    if (process == null) return false;
                    string output = process.StandardOutput.ReadToEnd().Trim();
                    process.WaitForExit(15000);
                    int count;
                    return int.TryParse(output, NumberStyles.Integer, CultureInfo.InvariantCulture, out count) && count > 0;
                }
            }
            catch (Exception)
            {
                return false;
            }
        }
    }
}
