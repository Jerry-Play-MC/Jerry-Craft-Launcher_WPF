using Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages;
using Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Updater;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Threading;
using static Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    public partial class App : Application
    {
        public App()
        {
            AppDomain.CurrentDomain.UnhandledException += (s, args) =>
            {
                try
                {
                    var ex = args.ExceptionObject as Exception;
                    if (ex != null)
                        RecordCaught(ex, "AppDomain 未处理异常（进程即将终止）");
                    else
                        recordLog(LogLevel.Fatal, "AppDomain 未处理异常（非 Exception 对象）: " + args.ExceptionObject);
                }
                catch (Exception logEx)
                {
                    System.Diagnostics.Debug.WriteLine("[App] 记录未处理异常失败: " + logEx);
                    System.Diagnostics.Trace.WriteLine("[App] 记录未处理异常失败: " + logEx);
                    AppLog.TryEmergencyWrite(AppLog.BuildExceptionDetail(logEx, "AppDomain 异常处理器写日志失败"));
                }
                finally
                {
                    CloseLogFile();
                }
            };

            DispatcherUnhandledException += (s, args) =>
            {
                try
                {
                    RecordCaught(args.Exception, "Dispatcher 未处理异常（UI 线程）");
                    try
                    {
                        MessageBox.Show("启动器界面发生未处理异常，详细信息已写入日志。\n\n" +
                                        args.Exception.GetType().Name + ": " + args.Exception.Message,
                            "Jerry Craft Launcher", MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                    catch (Exception showEx)
                    {
                        System.Diagnostics.Debug.WriteLine("[App] 显示未处理异常提示失败: " + showEx);
                        System.Diagnostics.Trace.WriteLine("[App] 显示未处理异常提示失败: " + showEx);
                        AppLog.TryEmergencyWrite(AppLog.BuildExceptionDetail(showEx, "Dispatcher 异常提示显示失败"));
                    }
                    args.Handled = true; // 已记录并提示，避免 UI 线程异常直接终止进程
                }
                catch (Exception logEx)
                {
                    System.Diagnostics.Debug.WriteLine("[App] Dispatcher 异常处理器失败: " + logEx);
                    System.Diagnostics.Trace.WriteLine("[App] Dispatcher 异常处理器失败: " + logEx);
                    AppLog.TryEmergencyWrite(AppLog.BuildExceptionDetail(logEx, "Dispatcher 异常处理器失败"));
                }
            };

            System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (s, args) =>
            {
                try
                {
                    RecordCaught(args.Exception, "未观察到的 Task 异常");
                    args.SetObserved();
                }
                catch (Exception logEx)
                {
                    System.Diagnostics.Debug.WriteLine("[App] 记录未观察到的 Task 异常失败: " + logEx);
                    System.Diagnostics.Trace.WriteLine("[App] 记录未观察到的 Task 异常失败: " + logEx);
                    AppLog.TryEmergencyWrite(AppLog.BuildExceptionDetail(logEx, "Task 异常处理器写日志失败"));
                }
            };
        }

        public static AppConfig Config { get; } = new AppConfig();

        // --------------------------------  常量区  --------------------------------

        // =====程序版本信息=====
        public const string Version = "1.9.0"; // 主程序版本号
        // =====目录路径=====
        public static readonly string exePath = LauncherLayout.Current.Root; // 程序根目录
        public static readonly string minecraftPath = LauncherLayout.Current.JavaClient; // Java 客户端目录
        public static readonly string settingPath = LauncherLayout.Current.SettingDirectory; // 设置目录
        public static readonly string logPath = LauncherLayout.Current.Logs; // 日志目录
        public static readonly string rolePath = LauncherLayout.Current.Roles; // 角色目录
        public static readonly string javaPath = LauncherLayout.Current.JavaRuntime; // Java 运行时目录
        public static readonly string cachePath = LauncherLayout.Current.Cache; // 缓存目录
        public static readonly string nativePath = LauncherLayout.Current.Natives; // 启动器运行库目录
        public static readonly string tempPath = LauncherLayout.Current.Temp; // 启动器临时目录
        // =====占位变量=====
        // -------------------------------------------------------------------------

        /// <summary>
        /// 程序运行时方法
        /// </summary>
        /// <param name="e"></param>
        protected override void OnStartup(StartupEventArgs e)
        {
            // 创建并占用日志文件，防止多个实例同时写入或外部移动、修改
            try
            {
                CreateLogFile(logPath);
            }
            catch (Exception ex)
            {
                AppLog.TryEmergencyWrite(AppLog.BuildExceptionDetail(ex, "创建日志文件失败: " + logPath));
                EmbeddedDialogHost.ShowMessage("启动警告",
                    "日志文件创建失败，本次运行可能无法记录日志：\n" + ex.Message);
            }

            recordLog(LogLevel.Info, $"Jerry Craft Launcher {Version} 启动！");

            // ★ 提权辅助进程：只做注册表写入，写完就退出，不启动主窗口
            if (e.Args.Length >= 2 &&
                string.Equals(e.Args[0], "--register-java", StringComparison.OrdinalIgnoreCase))
            {
                string javaHome = e.Args[1];
                recordLog(LogLevel.Info, $"[提权副本] 开始写入注册表: {javaHome}");

                try
                {
                    string regPath = Java.Install_Java.JavaRegistryRegistrar.Register(javaHome);
                    recordLog(LogLevel.Info, $"[提权副本] 注册表写入成功: {regPath}");

                    EmbeddedDialogHost.ShowMessage("写入注册表",
                        "已写入 HKLM 注册表：\n" + regPath +
                        "\n\n其他启动器现在应该能自动发现该 Java。");
                }
                catch (Exception ex)
                {
                    recordLog(LogLevel.Error, $"[提权副本] 注册表写入失败: {ex.Message}");
                    EmbeddedDialogHost.ShowMessage("写入注册表",
                        "写入注册表失败：\n" + ex.Message);
                }

                // Environment.Exit 不会触发 OnExit，必须手动关日志句柄
                CloseLogFile();
                Environment.Exit(0);
                return;
            }

            base.OnStartup(e);
            try
            {
                // 目录布局版本检查必须在任何业务目录被读取或创建之前执行。
                // 当前版本为布局 1，保持既有 .minecraft / Server / Launcher Setting 位置不变。
                LauncherLayoutCompatibility.EnsureCurrentLayout(
                    message => recordLog(LogLevel.Info, "[Layout] " + message));
                LauncherLayout.EnsureBusinessDirectories();

                // 前置检查：launcher_profiles.json
                EnsureLauncherProfiles(minecraftPath);

                // 1. 原生库
                TryLoadWebPDll();

                // 2. 模组翻译服务
                ModTranslationService.Initialize();
                ModTranslationService.StartRefresh();

                // 3. 角色 / 设置
                RoleManager.Initialize();
                SettingsManager.Initialize();
                ThemeManager.Initialize();
                ThemeManager.SetDarkMode(SettingsManager.GetDarkMode());
                recordLog(LogLevel.Info, "[系统] " + DrivePerformanceDetector.DescribeGameDrive());
                SetupTempCleanup();
                MigrateLegacyCacheFolders();

                // 4. 语言和字体必须在创建任何窗口之前初始化
                LanguageManager.Initialize();
                FontManager.Initialize();

                // 5. 主窗口
                recordLog(LogLevel.Info, "========== 开始渲染主窗体 ==========");
                var main = new MainWindow();
                MainWindow = main;
                main.Show();

                // 6. 后台静默检查更新
                _ = CheckUpdateAtStartupAsync(main);

                // 6.1 后台下载/更新 Java 版离线皮肤 Agent
                _ = JavaAgentService.UpdateInBackgroundAsync();

                // 7. 后台刷新过期令牌
                _ = RefreshExpiredTokensAsync();

                // 8. 首次启动提示创建角色
                if (!RoleManager.HasAnyRole())
                    PromptCreateRole(main, isFirstUse: true);
            }
            catch (Exception ex)
            {
                // 启动阶段任何未处理异常都必须进日志，不能静默退出。
                AppLog.RecordCaught(ex, "App.OnStartup 主流程失败");
                try
                {
                    MessageBox.Show("启动器初始化失败，详细信息已写入日志。\n\n" +
                                    ex.GetType().Name + ": " + ex.Message,
                        "Jerry Craft Launcher", MessageBoxButton.OK, MessageBoxImage.Error);
                }
                catch (Exception showEx)
                {
                    AppLog.TryEmergencyWrite(AppLog.BuildExceptionDetail(showEx, "OnStartup 失败提示框也失败"));
                }
                Shutdown(1);
            }
        }

        /// <summary>
        /// 程序退出时方法
        /// </summary>
        /// <param name="e"></param>
        protected override void OnExit(ExitEventArgs e)
        {
            recordLog(LogLevel.Info, $"程序退出！");

            // 关闭日志句柄：Flush 残余 → Dispose → 用户才能删日志文件
            AppLog.CloseLogFile();

            base.OnExit(e);
        }

        /// <summary>
        /// 启动器临时目录清理：
        ///   · 每次启动清理一次；
        ///   · 运行期间按设置的时间间隔定时清理（默认 10 分钟，-1 = 永不清理）；
        ///   · 只清空内容，不删除 Temp 文件夹本身；被占用的文件跳过。
        /// </summary>
        private static DispatcherTimer _tempCleanTimer;
        private static int _tempCleanMinutes = int.MinValue;
        private static readonly object _tempCleanLock = new object();

        private static void SetupTempCleanup()
        {
            // 启动时清一次（后台执行，不阻塞界面）
            try
            {
                System.Threading.Tasks.Task.Run(() => ClearTempDirectory());
            }
            catch (Exception ex)
            {
                recordLog(LogLevel.Warn, "[Temp] 启动时调度清理临时文件失败: " + ex);
            }

            SettingsManager.SettingsChanged += OnSettingsChangedForTempCleanup;
            UpdateTempCleanTimer();
        }

        private static void OnSettingsChangedForTempCleanup()
        {
            try
            {
                var app = Current;
                if (app == null || app.Dispatcher.CheckAccess())
                    UpdateTempCleanTimer();
                else
                    app.Dispatcher.BeginInvoke(new Action(UpdateTempCleanTimer));
            }
            catch (Exception ex)
            {
                recordLog(LogLevel.Warn, "[Temp] 响应临时文件清理设置变更失败: " + ex);
            }
        }

        private static void UpdateTempCleanTimer()
        {
            int minutes = SettingsManager.GetTempCleanInterval();

            if (_tempCleanTimer == null)
            {
                _tempCleanTimer = new DispatcherTimer();
                _tempCleanTimer.Tick += (s, e) =>
                {
                    try
                    {
                        // 有安装/下载任务在跑时不清理，避免删掉任务正在用的临时文件
                        if (TaskCenter.Instance.IsBusy) return;

                        System.Threading.Tasks.Task.Run(() => ClearTempDirectory());
                    }
                    catch (Exception ex)
                    {
                        recordLog(LogLevel.Warn, "[Temp] 定时清理临时文件失败: " + ex);
                    }
                };
            }

            if (minutes == _tempCleanMinutes && _tempCleanTimer.IsEnabled == (minutes > 0))
                return;

            _tempCleanMinutes = minutes;
            _tempCleanTimer.Stop();

            if (minutes > 0)
            {
                _tempCleanTimer.Interval = TimeSpan.FromMinutes(minutes);
                _tempCleanTimer.Start();
            }
        }

        /// <summary>清空启动器临时目录内容；目录不存在则创建。</summary>
        public static void ClearTempDirectory()
        {
            lock (_tempCleanLock)
            {
                ClearFolderContents(tempPath);
            }
        }

        /// <summary>
        /// 清空指定文件夹的内容（保留文件夹本身）；目录不存在则创建。
        /// 被占用的文件/目录跳过。返回实际删除的文件字节总数。
        /// </summary>
        public static long ClearFolderContents(string dir)
        {
            long deleted = 0;

            if (string.IsNullOrEmpty(dir)) return 0;

            try
            {
                if (!Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                    return 0;
                }

                deleted = DeleteDirectoryChildren(dir);
            }
            catch (Exception ex)
            {
                recordLog(LogLevel.Warn, "[Clean] 清理目录失败: " + dir + " : " + ex.Message);
            }

            return deleted;
        }

        private static long DeleteDirectoryChildren(string dir)
        {
            long deleted = 0;

            try
            {
                foreach (var file in Directory.GetFiles(dir))
                {
                    try
                    {
                        long len = new FileInfo(file).Length;
                        File.Delete(file);
                        deleted += len;
                    }
                    catch (Exception ex)
                    {
                        recordLog(LogLevel.Warn, "[Temp] 删除临时文件失败: " + file + " — " + ex);
                    }
                }

                foreach (var sub in Directory.GetDirectories(dir))
                {
                    deleted += DeleteDirectoryChildren(sub);
                    try { Directory.Delete(sub, false); }
                    catch (Exception ex) { recordLog(LogLevel.Warn, "[Temp] 删除临时子目录失败: " + sub + " — " + ex); }
                }
            }
            catch (Exception ex)
            {
                recordLog(LogLevel.Warn, "[Temp] 遍历临时目录失败: " + dir + " — " + ex);
            }

            return deleted;
        }

        /// <summary>
        /// 旧的缓存目录在 Launcher Setting 根目录下，现在统一挪到 Cache 子目录；
        /// 启动时自动迁移旧目录，避免已下载的安装器/整合包重新下载。
        /// </summary>
        private static void MigrateLegacyCacheFolders()
        {
            try
            {
                Directory.CreateDirectory(cachePath);
                MigrateCacheFolder("Mode Loader Installer");
                MigrateCacheFolder("ModPack");
            }
            catch (Exception ex)
            {
                recordLog(LogLevel.Warn, "[Cache] 迁移旧缓存目录失败: " + ex.Message);
            }
        }

        private static void MigrateCacheFolder(string name)
        {
            string oldDir = Path.Combine(settingPath, name);
            string newDir = Path.Combine(cachePath, name);

            if (!Directory.Exists(oldDir)) return;

            try
            {
                if (!Directory.Exists(newDir))
                {
                    Directory.Move(oldDir, newDir);
                    recordLog(LogLevel.Info, "[Cache] 已迁移缓存目录: " + oldDir + " -> " + newDir);
                    return;
                }

                // 目标已存在：逐个移动/覆盖文件，然后尝试删除空旧目录
                foreach (var file in Directory.GetFiles(oldDir))
                {
                    string dest = Path.Combine(newDir, Path.GetFileName(file));
                    try
                    {
                        if (File.Exists(dest)) File.Delete(file);
                        else File.Move(file, dest);
                    }
                    catch (Exception ex)
                    {
                        recordLog(LogLevel.Warn, "[Cache] 迁移缓存文件失败: " + file + " -> " + dest + " — " + ex);
                    }
                }

                foreach (var sub in Directory.GetDirectories(oldDir))
                {
                    string dest = Path.Combine(newDir, Path.GetFileName(sub));
                    try
                    {
                        if (!Directory.Exists(dest)) Directory.Move(sub, dest);
                    }
                    catch (Exception ex)
                    {
                        recordLog(LogLevel.Warn, "[Cache] 迁移缓存子目录失败: " + sub + " -> " + dest + " — " + ex);
                    }
                }

                try
                {
                    if (Directory.Exists(oldDir) && Directory.GetFileSystemEntries(oldDir).Length == 0)
                        Directory.Delete(oldDir, false);
                }
                catch (Exception ex)
                {
                    recordLog(LogLevel.Warn, "[Cache] 删除旧缓存空目录失败: " + oldDir + " — " + ex);
                }
            }
            catch (Exception ex)
            {
                recordLog(LogLevel.Warn, "[Cache] 迁移 " + name + " 失败: " + ex.Message);
            }
        }

        private static void TryLoadWebPDll()
        {
            recordLog(LogLevel.Info, "========== 开始加载运行库 ==========");
            string root = typeof(App).Namespace;
            try
            {
                recordLog(LogLevel.Info, "加载libwebp_x86.dll");
                NativeLibraryLoader.LoadEmbeddedDll(
                    root + ".Java.libwebp_x86.dll", "libwebp_x86.dll");
                recordLog(LogLevel.Info, "========== 加载运行库完成 ==========");
            }
            catch (Exception ex)
            {
                recordLog(LogLevel.Error, "[libwebp_x86.dll] x86 加载失败：" + ex.Message);
            }
        }

        /// <summary>
        /// 启动后延迟检查更新。失败静默，不打扰用户。
        /// </summary>
        private async System.Threading.Tasks.Task CheckUpdateAtStartupAsync(Window owner)
        {
            recordLog(LogLevel.Info, "========== 开始检查更新 ==========");
            try
            {
                await System.Threading.Tasks.Task.Delay(1500);

                var result = await UpdateService.CheckAsync();

                if (!result.Success || !result.HasUpdate) {
                    recordLog(LogLevel.Info, "更新完成或无更新");
                    return;
                }

                await Dispatcher.InvokeAsync(() =>
                {
                    if (UpdateFlow.AskForUpdate(result.Info))
                        _ = UpdateFlow.RunAsync(result.Info);
                });
            }
            catch (Exception ex)
            {
                recordLog(LogLevel.Error, "更新失败：" + ex.Message);
            }
        }

        /// <summary>
        /// 启动后延迟刷新过期的微软账号令牌。全部在后台线程执行，不阻塞 UI。
        /// 单个账号刷新失败不抛异常，其它账号继续。刷新完主动通知 UI 更新。
        /// </summary>
        private async System.Threading.Tasks.Task RefreshExpiredTokensAsync()
        {
            recordLog(LogLevel.Info, "========== 刷新正版账号令牌 ==========");
            try
            {
                // 延迟一点，让主界面先渲染出来，刷新流程悄悄跑
                await System.Threading.Tasks.Task.Delay(2000);

                await System.Threading.Tasks.Task.Run(() =>
                {
                    // ★ 用快照避免和 UI 线程并发遍历
                    var snapshot = RoleManager.Roles.ToList();
                    foreach (var role in snapshot)
                    {
                        try
                        {
                            if (role.Type != "Microsoft") continue;
                            if (string.IsNullOrEmpty(role.AccessToken)) continue;

                            // 还有 5 分钟以上才过期 → 不刷
                            if (!MinecraftTokenHelper.IsExpired(role.AccessToken, 300))
                                continue;

                            RefreshRoleToken(role);
                        }
                        catch (Exception ex)
                        {
                            recordLog(LogLevel.Error, "刷新失败：" + ex.Message);
                        }
                    }
                });

                // 通知 UI 刷新头像 / 名字（如果被刷的正好是当前角色）
                await Dispatcher.InvokeAsync(() =>
                {
                    RoleManager.NotifyCurrentChanged();
                });
            }
            catch (Exception ex)
            {
                recordLog(LogLevel.Error, "刷新失败：" + ex.Message);
            }
        }

        /// <summary>
        /// 用 refresh_token 把一个已过期的微软账号刷成新的。
        /// 同步方法，调用方负责放到后台线程执行。
        /// 成功返回 true，并把新令牌写回内存对象 + 磁盘。
        /// 失败返回 false，账号文件保持原样（不删）。
        /// </summary>
        public static bool RefreshRoleToken(Role role)
        {
            if (role == null) return false;
            if (!string.Equals(role.Type, "Microsoft", StringComparison.OrdinalIgnoreCase))
                return false;
            if (string.IsNullOrEmpty(role.RefreshToken))
                return false;

            var auth = new MinecraftAuthenticator();

            // 1. Azure refresh_token → 新 Azure access_token
            auth.RefreshAzureToken(
                role.RefreshToken,
                out string newAzureToken,
                out string newRefreshToken);

            // 2. 完整走一遍 XBL → XSTS → Minecraft
            var mcResult = auth.RefreshToMinecraft(newAzureToken);

            // 3. 更新内存对象
            role.AccessToken = mcResult.AccessToken;
            role.RefreshToken = newRefreshToken;
            role.Uuid = mcResult.Uuid;
            role.Username = mcResult.Username;
            role.Xuid = mcResult.Xuid;

            // 4. 写回磁盘
            RoleManager.SaveRole(role);

            return true;
        }

        public static void PromptCreateRole(Window owner, bool isFirstUse)
        {
            recordLog(LogLevel.Info,
                isFirstUse ? "首次运行，提示用户创建账户。" : "提示用户创建账户。");

            var sel = new SelectLoginTypeWindow { Owner = owner };
            if (sel.ShowDialog() != true) return;

            if (sel.Selected == LoginType.Offline)
            {
                var dlg = new CreateRoleWindow(isFirstUse) { Owner = owner };
                dlg.ShowDialog();
            }
            else if (sel.Selected == LoginType.Microsoft)
            {
                var dlg = new MicrosoftLoginWindow { Owner = owner };
                if (dlg.ShowDialog() == true)
                {
                    // ★ 登录成功，让账号列表立即刷新
                    RoleManager.Reload();
                }
            }
        }

        // 确保launcher_profiles.json存在
        public static void EnsureLauncherProfiles(string minecraftDir)
        {
            // ★ 参数空检查
            if (string.IsNullOrEmpty(minecraftDir))
            {
                recordLog(LogLevel.Warn, "EnsureLauncherProfiles: minecraftDir 为空，跳过");
                return;
            }

            // ★ 第一步：确保 .minecraft 目录存在（修复 DirectoryNotFoundException）
            try
            {
                if (!Directory.Exists(minecraftDir))
                {
                    Directory.CreateDirectory(minecraftDir);
                    recordLog(LogLevel.Info, $"已创建 .minecraft 目录: {minecraftDir}");
                }
            }
            catch (Exception ex)
            {
                // 目录创建失败（权限/磁盘满）→ 后续写入必失败，直接退出
                recordLog(LogLevel.Error,
                    $"[启动检查] 创建 .minecraft 目录失败（不致命）: {minecraftDir}\n{ex}");
                return;
            }

            string path = Path.Combine(minecraftDir, "launcher_profiles.json");

            // 已存在 → 不动它，OptiFine 安装器会自己往里加版本条目
            if (File.Exists(path))
            {
                try
                {
                    if (new FileInfo(path).Length > 0)
                    {
                        recordLog(LogLevel.Info, $"launcher_profiles.json 已存在，保持不变: {path}");
                        return;
                    }
                }
                catch (Exception ex)
                {
                    recordLog(LogLevel.Warn, $"检查 launcher_profiles.json 大小失败（不致命）: {ex.Message}");
                }
            }

            // 不存在或为空 → 写一个最小可用的
            try
            {
                var root = new Dictionary<string, object>
        {
            { "profiles", new Dictionary<string, object>() },
            { "settings", new Dictionary<string, object>() },
            { "version", 3 }
        };

                File.WriteAllText(path,
                    new JavaScriptSerializer().Serialize(root),
                    new UTF8Encoding(false));

                recordLog(LogLevel.Info, $"已写入 launcher_profiles.json（无 BOM）: {path}");
            }
            catch (Exception ex)
            {
                // ★ 启动前置检查不应该崩溃：失败时记日志，继续启动
                recordLog(LogLevel.Error,
                    $"[启动检查] 写入 launcher_profiles.json 失败（不致命）: {path}\n{ex}");
            }
        }


        /// <summary>
        /// 全局日志写入器。OnStartup 调一次 CreateLogFile 打开文件，
        /// 之后任何地方调 WriteFile 直接追加到同一句柄。
        /// </summary>
        public static class AppLog
        {
            // ===== 状态藏在类内部，调用方完全感知不到 =====
            private static FileStream _fs;
            private static string _fsPath;
            private static readonly object _fsLock = new object();
            private static readonly Encoding Utf8NoBom = new UTF8Encoding(false);

            /// <summary>
            /// 在 OnStartup 调用一次。创建日志目录与文件，句柄常开。
            /// 重复调用是幂等的（已打开则直接返回）。
            /// 失败抛异常（UnauthorizedAccess / IOException 等），由启动流程处理。
            /// </summary>
            public static void CreateLogFile(string filePath)
            {
                lock (_fsLock)
                {
                    if (_fs != null) return;

                    if (!Directory.Exists(filePath))
                        Directory.CreateDirectory(filePath);

                    string fileName = "Log-" + DateTime.Now.ToString("yyyyMMdd_HHmmss");
                    const string ext = ".log";

                    int i = 1;
                    while (true)
                    {
                        string name = i == 1 ? fileName + ext : fileName + "-" + i + ext;
                        string path = Path.Combine(filePath, name);
                        try
                        {
                            // CreateNew 原子占坑；FileShare.Read 允许别人只读，禁写/删
                            _fs = new FileStream(path, FileMode.CreateNew,
                                                 FileAccess.Write, FileShare.Read);
                            _fsPath = path;
                            return;
                        }
                        catch (IOException __jclEx) {
                            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "App.xaml.cs:672");

                            i++;   // 文件名被占，换下一个序号
                        }
                    }
                }
            }

            /// <summary>
            /// 追加一行日志。CreateLogFile 之前调用则静默丢弃。
            /// </summary>
            public static void WriteFile(string content)
            {
                if (string.IsNullOrEmpty(content)) return;
                byte[] bytes = Utf8NoBom.GetBytes(content);

                lock (_fsLock)
                {
                    if (_fs == null)
                    {
                        System.Diagnostics.Debug.WriteLine("[AppLog] WriteFile 时 _fs 为 null，丢弃: " + content);
                        return;
                    }
                    _fs.Write(bytes, 0, bytes.Length);
                    _fs.Flush();   // 进 OS page cache，进程崩溃不丢
                }
            }

            /// <summary>
            /// 退出/崩溃兜底时调用。释放句柄后用户才能删文件。
            /// </summary>
            public static void CloseLogFile()
            {
                lock (_fsLock)
                {
                    if (_fs == null) return;
                    try { _fs.Flush(); _fs.Dispose(); } catch (Exception __jclEx) {
    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "App.xaml.cs:708");
 }
                    _fs = null;
                    _fsPath = null;
                }
            }

            public enum LogLevel { Info, Warn, Error, Fatal }

            public static string Log(LogLevel level, string message)
            {
                string tag;
                switch (level)
                {
                    case LogLevel.Warn: tag = "[WARN] "; break;
                    case LogLevel.Error: tag = "[ERROR] "; break;
                    case LogLevel.Fatal: tag = "[FATAL] "; break;
                    default: tag = "[INFO] "; break;
                }

                string logMessage = "[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "] " + tag + message;

                return logMessage;
            }

            /// <summary>
            /// 写入日志文件<br/>
            /// 调用：<code>App.AppLog.recordLog(LogLevel.Info, "日志内容");</code><br/>
            /// logLevel.Info(默认)正常 Warn警告 Error错误 Fatal错误（致命）
            /// </summary>
            /// <param name="level"></param>
            /// <param name="message"></param>
        public static void recordLog(LogLevel level, string message)
            {
                string logMessage = Log(level, message);

                try
                {
                    Console.WriteLine(logMessage);
                }
                catch (Exception ex)
                {
                    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(ex, "App.xaml.cs:747");

                    System.Diagnostics.Debug.WriteLine("[AppLog] Console 输出失败: " + ex.Message);
                    System.Diagnostics.Debug.WriteLine(logMessage);
                }

                try
                {
                    WriteFile(logMessage + "\r\n");
                }
                catch (Exception ex)
                {
                    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(ex, "App.xaml.cs:757");

                    System.Diagnostics.Debug.WriteLine("[AppLog] 写日志失败: " + ex.Message);
                    TryEmergencyWrite((logMessage + "\r\n") + "[日志写入失败] " + ex + "\r\n");
                }
            }

            /// <summary>
            /// 统一记录被 catch 捕获的异常：完整类型、消息、内部异常、堆栈、HResult、Source、TargetSite。
            /// 不改变原有流程，只保证异常不会被静默吞掉。
            /// </summary>
            public static void RecordCaught(Exception ex, string context)
            {
                string detail = BuildExceptionDetail(ex, context);
                try { recordLog(LogLevel.Error, detail); }
                catch (Exception logEx)
                {
                    System.Diagnostics.Debug.WriteLine("[AppLog] RecordCaught 写日志失败: " + logEx);
                    System.Diagnostics.Trace.WriteLine("[AppLog] RecordCaught 写日志失败: " + logEx);
                }

                bool fileLogOpen;
                lock (_fsLock) { fileLogOpen = _fs != null; }
                if (!fileLogOpen)
                    TryEmergencyWrite(detail + "\r\n");

                try { Console.Error.WriteLine(detail); } catch (Exception consoleEx) {
    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(consoleEx, "App.xaml.cs:783");
 System.Diagnostics.Debug.WriteLine(consoleEx); }
                try { System.Diagnostics.Trace.WriteLine(detail); } catch (Exception __jclEx) {
    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "App.xaml.cs:784");
 }
            }

            public static string BuildExceptionDetail(Exception ex, string context)
            {
                var sb = new StringBuilder();
                sb.AppendLine("[CAUGHT] " + (context ?? "(未知位置)"));
                if (ex == null)
                {
                    sb.AppendLine("异常对象为 null");
                    return sb.ToString();
                }

                Exception cur = ex;
                int depth = 0;
                while (cur != null)
                {
                    sb.AppendLine("--- InnerException[" + depth + "] ---");
                    sb.AppendLine("Type: " + cur.GetType().FullName);
                    sb.AppendLine("Message: " + cur.Message);
                    sb.AppendLine("HResult: 0x" + cur.HResult.ToString("X8"));
                    sb.AppendLine("Source: " + (cur.Source ?? "(null)"));
                    try { sb.AppendLine("TargetSite: " + (cur.TargetSite != null ? cur.TargetSite.ToString() : "(null)")); } catch (Exception __jclEx) {
    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "App.xaml.cs:806");
 }
                    sb.AppendLine("StackTrace:");
                    sb.AppendLine(cur.StackTrace ?? "(null)");
                    if (cur.Data != null && cur.Data.Count > 0)
                    {
                        sb.AppendLine("Data:");
                        foreach (System.Collections.DictionaryEntry de in cur.Data)
                            sb.AppendLine("  " + de.Key + " = " + de.Value);
                    }
                    cur = cur.InnerException;
                    depth++;
                    if (depth > 8) { sb.AppendLine("... inner exception depth limited ..."); break; }
                }
                return sb.ToString();
            }

            public static void TryEmergencyWrite(string text)
            {
                try
                {
                    string p = Path.Combine(Path.GetTempPath(), "JerryCraftLauncher_emergency.log");
                    File.AppendAllText(p, "[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "] " + text + "\r\n",
                        new UTF8Encoding(false));
                }
                catch (Exception ex)
                {
                    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(ex, "App.xaml.cs:830");

                    System.Diagnostics.Debug.WriteLine("[AppLog] 紧急日志写入失败: " + ex);
                    System.Diagnostics.Trace.WriteLine("[AppLog] 紧急日志写入失败: " + ex);
                }
            }
        }
    }
}
