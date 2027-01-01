using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Updater;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    /// <summary>
    /// Java 版离线皮肤 Agent 的下载、自动更新和启动参数生成。
    /// JAR 放在 Launcher Setting\Natives；Agent 的运行缓存放在 Launcher Setting\Cache\JESkinAgent。
    /// </summary>
    public static class JavaAgentService
    {
        public const string DefaultManifestUrl =
            "https://raw.githubusercontent.com/Jerry-Play-MC/Jerry-Craft-Launcher_WPF/JESkinAgent/latest.json";
        public const string AgentJarFileName = "skin-agent.jar";
        private const int ManifestTimeoutSeconds = 12;
        private const int DownloadTimeoutSeconds = 30;
        private const int LaunchUpdateWaitMilliseconds = 30000;
        private const int VersionQueryTimeoutMilliseconds = 15000;

        private static readonly object UpdateGate = new object();
        private static readonly SemaphoreSlim UpdateSerial = new SemaphoreSlim(1, 1);
        private static Task<bool> _updateTask;
        private static string _updateJavaPath;

        public sealed class AgentManifest
        {
            public string version { get; set; }
            public string notes { get; set; }
            public string url { get; set; }
            public string sha256 { get; set; }
            public long size { get; set; }
        }

        public static string NativeDirectory
        {
            get { return Path.Combine(App.settingPath, "Natives"); }
        }

        public static string AgentJarPath
        {
            get { return Path.Combine(NativeDirectory, AgentJarFileName); }
        }

        /// <summary>Agent 的第一个位置参数：运行缓存位于 Cache 下，只把此目录交给它做清理。</summary>
        public static string RuntimeCacheDirectory
        {
            get { return Path.Combine(App.cachePath, "JESkinAgent"); }
        }

        /// <summary>正式清单地址；可用环境变量临时覆盖，便于镜像测试或离线部署。</summary>
        public static string ManifestUrl
        {
            get
            {
                string configured = Environment.GetEnvironmentVariable(
                    "JERRYCRAFT_JAVA_AGENT_MANIFEST_URL");
                return string.IsNullOrWhiteSpace(configured)
                    ? DefaultManifestUrl : configured.Trim();
            }
        }

        /// <summary>启动后台检查并下载/更新 Agent；优先使用自动找到的 Java 执行 -version。</summary>
        public static Task<bool> UpdateInBackgroundAsync()
        {
            return UpdateInBackgroundAsync(FindJavaRuntime());
        }

        /// <summary>使用指定 java.exe / javaw.exe 检查本地 Agent 内部版本。</summary>
        public static Task<bool> UpdateInBackgroundAsync(string javaPath)
        {
            string effectiveJavaPath = ResolveJavaPath(javaPath);
            lock (UpdateGate)
            {
                if (_updateTask == null || _updateTask.IsCompleted ||
                    !string.Equals(_updateJavaPath, effectiveJavaPath, StringComparison.OrdinalIgnoreCase))
                {
                    _updateJavaPath = effectiveJavaPath;
                    string javaForTask = effectiveJavaPath;
                    _updateTask = Task.Run(new Func<Task<bool>>(() => UpdateOnceAsync(javaForTask)));
                }
                return _updateTask;
            }
        }

        /// <summary>
        /// 启动 Java 客户端前强制完成一次清单检查和下载/更新。检查失败但本地已有 JAR 时
        /// 继续使用本地版本；没有可用 JAR 时抛出异常，由调用方取消本次启动并向用户报错。
        /// </summary>
        public static string EnsureReadyForLaunch()
        {
            return EnsureReadyForLaunch(null);
        }

        public static string EnsureReadyForLaunch(string javaPath)
        {
            Task<bool> task = UpdateInBackgroundAsync(javaPath);
            try
            {
                if (!task.Wait(LaunchUpdateWaitMilliseconds))
                    LogWarn("等待 Java Agent 清单检查和下载超时");
            }
            catch (Exception ex)
            {
                LogWarn("等待 Java Agent 清单检查和下载失败: " + ex.Message);
            }

            if (File.Exists(AgentJarPath))
                return AgentJarPath;

            throw new InvalidOperationException(
                "Java Agent 下载失败或尚未完成，已取消启动。请检查网络，并确认 "
                + "JESkinAgent 分支的 latest.json 已经提交并推送。清单地址: " + ManifestUrl);
        }

        private static async Task<bool> UpdateOnceAsync(string javaPath)
        {
            await UpdateSerial.WaitAsync().ConfigureAwait(false);
            string tempPath = null;
            try
            {
                Directory.CreateDirectory(NativeDirectory);
                Directory.CreateDirectory(RuntimeCacheDirectory);
                AgentManifest manifest = await FetchManifestAsync().ConfigureAwait(false);
                ValidateManifest(manifest);

                bool localExists = File.Exists(AgentJarPath);
                string localVersion = null;
                if (localExists && !string.IsNullOrWhiteSpace(javaPath))
                    localVersion = TryReadAgentVersion(AgentJarPath, javaPath);

                if (!string.IsNullOrWhiteSpace(localVersion))
                {
                    if (!UpdateService.IsNewer(manifest.version, localVersion))
                    {
                        LogInfo("Java Agent 已是最新版本 " + localVersion
                            + "（清单 " + manifest.version + "），跳过 JAR 下载");
                        return true;
                    }
                    LogInfo("发现 Java Agent 新版本 " + manifest.version + "（本地 " + localVersion + "）");
                }
                else if (localExists)
                {
                    // 首次启动尚未找到 Java 或版本查询失败时，仍可用清单哈希判断是否已经是最新文件。
                    try
                    {
                        string localHash = ComputeFileSha256(AgentJarPath);
                        if (string.Equals(localHash, manifest.sha256, StringComparison.OrdinalIgnoreCase))
                        {
                            LogInfo("本地 Java Agent 版本未能通过 -version 读取，但文件与清单一致，跳过下载");
                            return true;
                        }
                    }
                    catch (Exception ex)
                    {
                        LogWarn("读取本地 Java Agent 校验值失败: " + ex.Message);
                    }
                    LogWarn("无法读取本地 Java Agent 版本且文件与清单不一致，准备下载清单版本 "
                        + manifest.version);
                }

                tempPath = Path.Combine(NativeDirectory,
                    AgentJarFileName + ".download-" + Guid.NewGuid().ToString("N") + ".tmp");
                await DownloadJarFromMirrorsAsync(manifest, tempPath).ConfigureAwait(false);
                ValidateDownloadedFile(tempPath, manifest);
                if (!string.IsNullOrWhiteSpace(javaPath))
                {
                    string downloadedVersion = TryReadAgentVersion(tempPath, javaPath);
                    if (!string.IsNullOrEmpty(downloadedVersion) &&
                        !string.Equals(downloadedVersion, manifest.version, StringComparison.OrdinalIgnoreCase))
                    {
                        throw new InvalidDataException(
                            "下载的 Java Agent 内部版本 " + downloadedVersion
                            + " 与 latest.json 版本 " + manifest.version + " 不一致");
                    }
                }
                ReplaceJar(tempPath, AgentJarPath);
                tempPath = null;

                LogInfo("Java Agent 已更新到 " + manifest.version + ": " + AgentJarPath
                    + "，大小 " + manifest.size + "，SHA-256 " + manifest.sha256);
                return true;
            }
            catch (Exception ex)
            {
                if (File.Exists(AgentJarPath))
                    LogWarn("检查或更新 Java Agent 失败，继续使用本地已有版本: " + ex.Message);
                else
                    LogWarn("检查或更新 Java Agent 失败，本地还没有可用版本: " + ex.Message);
                return false;
            }
            finally
            {
                if (!string.IsNullOrEmpty(tempPath))
                {
                    try { if (File.Exists(tempPath)) File.Delete(tempPath); }
                    catch (Exception) { }
                }
                UpdateSerial.Release();
            }
        }

        private static async Task<AgentManifest> FetchManifestAsync()
        {
            Exception last = null;
            foreach (string url in BuildAgentUrls(ManifestUrl))
            {
                using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(ManifestTimeoutSeconds)))
                {
                    try
                    {
                        string json = await UpdateService.DownloadStringAsync(url, timeout.Token)
                            .ConfigureAwait(false);
                        var manifest = new JavaScriptSerializer().Deserialize<AgentManifest>(json);
                        if (manifest == null)
                            throw new InvalidDataException("latest.json 内容为空");
                        return manifest;
                    }
                    catch (Exception ex)
                    {
                        last = ex;
                        LogInfo("Java Agent 更新清单源失败: " + url + " | " + ex.Message);
                    }
                }
            }
            throw new IOException("读取 Java Agent latest.json 的所有源都失败了", last);
        }

        private static string ResolveJavaPath(string javaPath)
        {
            if (!string.IsNullOrWhiteSpace(javaPath) && File.Exists(javaPath))
            {
                string full = Path.GetFullPath(javaPath);
                // 游戏进程使用 javaw.exe，但查询版本需要能看到 stdout，优先使用同目录的 java.exe。
                if (string.Equals(Path.GetFileName(full), "javaw.exe", StringComparison.OrdinalIgnoreCase))
                {
                    string consoleJava = Path.Combine(Path.GetDirectoryName(full), "java.exe");
                    if (File.Exists(consoleJava)) return consoleJava;
                }
                return full;
            }
            return FindJavaRuntime();
        }

        private static string FindJavaRuntime()
        {
            try
            {
                string builtInRoot = App.javaPath;
                if (Directory.Exists(builtInRoot))
                {
                    foreach (string directory in Directory.GetDirectories(builtInRoot))
                    {
                        string candidate = Path.Combine(directory, "bin", "java.exe");
                        if (File.Exists(candidate)) return candidate;
                    }
                }
            }
            catch (Exception)
            {
            }

            try
            {
                foreach (JavaLocator.JavaCandidate candidate in JavaLocator.GetAllCandidates(null))
                {
                    if (candidate == null || string.IsNullOrEmpty(candidate.Path)) continue;
                    string directory = Path.GetDirectoryName(candidate.Path);
                    string consoleJava = Path.Combine(directory, "java.exe");
                    if (File.Exists(consoleJava)) return consoleJava;
                }
            }
            catch (Exception)
            {
            }

            try
            {
                string javaHome = Environment.GetEnvironmentVariable("JAVA_HOME");
                if (!string.IsNullOrWhiteSpace(javaHome))
                {
                    string candidate = Path.Combine(javaHome.Trim().Trim('"'), "bin", "java.exe");
                    if (File.Exists(candidate)) return candidate;
                }
            }
            catch (Exception)
            {
            }

            try
            {
                string path = Environment.GetEnvironmentVariable("PATH") ?? "";
                foreach (string entry in path.Split(';'))
                {
                    if (string.IsNullOrWhiteSpace(entry)) continue;
                    string candidate = Path.Combine(entry.Trim().Trim('"'), "java.exe");
                    if (File.Exists(candidate)) return candidate;
                }
            }
            catch (Exception)
            {
            }
            return null;
        }

        /// <summary>
        /// 运行 java -jar &lt;agent.jar&gt; -version，读取 AgentMain 输出的内部版本。
        /// 仅用于更新判断，不启动 Agent、HTTP、同步或 Minecraft 转换。
        /// </summary>
        private static string TryReadAgentVersion(string jarPath, string javaPath)
        {
            if (string.IsNullOrWhiteSpace(jarPath) || string.IsNullOrWhiteSpace(javaPath) ||
                !File.Exists(jarPath) || !File.Exists(javaPath))
                return null;

            try
            {
                var startInfo = new ProcessStartInfo
                {
                    FileName = javaPath,
                    Arguments = "-jar \"" + jarPath + "\" -version",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using (Process process = Process.Start(startInfo))
                {
                    if (process == null) return null;
                    if (!process.WaitForExit(VersionQueryTimeoutMilliseconds))
                    {
                        try { process.Kill(); } catch (Exception) { }
                        LogWarn("读取 Java Agent 内部版本超时: " + jarPath);
                        return null;
                    }

                    string output = process.StandardOutput.ReadToEnd();
                    string error = process.StandardError.ReadToEnd();
                    if (process.ExitCode != 0)
                    {
                        LogWarn("Java Agent -version 返回退出码 " + process.ExitCode
                            + (string.IsNullOrWhiteSpace(error) ? "" : "：" + error.Trim()));
                        return null;
                    }

                    string version = (output ?? "").Trim();
                    if (!IsVersionLike(version))
                    {
                        LogWarn("Java Agent -version 输出了无法识别的版本: " + version);
                        return null;
                    }
                    return version;
                }
            }
            catch (Exception ex)
            {
                LogWarn("读取 Java Agent 内部版本失败: " + ex.Message);
                return null;
            }
        }

        private static bool IsVersionLike(string value)
        {
            if (string.IsNullOrWhiteSpace(value) || value.Length > 64) return false;
            bool hasDigit = false;
            bool hasDot = false;
            foreach (char c in value)
            {
                if (c >= '0' && c <= '9') hasDigit = true;
                else if (c == '.') hasDot = true;
                else return false;
            }
            return hasDigit && hasDot && value[0] != '.' && value[value.Length - 1] != '.';
        }

        private static void ValidateManifest(AgentManifest manifest)
        {
            if (string.IsNullOrWhiteSpace(manifest.version))
                throw new InvalidDataException("Java Agent latest.json 缺少 version");
            if (string.IsNullOrWhiteSpace(manifest.url))
                throw new InvalidDataException("Java Agent latest.json 缺少 url");
            Uri uri;
            if (!Uri.TryCreate(manifest.url, UriKind.Absolute, out uri) ||
                (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
                throw new InvalidDataException("Java Agent latest.json 的 url 不是 http/https 地址");
            if (!IsSha256Hex(manifest.sha256))
                throw new InvalidDataException("Java Agent latest.json 的 sha256 无效");
            if (manifest.size <= 0 || manifest.size > 64L * 1024L * 1024L)
                throw new InvalidDataException("Java Agent latest.json 的 size 无效");
        }

        private static async Task DownloadJarFromMirrorsAsync(AgentManifest manifest, string tempPath)
        {
            Exception last = null;
            foreach (string url in BuildAgentUrls(manifest.url))
            {
                using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(DownloadTimeoutSeconds)))
                {
                    try
                    {
                        await UpdateService.DownloadFileAsync(url, tempPath, null, timeout.Token)
                            .ConfigureAwait(false);
                        ValidateDownloadedFile(tempPath, manifest);
                        return;
                    }
                    catch (Exception ex)
                    {
                        last = ex;
                        LogInfo("Java Agent 文件源失败: " + url + " | " + ex.Message);
                        try { if (File.Exists(tempPath)) File.Delete(tempPath); }
                        catch (Exception) { }
                    }
                }
            }
            throw new IOException("下载 Java Agent 的所有源都失败了", last);
        }

        private static void ValidateDownloadedFile(string path, AgentManifest manifest)
        {
            if (!File.Exists(path))
                throw new FileNotFoundException("Java Agent 下载后文件不存在", path);
            long actualSize = new FileInfo(path).Length;
            if (actualSize != manifest.size)
                throw new InvalidDataException("Java Agent 大小不符: 期望 " + manifest.size + "，实际 " + actualSize);
            string actualHash = ComputeFileSha256(path);
            if (!string.Equals(actualHash, manifest.sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Java Agent SHA-256 校验失败");
        }

        /// <summary>
        /// GitHub raw / releases 地址复用启动器的镜像列表；自定义 http/https 地址直接使用，
        /// 这样正式发布地址可以切到自建服务器或本地测试服务器。
        /// </summary>
        private static List<string> BuildAgentUrls(string fullUrl)
        {
            var urls = UpdateService.BuildMirrorUrls(fullUrl);
            if (urls.Count == 0 && !string.IsNullOrWhiteSpace(fullUrl))
            {
                Uri uri;
                if (Uri.TryCreate(fullUrl.Trim(), UriKind.Absolute, out uri) &&
                    (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
                    urls.Add(fullUrl.Trim());
            }
            return urls;
        }

        private static void ReplaceJar(string tempPath, string targetPath)
        {
            if (File.Exists(targetPath))
            {
                try
                {
                    File.Replace(tempPath, targetPath, null);
                }
                catch (Exception)
                {
                    // 某些文件系统不支持 File.Replace；确认目标可写后再替换。
                    File.Delete(targetPath);
                    File.Move(tempPath, targetPath);
                }
            }
            else
            {
                File.Move(tempPath, targetPath);
            }
        }

        private static string ComputeFileSha256(string path)
        {
            using (SHA256 sha = SHA256.Create())
            using (FileStream stream = File.OpenRead(path))
            {
                byte[] hash = sha.ComputeHash(stream);
                var builder = new System.Text.StringBuilder(hash.Length * 2);
                foreach (byte value in hash) builder.Append(value.ToString("x2"));
                return builder.ToString();
            }
        }

        private static bool IsSha256Hex(string value)
        {
            if (string.IsNullOrEmpty(value) || value.Length != 64) return false;
            foreach (char c in value)
            {
                if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F')))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// 构造 Agent 第一个位置参数：cache[|skin[|cape]]。没有皮肤或披风时省略对应槽位；
        /// 只有披风时保留空的第二槽（cache||cape），以符合 Agent 的位置参数语法。
        /// </summary>
        public static string BuildAgentOption(string cacheDirectory, string skinPath, string capePath)
        {
            if (string.IsNullOrWhiteSpace(cacheDirectory))
                throw new ArgumentException("Agent 缓存目录不能为空", "cacheDirectory");

            bool hasSkin = !string.IsNullOrWhiteSpace(skinPath);
            bool hasCape = !string.IsNullOrWhiteSpace(capePath);
            if (hasSkin && hasCape)
                return cacheDirectory + "|" + skinPath + "|" + capePath;
            if (hasSkin)
                return cacheDirectory + "|" + skinPath;
            if (hasCape)
                return cacheDirectory + "||" + capePath;
            return cacheDirectory;
        }

        public static string BuildAgentJvmArgument(string agentJarPath, string cacheDirectory,
            string skinPath, string capePath)
        {
            if (string.IsNullOrWhiteSpace(agentJarPath))
                throw new ArgumentException("Agent JAR 路径不能为空", "agentJarPath");
            return "-javaagent:" + agentJarPath + "="
                + BuildAgentOption(cacheDirectory, skinPath, capePath);
        }

        public static Role FindRoleForAccount(string uuid)
        {
            if (!string.IsNullOrEmpty(uuid))
            {
                foreach (Role role in RoleManager.Roles)
                {
                    if (role != null && string.Equals(role.Uuid, uuid, StringComparison.OrdinalIgnoreCase))
                        return role;
                }
            }
            return RoleManager.Current;
        }

        public static string ResolveRoleSkinPath(Role role)
        {
            return ResolveRoleAssetPath(role, false);
        }

        public static string ResolveRoleCapePath(Role role)
        {
            return ResolveRoleAssetPath(role, true);
        }

        private static string ResolveRoleAssetPath(Role role, bool cape)
        {
            if (role == null || string.IsNullOrEmpty(role.Uuid) || role.IsMicrosoft ||
                string.Equals(role.Type, "Bedrock", StringComparison.OrdinalIgnoreCase))
                return null;

            string selected = cape ? role.CapePath : role.SkinPath;
            string path = ExistingResolvedPath(role.Uuid, selected);
            if (path != null) return path;

            // 兼容用户直接把文件放在 Roles\{uuid}\ 下，以及旧的 camp.png 拼写。
            path = ExistingResolvedPath(role.Uuid, cape ? "cape.png" : "skin.png");
            if (path != null) return path;
            if (cape) return ExistingResolvedPath(role.Uuid, "camp.png");
            return null;
        }

        private static string ExistingResolvedPath(string uuid, string relativePath)
        {
            try
            {
                string full = RoleManager.ResolveOfflineResourcePath(uuid, relativePath);
                return !string.IsNullOrEmpty(full) && File.Exists(full) ? full : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static void LogInfo(string message)
        {
            try { App.AppLog.recordLog(App.AppLog.LogLevel.Info, "[JavaAgent] " + message); }
            catch (Exception) { }
        }

        private static void LogWarn(string message)
        {
            try { App.AppLog.recordLog(App.AppLog.LogLevel.Warn, "[JavaAgent] " + message); }
            catch (Exception) { }
        }
    }
}
