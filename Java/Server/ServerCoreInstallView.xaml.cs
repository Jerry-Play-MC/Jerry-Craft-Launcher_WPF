using Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    /// <summary>
    /// 服务端核心侧滑面板：Paper 获取/下载/校验/放置，Spigot 给出 BuildTools 指引。
    /// </summary>
    public partial class ServerCoreInstallView : UserControl
    {
        private const string BuildToolsDownloadUrl =
            "https://hub.spigotmc.org/jenkins/job/BuildTools/lastSuccessfulBuild/artifact/target/BuildTools.jar";

        private enum StatusKind { Normal, Success, Error }

        private sealed class BuildChoice
        {
            public PaperBuildInfo Build { get; set; }
            public string Display { get; set; }
            public BuildChoice(PaperBuildInfo build, string display)
            {
                Build = build;
                Display = display;
            }
            public override string ToString() { return Display ?? ""; }
        }

        private readonly string _baseServerDir = Path.Combine(
            AppDomain.CurrentDomain.BaseDirectory, "Server");

        private bool _uiReady;
        private bool _suppress;
        private bool _serverNameAuto = true;
        private bool _updatingServerName;
        private bool _isPaper = true;
        private bool _isDownloading;
        private bool _isLoadingVersions;
        private bool _isLoadingBuilds;
        private bool _acceptProgress;
        private bool _canCancel;
        private bool _embedded;
        private int _versionsRequestId;
        private int _buildsRequestId;
        private CancellationTokenSource _downloadCts;
        private DateTime _downloadStartUtc;
        private List<PaperBuildInfo> _currentBuilds = new List<PaperBuildInfo>();

        public event EventHandler BackRequested;
        public event EventHandler CorePlaced;
        public event EventHandler DownloadStateChanged;

        public bool IsDownloading { get { return _isDownloading; } }

        public ServerCoreInstallView()
        {
            InitializeComponent();
            BuildToolsUrlBox.Text = BuildToolsDownloadUrl;
            SpigotCommandBox.Text = "java -jar BuildTools.jar --rev ";
            _suppress = true;
            CoreTypeCombo.SelectedIndex = 0;
            _suppress = false;
            _uiReady = true;
            Unloaded += ServerCoreInstallView_Unloaded;
        }

        /// <summary>作为统一安装入口的「插件服」页嵌入时，去掉自身遮罩、标题栏和固定宽度。</summary>
        public void SetEmbeddedMode(bool embedded)
        {
            _embedded = embedded;
            if (!embedded) return;

            RootOverlay.Background = Brushes.Transparent;
            Panel.HorizontalAlignment = HorizontalAlignment.Stretch;
            Panel.Width = double.NaN;
            Panel.Margin = new Thickness(24, 0, 24, 0);
            Panel.BorderThickness = new Thickness(0);
            Panel.Background = Brushes.Transparent;
            Panel.Effect = null;
            HeaderBar.Visibility = Visibility.Collapsed;
            ContentScroll.Padding = new Thickness(0, 14, 0, 16);
            FooterPanel.Padding = new Thickness(0, 10, 0, 10);
        }

        private static string Loc(string zh, string en, string tw = null)
        {
            string lang = LanguageManager.Current ?? "";
            if (lang.StartsWith("zh-TW", StringComparison.OrdinalIgnoreCase)) return tw ?? zh;
            if (lang.StartsWith("zh", StringComparison.OrdinalIgnoreCase)) return zh;
            return en;
        }

        private static string F(string format, params object[] args)
        {
            try { return string.Format(format, args); }
            catch { return format; }
        }

        private static string L(string key)
        {
            string text = LanguageManager.Get(key);
            return string.Equals(text, key, StringComparison.Ordinal) ? key : text;
        }

        private static Brush Hex(string color)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
            brush.Freeze();
            return brush;
        }

        // ===================== 打开 / 关闭 =====================

        public void Open(List<ServerInfo> servers, ServerInfo selected)
        {
            _versionsRequestId++;
            _buildsRequestId++;
            _isDownloading = false;
            _isLoadingVersions = false;
            _isLoadingBuilds = false;
            _acceptProgress = false;
            _canCancel = false;
            _currentBuilds = new List<PaperBuildInfo>();

            _suppress = true;
            try
            {
                CoreTypeCombo.SelectedIndex = 0;
                GameVersionCombo.ItemsSource = null;
                BuildCombo.ItemsSource = null;
            }
            finally { _suppress = false; }

            _isPaper = true;
            // 安装总是创建或覆盖 Server\<服务器名>，不再使用当前选中的实例目录作为根目录。
            _serverNameAuto = true;
            DownloadDirBox.Text = GetDefaultDownloadDir();
            UpdateDefaultServerName();

            BuildToolsUrlBox.Text = BuildToolsDownloadUrl;

            VersionInfoText.Text = "";
            VersionInfoText.Foreground = Hex("#9CA3AF");
            BuildInfoText.Text = "";
            SpigotStatusText.Text = "";
            ResetDownloadDisplay();
            UpdateCoreTypeVisibility();
            UpdateVersionInfoText();
            UpdateSpigotGuide();
            UpdateControlStates();

            Visibility = Visibility.Visible;
            RefreshPanelWidth();
            _ = LoadVersionsAsync();
        }

        private void ClosePanel()
        {
            if (_embedded) return;
            if (_isDownloading)
            {
                SetStatus(Loc("正在下载，请先取消下载再关闭。", "Download in progress. Cancel it before closing.",
                    "正在下載，請先取消下載再關閉。"), StatusKind.Error);
                return;
            }
            _versionsRequestId++;
            _buildsRequestId++;
            _isLoadingVersions = false;
            _isLoadingBuilds = false;
            _acceptProgress = false;
            _canCancel = false;
            Visibility = Visibility.Collapsed;
            if (BackRequested != null) BackRequested(this, EventArgs.Empty);
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            ClosePanel();
        }

        private void RootOverlay_MouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (_embedded) return;
            if (ReferenceEquals(e.OriginalSource, RootOverlay)) ClosePanel();
        }

        private void ServerCoreInstallView_Unloaded(object sender, RoutedEventArgs e)
        {
            _acceptProgress = false;
            if (_downloadCts != null)
            {
                try { _downloadCts.Cancel(); }
                catch { }
            }
        }

        private void ServerCoreInstallView_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            RefreshPanelWidth();
        }

        private void RefreshPanelWidth()
        {
            if (_embedded) return;
            if (Panel == null) return;
            double width = ActualWidth > 0 ? ActualWidth : 900.0;
            double target = Math.Min(620.0, Math.Max(360.0, width * 0.68));
            Panel.Width = target;
        }

        private static string GetDefaultDownloadDir()
        {
            string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (string.IsNullOrEmpty(profile)) profile = AppDomain.CurrentDomain.BaseDirectory;
            return Path.Combine(profile, "Downloads", "JerryCraftLauncher", "ServerCores");
        }

        // ===================== 核心类型 / 版本 / 构建 =====================

        private void CoreTypeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_uiReady || _suppress) return;
            if (_isDownloading || _isLoadingVersions) return;
            _isPaper = CoreTypeCombo.SelectedIndex == 0;
            _suppress = true;
            try
            {
                GameVersionCombo.ItemsSource = null;
                BuildCombo.ItemsSource = null;
            }
            finally { _suppress = false; }
            _currentBuilds = new List<PaperBuildInfo>();
            UpdateDefaultServerName();
            BuildInfoText.Text = "";
            SpigotStatusText.Text = "";
            ResetDownloadDisplay();
            UpdateCoreTypeVisibility();
            UpdateVersionInfoText();
            UpdateSpigotGuide();
            UpdateControlStates();
            UpdateTargetConflictWarning();
            _ = LoadVersionsAsync();
        }

        private void GameVersionCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_uiReady || _suppress) return;
            UpdateDefaultServerName();
            UpdateVersionInfoText();
            if (_isPaper) _ = LoadBuildsAsync();
            else
            {
                UpdateSpigotGuide();
                UpdateControlStates();
            }
        }

        private void BuildCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_uiReady || _suppress) return;
            ResetDownloadDisplay();
            UpdateBuildInfoText();
            UpdateControlStates();
        }

        private async Task LoadVersionsAsync()
        {
            int request = ++_versionsRequestId;
            ++_buildsRequestId;
            _isLoadingVersions = true;
            _isLoadingBuilds = false;
            _currentBuilds = new List<PaperBuildInfo>();
            _suppress = true;
            try
            {
                GameVersionCombo.ItemsSource = null;
                BuildCombo.ItemsSource = null;
            }
            finally { _suppress = false; }

            BuildInfoText.Text = "";
            VersionInfoText.Foreground = Hex("#9CA3AF");
            VersionInfoText.Text = Loc("正在读取版本列表...", "Loading versions...", "正在讀取版本列表...");
            SetStatus(VersionInfoText.Text, StatusKind.Normal);
            ResetDownloadDisplay();
            UpdateControlStates();

            try
            {
                if (_isPaper)
                {
                    List<PaperVersionInfo> all = await Task.Run(
                        () => ServerCoreInstallService.GetPaperVersions());
                    if (request != _versionsRequestId || !_isPaper) return;
                    List<PaperVersionInfo> versions = all.Where(v => v.HasBuilds).ToList();
                    if (versions.Count == 0)
                        throw new InvalidDataException(Loc("接口没有返回可用的构建版本。",
                            "The API returned no versions with builds.", "介面沒有傳回可用的建置版本。"));
                    _isLoadingVersions = false;
                    _suppress = true;
                    try
                    {
                        GameVersionCombo.ItemsSource = versions;
                        PaperVersionInfo latestStable = versions.FirstOrDefault(v => v.IsStable);
                        GameVersionCombo.SelectedItem = latestStable ?? versions[0];
                    }
                    finally { _suppress = false; }
                    UpdateDefaultServerName();
                    UpdateVersionInfoText();
                    SetStatus(F(Loc("已加载 {0} 个 Paper 版本。", "Loaded {0} Paper versions.",
                        "已載入 {0} 個 Paper 版本。"), versions.Count), StatusKind.Normal);
                    await LoadBuildsAsync();
                }
                else
                {
                    List<string> versions = await Task.Run(
                        () => ServerCoreInstallService.GetMinecraftReleaseVersions());
                    if (request != _versionsRequestId || _isPaper) return;
                    _isLoadingVersions = false;
                    _suppress = true;
                    try
                    {
                        GameVersionCombo.ItemsSource = versions;
                        GameVersionCombo.SelectedIndex = versions.Count > 0 ? 0 : -1;
                    }
                    finally { _suppress = false; }
                    UpdateDefaultServerName();
                    UpdateVersionInfoText();
                    UpdateSpigotGuide();
                    SetStatus(F(Loc("已加载 {0} 个 Minecraft 正式版。", "Loaded {0} Minecraft releases.",
                        "已載入 {0} 個 Minecraft 正式版。"), versions.Count), StatusKind.Normal);
                    UpdateControlStates();
                }
            }
            catch (Exception ex)
            {
                if (request != _versionsRequestId) return;
                _isLoadingVersions = false;
                _isLoadingBuilds = false;
                VersionInfoText.Foreground = Hex("#B91C1C");
                VersionInfoText.Text = F(Loc("读取版本列表失败：{0}", "Failed to load versions: {0}",
                    "讀取版本列表失敗：{0}"), ex.Message);
                SetStatus(VersionInfoText.Text, StatusKind.Error);
                App.AppLog.RecordCaught(ex, "ServerCoreInstallView.LoadVersionsAsync");
                UpdateControlStates();
            }
        }

        private async Task LoadBuildsAsync()
        {
            if (!_isPaper) return;
            var version = GameVersionCombo.SelectedItem as PaperVersionInfo;
            if (version == null) return;
            int request = ++_buildsRequestId;
            _isLoadingBuilds = true;
            _currentBuilds = new List<PaperBuildInfo>();
            _suppress = true;
            try { BuildCombo.ItemsSource = null; }
            finally { _suppress = false; }
            BuildInfoText.Text = "";
            SetStatus(F(Loc("正在读取 {0} 的构建列表...", "Loading builds for {0}...",
                "正在讀取 {0} 的建置列表..."), version.Id), StatusKind.Normal);
            UpdateControlStates();

            try
            {
                List<PaperBuildInfo> builds = await Task.Run(
                    () => ServerCoreInstallService.GetPaperBuilds(version.Id));
                if (request != _buildsRequestId || !_isPaper) return;
                _isLoadingBuilds = false;
                _currentBuilds = builds;
                if (_currentBuilds.Count == 0)
                {
                    _suppress = true;
                    try { BuildCombo.ItemsSource = null; }
                    finally { _suppress = false; }
                    BuildInfoText.Text = Loc("这个版本没有可下载的构建。", "No downloadable builds for this version.",
                        "這個版本沒有可下載的建置。");
                    SetStatus(BuildInfoText.Text, StatusKind.Error);
                    UpdateControlStates();
                    return;
                }

                var choices = new List<BuildChoice>();
                bool hasStable = _currentBuilds.Any(b => b.IsStable);
                choices.Add(new BuildChoice(null, hasStable
                    ? L("ServerCore.BuildAuto") : L("ServerCore.BuildAutoAny")));
                foreach (PaperBuildInfo build in _currentBuilds)
                    choices.Add(new BuildChoice(build, FormatBuildDisplay(build)));
                _suppress = true;
                try
                {
                    BuildCombo.ItemsSource = choices;
                    BuildCombo.SelectedIndex = 0;
                }
                finally { _suppress = false; }
                UpdateBuildInfoText();
                if (hasStable)
                {
                    SetStatus(F(Loc("已加载 {0} 个构建，默认使用最新稳定构建。",
                        "Loaded {0} builds; the latest stable build is selected by default.",
                        "已載入 {0} 個建置，預設使用最新穩定建置。"), _currentBuilds.Count),
                        StatusKind.Normal);
                }
                else
                {
                    string latestChannel = _currentBuilds[0].Channel ?? "";
                    SetStatus(F(Loc("已加载 {0} 个构建；该版本没有 STABLE 构建，默认使用最新构建{1}。",
                        "Loaded {0} builds; no STABLE build exists for this version, so the latest build{1} is selected.",
                        "已載入 {0} 個建置；此版本沒有 STABLE 建置，預設使用最新建置{1}。"),
                        _currentBuilds.Count,
                        string.IsNullOrEmpty(latestChannel) ? "" : " (" + latestChannel + ")"),
                        StatusKind.Normal);
                }
                UpdateControlStates();
            }
            catch (Exception ex)
            {
                if (request != _buildsRequestId || !_isPaper) return;
                _isLoadingBuilds = false;
                _currentBuilds = new List<PaperBuildInfo>();
                _suppress = true;
                try { BuildCombo.ItemsSource = null; }
                finally { _suppress = false; }
                BuildInfoText.Text = F(Loc("读取构建列表失败：{0}", "Failed to load builds: {0}",
                    "讀取建置列表失敗：{0}"), ex.Message);
                SetStatus(BuildInfoText.Text, StatusKind.Error);
                App.AppLog.RecordCaught(ex, "ServerCoreInstallView.LoadBuildsAsync");
                UpdateControlStates();
            }
        }

        private PaperBuildInfo GetSelectedBuild()
        {
            var choice = BuildCombo.SelectedItem as BuildChoice;
            if (choice == null) return null;
            if (choice.Build != null) return choice.Build;
            return _currentBuilds.FirstOrDefault(b => b.IsStable) ?? _currentBuilds.FirstOrDefault();
        }

        private static string FormatBuildDisplay(PaperBuildInfo build)
        {
            string time = build.TimeLocal == DateTime.MinValue ? "—" : build.TimeLocal.ToString("yyyy-MM-dd HH:mm");
            string channel = string.IsNullOrEmpty(build.Channel) ? "" : " · " + build.Channel;
            return "#" + build.Id + " · " + time + channel;
        }

        private void UpdateBuildInfoText()
        {
            PaperBuildInfo build = GetSelectedBuild();
            if (build == null)
            {
                BuildInfoText.Text = "";
                return;
            }
            string text = Loc("当前选择：", "Selected: ", "目前選擇：") + FormatBuildDisplay(build);
            if (build.Size > 0) text += " · " + FormatBytes(build.Size);
            BuildInfoText.Text = text;
        }

        private void UpdateVersionInfoText()
        {
            if (!_isPaper)
            {
                string version = GameVersionCombo.SelectedItem as string;
                VersionInfoText.Foreground = Hex("#9CA3AF");
                VersionInfoText.Text = string.IsNullOrEmpty(version) ? "" :
                    F(Loc("Minecraft 正式版：{0}（用于 BuildTools --rev）",
                        "Minecraft release: {0} (for BuildTools --rev)",
                        "Minecraft 正式版：{0}（用於 BuildTools --rev）"), version);
                return;
            }
            var pv = GameVersionCombo.SelectedItem as PaperVersionInfo;
            if (pv == null)
            {
                VersionInfoText.Text = "";
                return;
            }
            VersionInfoText.Foreground = Hex("#9CA3AF");
            VersionInfoText.Text = F(Loc("Paper 支持状态：{0} · {1} 个构建",
                "Paper support: {0} · {1} builds", "Paper 支援狀態：{0} · {1} 個建置"),
                string.IsNullOrEmpty(pv.SupportStatus) ? "—" : pv.SupportStatus, pv.BuildCount);
        }

        private void UpdateCoreTypeVisibility()
        {
            BuildPanel.Visibility = _isPaper ? Visibility.Visible : Visibility.Collapsed;
            ModePanel.Visibility = _isPaper ? Visibility.Visible : Visibility.Collapsed;
            PaperDownloadPanel.Visibility = _isPaper ? Visibility.Visible : Visibility.Collapsed;
            SpigotPanel.Visibility = _isPaper ? Visibility.Collapsed : Visibility.Visible;
            FooterPanel.Visibility = _isPaper ? Visibility.Visible : Visibility.Collapsed;
            bool place = PlaceModeRadio.IsChecked != false;
            if (_isPaper)
            {
                ServerNamePanel.Visibility = place ? Visibility.Visible : Visibility.Collapsed;
                DownloadDirPanel.Visibility = place ? Visibility.Collapsed : Visibility.Visible;
            }
            else
            {
                ServerNamePanel.Visibility = Visibility.Visible;
                DownloadDirPanel.Visibility = Visibility.Collapsed;
            }
            UpdateInstallPathDisplay();
        }

        private void UpdateDefaultServerName()
        {
            if (!_serverNameAuto || ServerNameBox == null) return;

            string core = _isPaper ? "paper" : "spigot";
            string version = "";
            if (_isPaper)
            {
                var pv = GameVersionCombo.SelectedItem as PaperVersionInfo;
                if (pv != null) version = pv.Id;
            }
            else
            {
                version = GameVersionCombo.SelectedItem as string ?? "";
            }

            string name = ServerNameHelper.BuildDefaultName(core, version);
            name = ServerNameHelper.MakeUniqueServerName(_baseServerDir, name);
            SetServerName(name);
            UpdateInstallPathDisplay();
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
            UpdateInstallPathDisplay();
        }

        /// <summary>按启动器规范，服务端目录固定为 程序目录\Server\服务器名。</summary>
        private string GetTargetServerDir()
        {
            if (ServerNameBox == null) return "";
            string serverName = (ServerNameBox.Text ?? "").Trim();
            if (string.IsNullOrEmpty(serverName)) return "";

            foreach (char c in Path.GetInvalidFileNameChars())
                if (serverName.IndexOf(c) >= 0) return "";

            try
            {
                return Path.GetFullPath(Path.Combine(_baseServerDir, serverName));
            }
            catch
            {
                return "";
            }
        }

        private void UpdateInstallPathDisplay()
        {
            string target = GetTargetServerDir();
            if (InstallPathText != null)
            {
                InstallPathText.Text = string.IsNullOrEmpty(target) ? "" :
                    F(Loc("服务端目录：{0}", "Server folder: {0}", "伺服器目錄：{0}"), target);
            }
            if (!_isPaper) UpdateSpigotGuide();
            UpdateTargetConflictWarning();
        }

        /// <summary>
        /// 把当前目标目录的冲突直接显示在路径下方。Paper 开始下载前还会再次校验并阻断，
        /// Spigot 只提供 BuildTools 指引，因此用同样的警告避免引导用户手动混装。
        /// </summary>
        private void UpdateTargetConflictWarning()
        {
            if (TargetConflictText == null || ServerNameBox == null) return;

            string warning = "";
            bool checksTarget = !_isPaper || PlaceModeRadio.IsChecked != false;
            string target = GetTargetServerDir();
            if (checksTarget && !string.IsNullOrEmpty(target))
            {
                try
                {
                    warning = GetPluginTargetConflictMessage(target);
                }
                catch
                {
                    warning = "";
                }
            }

            TargetConflictText.Text = warning;
            TargetConflictText.Visibility = string.IsNullOrEmpty(warning)
                ? Visibility.Collapsed : Visibility.Visible;
        }

        /// <summary>返回目标目录作为插件服根目录时的冲突说明；无冲突返回空字符串。</summary>
        private string GetPluginTargetConflictMessage(string fullPath)
        {
            if (string.IsNullOrEmpty(fullPath)) return "";

            var detection = ServerKindDetector.Detect(fullPath);
            if (detection.Kind == ServerKind.Mod)
            {
                string detail = string.IsNullOrEmpty(detection.Detail) ? "Mod" : detection.Detail;
                return F(Loc(
                    "该目录已经是 Mod 服（{0}）。插件服与 Mod 服不能共用同一个实例，请更改服务器名后重试。",
                    "This folder is already a modded server ({0}). Plugin servers and modded servers cannot share an instance. Choose a different server name and try again.",
                    "此目錄已經是 Mod 伺服器（{0}）。外掛伺服器與 Mod 伺服器不能共用同一個實例，請變更伺服器名稱後重試。"),
                    detail);
            }
            if (detection.Kind == ServerKind.Mixed)
            {
                return Loc(
                    "该目录同时包含插件服和 Mod 服特征，无法作为插件服使用。请更改服务器名后重试。",
                    "This folder contains both plugin-server and modded-server markers, so it cannot be used as a plugin server. Choose a different server name and try again.",
                    "此目錄同時包含外掛伺服器與 Mod 伺服器特徵，無法作為外掛伺服器使用。請變更伺服器名稱後重試。");
            }
            return "";
        }

        private void ModeRadio_Changed(object sender, RoutedEventArgs e)
        {
            if (!_uiReady) return;
            ResetDownloadDisplay();
            UpdateCoreTypeVisibility();
            UpdateControlStates();
            UpdateTargetConflictWarning();
            if (PlaceModeRadio.IsChecked != false)
            {
                SetStatus(Loc(
                    "放置模式：会按服务器名创建服务端目录，并把名称写入 server.properties。",
                    "Place mode: creates the server folder from the name and writes it to server.properties.",
                    "放置模式：會依伺服器名稱建立伺服器目錄，並將名稱寫入 server.properties。"),
                    StatusKind.Normal);
            }
            else
            {
                SetStatus(Loc(
                    "仅下载模式：不会创建服务端目录，也不会写入 server.properties。",
                    "Download-only mode: no server folder is created and server.properties is not written.",
                    "僅下載模式：不會建立伺服器目錄，也不會寫入 server.properties。"),
                    StatusKind.Normal);
            }
        }

        private void UpdateSpigotGuide()
        {
            string version = GameVersionCombo.SelectedItem as string;
            SpigotCommandBox.Text = "java -jar BuildTools.jar --rev " +
                (string.IsNullOrEmpty(version) ? "<version>" : version);
            string target = GetTargetServerDir();
            SpigotTargetText.Text = string.IsNullOrEmpty(target) ? "" :
                F(Loc("目标服务端根目录：\n{0}", "Target server root:\n{0}", "目標伺服器根目錄：\n{0}"), target);
        }

        private void UpdateControlStates()
        {
            if (!_uiReady) return;
            bool paper = _isPaper;
            bool loading = _isLoadingVersions || _isLoadingBuilds;
            bool hasVersion = GameVersionCombo.Items.Count > 0 && GameVersionCombo.SelectedItem != null;
            bool hasBuild = GetSelectedBuild() != null;

            CoreTypeCombo.IsEnabled = !_isDownloading && !_isLoadingVersions;
            GameVersionCombo.IsEnabled = !_isDownloading && !_isLoadingVersions &&
                GameVersionCombo.Items.Count > 0;
            BuildCombo.IsEnabled = paper && !_isDownloading && !loading && BuildCombo.Items.Count > 0;
            RefreshButton.IsEnabled = !_isDownloading && !loading;
            CloseButton.IsEnabled = !_isDownloading;
            PlaceModeRadio.IsEnabled = !_isDownloading && paper;
            DownloadOnlyRadio.IsEnabled = !_isDownloading && paper;
            ServerNameBox.IsEnabled = !_isDownloading;
            DownloadDirBox.IsEnabled = !_isDownloading;
            BrowseDownloadButton.IsEnabled = !_isDownloading;
            CopyLinkButton.IsEnabled = !_isDownloading;
            OpenBuildToolsButton.IsEnabled = !_isDownloading;
            CopyCommandButton.IsEnabled = !_isDownloading;
            DownloadButton.IsEnabled = paper && !_isDownloading && !loading && hasVersion && hasBuild;
            CancelButton.Visibility = _isDownloading ? Visibility.Visible : Visibility.Collapsed;
            CancelButton.IsEnabled = _isDownloading && _canCancel;
        }

        private void RefreshButton_Click(object sender, RoutedEventArgs e)
        {
            if (_isDownloading || _isLoadingVersions || _isLoadingBuilds) return;
            _ = LoadVersionsAsync();
        }

        // ===================== 路径选择 =====================

        private void BrowseDownloadDir_Click(object sender, RoutedEventArgs e)
        {
            string selected = BrowseFolder(Loc("选择仅下载保存目录", "Select download-only directory",
                "選擇僅下載儲存目錄"), DownloadDirBox.Text);
            if (selected == null) return;
            DownloadDirBox.Text = selected;
        }

        private static string BrowseFolder(string description, string current)
        {
            try
            {
                using (var dlg = new System.Windows.Forms.FolderBrowserDialog())
                {
                    dlg.Description = description;
                    dlg.ShowNewFolderButton = true;
                    if (!string.IsNullOrEmpty(current) && Directory.Exists(current))
                        dlg.SelectedPath = current;
                    return dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK
                        ? dlg.SelectedPath : null;
                }
            }
            catch (Exception ex)
            {
                App.AppLog.RecordCaught(ex, "ServerCoreInstallView.BrowseFolder");
                return null;
            }
        }

        // ===================== 下载 / 校验 / 放置 =====================

        private async void DownloadButton_Click(object sender, RoutedEventArgs e)
        {
            if (_isDownloading || !_isPaper) return;
            var pv = GameVersionCombo.SelectedItem as PaperVersionInfo;
            PaperBuildInfo build = GetSelectedBuild();
            if (pv == null || build == null)
            {
                SetStatus(Loc("请先选择 Paper 版本和构建。", "Select a Paper version and build first.",
                    "請先選擇 Paper 版本與建置。"), StatusKind.Error);
                return;
            }

            bool place = PlaceModeRadio.IsChecked != false;
            string serverName = "";
            string targetDir = "";
            string finalPath = "";
            try
            {
                if (place)
                {
                    serverName = (ServerNameBox.Text ?? "").Trim();
                    if (serverName.Length == 0)
                    {
                        string message = L("ServerInstall.NameRequired");
                        SetStatus(message, StatusKind.Error);
                        EmbeddedDialogHost.ShowMessage(L("ServerCore.Title"), message);
                        return;
                    }
                    foreach (char c in Path.GetInvalidFileNameChars())
                    {
                        if (serverName.IndexOf(c) >= 0)
                        {
                            string message = F(L("ServerInstall.NameInvalid"), c);
                            SetStatus(message, StatusKind.Error);
                            EmbeddedDialogHost.ShowMessage(L("ServerCore.Title"), message);
                            return;
                        }
                    }
                    targetDir = GetTargetServerDir();
                    if (string.IsNullOrEmpty(targetDir))
                    {
                        string message = Loc("服务器名无效，请检查名称后重试。",
                            "The server name is invalid. Check it and try again.",
                            "伺服器名稱無效，請檢查名稱後重試。");
                        SetStatus(message, StatusKind.Error);
                        EmbeddedDialogHost.ShowMessage(L("ServerCore.Title"), message);
                        return;
                    }
                }
                else
                {
                    targetDir = (DownloadDirBox.Text ?? "").Trim();
                    if (string.IsNullOrEmpty(targetDir))
                    {
                        SetStatus(Loc("请填写目标目录。", "Please enter a target directory.",
                            "請填寫目標目錄。"), StatusKind.Error);
                        return;
                    }
                    targetDir = Path.GetFullPath(targetDir);
                }

                if (place)
                {
                    string conflict = GetPluginTargetConflictMessage(targetDir);
                    if (!string.IsNullOrEmpty(conflict))
                    {
                        SetStatus(conflict, StatusKind.Error);
                        UpdateTargetConflictWarning();
                        EmbeddedDialogHost.ShowMessage(L("ServerCore.Title"), conflict);
                        return;
                    }
                }
                Directory.CreateDirectory(targetDir);
                finalPath = place ? Path.Combine(targetDir, "server.jar")
                    : Path.Combine(targetDir, SafeFileName(build.DownloadName));
            }
            catch (Exception ex)
            {
                SetStatus(F(Loc("目标目录无效：{0}", "Invalid target directory: {0}",
                    "目標目錄無效：{0}"), ex.Message), StatusKind.Error);
                return;
            }

            if (File.Exists(finalPath))
            {
                string confirmText = place
                    ? F(Loc("服务端根目录已存在 server.jar：\n{0}\n\n是否覆盖？",
                        "server.jar already exists in the server root:\n{0}\n\nOverwrite it?",
                        "伺服器根目錄已存在 server.jar：\n{0}\n\n是否覆寫？"), finalPath)
                    : F(Loc("目标位置已存在同名文件：\n{0}\n\n是否覆盖？",
                        "A file with the same name already exists:\n{0}\n\nOverwrite it?",
                        "目標位置已存在同名檔案：\n{0}\n\n是否覆寫？"), finalPath);
                if (!EmbeddedDialogHost.Confirm(L("ServerCore.Title"), confirmText)) return;
            }

            string tempDir = Path.Combine(Path.GetTempPath(), "JerryCraftLauncher",
                "ServerCoreDownload", Guid.NewGuid().ToString("N"));
            string tempFile = Path.Combine(tempDir, SafeFileName(build.DownloadName));
            _isDownloading = true;
            NotifyDownloadStateChanged();
            _acceptProgress = true;
            _canCancel = true;
            _downloadStartUtc = DateTime.UtcNow;
            _downloadCts = new CancellationTokenSource();
            CancellationToken token = _downloadCts.Token;
            DownloadProgressBar.IsIndeterminate = false;
            DownloadProgressBar.Value = 0;
            ProgressPercentText.Text = "0%";
            ProgressSizeText.Text = "0 B / " + (build.Size > 0 ? FormatBytes(build.Size) : "?");
            ProgressEtaText.Text = "--:--";
            VerifyText.Text = "—";
            VerifyText.Foreground = Hex("#6B7280");
            SetStatus(F(Loc("正在下载 {0}...", "Downloading {0}...", "正在下載 {0}..."),
                build.DownloadName), StatusKind.Normal);
            UpdateControlStates();

            try
            {
                Directory.CreateDirectory(tempDir);
                var progress = new Progress<ServerCoreDownloadProgress>(OnDownloadProgress);
                await Task.Run(() => ServerCoreInstallService.DownloadFile(
                    build.DownloadUrl, tempFile, build.Size, progress, token), token);

                _acceptProgress = false;
                _canCancel = false;
                UpdateControlStates();
                SetStatus(Loc("下载完成，正在校验文件...", "Download complete; verifying...",
                    "下載完成，正在校驗檔案..."), StatusKind.Normal);
                VerifyText.Text = Loc("正在校验...", "Verifying...", "正在校驗...");
                VerifyText.Foreground = Hex("#6B7280");

                bool hasChecksum = false;
                bool verifyOk = false;
                string algorithm = "";
                string expected = "";
                string actual = "";
                if (!string.IsNullOrEmpty(build.Sha256))
                {
                    algorithm = "SHA256";
                    expected = build.Sha256;
                    actual = await Task.Run(() => ServerCoreInstallService.ComputeSha256(tempFile));
                    hasChecksum = true;
                    verifyOk = string.Equals(expected, actual, StringComparison.OrdinalIgnoreCase);
                }
                else if (!string.IsNullOrEmpty(build.Sha1))
                {
                    algorithm = "SHA1";
                    expected = build.Sha1;
                    actual = await Task.Run(() => ServerCoreInstallService.ComputeSha1(tempFile));
                    hasChecksum = true;
                    verifyOk = string.Equals(expected, actual, StringComparison.OrdinalIgnoreCase);
                }

                string verifySummary;
                if (!hasChecksum)
                {
                    verifySummary = Loc("来源未提供校验值，已跳过校验",
                        "No checksum provided by source; verification skipped",
                        "來源未提供校驗值，已略過校驗");
                    VerifyText.Text = verifySummary;
                    VerifyText.Foreground = Hex("#B45309");
                }
                else if (!verifyOk)
                {
                    VerifyText.Text = F(Loc("{0} 校验失败", "{0} verification failed",
                        "{0} 校驗失敗"), algorithm);
                    VerifyText.Foreground = Hex("#B91C1C");
                    string failMessage = F(Loc(
                        "文件校验失败：\n期望 {0}：{1}\n实际 {0}：{2}\n\n文件未放置，请重新下载。",
                        "File verification failed:\nExpected {0}: {1}\nActual {0}: {2}\n\nThe file was not placed. Please download again.",
                        "檔案校驗失敗：\n預期 {0}：{1}\n實際 {0}：{2}\n\n檔案未放置，請重新下載。"),
                        algorithm, expected, actual);
                    SetStatus(Loc("校验失败，文件未放置。请重新下载。",
                        "Verification failed; the file was not placed. Please download again.",
                        "校驗失敗，檔案未放置。請重新下載。"), StatusKind.Error);
                    EmbeddedDialogHost.ShowMessage(L("ServerCore.Title"), failMessage);
                    return;
                }
                else
                {
                    verifySummary = F(Loc("{0} 校验通过", "{0} verification passed",
                        "{0} 校驗通過"), algorithm);
                    VerifyText.Text = verifySummary;
                    VerifyText.Foreground = Hex("#047857");
                }

                if (place)
                {
                    SetStatus(Loc("正在放置到服务端根目录...", "Placing the core into the server root...",
                        "正在放置到伺服器根目錄..."), StatusKind.Normal);
                    string propertiesPath = Path.Combine(targetDir, "server.properties");
                    string configuredName = serverName;
                    try
                    {
                        await Task.Run(() =>
                        {
                            // 先确保配置文件里有默认名称，再把核心放到目录中。
                            ServerProperties.EnsureServerName(propertiesPath, serverName);
                            File.Copy(tempFile, finalPath, true);
                        });
                        configuredName = ServerProperties.ReadProperty(propertiesPath, "server-name");
                        if (string.IsNullOrEmpty(configuredName)) configuredName = serverName;
                    }
                    catch (Exception placeEx)
                    {
                        App.AppLog.RecordCaught(placeEx, "ServerCoreInstallView.PlaceCore");
                        string failure = F(Loc(
                            "核心放置失败：{0}\n\n请检查目标目录权限后重试。",
                            "Failed to place the server core: {0}\n\nCheck the target folder permissions and try again.",
                            "伺服器核心放置失敗：{0}\n\n請檢查目標目錄權限後重試。"), placeEx.Message);
                        SetStatus(failure, StatusKind.Error);
                        VerifyText.Text = Loc("放置失败", "Placement failed", "放置失敗");
                        VerifyText.Foreground = Hex("#B91C1C");
                        EmbeddedDialogHost.ShowMessage(L("ServerCore.Title"), failure);
                        return;
                    }
                    string success = F(Loc(
                        "核心已就绪，可启动服务端。\n\n已放置：{0}\n官方文件：{1}\n校验：{2}\n服务器名称：{3}",
                        "Server core is ready. You can start the server.\n\nPlaced: {0}\nOfficial file: {1}\nVerification: {2}\nServer name: {3}",
                        "伺服器核心已就緒，可啟動伺服器。\n\n已放置：{0}\n官方檔案：{1}\n校驗：{2}\n伺服器名稱：{3}"),
                        finalPath, build.DownloadName, verifySummary, configuredName);
                    SetStatus(Loc("核心已就绪，可启动服务端。", "Server core is ready. You can start the server.",
                        "伺服器核心已就緒，可啟動伺服器。"), StatusKind.Success);
                    App.AppLog.recordLog(App.AppLog.LogLevel.Info,
                        "[ServerCore] Paper 核心已放置: " + finalPath);
                    if (CorePlaced != null) CorePlaced(this, EventArgs.Empty);
                    EmbeddedDialogHost.ShowMessage(L("ServerCore.Title"), success);
                }
                else
                {
                    SetStatus(Loc("正在保存下载文件...", "Saving downloaded file...",
                        "正在儲存下載檔案..."), StatusKind.Normal);
                    await Task.Run(() => File.Copy(tempFile, finalPath, true));
                    string success = F(Loc(
                        "下载完成（仅下载，未放置）。\n\n保存位置：{0}\n官方文件：{1}\n校验：{2}",
                        "Download complete (download only; not placed).\n\nSaved to: {0}\nOfficial file: {1}\nVerification: {2}",
                        "下載完成（僅下載，未放置）。\n\n儲存位置：{0}\n官方檔案：{1}\n校驗：{2}"),
                        finalPath, build.DownloadName, verifySummary);
                    SetStatus(Loc("下载完成（仅下载，未放置）。", "Download complete (download only; not placed).",
                        "下載完成（僅下載，未放置）。"), StatusKind.Success);
                    App.AppLog.recordLog(App.AppLog.LogLevel.Info,
                        "[ServerCore] Paper 核心已下载: " + finalPath);
                    EmbeddedDialogHost.ShowMessage(L("ServerCore.Title"), success);
                }
            }
            catch (OperationCanceledException)
            {
                SetStatus(Loc("已取消下载。", "Download canceled.", "已取消下載。"), StatusKind.Normal);
                VerifyText.Text = Loc("已取消", "Canceled", "已取消");
                VerifyText.Foreground = Hex("#6B7280");
            }
            catch (Exception ex)
            {
                if (token.IsCancellationRequested)
                {
                    SetStatus(Loc("已取消下载。", "Download canceled.", "已取消下載。"), StatusKind.Normal);
                    VerifyText.Text = Loc("已取消", "Canceled", "已取消");
                    VerifyText.Foreground = Hex("#6B7280");
                }
                else
                {
                    App.AppLog.RecordCaught(ex, "ServerCoreInstallView.DownloadButton_Click");
                    SetStatus(F(Loc("下载失败：{0}", "Download failed: {0}", "下載失敗：{0}"), ex.Message),
                        StatusKind.Error);
                    VerifyText.Text = Loc("未完成", "Not completed", "未完成");
                    VerifyText.Foreground = Hex("#B91C1C");
                    EmbeddedDialogHost.ShowMessage(L("ServerCore.Title"), F(Loc(
                        "下载失败：\n{0}\n\n请检查网络连接后重新下载。",
                        "Download failed:\n{0}\n\nCheck your network connection and download again.",
                        "下載失敗：\n{0}\n\n請檢查網路連線後重新下載。"), ex.Message));
                }
            }
            finally
            {
                _acceptProgress = false;
                _canCancel = false;
                try
                {
                    if (!string.IsNullOrEmpty(tempDir) && Directory.Exists(tempDir))
                        Directory.Delete(tempDir, true);
                }
                catch { }
                if (_downloadCts != null)
                {
                    try { _downloadCts.Dispose(); }
                    catch { }
                    _downloadCts = null;
                }
                _isDownloading = false;
                NotifyDownloadStateChanged();
                UpdateControlStates();
            }
        }

        private void NotifyDownloadStateChanged()
        {
            var handler = DownloadStateChanged;
            if (handler != null) handler(this, EventArgs.Empty);
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            if (!_isDownloading || _downloadCts == null || !_canCancel) return;
            _canCancel = false;
            try { _downloadCts.Cancel(); }
            catch { }
            SetStatus(Loc("正在取消下载...", "Canceling download...", "正在取消下載..."), StatusKind.Normal);
            UpdateControlStates();
        }

        private void OnDownloadProgress(ServerCoreDownloadProgress progress)
        {
            if (!_acceptProgress || progress == null) return;
            long total = progress.TotalBytes;
            double percent = total > 0 ? Math.Min(100.0, progress.BytesReceived * 100.0 / total) : 0;
            DownloadProgressBar.IsIndeterminate = total <= 0;
            DownloadProgressBar.Value = percent;
            ProgressPercentText.Text = total > 0 ? Math.Round(percent) + "%" : "…";
            ProgressSizeText.Text = FormatBytes(progress.BytesReceived) + " / " +
                (total > 0 ? FormatBytes(total) : "?");
            double elapsed = (DateTime.UtcNow - _downloadStartUtc).TotalSeconds;
            if (total > 0 && progress.BytesReceived > 0 && elapsed > 0.25)
            {
                double speed = progress.BytesReceived / elapsed;
                if (speed > 1)
                {
                    TimeSpan remaining = TimeSpan.FromSeconds(
                        Math.Max(0, (total - progress.BytesReceived) / speed));
                    ProgressEtaText.Text = remaining.TotalHours >= 1
                        ? remaining.ToString(@"hh\:mm\:ss")
                        : remaining.ToString(@"mm\:ss");
                }
            }
        }

        private void ResetDownloadDisplay()
        {
            _acceptProgress = false;
            _canCancel = false;
            DownloadProgressBar.IsIndeterminate = false;
            DownloadProgressBar.Value = 0;
            ProgressPercentText.Text = "0%";
            ProgressSizeText.Text = "0 B / 0 B";
            ProgressEtaText.Text = "--:--";
            VerifyText.Text = "—";
            VerifyText.Foreground = Hex("#6B7280");
            CancelButton.Visibility = Visibility.Collapsed;
        }

        private void SetStatus(string text, StatusKind kind)
        {
            if (StatusText == null) return;
            StatusText.Text = text ?? "";
            if (kind == StatusKind.Success)
            {
                StatusText.Foreground = Hex("#047857");
                StatusBorder.Background = Hex("#ECFDF5");
            }
            else if (kind == StatusKind.Error)
            {
                StatusText.Foreground = Hex("#B91C1C");
                StatusBorder.Background = Hex("#FEF2F2");
            }
            else
            {
                StatusText.Foreground = Hex("#374151");
                StatusBorder.Background = Hex("#EEF2FF");
            }
        }

        private static string SafeFileName(string name)
        {
            string result = Path.GetFileName(name ?? "");
            foreach (char c in Path.GetInvalidFileNameChars()) result = result.Replace(c, '_');
            return string.IsNullOrEmpty(result) ? "server-core.jar" : result;
        }

        private static string FormatBytes(long bytes)
        {
            if (bytes < 1024) return bytes.ToString() + " B";
            double kb = bytes / 1024.0;
            if (kb < 1024) return kb.ToString("0.#") + " KB";
            double mb = kb / 1024.0;
            if (mb < 1024) return mb.ToString("0.##") + " MB";
            return (mb / 1024.0).ToString("0.##") + " GB";
        }

        // ===================== Spigot BuildTools 指引 =====================

        private void CopyBuildToolsLink_Click(object sender, RoutedEventArgs e)
        {
            CopySpigotText(BuildToolsDownloadUrl, Loc("已复制 BuildTools 下载链接。",
                "BuildTools download link copied.", "已複製 BuildTools 下載連結。"),
                Loc("复制失败，请手动选择链接文本。", "Copy failed; select the link manually.",
                    "複製失敗，請手動選取連結文字。"));
        }

        private void CopyBuildToolsCommand_Click(object sender, RoutedEventArgs e)
        {
            CopySpigotText(SpigotCommandBox.Text, Loc("已复制 BuildTools 构建命令。",
                "BuildTools command copied.", "已複製 BuildTools 建置命令。"),
                Loc("复制失败，请手动选择命令文本。", "Copy failed; select the command manually.",
                    "複製失敗，請手動選取命令文字。"));
        }

        private void CopySpigotText(string text, string success, string failure)
        {
            try
            {
                Clipboard.SetText(text ?? "");
                SpigotStatusText.Text = success;
                SpigotStatusText.Foreground = Hex("#047857");
            }
            catch (Exception ex)
            {
                App.AppLog.RecordCaught(ex, "ServerCoreInstallView.CopySpigotText");
                SpigotStatusText.Text = failure;
                SpigotStatusText.Foreground = Hex("#B91C1C");
            }
        }

        private void OpenBuildTools_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Process.Start(new ProcessStartInfo(BuildToolsDownloadUrl) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                App.AppLog.RecordCaught(ex, "ServerCoreInstallView.OpenBuildTools_Click");
                SpigotStatusText.Text = F(Loc("打开下载页失败：{0}", "Failed to open download page: {0}",
                    "開啟下載頁失敗：{0}"), ex.Message);
                SpigotStatusText.Foreground = Hex("#B91C1C");
            }
        }
    }
}
