using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace JerryCraft.Bedrock.Gdk
{
    /// <summary>
    /// 数据隔离策略。语义与 Portal 的 folderPolicyString 一一对应：
    ///   Native       —— 不隔离，直接用 %APPDATA%\Minecraft Bedrock（Portal 里叫 native）
    ///   Shares       —— 隔离到实例目录下的 "Minecraft Bedrock[ Preview]"
    ///   Independence —— 隔离到 <实例>\config\Portal\isolation
    ///   Portal       —— 隔离到 %APPDATA%\cc.tiouo.Portal\Bedrock（多个实例共用一份）
    /// </summary>
    public enum BedrockFolderPolicy
    {
        Native,
        Shares,
        Independence,
        Portal
    }

    public sealed class IsolationOptions
    {
        public BedrockFolderPolicy Policy { get; set; }

        /// <summary>Portal.Preload.dll 的路径；为 null 时按常见位置自动查找。</summary>
        public string PreloadDllPath { get; set; }

        /// <summary>是否启用"启动信息"改写（会把 .lang 的版权行替换成自定义文字）。</summary>
        public bool EnableLaunchInfo { get; set; }
    }

    public sealed class IsolationResult
    {
        public string DataRoot { get; internal set; }
        public string ConfigPath { get; internal set; }
        public string PreloadDllPath { get; internal set; }
        public string NativeLogPath { get; internal set; }
    }

    /// <summary>
    /// 数据隔离的"落地"部分：写 Portal.Preload.dll 认得的 config.json、准备隔离目录、部署组件。
    ///
    /// 真正干活的是 Portal.Preload.dll —— 它在目标进程里挂钩 8 个 ntdll 文件 API，
    /// 把 %APPDATA%\Minecraft Bedrock 下的访问改成"隔离根 + 相对路径"，
    /// 且不改调用方的绝对路径，而是替换 OBJECT_ATTRIBUTES 的 RootDirectory，
    /// 所以子进程、相对路径、目录枚举都能自然跟随。
    /// </summary>
    public static class DataIsolation
    {
        public const string PreloadDllName = "Portal.Preload.dll";
        public const string ConfigFolderName = @"config\Portal";

        public static IsolationResult Prepare(BedrockInstance instance, IsolationOptions options, ILog log = null)
        {
            if (instance == null) throw new ArgumentNullException("instance");
            if (options == null) options = new IsolationOptions();
            log = log ?? NullLog.Instance;

            if (instance.BuildType != BedrockBuildType.GDK)
                throw new NotSupportedException("数据隔离只对 GDK 构建有效（UWP 走 AppContainer，路径本来就隔离）");

            string configFolder = Path.Combine(instance.InstancePath, ConfigFolderName);
            Directory.CreateDirectory(configFolder);
            string logFolder = Path.Combine(configFolder, "logs");
            Directory.CreateDirectory(logFolder);

            string preloadPath = ResolvePreloadDll(options.PreloadDllPath, instance.InstancePath);
            string deployed = Path.Combine(instance.InstancePath, PreloadDllName);
            if (!SameFile(preloadPath, deployed))
            {
                File.Copy(preloadPath, deployed, true);
                log.Info("已部署预加载组件：" + deployed);
            }

            string dataRoot = GetDataRoot(instance, options.Policy);
            if (dataRoot != null)
            {
                Directory.CreateDirectory(dataRoot);
                log.Info("隔离根目录：" + dataRoot);
            }

            string nativeLogFile = "native-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" +
                                   Guid.NewGuid().ToString("N") + ".log";
            string configPath = Path.Combine(configFolder, "config.json");
            File.WriteAllText(configPath, BuildConfigJson(options, instance, nativeLogFile), new UTF8Encoding(false));
            log.Info("已写入预加载配置：" + configPath);

            return new IsolationResult
            {
                DataRoot = dataRoot,
                ConfigPath = configPath,
                PreloadDllPath = deployed,
                NativeLogPath = Path.Combine(logFolder, nativeLogFile)
            };
        }

        /// <summary>隔离后的游戏数据根目录；Native 策略返回 null 表示"不重定向"。</summary>
        public static string GetDataRoot(BedrockInstance instance, BedrockFolderPolicy policy)
        {
            string instancePath = instance.InstancePath;
            string folderName = instance.ReleaseType == BedrockReleaseType.Preview
                ? "Minecraft Bedrock Preview"
                : "Minecraft Bedrock";

            switch (policy)
            {
                case BedrockFolderPolicy.Shares:
                    return Path.Combine(instancePath, folderName);
                case BedrockFolderPolicy.Independence:
                    return Path.Combine(instancePath, ConfigFolderName, "isolation");
                case BedrockFolderPolicy.Portal:
                    return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                        "cc.tiouo.Portal", "Bedrock");
                default:
                    return null;
            }
        }

        private static string BuildConfigJson(IsolationOptions options, BedrockInstance instance, string nativeLogFile)
        {
            string policy = PolicyToString(options.Policy);
            bool isolated = options.Policy != BedrockFolderPolicy.Native;
            int versionType = instance.ReleaseType == BedrockReleaseType.Release ? 1 : 0;

            var builder = new StringBuilder();
            builder.Append("{\n");
            builder.Append("  \"config\": {\n");
            builder.Append("    \"isConsole\": false,\n");
            builder.Append("    \"isVersionIsolated\": ").Append(isolated ? "true" : "false").Append(",\n");
            builder.Append("    \"isDetailedLog\": false,\n");
            builder.Append("    \"launchInfoEnabled\": ").Append(options.EnableLaunchInfo ? "true" : "false").Append(",\n");
            builder.Append("    \"folderPolicyString\": \"").Append(policy).Append("\",\n");
            builder.Append("    \"nativeLogFile\": \"").Append(nativeLogFile).Append("\"\n");
            builder.Append("  },\n");
            builder.Append("  \"info\": {\n");
            builder.Append("    \"versionType\": ").Append(versionType).Append("\n");
            builder.Append("  }\n");
            builder.Append("}\n");
            return builder.ToString();
        }

        private static string PolicyToString(BedrockFolderPolicy policy)
        {
            switch (policy)
            {
                case BedrockFolderPolicy.Shares: return "shares";
                case BedrockFolderPolicy.Independence: return "independence";
                case BedrockFolderPolicy.Portal: return "portal";
                default: return "native";
            }
        }

        private static string ResolvePreloadDll(string explicitPath, string instancePath)
        {
            if (!string.IsNullOrWhiteSpace(explicitPath))
            {
                if (!File.Exists(explicitPath)) throw new FileNotFoundException("指定的预加载组件不存在", explicitPath);
                return Path.GetFullPath(explicitPath);
            }

            foreach (string candidate in EnumerateCandidates(instancePath))
            {
                if (File.Exists(candidate)) return candidate;
            }

            throw new FileNotFoundException(
                "找不到 " + PreloadDllName + "。请用 --preload 指定，或把它放到程序目录 / 实例目录下。");
        }

        private static IEnumerable<string> EnumerateCandidates(string instancePath)
        {
            yield return Path.Combine(instancePath, PreloadDllName);

            string baseDirectory = AppDomain.CurrentDomain.BaseDirectory;
            if (!string.IsNullOrEmpty(baseDirectory))
            {
                yield return Path.Combine(baseDirectory, PreloadDllName);
                yield return Path.Combine(baseDirectory, "preload", PreloadDllName);
            }
        }

        private static bool SameFile(string left, string right)
        {
            try
            {
                if (!File.Exists(right)) return false;
                var a = new FileInfo(left);
                var b = new FileInfo(right);
                if (a.Length != b.Length) return false;
                return string.Equals(PackageDownloader.ComputeMd5(left), PackageDownloader.ComputeMd5(right),
                    StringComparison.OrdinalIgnoreCase);
            }
            catch (IOException)
            {
                return false;
            }
        }
    }
}
