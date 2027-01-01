using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using JerryCraft.Bedrock.Gdk;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    /// <summary>基岩版实例的展示信息。</summary>
    public sealed class BedrockInstanceInfo
    {
        public string Name { get; set; }
        public string Version { get; set; }
        public string BuildType { get; set; }
        public string ReleaseType { get; set; }
        public string Path { get; set; }
        public string Detail => (string.IsNullOrEmpty(Version) ? "未知版本" : Version) +
                                (string.IsNullOrEmpty(BuildType) ? string.Empty : " · " + BuildType);
    }

    /// <summary>
    /// 主启动器里基岩版（GDK）能力的统一入口：扫描实例、下载安装、启动。
    /// 具体的下载/解密/解包/隔离注入实现在 Minecraft\Bedrock\Runtime 下（与 Java 端平级）。
    /// </summary>
    public static class BedrockService
    {
        /// <summary>基岩版客户端实例根目录：&lt;启动器目录&gt;\BedrockEdition\Client\&lt;版本号&gt;。</summary>
        public static string VersionsRoot => LauncherLayout.Current.BedrockClient;

        /// <summary>基岩版服务端目录：&lt;启动器目录&gt;\BedrockEdition\Server。</summary>
        public static string ServerRoot => LauncherLayout.Current.BedrockServer;

        public static List<BedrockInstanceInfo> ScanInstances()
        {
            var result = new List<BedrockInstanceInfo>();
            string root = VersionsRoot;
            if (!Directory.Exists(root)) return result;

            foreach (string dir in Directory.GetDirectories(root))
            {
                if (!File.Exists(System.IO.Path.Combine(dir, BedrockConstants.GameExecutableName))) continue;
                try
                {
                    var instance = BedrockInstance.Load(dir);
                    result.Add(new BedrockInstanceInfo
                    {
                        Name = instance.Name,
                        Version = instance.PackageVersion,
                        BuildType = instance.BuildType.ToString(),
                        ReleaseType = instance.ReleaseType.ToString(),
                        Path = dir
                    });
                }
                catch (Exception)
                {
                    // 扫描失败的单目录跳过，不影响其它实例
                }
            }

            return result.OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        public static GdkInstaller CreateInstaller(ILog log)
        {
            return new GdkInstaller(GdkInstaller.DefaultCacheDirectory, log ?? NullLog.Instance);
        }

        /// <summary>把某个 GDK 版本安装到 &lt;启动器目录&gt;\BedrockEdition\Client\&lt;版本号&gt;。</summary>
        public static async Task InstallAsync(BedrockVersion version, IProgress<InstallProgress> progress,
            ILog log, CancellationToken cancellationToken)
        {
            log = log ?? NullLog.Instance;
            string explicitHex = BedrockKeyStore.ResolveExplicitHex(version.IsPreview, log);
            Cik cik = CikProvider.Resolve(version.IsPreview, explicitHex, AppDomain.CurrentDomain.BaseDirectory, log);
            if (cik == null)
                throw new InvalidOperationException(
                    "缺少基岩版解密密钥。请到「设置 → 基岩版」导入密钥文件，" +
                    "或者配置 JERRYCRAFT_GDK_CIK / PRE_MC_KEY / REL_MC_KEY 环境变量。");

            string destination = System.IO.Path.Combine(VersionsRoot, version.Id);
            if (Directory.Exists(destination))
                throw new InvalidOperationException("目标目录已存在：" + destination);

            var installer = CreateInstaller(log);
            try
            {
                await installer.InstallAsync(version, destination, cik, progress, cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                // 只在本次新建的目标目录里清理半成品，下载缓存保留，重试不用重下。
                try
                {
                    if (Directory.Exists(destination)) Directory.Delete(destination, true);
                }
                catch
                {
                    // 清理失败不覆盖真正的安装/取消异常。
                }
                throw;
            }
        }

        /// <summary>启动一个已安装的基岩版实例：优先数据隔离（需要 Portal.Preload.dll），没有组件则退回不隔离。</summary>
        public static Process Launch(BedrockInstanceInfo info, ILog log)
        {
            return Launch(info, null, log);
        }

        /// <summary>
        /// 启动实例，并可通过内存中的会话载荷注入 Xbox 账号。
        /// 会话载荷来自 <see cref="BedrockAuthService.CreateSessionPayloadAsync"/>，不会写入磁盘。
        /// </summary>
        public static Process Launch(BedrockInstanceInfo info, byte[] accountSessionPayload, ILog log)
        {
            log = log ?? NullLog.Instance;
            if (info == null) throw new ArgumentNullException("info");
            string baseDirectory = AppDomain.CurrentDomain.BaseDirectory;
            string helperPath = System.IO.Path.Combine(baseDirectory, HelperFileName);
            string preloadPath = System.IO.Path.Combine(baseDirectory, "Portal.Preload.dll");
            string hookPath = System.IO.Path.Combine(baseDirectory, "Portal.XUserHook.dll");

            BedrockFolderPolicy policy;
            if (!Enum.TryParse(SettingsManager.GetBedrockIsolationPolicy(), true, out policy))
                policy = BedrockFolderPolicy.Independence;

            if (!File.Exists(helperPath))
            {
                log.Warn("未找到 64 位基岩启动组件 " + HelperFileName +
                         "，本次以不隔离、不注入账号的方式启动。");
                return LaunchDirect(info, log);
            }

            if ((policy != BedrockFolderPolicy.Native || accountSessionPayload != null) &&
                !File.Exists(preloadPath))
            {
                log.Warn("未找到 Portal.Preload.dll，已跳过数据隔离" +
                         (accountSessionPayload != null ? "和账号会话注入。" : "。"));
                policy = BedrockFolderPolicy.Native;
                accountSessionPayload = null;
            }

            if (accountSessionPayload != null && !File.Exists(hookPath))
            {
                log.Warn("未找到 Portal.XUserHook.dll，已跳过 Xbox 账号会话注入。");
                accountSessionPayload = null;
            }

            if (policy == BedrockFolderPolicy.Native && accountSessionPayload == null)
                return LaunchDirect(info, log);

            return LaunchThroughHelper(info, policy, helperPath, preloadPath, hookPath,
                accountSessionPayload, log);
        }

        private const string HelperFileName = "JerryCraft.BedrockLaunchHelper.exe";

        private static Process LaunchDirect(BedrockInstanceInfo info, ILog log)
        {
            string executable = System.IO.Path.Combine(info.Path, BedrockConstants.GameExecutableName);
            if (!File.Exists(executable))
                throw new FileNotFoundException("找不到游戏可执行文件", executable);
            log.Info("直接启动基岩版（不隔离、不注入账号）：" + executable);
            var startInfo = new ProcessStartInfo
            {
                FileName = executable,
                WorkingDirectory = info.Path,
                UseShellExecute = false,
            };
            var process = Process.Start(startInfo);
            if (process == null) throw new InvalidOperationException("CreateProcess 失败");
            return process;
        }

        private static Process LaunchThroughHelper(BedrockInstanceInfo info, BedrockFolderPolicy policy,
            string helperPath, string preloadPath, string hookPath, byte[] accountSessionPayload, ILog log)
        {
            var arguments = new StringBuilder();
            arguments.Append("--instance ").Append(QuoteArgument(info.Path));
            arguments.Append(" --policy ").Append(policy.ToString());
            if (File.Exists(preloadPath))
                arguments.Append(" --preload ").Append(QuoteArgument(preloadPath));
            if (accountSessionPayload != null && File.Exists(hookPath))
                arguments.Append(" --hook ").Append(QuoteArgument(hookPath));
            if (accountSessionPayload != null)
                arguments.Append(" --session");

            var startInfo = new ProcessStartInfo
            {
                FileName = helperPath,
                Arguments = arguments.ToString(),
                WorkingDirectory = AppDomain.CurrentDomain.BaseDirectory,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = new UTF8Encoding(false),
                StandardErrorEncoding = new UTF8Encoding(false),
            };

            Process helper = null;
            try
            {
                helper = Process.Start(startInfo);
                if (helper == null) throw new InvalidOperationException("无法启动 64 位基岩启动组件");

                if (accountSessionPayload != null)
                    helper.StandardInput.Write(Convert.ToBase64String(accountSessionPayload));
                helper.StandardInput.Close();

                var errorTask = helper.StandardError.ReadToEndAsync();
                string stdout = helper.StandardOutput.ReadToEnd();
                if (!helper.WaitForExit(120000))
                {
                    try { helper.Kill(); } catch { }
                    throw new TimeoutException("基岩版启动组件在 120 秒内没有返回。");
                }
                string stderr = errorTask.GetAwaiter().GetResult();
                if (!string.IsNullOrWhiteSpace(stderr))
                    log.Info(stderr.Trim());

                if (helper.ExitCode != 0)
                    throw new InvalidOperationException("64 位基岩启动组件失败：" +
                        (string.IsNullOrWhiteSpace(stderr) ? "退出码 " + helper.ExitCode : stderr.Trim()));

                int pid;
                if (!TryParsePid(stdout, out pid))
                    throw new InvalidDataException("64 位基岩启动组件没有返回游戏进程 PID。");
                return Process.GetProcessById(pid);
            }
            finally
            {
                if (helper != null) helper.Dispose();
            }
        }

        private static bool TryParsePid(string output, out int pid)
        {
            pid = 0;
            if (string.IsNullOrEmpty(output)) return false;
            foreach (string rawLine in output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string line = rawLine.Trim();
                if (!line.StartsWith("PID=", StringComparison.OrdinalIgnoreCase)) continue;
                if (int.TryParse(line.Substring(4), out pid) && pid > 0) return true;
            }
            return false;
        }

        private static string QuoteArgument(string value)
        {
            if (value == null) return "\"\"";
            var builder = new StringBuilder();
            builder.Append('"');
            int backslashes = 0;
            foreach (char c in value)
            {
                if (c == '\\')
                {
                    backslashes++;
                }
                else if (c == '"')
                {
                    builder.Append('\\', backslashes * 2 + 1).Append('"');
                    backslashes = 0;
                }
                else
                {
                    if (backslashes > 0)
                    {
                        builder.Append('\\', backslashes);
                        backslashes = 0;
                    }
                    builder.Append(c);
                }
            }
            if (backslashes > 0) builder.Append('\\', backslashes * 2);
            builder.Append('"');
            return builder.ToString();
        }
    }

    /// <summary>把基岩运行时的日志转成普通字符串回调，供界面显示。</summary>
    public sealed class BedrockLog : ILog
    {
        private readonly Action<string> _sink;

        public BedrockLog(Action<string> sink)
        {
            _sink = sink;
        }

        public void Info(string message) { _sink("[Bedrock] " + message); }
        public void Warn(string message) { _sink("[Bedrock] 警告: " + message); }
        public void Error(string message) { _sink("[Bedrock] 错误: " + message); }
    }
}
