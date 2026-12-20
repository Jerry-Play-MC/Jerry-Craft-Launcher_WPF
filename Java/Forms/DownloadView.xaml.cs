using Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    public partial class DownloadView : UserControl
    {
        private List<ManifestVersion> _allVersions = new List<ManifestVersion>();
        private string _currentCategory = "Release";

        public DownloadView()
        {
            InitializeComponent();
            Loaded += DownloadView_Loaded;
        }

        private bool _refreshingManifest;

        private async void DownloadView_Loaded(object sender, RoutedEventArgs e)
        {
            if (_allVersions.Count == 0)
                await RefreshManifestAsync();
        }

        private void SubNav_Checked(object sender, RoutedEventArgs e)
        {
            var rb = sender as RadioButton;
            if (rb == null) return;
            if (MinecraftPanel == null || PlaceholderPanel == null) return;

            string tag = rb.Tag as string;

            MinecraftPanel.Visibility = Visibility.Collapsed;
            ModPanel.Visibility = Visibility.Collapsed;
            PlaceholderPanel.Visibility = Visibility.Collapsed;
            if (ClientInstallPanel != null)
                ClientInstallPanel.Visibility = Visibility.Collapsed;

            switch (tag)
            {
                case "Minecraft":
                    MinecraftPanel.Visibility = Visibility.Visible;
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
            else if (PlaceholderPanel.Visibility == Visibility.Visible)
                UiTransition.Play(PlaceholderPanel);
        }

        private async void RefreshManifest_Click(object sender, RoutedEventArgs e)
        {
            await RefreshManifestAsync();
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
            catch { return DateTime.MinValue; }
        }

        // ★ 点击版本条目 -> 显示安装页
        private void ManifestVersionList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            var item = ManifestVersionList.SelectedItem as ManifestVersion;
            if (item == null) return;

            ManifestVersionList.SelectedItem = null;

            ShowInstallView(item.Id);
        }

        private void ShowInstallView(string gameVersion)
        {
            if (ClientInstallViewControl == null) return;

            MinecraftPanel.Visibility = Visibility.Collapsed;
            ModPanel.Visibility = Visibility.Collapsed;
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
            if (SubNavMod != null) SubNavMod.IsEnabled = enabled;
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