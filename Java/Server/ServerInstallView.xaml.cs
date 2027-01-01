using Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    /// <summary>
    /// 内嵌的"安装服务端"页：替换原来的 ServerInstallWindow 弹窗。
    /// 点「安装」后不再在页面里跑安装，而是创建任务组丢进「任务」页，
    /// 这里只负责收集参数并给出"已加入任务"的提示。
    /// </summary>
    public partial class ServerInstallView : UserControl
    {
        private static readonly string[] VanillaLoaderTypes =
        {
            "Vanilla"
        };

        private static readonly string[] ModLoaderTypes =
        {
            "Forge", "NeoForge", "Fabric", "Quilt"
        };

        /// <summary>点「返回」时通知宿主收起本页。</summary>
        public event EventHandler BackRequested;

        /// <summary>安装任务结束时触发（无论成功失败）。</summary>
        public event EventHandler InstallFinished;

        /// <summary>最近一次安装是否成功。</summary>
        public bool LastInstallSucceeded { get; private set; }

        private bool _busy;
        private bool _fetchingLoaderVersions;
        private bool _uiReady;
        private bool _serverNameAuto = true;
        private bool _updatingServerName;
        private readonly string _baseServerDir = Path.Combine(
            AppDomain.CurrentDomain.BaseDirectory, "Server");

        /// <summary>加载器版本下拉项：Version 为 null 表示"最新版本"。</summary>
        private class LoaderVersionEntry
        {
            public string Version { get; set; }
            public string Display { get; set; }
            public override string ToString() { return Display; }
        }

        public ServerInstallView()
        {
            InitializeComponent();

            LoaderBox.ItemsSource = ModLoaderTypes;
            LoaderBox.SelectedIndex = 0;

            LoaderBox.SelectionChanged += LoaderBox_SelectionChanged;
            GameVersionBox.SelectionChanged += GameVersionBox_SelectionChanged;

            _uiReady = true;
            Loaded += (s, e) => RefreshVersions();
            UpdateDefaultServerName();
        }

        /// <summary>被统一安装入口内嵌时隐藏本页自己的返回标题栏。</summary>
        public void SetEmbeddedMode(bool embedded)
        {
            if (HeaderPanel != null)
                HeaderPanel.Visibility = embedded ? Visibility.Collapsed : Visibility.Visible;
        }

        /// <summary>
        /// 按统一入口选择的服务端类型收窄加载器范围：
        /// 原版服只允许 Vanilla，Mod 服只允许 Forge / NeoForge / Fabric / Quilt。
        /// </summary>
        public void ConfigureCategory(ServerKind kind)
        {
            bool isMod = kind == ServerKind.Mod;

            LoaderBox.ItemsSource = isMod ? ModLoaderTypes : VanillaLoaderTypes;
            LoaderBox.SelectedIndex = 0;
            LoaderSection.Visibility = isMod ? Visibility.Visible : Visibility.Collapsed;
            LoaderVersionSection.Visibility = isMod ? Visibility.Visible : Visibility.Collapsed;

            if (!isMod)
            {
                LoaderVersionBox.ItemsSource = null;
                LoaderVersionBox.IsEnabled = false;
            }
            else
            {
                _ = RefreshLoaderVersionsAsync();
            }
            UpdateDefaultServerName();
        }

        /// <summary>每次重新打开安装页时恢复自动默认名称；用户手动输入的名称不会被重置。</summary>
        public void ResetServerNameDefault()
        {
            _serverNameAuto = true;
            UpdateDefaultServerName();
        }

        /// <summary>在用户没有手动改过名称时，随类别、加载器和版本更新默认服务器名。</summary>
        private void UpdateDefaultServerName()
        {
            if (!_serverNameAuto || ServerNameBox == null) return;

            string loader = LoaderBox.SelectedItem as string;
            if (string.IsNullOrEmpty(loader)) loader = "server";
            string version = GameVersionBox.SelectedItem as string;
            if (string.IsNullOrEmpty(version)) version = (GameVersionBox.Text ?? "").Trim();

            string defaultName = ServerNameHelper.BuildDefaultName(loader, version);
            defaultName = ServerNameHelper.MakeUniqueServerName(_baseServerDir, defaultName);
            SetServerName(defaultName);
        }

        private void SetServerName(string name)
        {
            if (ServerNameBox == null) return;
            _updatingServerName = true;
            try { ServerNameBox.Text = name ?? ""; }
            finally { _updatingServerName = false; }
        }

        private void ServerNameBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (!_uiReady || _updatingServerName) return;
            _serverNameAuto = false;
        }

        // ===================== 加载器版本下拉 =====================

        private void LoaderBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            if (LoaderBox == null || LoaderVersionBox == null) return;
            UpdateDefaultServerName();
            _ = RefreshLoaderVersionsAsync();
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Server/ServerInstallView.xaml.cs:63 LoaderBox_SelectionChanged");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Server/ServerInstallView.xaml.cs:63 LoaderBox_SelectionChanged");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Server/ServerInstallView.xaml.cs:63 LoaderBox_SelectionChanged");
        }
    }
}

        private void GameVersionBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            if (GameVersionBox == null || LoaderVersionBox == null) return;
            UpdateDefaultServerName();
            _ = RefreshLoaderVersionsAsync();
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Server/ServerInstallView.xaml.cs:69 GameVersionBox_SelectionChanged");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Server/ServerInstallView.xaml.cs:69 GameVersionBox_SelectionChanged");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Server/ServerInstallView.xaml.cs:69 GameVersionBox_SelectionChanged");
        }
    }
}

        /// <summary>根据当前"加载器 + Minecraft 版本"拉取可选的加载器版本。</summary>
        private async Task RefreshLoaderVersionsAsync()
        {
            if (_fetchingLoaderVersions) return;
            if (LoaderBox == null || LoaderVersionBox == null || GameVersionBox == null) return;

            string loader = LoaderBox.SelectedItem as string;
            bool needsVersion = !string.IsNullOrEmpty(loader) &&
                !loader.Equals("Vanilla", StringComparison.OrdinalIgnoreCase);

            if (!needsVersion)
            {
                LoaderVersionBox.ItemsSource = null;
                LoaderVersionBox.IsEnabled = false;
                return;
            }

            string mc = GameVersionBox.SelectedItem as string;
            if (string.IsNullOrEmpty(mc)) mc = GameVersionBox.Text;
            if (string.IsNullOrEmpty(mc)) return;

            _fetchingLoaderVersions = true;
            LoaderVersionBox.IsEnabled = false;

            var loading = new List<LoaderVersionEntry>
            {
                new LoaderVersionEntry
                {
                    Version = null,
                    Display = LanguageManager.Get("ServerInstall.LoadingLoaderVersions")
                }
            };
            LoaderVersionBox.ItemsSource = loading;
            LoaderVersionBox.SelectedIndex = 0;

            List<string> versions = null;
            string fetchedLoader = loader;
            string fetchedMc = mc;

            try
            {
                versions = await Task.Run(() =>
                    ClientInstallView.GetLoaderVersionList(fetchedLoader, fetchedMc));
            }
            catch (Exception ex)
            {
                App.AppLog.recordLog(App.AppLog.LogLevel.Warn,
                    "[ServerInstall] 获取加载器版本失败: " + ex.Message);
            }

            _fetchingLoaderVersions = false;

            // 等待期间用户又改了选择：直接按新选择重来
            string currentLoader = LoaderBox.SelectedItem as string;
            string currentMc = GameVersionBox.SelectedItem as string;
            if (!string.Equals(currentLoader, fetchedLoader, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(currentMc, fetchedMc, StringComparison.OrdinalIgnoreCase))
            {
                _ = RefreshLoaderVersionsAsync();
                return;
            }

            var entries = new List<LoaderVersionEntry>
            {
                new LoaderVersionEntry
                {
                    Version = null,
                    Display = LanguageManager.Get("ServerInstall.LatestVersion")
                }
            };

            if (versions != null)
            {
                foreach (var v in versions)
                    entries.Add(new LoaderVersionEntry { Version = v, Display = v });
            }

            LoaderVersionBox.ItemsSource = entries;
            LoaderVersionBox.SelectedIndex = 0;
            LoaderVersionBox.IsEnabled = true;
        }

        private async void RefreshVersions()
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            if (VersionStatusText == null) return;

            VersionStatusText.Text = LanguageManager.Get("ServerInstall.LoadingManifest");
            GameVersionBox.IsEnabled = false;

            try
            {
                var list = await Task.Run(() => VersionManifestScanner.Fetch());

                var releases = list
                    .Where(v => v.Category == VersionCategory.Release)
                    .Select(v => v.Id)
                    .ToList();

                GameVersionBox.ItemsSource = releases;
                if (releases.Count > 0 && GameVersionBox.SelectedIndex < 0)
                    GameVersionBox.SelectedIndex = 0;

                VersionStatusText.Text = string.Format(
                    LanguageManager.Get("ServerInstall.ReleaseCount"), releases.Count);
            }
            catch (Exception ex)
            {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(ex, "Java/Server/ServerInstallView.xaml.cs:180");

                VersionStatusText.Text = LanguageManager.Get("ServerInstall.LoadFailed")
                    + "：" + ex.Message;
            }
            finally
            {
                GameVersionBox.IsEnabled = true;
            }
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Server/ServerInstallView.xaml.cs:157 RefreshVersions");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Server/ServerInstallView.xaml.cs:157 RefreshVersions");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Server/ServerInstallView.xaml.cs:157 RefreshVersions");
        }
    }
}

        private void RefreshVersions_Click(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            if (!_busy) RefreshVersions();
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Server/ServerInstallView.xaml.cs:193 RefreshVersions_Click");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Server/ServerInstallView.xaml.cs:193 RefreshVersions_Click");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Server/ServerInstallView.xaml.cs:193 RefreshVersions_Click");
        }
    }
}

        private void Back_Click(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            // 安装中也可以返回：任务在后台继续跑，进度去「任务」页看
            BackRequested?.Invoke(this, EventArgs.Empty);
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Server/ServerInstallView.xaml.cs:198 Back_Click");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Server/ServerInstallView.xaml.cs:198 Back_Click");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Server/ServerInstallView.xaml.cs:198 Back_Click");
        }
    }
}

        private async void Install_Click(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            if (_busy) return;

            string serverName = (ServerNameBox.Text ?? "").Trim();
            string gameVersion = (GameVersionBox.Text ?? "").Trim();
            string loaderName = LoaderBox.SelectedItem as string;
            string loaderVersion = "";
            var selectedLoaderVersion = LoaderVersionBox.SelectedItem as LoaderVersionEntry;
            if (selectedLoaderVersion != null && !string.IsNullOrEmpty(selectedLoaderVersion.Version))
                loaderVersion = selectedLoaderVersion.Version.Trim();

            if (string.IsNullOrEmpty(serverName))
            {
                LanguageManager.ShowInfo("ServerInstall.NameRequired");
                return;
            }

            foreach (char c in Path.GetInvalidFileNameChars())
            {
                if (serverName.IndexOf(c) >= 0)
                {
                    LanguageManager.ShowWarning("ServerInstall.NameInvalid", c);
                    return;
                }
            }

            if (string.IsNullOrEmpty(gameVersion))
            {
                LanguageManager.ShowInfo("ServerInstall.VersionRequired");
                return;
            }

            if (string.IsNullOrEmpty(loaderName)) loaderName = "Vanilla";

            string serverDir = Path.Combine(_baseServerDir, serverName);

            if (!ValidateTargetCompatibility(serverDir, loaderName))
                return;

            if (Directory.Exists(serverDir) &&
                Directory.GetFileSystemEntries(serverDir).Length > 0)
            {
                if (!EmbeddedDialogHost.Confirm(
                        LanguageManager.Get("ServerInstall.Title"),
                        string.Format(LanguageManager.Get("ServerInstall.FolderExists"), serverDir)))
                    return;
            }

            Directory.CreateDirectory(serverDir);

            try
            {
                // 在任务开始前写入默认名称，Fabric/Quilt 首次启动生成世界时就能读到它。
                ServerProperties.EnsureServerName(
                    Path.Combine(serverDir, "server.properties"), serverName);
            }
            catch (Exception ex)
            {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(
                    ex, "ServerInstallView.EnsureServerName");
                LanguageManager.ShowError("ServerInstall.InstallError", ex.Message);
                return;
            }

            string loaderType = loaderName;
            if (!string.IsNullOrEmpty(loaderVersion))
                loaderType += "[" + loaderVersion + "]";

            // ★ 建任务组：安装过程全部丢到「任务」页
            var group = TaskCenter.Instance.CreateGroup(string.Format(
                TaskText.Get("Task.InstallServer", "安装服务器 {0}"), serverName));
            group.State = TaskState.Running;
            group.IsIndeterminate = true;
            group.SummaryText = TaskText.Summary(TaskState.Running);
            group.AppendLogs(new[]
            {
                "[Server] " + serverName + "  " + gameVersion + "  " + loaderName
                    + (string.IsNullOrEmpty(loaderVersion) ? "" : " " + loaderVersion),
                "[Server] target: " + serverDir,
            });
            TaskCenter.Instance.NotifyStateChanged();

            _busy = true;
            InstallButton.IsEnabled = false;
            InstallStatusText.Text = LanguageManager.Get("ServerInstall.Queued");

            // 收起表单页，安装进度去「任务」页看
            BackRequested?.Invoke(this, EventArgs.Empty);

            bool ok = false;
            try
            {
                var installTask = VersionInstaller.RunServerAsync(
                    loaderType, gameVersion, serverDir,
                    log: line => group.AppendLogs(new[] { line }),
                    group: group);

                group.IsIndeterminate = false;

                int rc = await installTask;
                ok = (rc == 0);
            }
            catch (Exception ex)
            {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(ex, "Java/Server/ServerInstallView.xaml.cs:290");

                group.AppendLogs(new[] { "[Server] error: " + ex.Message });
            }
            finally
            {
                bool canceled = group.State == TaskState.Canceled;

                if (!canceled)
                {
                    group.IsIndeterminate = false;
                    group.State = ok ? TaskState.Success : TaskState.Failed;
                    group.SummaryText = TaskText.Summary(ok ? TaskState.Success : TaskState.Failed);
                    if (ok) group.OverallProgress = 1;
                    TaskCenter.Instance.NotifyStateChanged();
                }

                _busy = false;
                InstallButton.IsEnabled = true;
                LastInstallSucceeded = ok;

                if (!canceled)
                {
                    if (ok)
                    {
                        InstallStatusText.Text = LanguageManager.Get("ClientInstall.InstallDone");
                        LanguageManager.ShowInfo("ServerInstall.InstallSuccess", serverName);
                    }
                    else
                    {
                        InstallStatusText.Text = LanguageManager.Get("ClientInstall.InstallFailed");
                        LanguageManager.ShowError("ServerInstall.InstallFailed");
                    }
                }

                InstallFinished?.Invoke(this, EventArgs.Empty);
            }
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Server/ServerInstallView.xaml.cs:204 Install_Click");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Server/ServerInstallView.xaml.cs:204 Install_Click");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Server/ServerInstallView.xaml.cs:204 Install_Click");
            }
        }
    }

        /// <summary>
        /// 插件服与 Mod 服互斥。原版服也不能直接安装到已有的插件服或 Mod 服实例中，
        /// 避免覆盖核心后留下另一类服务端的入口和配置。
        /// </summary>
        private static bool ValidateTargetCompatibility(string serverDir, string loaderName)
        {
            var detection = ServerKindDetector.Detect(serverDir);
            if (detection.Kind == ServerKind.Unknown) return true;

            bool incomingMod = !string.Equals(loaderName, "Vanilla",
                StringComparison.OrdinalIgnoreCase);

            bool conflict =
                detection.Kind == ServerKind.Plugin ||
                detection.Kind == ServerKind.Mixed ||
                (!incomingMod && detection.Kind == ServerKind.Mod);
            if (!conflict) return true;

            string existingLabel;
            switch (detection.Kind)
            {
                case ServerKind.Plugin:
                    existingLabel = LanguageManager.Get("Server.Kind.Plugin");
                    break;
                case ServerKind.Mod:
                    existingLabel = LanguageManager.Get("Server.Kind.Mod");
                    break;
                case ServerKind.Mixed:
                    existingLabel = LanguageManager.Get("Server.Kind.Mixed");
                    break;
                default:
                    existingLabel = LanguageManager.Get("Server.Kind.Unknown");
                    break;
            }

            string detail = string.IsNullOrEmpty(detection.Detail)
                ? existingLabel : detection.Detail;
            string incomingLabel = incomingMod
                ? LanguageManager.Get("Server.Kind.Mod")
                : LanguageManager.Get("Server.Kind.Vanilla");
            LanguageManager.ShowWarning("ServerInstall.TargetConflict",
                existingLabel, detail, incomingLabel);
            return false;
        }
    }
}
