using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using static Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    internal class InstallQuilt
    {
        private const string QUILT_META = "https://meta.quiltmc.org/v3";
        private const string QUILT_MAVEN = "https://maven.quiltmc.org/repository/release/";
        private const string FABRIC_MAVEN = "https://maven.fabricmc.net/";
        private const string BMCL_BASE = "https://bmclapi2.bangbang93.com";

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

        private const string SERVER_MAX_MEMORY = "4G";
        private const string SERVER_MIN_MEMORY = "4G";

        private const string JVM_ARGS =
            "-Djava.net.preferIPv4Stack=true " +
            "-Dsun.net.spi.nameservice.nameservers=223.5.5.5,119.29.29.29 " +
            "-Dsun.net.inetaddr.ttl=0 " +
            "-Dsun.net.client.defaultConnectTimeout=3000 " +
            "-Dsun.net.client.defaultReadTimeout=3000";

        private static void LogEx(string context, Exception ex, LogLevel level = LogLevel.Error)
        {
            recordLog(level, context + " -> " + (ex == null ? "null" : ex.ToString()));
        }

        // ===================== 客户端 =====================
        public static string ResolveInstallVersionId(string mcVersion, string loaderParam)
        {
            return $"quilt-loader-{ResolveLoaderVersion(mcVersion, loaderParam)}-{mcVersion}";
        }

        public static void InstallClient(string version, string minecraftDir, string loaderParam,
    TaskGroup group = null, CancellationToken ct = default(CancellationToken), InstallStages stages = null,
    ManualResetEventSlim vanillaClientJarReady = null, string vanillaVersionDir = null,
    string resolvedVersionId = null)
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
                    FabricProfile = group.AddStage("Fetch Quilt profile", 2),
                    FabricLibraries = group.AddStage("Download Quilt libraries", 15),
                    FabricCore = group.AddStage("Copy client.jar", 3),
                };
            }

            ct.ThrowIfCancellationRequested();
            recordLog(LogLevel.Info, $"[Quilt] 开始安装客户端 Quilt {version}");

            string loaderVersion = null;
            const string idPrefix = "quilt-loader-";
            string idSuffix = "-" + version;
            if (!string.IsNullOrEmpty(resolvedVersionId) &&
                resolvedVersionId.StartsWith(idPrefix, StringComparison.OrdinalIgnoreCase) &&
                resolvedVersionId.EndsWith(idSuffix, StringComparison.OrdinalIgnoreCase) &&
                resolvedVersionId.Length > idPrefix.Length + idSuffix.Length)
                loaderVersion = resolvedVersionId.Substring(idPrefix.Length,
                    resolvedVersionId.Length - idPrefix.Length - idSuffix.Length);
            if (string.IsNullOrEmpty(loaderVersion))
                loaderVersion = ResolveLoaderVersion(version, loaderParam);
            if (string.IsNullOrEmpty(loaderVersion))
                throw new Exception("无法获取 Quilt Loader 版本");
            recordLog(LogLevel.Info, $"[Quilt] 使用 Loader 版本: {loaderVersion}");

            string versionId = $"quilt-loader-{loaderVersion}-{version}";

            // ═══ 阶段 1：Fetch profile + 合并父 JSON + 写文件 ═══
            if (stages?.FabricProfile != null)
                group?.UpdateStage(stages.FabricProfile, 0, "Fetching profile");

            string profileUrl = $"{QUILT_META}/versions/loader/" +
                                $"{Uri.EscapeDataString(version)}/" +
                                $"{Uri.EscapeDataString(loaderVersion)}/profile/json";
            recordLog(LogLevel.Info, $"[Quilt] 获取 profile: {profileUrl}");
            string profileJson = DownloadString(profileUrl);
            ct.ThrowIfCancellationRequested();

            string mergedJson = MergeParentJson(profileJson, minecraftDir, versionId, vanillaVersionDir);
            ct.ThrowIfCancellationRequested();

            string versionsDir = Path.Combine(minecraftDir, "versions");
            string versionDir = Path.Combine(versionsDir, versionId);
            Directory.CreateDirectory(versionDir);
            string versionJsonPath = Path.Combine(versionDir, versionId + ".json");
            try { File.WriteAllText(versionJsonPath, mergedJson, Encoding.UTF8); }
            catch (Exception ex) { throw new Exception($"[Quilt] 写入版本 JSON 失败: {versionJsonPath}", ex); }
            recordLog(LogLevel.Info, $"[Quilt] 版本 JSON 已保存: {versionJsonPath}");

            group?.CompleteStage(stages?.FabricProfile);

            // ═══ 阶段 2：Copy client.jar ═══
            if (stages?.FabricCore != null)
                group?.UpdateStage(stages.FabricCore, 0, "Copying client.jar");
            if (vanillaClientJarReady != null) vanillaClientJarReady.Wait(ct);
            CopyClientJar(versionsDir, version, versionDir, versionId, vanillaVersionDir);
            group?.CompleteStage(stages?.FabricCore);

            // ═══ 阶段 3：Download libraries ═══
            var root = ParseJson(mergedJson);
            if (root == null || !root.ContainsKey("libraries"))
                throw new Exception("profile JSON 缺少 libraries");

            string librariesDir = Path.Combine(minecraftDir, "libraries");
            var tasks = CollectLibraryTasks(root, librariesDir, "client");
            recordLog(LogLevel.Info, $"[Quilt] Libraries 任务: {tasks.Count}");

            if (tasks.Count > 0)
                ParallelDownload(tasks, MAX_CONCURRENCY, group, stages?.FabricLibraries, ct);
            group?.CompleteStage(stages?.FabricLibraries);

            VerifyQuiltLoaderJar(librariesDir, loaderVersion);

            recordLog(LogLevel.Info, $"[Quilt] 客户端 Quilt {version} 安装完成");
        }

        // ===================== 服务端 =====================
        public static void InstallServer(string version, string serverDir, string loaderParam,
    CancellationToken ct = default(CancellationToken))
        {
            if (string.IsNullOrEmpty(version))
                throw new ArgumentException("版本号不能为空", "version");
            if (string.IsNullOrEmpty(serverDir))
                throw new ArgumentException("服务端路径不能为空", "serverDir");

            ct.ThrowIfCancellationRequested();
            recordLog(LogLevel.Info, $"[Quilt] 开始安装服务端 Quilt {version}");

            string serverJarPath = Path.Combine(serverDir, "server.jar");
            if (!File.Exists(serverJarPath) || new FileInfo(serverJarPath).Length == 0)
                recordLog(LogLevel.Warn, $"[Quilt] 警告: 未找到原版 server.jar，请先运行 Vanilla.InstallServer");

            string loaderVersion = ResolveLoaderVersion(version, loaderParam);
            if (string.IsNullOrEmpty(loaderVersion))
                throw new Exception("无法获取 Quilt Loader 版本");
            recordLog(LogLevel.Info, $"[Quilt] 使用 Loader 版本: {loaderVersion}");

            Directory.CreateDirectory(serverDir);
            string librariesDir = Path.Combine(serverDir, "libraries");

            string profileUrl = $"{QUILT_META}/versions/loader/" +
                                $"{Uri.EscapeDataString(version)}/" +
                                $"{Uri.EscapeDataString(loaderVersion)}/profile/json";
            recordLog(LogLevel.Info, $"[Quilt] 获取 profile: {profileUrl}");
            string profileJson = DownloadString(profileUrl);

            var root = ParseJson(profileJson);
            if (root == null || !root.ContainsKey("libraries"))
                throw new Exception("profile JSON 缺少 libraries");

            var tasks = CollectLibraryTasks(root, librariesDir, "server");

            string installerVersion = GetLatestInstallerVersion();
            string launchJarUrl = $"{QUILT_META}/versions/loader/" +
                                  $"{Uri.EscapeDataString(version)}/" +
                                  $"{Uri.EscapeDataString(loaderVersion)}/" +
                                  $"{Uri.EscapeDataString(installerVersion)}/server/jar";
            tasks.Add(new DownloadTask
            {
                Url = launchJarUrl,
                Dest = Path.Combine(serverDir, "quilt-server-launch.jar"),
                Name = "quilt-server-launch.jar",
                Type = "server",
                ShowProgress = true
            });

            recordLog(LogLevel.Info, $"[Quilt] 共 {tasks.Count} 个下载任务");

            if (tasks.Count > 0)
                ParallelDownload(tasks, MAX_CONCURRENCY, null, null, ct);

            GenerateStartBat(serverDir);

            recordLog(LogLevel.Info, $"[Quilt] 首次启动验证...");
            VerifyFirstLaunch(serverDir);

            recordLog(LogLevel.Info, $"[Quilt] 服务端 Quilt {version} 安装完成");
            recordLog(LogLevel.Info, $"[Quilt] 启动脚本已生成: start.bat");
        }

        private static void VerifyQuiltLoaderJar(string librariesDir, string loaderVersion)
        {
            string jarPath = Path.Combine(librariesDir,
                "org", "quiltmc", "quilt-loader", loaderVersion,
                $"quilt-loader-{loaderVersion}.jar");

            if (File.Exists(jarPath) && new FileInfo(jarPath).Length > 0)
            {
                recordLog(LogLevel.Info, $"[Quilt] ✅ quilt-loader jar 已就绪: {jarPath}");
                return;
            }

            throw new Exception(
                $"Quilt 安装失败：缺少关键库 quilt-loader-{loaderVersion}.jar\n" +
                $"期望路径: {jarPath}\n" +
                $"请检查网络，或手动下载：\n" +
                $"  https://maven.quiltmc.org/repository/release/org/quiltmc/quilt-loader/{loaderVersion}/quilt-loader-{loaderVersion}.jar");
        }

        private static void GenerateStartBat(string serverDir)
        {
            try
            {
                string batPath = Path.Combine(serverDir, "start.bat");

                var sb = new StringBuilder();
                sb.AppendLine("@echo off");
                sb.AppendLine("cd /d \"%~dp0\"");
                sb.AppendLine($"java {JVM_ARGS} -Xms{SERVER_MIN_MEMORY} -Xmx{SERVER_MAX_MEMORY} -jar quilt-server-launch.jar nogui");
                sb.AppendLine("pause");

                File.WriteAllText(batPath, sb.ToString(), Encoding.Default);
                recordLog(LogLevel.Info, $"[Quilt] start.bat 已生成: {batPath}");
            }
            catch (Exception ex)
            {
                LogEx($"[Quilt] 生成 start.bat 失败(不致命): {serverDir}", ex);
            }
        }

        private static void VerifyFirstLaunch(string serverDir)
        {
            string javaPath = FindJavaForServer();
            if (string.IsNullOrEmpty(javaPath))
                throw new Exception("未找到 Java 运行时，请安装 Java 17+ 并设置 JAVA_HOME");

            recordLog(LogLevel.Info, $"[Quilt] 使用 Java: {javaPath}");

            var psi = new ProcessStartInfo
            {
                FileName = javaPath,
                Arguments = $"{JVM_ARGS} -Xms{SERVER_MIN_MEMORY} -Xmx{SERVER_MAX_MEMORY} " +
                            "-jar quilt-server-launch.jar nogui",
                WorkingDirectory = serverDir,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = true
            };

            var outputBuilder = new StringBuilder();
            object outLock = new object();
            bool eulaDetected = false;
            bool startedDetected = false;

            using (var process = new Process { StartInfo = psi })
            {
                process.OutputDataReceived += (sender, e) =>
                {
                    if (string.IsNullOrEmpty(e.Data)) return;
                    string line = e.Data;
                    lock (outLock) outputBuilder.AppendLine(line);

                    string trimmed = line.Trim();
                    if (trimmed.Contains("下载") || trimmed.Contains("Unpacking") ||
                        trimmed.Contains("Loading Minecraft") || trimmed.Contains("Starting") ||
                        trimmed.Contains("ERROR") || trimmed.Contains("WARN") ||
                        trimmed.Contains("eula") || trimmed.Contains("EULA") ||
                        trimmed.Contains("Done"))
                    {
                        recordLog(LogLevel.Info, $"[服务器] " + trimmed);
                    }

                    if (trimmed.Contains("You need to agree to the EULA") ||
                        trimmed.Contains("Failed to load eula.txt"))
                    {
                        eulaDetected = true;
                    }

                    if (trimmed.Contains("Done (") && trimmed.Contains("For help"))
                    {
                        startedDetected = true;
                    }
                };

                process.ErrorDataReceived += (sender, e) =>
                {
                    if (string.IsNullOrEmpty(e.Data)) return;
                    lock (outLock) outputBuilder.AppendLine(e.Data);
                };

                try { process.Start(); }
                catch (Exception ex)
                {
                    throw new Exception($"[Quilt] 启动 java 进程失败: {javaPath}", ex);
                }

                process.BeginOutputReadLine();
                process.BeginErrorReadLine();

                bool exited = process.WaitForExit(FIRST_LAUNCH_TIMEOUT_MS);
                if (exited) process.WaitForExit();

                if (!exited)
                {
                    recordLog(LogLevel.Info, $"[Quilt] 服务器已启动，发送 stop 命令...");
                    try
                    {
                        process.StandardInput.WriteLine("stop");
                        process.StandardInput.Flush();
                    }
                    catch (Exception ex)
                    {
                        LogEx($"[Quilt] 向服务器发送 stop 失败（可能已退出）", ex, LogLevel.Warn);
                    }

                    if (!process.WaitForExit(30000))
                    {
                        recordLog(LogLevel.Error, $"[Quilt] 服务器未正常退出，强制结束");
                        try { process.Kill(); }
                        catch (Exception ex) { LogEx($"[Quilt] Kill 服务器进程失败", ex); }
                        process.WaitForExit(5000);
                    }
                }

                string fullOutput;
                lock (outLock) fullOutput = outputBuilder.ToString();

                if (eulaDetected)
                {
                    recordLog(LogLevel.Info, $"[Quilt] ✅ 检测到 EULA 提示，Quilt 库已下载完成，安装验证通过");
                    return;
                }

                if (startedDetected)
                {
                    recordLog(LogLevel.Info, $"[Quilt] ✅ 服务器已成功启动，安装验证通过");
                    return;
                }

                string eulaPath = Path.Combine(serverDir, "eula.txt");
                string propsPath = Path.Combine(serverDir, "server.properties");
                if (File.Exists(eulaPath) || File.Exists(propsPath))
                {
                    recordLog(LogLevel.Info, $"[Quilt] ✅ 检测到配置文件已生成，安装验证通过");
                    return;
                }

                throw new Exception(
                    "Quilt 首次启动验证失败，未检测到 EULA 提示或服务器启动。\n" +
                    "输出摘要:\n" + Truncate(fullOutput, 2000));
            }
        }

        private static string Truncate(string text, int maxLen)
        {
            if (string.IsNullOrEmpty(text)) return text;
            if (text.Length <= maxLen) return text;
            return text.Substring(0, maxLen) + "\n... (已截断)";
        }

        private static string FindJavaForServer()
        {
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

            string[] roots = new string[]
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
                catch (Exception ex) { LogEx($"[Quilt] 枚举 Java 目录失败: {root}", ex, LogLevel.Warn); }
            }
            return "java";
        }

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
                string url = $"{QUILT_META}/versions/loader/{Uri.EscapeDataString(gameVersion)}";
                string json = DownloadString(url);
                if (string.IsNullOrEmpty(json)) return null;

                var arr = new JavaScriptSerializer().Deserialize<ArrayList>(json);
                if (arr == null || arr.Count == 0) return null;

                var list = new List<Tuple<string, QuiltLoaderVersion>>();
                foreach (var item in arr)
                {
                    var dict = item as Dictionary<string, object>;
                    if (dict == null || !dict.ContainsKey("loader")) continue;
                    var loaderDict = dict["loader"] as Dictionary<string, object>;
                    if (loaderDict == null || !loaderDict.ContainsKey("version")) continue;
                    string verStr = loaderDict["version"].ToString();
                    try
                    {
                        var sv = QuiltLoaderVersion.Parse(verStr);
                        list.Add(Tuple.Create(verStr, sv));
                    }
                    catch (Exception __jclEx) {
                        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Install Minecraft/Quilt.cs:457");

                        // 解析失败的异常版本直接跳过
                    }
                }

                // 降序：新版本放前面
                list.Sort((a, b) => b.Item2.CompareTo(a.Item2));

                // 如果你要把这个 list 给 UI 下拉，直接用 list 遍历 Item1 即可
                if (list.Count > 0)
                    return list[0].Item1;
            }
            catch (Exception ex)
            {
                LogEx($"[Quilt] 获取最新 Loader 版本失败: {gameVersion}", ex);
            }
            return null;
        }


        private static string GetLatestInstallerVersion()
        {
            try
            {
                string json = DownloadString($"{QUILT_META}/versions/installer");
                if (string.IsNullOrEmpty(json)) return "0.9.2";

                var arr = new JavaScriptSerializer().Deserialize<ArrayList>(json);
                if (arr != null && arr.Count > 0)
                {
                    var first = arr[0] as Dictionary<string, object>;
                    if (first != null && first.ContainsKey("version"))
                        return first["version"].ToString();
                }
            }
            catch (Exception ex)
            {
                LogEx($"[Quilt] 获取 Installer 版本失败，使用默认 0.9.2", ex, LogLevel.Warn);
            }
            return "0.9.2";
        }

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
                    url = GuessMavenUrl(name) + relPath;
                    recordLog(LogLevel.Info, $"[Quilt] 库无 url 字段，猜测源: {url}");
                }

                tasks.Add(new DownloadTask
                {
                    Url = url,
                    Dest = Path.Combine(librariesDir, relPath),
                    Name = relPath,
                    Type = type,
                    ShowProgress = false
                });
            }

            return tasks;
        }

        private static string GuessMavenUrl(string name)
        {
            if (string.IsNullOrEmpty(name)) return QUILT_MAVEN;
            string group = name.Split(':')[0];
            if (group.StartsWith("org.ow2.asm") ||
                group.StartsWith("net.fabricmc") ||
                group.StartsWith("org.spongepowered"))
            {
                return FABRIC_MAVEN;
            }
            return QUILT_MAVEN;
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

            recordLog(LogLevel.Info, $"[Quilt] 开始并行下载（{maxConcurrency} 线程，共 {total} 个任务）...");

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
                            if (tasks.Count - nextIndex <= 5) SmartDownloader.SetTailMode(true);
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

                            // 每 5 个或最后一个刷新
                            if (stage != null)
                                group?.UpdateStage(stage, (double)n / total, $"{n}/{total}");
                        }
                        catch (OperationCanceledException __jclEx) {
                            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Install Minecraft/Quilt.cs:653");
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
                            LogEx($"[Quilt] 下载失败: {task.Name}", ex);
                        }
                    }
                });
                worker.IsBackground = true;
                worker.Name = "QuiltDownloader-" + i;
                worker.Start();
                threads.Add(worker);
            }

            foreach (var t in threads) t.Join();

            ct.ThrowIfCancellationRequested();

            if (failed > 0)
            {
                var sb = new StringBuilder();
                sb.Append($"[Quilt] 有 {failed}/{total} 个库下载失败");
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
            Console.Write($"\r[Quilt] 跳过 {skipped} | 失败 {failed} | " +
                          $"总进度 {pct:F1}% ({completed}/{total})  ");
            try { Console.Out.Flush(); } catch (Exception __jclEx) {
    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Install Minecraft/Quilt.cs:700");
 }
        }

        private static string[] BuildUrlCandidates(string url)
        {
            if (string.IsNullOrEmpty(url)) return new string[0];

            // Quilt / Fabric 官方源与 BMCL 镜像：按「版本列表数据源」设置排序
            if (url.StartsWith(QUILT_META, StringComparison.OrdinalIgnoreCase))
                return VersionSourceHelper.Build(
                    new[] { url },
                    new[] { BMCL_BASE + "/quilt-meta" + url.Substring(QUILT_META.Length) },
                    VersionSourceHelper.CategoryLoaderVersion);

            if (url.StartsWith(QUILT_MAVEN, StringComparison.OrdinalIgnoreCase))
                return VersionSourceHelper.Build(
                    new[] { url },
                    new[] { BMCL_BASE + "/maven/" + url.Substring(QUILT_MAVEN.Length).TrimStart('/') },
                    VersionSourceHelper.CategoryLoaderLibrary);

            if (url.StartsWith(FABRIC_MAVEN, StringComparison.OrdinalIgnoreCase))
                return VersionSourceHelper.Build(
                    new[] { url },
                    new[] { BMCL_BASE + "/maven/" + url.Substring(FABRIC_MAVEN.Length).TrimStart('/') },
                    VersionSourceHelper.CategoryLoaderLibrary);

            return new[] { url };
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
            catch (Exception ex) { LogEx($"[Quilt] DNS 解析失败: {uri.Host}", ex, LogLevel.Warn); }

            if (ipv4List.Count == 0)
            {
                recordLog(LogLevel.Warn, $"[Quilt] 未解析到 IPv4，退回原 URL: {url}");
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
                catch (Exception ex) {
                    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(ex, "Java/Install Minecraft/Quilt.cs:757");
 lastEx = ex; }
            }

            throw new Exception($"所有 IPv4 都失败（{ipv4List.Count} 个）: {lastEx?.Message}", lastEx);
        }

        private static HttpWebResponse SendRaw(string url, string hostHeader,
                                               int timeoutMs, int readWriteTimeoutMs)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = UA_STRING;
            req.AllowAutoRedirect = true;
            req.KeepAlive = false;
            req.Timeout = timeoutMs;
            req.ReadWriteTimeout = readWriteTimeoutMs;
            req.AutomaticDecompression = DecompressionMethods.None;

            if (!string.IsNullOrEmpty(hostHeader))
                req.Host = hostHeader;

            return (HttpWebResponse)req.GetResponse();
        }

        private static bool IsJarPath(string path)
        {
            return path.EndsWith(".jar", StringComparison.OrdinalIgnoreCase) ||
                   path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);
        }

        private static void ValidateJarFile(string path)
        {
            using (var fs = File.OpenRead(path))
            {
                if (fs.Length < 4)
                    throw new Exception("文件太小，不是有效 zip/jar");

                byte[] header = new byte[4];
                int n = fs.Read(header, 0, 4);
                if (n < 4 || header[0] != 0x50 || header[1] != 0x4B)
                    throw new Exception("不是有效的 zip/jar 文件（可能是 HTML 错误页）");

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
                            throw new Exception("zip/jar 内无任何文件（可能是半截下载）");
                    }
                }
                catch (InvalidDataException ex)
                {
                    throw new Exception($"zip/jar 文件损坏: {ex.Message}", ex);
                }
            }
        }

        private static bool DownloadFile(string url, string dest, bool showProgress,
                                   CancellationToken ct = default(CancellationToken))
        {
            bool isJar = IsJarPath(dest);

            if (File.Exists(dest))
            {
                try
                {
                    if (new FileInfo(dest).Length > 0)
                    {
                        if (!isJar) return true;
                        try { ValidateJarFile(dest); return true; }
                        catch (Exception ex)
                        {
                            LogEx($"[Quilt] 已存在文件校验失败，删除重下: {dest}", ex, LogLevel.Warn);
                            try { File.Delete(dest); }
                            catch (Exception delEx) { LogEx($"[Quilt] 删除损坏文件失败: {dest}", delEx); }
                        }
                    }
                }
                catch (Exception ex) { LogEx($"[Quilt] 检查文件失败: {dest}", ex, LogLevel.Warn); }
            }

            string dir = Path.GetDirectoryName(dest);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                try { Directory.CreateDirectory(dir); }
                catch (Exception ex) { throw new Exception($"[Quilt] 创建目录失败: {dir}", ex); }
            }

            string tmpPath = DownloadTempPath.Create(dest);
            string[] urls = BuildUrlCandidates(url);
            Exception lastEx = null;

            for (int retry = 0; retry < RETRY_COUNT; retry++)
            {
                ct.ThrowIfCancellationRequested();

                foreach (string u in urls)
                {
                    try
                    {
                        // 加载器库优先走 SmartDownloader（分段并行 + 重试），失败再回退旧单流
                        if (!SmartDownloader.DownloadSync(u, tmpPath, null, ct, tempNamePrefix: "quilt"))
                            SingleDownload(u, tmpPath, showProgress, ct);

                        if (isJar)
                        {
                            try { ValidateJarFile(tmpPath); }
                            catch (Exception ex)
                            {
                                try { File.Delete(tmpPath); } catch (Exception __jclEx) {
    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Install Minecraft/Quilt.cs:872");
 }
                                throw new Exception($"[Quilt] jar 校验失败: {tmpPath}", ex);
                            }
                        }

                        if (File.Exists(dest))
                        {
                            try { File.Delete(dest); }
                            catch (Exception ex) { LogEx($"[Quilt] 删除旧目标失败: {dest}", ex, LogLevel.Warn); }
                        }
                        File.Move(tmpPath, dest);
                        return false;
                    }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception ex)
                    {
                        lastEx = ex;
                        try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch (Exception __jclEx) {
    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Install Minecraft/Quilt.cs:889");
 }
                        LogEx($"[Quilt] 下载失败({u})", ex);
                    }
                }

                if (retry < RETRY_COUNT - 1)
                {
                    if (ct.WaitHandle.WaitOne(500 * (retry + 1)))
                        ct.ThrowIfCancellationRequested();
                }
            }

            throw new Exception($"下载 {dest} 失败: {lastEx?.Message}", lastEx);
        }

        private static void SingleDownload(string url, string dest, bool showProgress,
                                     CancellationToken ct = default(CancellationToken))
        {
            ct.ThrowIfCancellationRequested();

            // ★ 全局下载许可
            DownloadGate.Global.Wait(ct);
            try
            {
                using (var resp = SendRequestIPv4First(url, HTTP_TIMEOUT_MS, HTTP_TIMEOUT_MS))
                using (var netStream = resp.GetResponseStream())
                using (var fs = new FileStream(dest, FileMode.Create, FileAccess.Write,
                                               FileShare.None, BUFFER_SIZE))
                {
                    long total = resp.ContentLength;
                    long received = 0;
                    byte[] buffer = new byte[BUFFER_SIZE];
                    int read;
                    bool displayProgress = showProgress && total > 1024 * 1024;

                    while ((read = netStream.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        ct.ThrowIfCancellationRequested();
                        fs.Write(buffer, 0, read);
                        received += read;

                        if (displayProgress)
                        {
                            int pct = total > 0 ? (int)(received * 100 / total) : 0;
                            lock (_consoleLock)
                            {
                                Console.Write($"\r[下载中] {Path.GetFileName(dest)} - {pct}% " +
                                              $"({FormatSize(received)}/{FormatSize(total)})   ");
                                try { Console.Out.Flush(); } catch (Exception __jclEx) {
    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Install Minecraft/Quilt.cs:937");
 }
                            }
                        }
                    }

                    if (displayProgress)
                    {
                        lock (_consoleLock)
                        {
                            Console.Write("\r" + new string(' ', 120) + "\r");
                            try { Console.Out.Flush(); } catch (Exception __jclEx) {
    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Install Minecraft/Quilt.cs:947");
 }
                        }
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
            string[] urls = BuildUrlCandidates(url);
            Exception lastEx = null;

            for (int retry = 0; retry < RETRY_COUNT; retry++)
            {
                foreach (string u in urls)
                {
                    try
                    {
                        recordLog(LogLevel.Info, $"[Quilt] 请求: {u}");
                        using (var resp = SendRequestIPv4First(u, HTTP_TIMEOUT_MS, HTTP_TIMEOUT_MS))
                        using (var stream = resp.GetResponseStream())
                        using (var reader = new StreamReader(stream, Encoding.UTF8))
                        {
                            return reader.ReadToEnd();
                        }
                    }
                    catch (Exception ex)
                    {
                        lastEx = ex;
                        LogEx($"[Quilt] 请求失败({u})", ex);
                    }
                }
                if (retry < RETRY_COUNT - 1)
                    Thread.Sleep(500 * (retry + 1));
            }
            throw new Exception($"下载 {url} 失败: {lastEx?.Message}", lastEx);
        }

        private static string FormatSize(long bytes)
        {
            if (bytes < 1024) return bytes + " B";
            if (bytes < 1024 * 1024) return (bytes / 1024.0).ToString("F1") + " KB";
            if (bytes < 1024L * 1024 * 1024) return (bytes / 1024.0 / 1024).ToString("F1") + " MB";
            return (bytes / 1024.0 / 1024 / 1024).ToString("F2") + " GB";
        }

        private static Dictionary<string, object> ParseJson(string json)
        {
            if (string.IsNullOrEmpty(json)) return null;
            try
            {
                return new JavaScriptSerializer()
                    .Deserialize<Dictionary<string, object>>(json);
            }
            catch (Exception ex) { LogEx("[Quilt] JSON 解析失败", ex); return null; }
        }

        // ★ 强制失败：原版 jar 缺失 → throw
        private static void CopyClientJar(string versionsDir, string originalVersion,
                                           string versionDir, string versionId,
                                           string vanillaVersionDir = null)
        {
            string originalClientJar = !string.IsNullOrEmpty(vanillaVersionDir)
                ? Path.Combine(vanillaVersionDir, originalVersion + ".jar")
                : Path.Combine(versionsDir, originalVersion, originalVersion + ".jar");
            string quiltVersionJar = Path.Combine(versionDir, versionId + ".jar");

            if (!File.Exists(originalClientJar) || new FileInfo(originalClientJar).Length == 0)
            {
                throw new Exception(
                    $"[Quilt] 原版 client.jar 缺失: {originalClientJar}\n" +
                    "请先执行 Vanilla.InstallClient 完成原版安装。");
            }

            try
            {
                long srcLen = new FileInfo(originalClientJar).Length;
                if (File.Exists(quiltVersionJar) &&
                    new FileInfo(quiltVersionJar).Length == srcLen)
                {
                    recordLog(LogLevel.Info, $"[Quilt] 版本核心已存在: {quiltVersionJar}");
                    return;
                }

                File.Copy(originalClientJar, quiltVersionJar, true);
                recordLog(LogLevel.Info, $"[Quilt] 已复制原版核心到: {quiltVersionJar}");
            }
            catch (Exception ex)
            {
                throw new Exception(
                    $"[Quilt] 复制原版核心失败: {originalClientJar} -> {quiltVersionJar}", ex);
            }
        }

        // ★ MergeParentJson 强制 id/jar
        private static string MergeParentJson(string quiltJson, string minecraftDir, string versionId,
                                              string vanillaVersionDir = null)
        {
            var quiltRoot = ParseJson(quiltJson);
            if (quiltRoot == null)
                throw new Exception("[Quilt] profile JSON 解析失败");

            // 无论是否 inheritsFrom，都强制改 id
            quiltRoot["id"] = versionId;
            quiltRoot["jar"] = versionId;

            if (!quiltRoot.ContainsKey("inheritsFrom"))
            {
                recordLog(LogLevel.Info, $"[Quilt] profile JSON 无 inheritsFrom，仅改写 id={versionId}");
                try { return new JavaScriptSerializer().Serialize(quiltRoot); }
                catch (Exception ex) { LogEx("[Quilt] 序列化 profile JSON 失败", ex); throw; }
            }

            string parentId = quiltRoot["inheritsFrom"].ToString();
            string parentPath = !string.IsNullOrEmpty(vanillaVersionDir)
                ? Path.Combine(vanillaVersionDir, parentId + ".json")
                : Path.Combine(minecraftDir, "versions", parentId, parentId + ".json");

            if (!File.Exists(parentPath))
                throw new Exception($"[Quilt] 找不到父版本 JSON: {parentPath}\n请先安装原版 Minecraft。");

            Dictionary<string, object> parentRoot;
            try { parentRoot = ParseJson(File.ReadAllText(parentPath)); }
            catch (Exception ex) { throw new Exception($"[Quilt] 读取父版本 JSON 失败: {parentPath}", ex); }
            if (parentRoot == null)
                throw new Exception($"[Quilt] 父版本 JSON 解析失败: {parentPath}");

            recordLog(LogLevel.Info, $"[Quilt] 合并父版本 {parentId} 到 {versionId}");

            var merged = new Dictionary<string, object>();
            foreach (var kv in parentRoot)
                merged[kv.Key] = kv.Value;

            foreach (var kv in quiltRoot)
            {
                if (kv.Key == "inheritsFrom") continue;
                if (kv.Key == "libraries") continue;
                if (kv.Key == "minecraftArguments") continue;
                merged[kv.Key] = kv.Value;
            }

            // ★ 强制锁定
            merged["id"] = versionId;
            merged["jar"] = versionId;

            merged["libraries"] = MergeLibraries(quiltRoot, parentRoot);

            var mergedArgs = MergeArguments(quiltRoot, parentRoot);
            if (mergedArgs != null)
                merged["arguments"] = mergedArgs;
            string combinedMcArgs = VersionJsonMergeHelper.CombineMinecraftArguments(quiltRoot, parentRoot);
            if (combinedMcArgs != null)
                merged["minecraftArguments"] = combinedMcArgs;

            try
            {
                string result = new JavaScriptSerializer().Serialize(merged);
                recordLog(LogLevel.Info, $"[Quilt] 合并完成，JSON 长度: {result.Length}");
                return result;
            }
            catch (Exception ex)
            {
                LogEx("[Quilt] 序列化合并结果失败", ex);
                throw;
            }
        }

        private static List<object> MergeLibraries(Dictionary<string, object> quiltRoot,
                                                    Dictionary<string, object> parentRoot)
        {
            return VersionJsonMergeHelper.MergeLibraries(quiltRoot, parentRoot);
        }

        private static Dictionary<string, object> MergeArguments(
            Dictionary<string, object> quiltRoot,
            Dictionary<string, object> parentRoot)
        {
            var parentArgs = parentRoot.ContainsKey("arguments")
                ? parentRoot["arguments"] as Dictionary<string, object> : null;
            var quiltArgs = quiltRoot.ContainsKey("arguments")
                ? quiltRoot["arguments"] as Dictionary<string, object> : null;

            if (parentArgs == null && quiltArgs == null) return null;

            var mergedArgs = new Dictionary<string, object>();

            var jvmList = new List<object>();
            if (parentArgs != null && parentArgs.ContainsKey("jvm"))
            {
                var l = parentArgs["jvm"] as ArrayList;
                if (l != null) foreach (var item in l) jvmList.Add(item);
            }
            if (quiltArgs != null && quiltArgs.ContainsKey("jvm"))
            {
                var l = quiltArgs["jvm"] as ArrayList;
                if (l != null) foreach (var item in l) jvmList.Add(item);
            }
            if (jvmList.Count > 0) mergedArgs["jvm"] = jvmList;

            var gameList = new List<object>();
            if (parentArgs != null && parentArgs.ContainsKey("game"))
            {
                var l = parentArgs["game"] as ArrayList;
                if (l != null) foreach (var item in l) gameList.Add(item);
            }
            if (quiltArgs != null && quiltArgs.ContainsKey("game"))
            {
                var l = quiltArgs["game"] as ArrayList;
                if (l != null) foreach (var item in l) gameList.Add(item);
            }
            if (gameList.Count > 0) mergedArgs["game"] = gameList;

            return mergedArgs;
        }

        private class DownloadTask
        {
            public string Url { get; set; }
            public string Dest { get; set; }
            public string Name { get; set; }
            public string Type { get; set; }
            public bool ShowProgress { get; set; }
        }

        public class QuiltLoaderVersion : IComparable<QuiltLoaderVersion>
        {
            public int Major { get; set; }
            public int Minor { get; set; }
            public int Patch { get; set; }
            public string Suffix { get; set; } // beta / rc / prerelease 等，空=稳定版

            public static QuiltLoaderVersion Parse(string raw)
            {
                // raw 示例： "0.30.0", "0.30.0-beta.1", "0.29.2"
                var dash = raw.IndexOf('-');
                string numPart = raw;
                string suffix = "";
                if (dash >= 0)
                {
                    numPart = raw.Substring(0, dash);
                    suffix = raw.Substring(dash + 1);
                }

                var parts = numPart.Split('.');
                int major = 0, minor = 0, patch = 0;
                if (parts.Length >= 1) int.TryParse(parts[0], out major);
                if (parts.Length >= 2) int.TryParse(parts[1], out minor);
                if (parts.Length >= 3) int.TryParse(parts[2], out patch);

                return new QuiltLoaderVersion
                {
                    Major = major,
                    Minor = minor,
                    Patch = patch,
                    Suffix = suffix
                };
            }

            public int CompareTo(QuiltLoaderVersion other)
            {
                if (other == null) return 1;
                int cmp = Major.CompareTo(other.Major);
                if (cmp != 0) return cmp;
                cmp = Minor.CompareTo(other.Minor);
                if (cmp != 0) return cmp;
                cmp = Patch.CompareTo(other.Patch);
                if (cmp != 0) return cmp;

                // 无后缀稳定版 > 带 beta/rc 后缀
                bool thisIsStable = string.IsNullOrEmpty(Suffix);
                bool otherIsStable = string.IsNullOrEmpty(other.Suffix);
                if (thisIsStable && !otherIsStable) return 1;
                if (!thisIsStable && otherIsStable) return -1;

                // 同是后缀，简单字符串比较（beta1 < beta2，够用展示）
                return string.Compare(Suffix, other.Suffix, StringComparison.OrdinalIgnoreCase);
            }
        }

    }
}
