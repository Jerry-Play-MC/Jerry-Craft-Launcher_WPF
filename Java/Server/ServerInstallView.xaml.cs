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
        private static readonly string[] LoaderTypes =
        {
            "Vanilla", "Forge", "NeoForge", "Fabric", "Quilt"
        };

        /// <summary>点「返回」时通知宿主收起本页。</summary>
        public event EventHandler BackRequested;

        /// <summary>安装任务结束时触发（无论成功失败）。</summary>
        public event EventHandler InstallFinished;

        /// <summary>最近一次安装是否成功。</summary>
        public bool LastInstallSucceeded { get; private set; }

        private bool _busy;
        private bool _fetchingLoaderVersions;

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

            LoaderBox.ItemsSource = LoaderTypes;
            LoaderBox.SelectedIndex = 1;

            LoaderBox.SelectionChanged += LoaderBox_SelectionChanged;
            GameVersionBox.SelectionChanged += GameVersionBox_SelectionChanged;

            Loaded += (s, e) => RefreshVersions();
        }

        // ===================== 加载器版本下拉 =====================

        private void LoaderBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (LoaderBox == null || LoaderVersionBox == null) return;
            _ = RefreshLoaderVersionsAsync();
        }

        private void GameVersionBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (GameVersionBox == null || LoaderVersionBox == null) return;
            _ = RefreshLoaderVersionsAsync();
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
                VersionStatusText.Text = LanguageManager.Get("ServerInstall.LoadFailed")
                    + "：" + ex.Message;
            }
            finally
            {
                GameVersionBox.IsEnabled = true;
            }
        }

        private void RefreshVersions_Click(object sender, RoutedEventArgs e)
        {
            if (!_busy) RefreshVersions();
        }

        private void Back_Click(object sender, RoutedEventArgs e)
        {
            // 安装中也可以返回：任务在后台继续跑，进度去「任务」页看
            BackRequested?.Invoke(this, EventArgs.Empty);
        }

        private async void Install_Click(object sender, RoutedEventArgs e)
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

            string baseServerDir = Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "Server");
            string serverDir = Path.Combine(baseServerDir, serverName);

            if (Directory.Exists(serverDir) &&
                Directory.GetFileSystemEntries(serverDir).Length > 0)
            {
                if (!EmbeddedDialogHost.Confirm(
                        LanguageManager.Get("ServerInstall.Title"),
                        string.Format(LanguageManager.Get("ServerInstall.FolderExists"), serverDir)))
                    return;
            }

            Directory.CreateDirectory(serverDir);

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
    }
}
