using Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages;
using JerryCraft.Bedrock.Gdk;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    public partial class DownloadView : UserControl
    {
        private List<ManifestVersion> _allVersions = new List<ManifestVersion>();
        private string _currentCategory = "Release";
        private readonly ObservableCollection<BedrockVersionListItem> _bedrockVersions =
            new ObservableCollection<BedrockVersionListItem>();
        private bool _bedrockVersionsLoaded;
        private bool _bedrockRefreshing;
        private bool _bedrockInstalling;
        private CancellationTokenSource _bedrockInstallCts;

        public DownloadView()
        {
            InitializeComponent();
            Loaded += DownloadView_Loaded;
            if (BedrockVersionList != null)
                BedrockVersionList.ItemsSource = _bedrockVersions;
        }

        private bool _refreshingManifest;

        private async void DownloadView_Loaded(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            if (_allVersions.Count == 0)
                await RefreshManifestAsync();
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Forms/DownloadView.xaml.cs:24 DownloadView_Loaded");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Forms/DownloadView.xaml.cs:24 DownloadView_Loaded");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Forms/DownloadView.xaml.cs:24 DownloadView_Loaded");
        }
    }
}

        private void SubNav_Checked(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            var rb = sender as RadioButton;
            if (rb == null) return;
            if (MinecraftPanel == null || PlaceholderPanel == null) return;

            string tag = rb.Tag as string;

            MinecraftPanel.Visibility = Visibility.Collapsed;
            ModPanel.Visibility = Visibility.Collapsed;
            if (BedrockDownloadPanel != null)
                BedrockDownloadPanel.Visibility = Visibility.Collapsed;
            PlaceholderPanel.Visibility = Visibility.Collapsed;
            if (ClientInstallPanel != null)
                ClientInstallPanel.Visibility = Visibility.Collapsed;

            switch (tag)
            {
                case "Minecraft":
                    MinecraftPanel.Visibility = Visibility.Visible;
                    break;
                case "Bedrock":
                    BedrockDownloadPanel.Visibility = Visibility.Visible;
                    _ = LoadBedrockVersionsAsync(false);
                    break;
                case "Mod":
                    ModPanel.Visibility = Visibility.Visible;
                    break;
                default:
                    PlaceholderPanel.Visibility = Visibility.Visible;
                    PlaceholderText.Text = rb.Content as string;
                    break;
            }

            if (MinecraftPanel.Visibility == Visibility.Visible)
                UiTransition.Play(MinecraftPanel);
            else if (ModPanel.Visibility == Visibility.Visible)
                UiTransition.Play(ModPanel);
            else if (BedrockDownloadPanel.Visibility == Visibility.Visible)
                UiTransition.Play(BedrockDownloadPanel);
            else if (PlaceholderPanel.Visibility == Visibility.Visible)
                UiTransition.Play(PlaceholderPanel);
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Forms/DownloadView.xaml.cs:30 SubNav_Checked");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Forms/DownloadView.xaml.cs:30 SubNav_Checked");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Forms/DownloadView.xaml.cs:30 SubNav_Checked");
        }
    }
}

        private async void RefreshManifest_Click(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            await RefreshManifestAsync();
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Forms/DownloadView.xaml.cs:66 RefreshManifest_Click");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Forms/DownloadView.xaml.cs:66 RefreshManifest_Click");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Forms/DownloadView.xaml.cs:66 RefreshManifest_Click");
        }
    }
}

        /// <summary>
        /// 获取版本清单放到后台线程，避免请求/解析时卡住 UI。
        /// </summary>
        private async Task RefreshManifestAsync()
        {
            if (_refreshingManifest) return;
            _refreshingManifest = true;

            LoadingText.Text = LanguageManager.Get("Download.Loading");
            ManifestVersionList.ItemsSource = null;

            try
            {
                var list = await Task.Run(() => VersionManifestScanner.Fetch());
                _allVersions = list ?? new List<ManifestVersion>();

                if (string.IsNullOrEmpty(_currentCategory))
                    _currentCategory = "Release";

                LoadingText.Text = string.Format(
                    LanguageManager.Get("Download.Count"),
                    _allVersions.Count);
                ApplyCategoryFilter();
            }
            catch (Exception ex)
            {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(ex, "Java/Forms/DownloadView.xaml.cs:95");

                LoadingText.Text = LanguageManager.Get("Download.Failure");
                LanguageManager.ShowError("Download.FetchFailed", ex.Message);
            }
            finally
            {
                _refreshingManifest = false;
            }
        }

        private void Category_Checked(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            var rb = sender as RadioButton;
            if (rb == null) return;

            string tag = rb.Tag as string;

            if (string.IsNullOrEmpty(tag))
            {
                string content = rb.Content as string;
                switch (content)
                {
                    case "正式版": tag = "Release"; break;
                    case "快照版": tag = "Snapshot"; break;
                    case "远古版": tag = "Old"; break;
                    case "愚人节版": tag = "AprilFools"; break;
                    default: tag = "Release"; break;
                }
            }

            _currentCategory = tag;

            if (ManifestVersionList != null)
                ApplyCategoryFilter();
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Forms/DownloadView.xaml.cs:108 Category_Checked");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Forms/DownloadView.xaml.cs:108 Category_Checked");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Forms/DownloadView.xaml.cs:108 Category_Checked");
        }
    }
}

        private void ApplyCategoryFilter()
        {
            if (_allVersions == null) return;

            List<ManifestVersion> filtered;

            switch (_currentCategory)
            {
                case "Release":
                    filtered = _allVersions
                        .Where(v => v.Category == VersionCategory.Release)
                        .ToList();
                    break;
                case "Snapshot":
                    filtered = _allVersions
                        .Where(v => v.Category == VersionCategory.Snapshot)
                        .ToList();
                    break;
                case "Old":
                    filtered = _allVersions
                        .Where(v => v.Category == VersionCategory.OldBeta ||
                                    v.Category == VersionCategory.OldAlpha)
                        .ToList();
                    break;
                case "AprilFools":
                    filtered = _allVersions
                        .Where(v => v.Category == VersionCategory.AprilFools)
                        .ToList();
                    break;
                default:
                    filtered = _allVersions;
                    break;
            }

            filtered = filtered
                .OrderByDescending(v => ParseTime(v.ReleaseTime))
                .ToList();

            ManifestVersionList.ItemsSource = filtered;
        }

        private static DateTime ParseTime(string s)
        {
            try { return DateTime.Parse(s); }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Forms/DownloadView.xaml.cs:176");
 return DateTime.MinValue; }
        }

        // ★ 点击版本条目 -> 显示安装页
        private void ManifestVersionList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            var item = ManifestVersionList.SelectedItem as ManifestVersion;
            if (item == null) return;

            ManifestVersionList.SelectedItem = null;

            ShowInstallView(item.Id);
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Forms/DownloadView.xaml.cs:184 ManifestVersionList_SelectionChanged");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Forms/DownloadView.xaml.cs:184 ManifestVersionList_SelectionChanged");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Forms/DownloadView.xaml.cs:184 ManifestVersionList_SelectionChanged");
        }
    }
}

        private void ShowInstallView(string gameVersion)
        {
            if (ClientInstallViewControl == null) return;

            MinecraftPanel.Visibility = Visibility.Collapsed;
            ModPanel.Visibility = Visibility.Collapsed;
            BedrockDownloadPanel.Visibility = Visibility.Collapsed;
            PlaceholderPanel.Visibility = Visibility.Collapsed;
            ClientInstallPanel.Visibility = Visibility.Visible;
            UiTransition.Play(ClientInstallPanel);

            ClientInstallViewControl.SetGameVersion(gameVersion);
        }

        private void BackToVersionList()
        {
            ClientInstallPanel.Visibility = Visibility.Collapsed;
            MinecraftPanel.Visibility = Visibility.Visible;

            SetSubNavEnabled(true);
        }

        private void SetSubNavEnabled(bool enabled)
        {
            if (SubNavMinecraft != null) SubNavMinecraft.IsEnabled = enabled;
            if (SubNavBedrock != null) SubNavBedrock.IsEnabled = enabled;
            if (SubNavMod != null) SubNavMod.IsEnabled = enabled;
        }

        // ===================== 基岩版（GDK）下载安装 =====================

        private async Task LoadBedrockVersionsAsync(bool refresh)
        {
            if (_bedrockRefreshing) return;
            if (_bedrockVersionsLoaded && !refresh) return;

            _bedrockRefreshing = true;
            BedrockRefreshButton.IsEnabled = false;
            BedrockLoadingText.Text = "正在获取版本列表...";
            try
            {
                var installer = BedrockService.CreateInstaller(null);
                IList<BedrockVersion> versions;
                using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30)))
                {
                    versions = await installer.GetVersionsAsync(refresh, timeout.Token);
                }

                _bedrockVersions.Clear();
                foreach (BedrockVersion version in versions)
                {
                    _bedrockVersions.Add(new BedrockVersionListItem
                    {
                        Id = version.Id,
                        DisplayName = version.DisplayName,
                        Channel = version.ReleaseType.ToString(),
                        Detail = version.BuildType + " · " +
                                 (version.ReleaseTime == DateTime.MinValue
                                     ? "日期未知"
                                     : version.ReleaseTime.ToString("yyyy-MM-dd")),
                        Version = version
                    });
                }
                _bedrockVersionsLoaded = true;
                BedrockLoadingText.Text = "共 " + _bedrockVersions.Count + " 个版本";
            }
            catch (OperationCanceledException)
            {
                BedrockLoadingText.Text = "请求超时";
                BedrockInstallLogBox.Visibility = Visibility.Visible;
                AppendBedrockDownloadLog("[错误] 获取基岩版版本列表超时（30 秒）。请检查网络后重试。");
            }
            catch (Exception ex)
            {
                App.AppLog.RecordCaught(ex, "DownloadView: 获取基岩版版本列表失败");
                BedrockLoadingText.Text = "加载失败";
                BedrockInstallLogBox.Visibility = Visibility.Visible;
                AppendBedrockDownloadLog("[错误] 获取基岩版版本列表失败: " + ex.Message);
            }
            finally
            {
                _bedrockRefreshing = false;
                BedrockRefreshButton.IsEnabled = true;
            }
        }

        private async void BedrockRefresh_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                await LoadBedrockVersionsAsync(true);
            }
            catch (Exception ex)
            {
                App.AppLog.RecordCaught(ex, "DownloadView: 刷新基岩版版本列表失败");
            }
        }

        private async void InstallBedrockVersion_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (_bedrockInstalling) return;
                var item = (sender as FrameworkElement)?.DataContext as BedrockVersionListItem;
                if (item == null || item.Version == null) return;

                string destination = Path.Combine(BedrockService.VersionsRoot, item.Id);
                if (Directory.Exists(destination))
                {
                    EmbeddedDialogHost.ShowMessage("已经安装",
                        "版本 " + item.DisplayName + " 已经安装过：\n" + destination +
                        "\n\n多个版本可以同时保留，无需覆盖安装。");
                    return;
                }

                if (!EmbeddedDialogHost.Confirm("安装基岩版",
                        "将安装基岩版 " + item.DisplayName + "（" + item.Id + "）。\n\n" +
                        "目标目录：" + destination +
                        "\n\n需要联网下载约 2 GB，并在本地解密解包。" +
                        "\n下载缓存会保留，失败后可以重试。是否继续？"))
                    return;

                _bedrockInstalling = true;
                _bedrockInstallCts = new CancellationTokenSource();
                BedrockInstallLogBox.Clear();
                BedrockInstallLogBox.Visibility = Visibility.Visible;
                BedrockInstallProgress.Value = 0;
                BedrockInstallProgress.Visibility = Visibility.Visible;
                BedrockCancelButton.Visibility = Visibility.Visible;
                BedrockInstallStatus.Text = "准备安装 " + item.DisplayName + "...";
                AppendBedrockDownloadLog("[Launcher] 开始安装 " + item.DisplayName + " → " + destination);

                var progress = new Progress<InstallProgress>(UpdateBedrockInstallProgress);
                var log = new BedrockLog(AppendBedrockDownloadLog);
                try
                {
                    await BedrockService.InstallAsync(item.Version, progress, log, _bedrockInstallCts.Token);
                    BedrockInstallProgress.Value = 100;
                    BedrockInstallStatus.Text = "安装完成：" + item.DisplayName;
                    AppendBedrockDownloadLog("[Launcher] 安装完成：" + destination);
                    EmbeddedDialogHost.ShowMessage("安装完成",
                        "基岩版 " + item.DisplayName + " 已安装。\n\n" +
                        "现在可以回到「启动」页，切换为基岩版并启动它。");
                }
                catch (OperationCanceledException)
                {
                    BedrockInstallStatus.Text = "安装已取消";
                    AppendBedrockDownloadLog("[Launcher] 安装已取消，已尝试清理未完成的实例目录，下载缓存保留。");
                }
                catch (Exception ex)
                {
                    App.AppLog.RecordCaught(ex, "DownloadView: 安装基岩版失败，版本=" + item.Id);
                    BedrockInstallStatus.Text = "安装失败";
                    AppendBedrockDownloadLog("[错误] 安装失败: " + ex.Message);
                    EmbeddedDialogHost.ShowMessage("安装失败",
                        ex.GetType().Name + ": " + ex.Message +
                        "\n\n已尝试清理未完成的实例目录，已下载的安装包会保留在缓存中。");
                }
                finally
                {
                    _bedrockInstalling = false;
                    if (_bedrockInstallCts != null)
                    {
                        _bedrockInstallCts.Dispose();
                        _bedrockInstallCts = null;
                    }
                    BedrockInstallProgress.Visibility = Visibility.Collapsed;
                    BedrockCancelButton.Visibility = Visibility.Collapsed;
                }
            }
            catch (Exception ex)
            {
                App.AppLog.RecordCaught(ex, "DownloadView: 基岩版安装入口异常");
                EmbeddedDialogHost.ShowMessage("安装失败", ex.GetType().Name + ": " + ex.Message);
            }
        }

        private void BedrockCancel_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (_bedrockInstallCts != null)
                {
                    _bedrockInstallCts.Cancel();
                    BedrockInstallStatus.Text = "正在取消安装...";
                }
            }
            catch (Exception ex)
            {
                App.AppLog.RecordCaught(ex, "DownloadView: 取消基岩版安装失败");
            }
        }

        private void UpdateBedrockInstallProgress(InstallProgress progress)
        {
            if (progress == null) return;
            BedrockInstallProgress.Value = progress.Fraction * 100d;

            string state;
            switch (progress.State)
            {
                case InstallState.Preparing: state = "准备"; break;
                case InstallState.Downloading: state = "下载"; break;
                case InstallState.Verifying: state = "校验"; break;
                case InstallState.Extracting: state = "解包"; break;
                case InstallState.Completed: state = "完成"; break;
                default: state = progress.State.ToString(); break;
            }

            string text = state + " " + (progress.Fraction * 100d).ToString("0") + "%";
            if (progress.State == InstallState.Downloading && progress.BytesPerSecond > 0)
            {
                text += " · " + FormatSpeed(progress.BytesPerSecond);
                if (progress.Remaining.HasValue)
                    text += " · 剩余 " + progress.Remaining.Value.ToString(@"mm\:ss");
            }
            BedrockInstallStatus.Text = text;
        }

        private static string FormatSpeed(double bytesPerSecond)
        {
            if (bytesPerSecond >= 1024d * 1024d)
                return (bytesPerSecond / 1024d / 1024d).ToString("0.0") + " MB/s";
            if (bytesPerSecond >= 1024d)
                return (bytesPerSecond / 1024d).ToString("0") + " KB/s";
            return bytesPerSecond.ToString("0") + " B/s";
        }

        private void AppendBedrockDownloadLog(string line)
        {
            if (string.IsNullOrEmpty(line)) return;
            Action append = () =>
            {
                if (BedrockInstallLogBox.Visibility != Visibility.Visible)
                    BedrockInstallLogBox.Visibility = Visibility.Visible;
                BedrockInstallLogBox.AppendText(line + Environment.NewLine);
                BedrockInstallLogBox.ScrollToEnd();
            };

            if (Dispatcher.CheckAccess())
            {
                append();
            }
            else
            {
                try
                {
                    Dispatcher.BeginInvoke(append);
                }
                catch (TaskCanceledException)
                {
                    // 窗口关闭时忽略迟到的安装日志。
                }
            }
        }

        // ===================== ClientInstallView 事件 =====================
        private void ClientInstallView_BackRequested(object sender, EventArgs e)
        {
            BackToVersionList();
        }

        private void ClientInstallView_InstallStarted(object sender, EventArgs e)
        {
            // 不再禁用子导航：安装进「任务」页后，用户可以自由切页/继续装别的版本
        }

        private void ClientInstallView_InstallCompleted(object sender, EventArgs e)
        {
            // 不自动切回版本列表：安装页保留，方便连续安装多个版本
            SetSubNavEnabled(true);
        }
    }
}
