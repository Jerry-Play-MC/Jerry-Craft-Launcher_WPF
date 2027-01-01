using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    /// <summary>
    /// 截图浏览页：按版本读取 screenshots 文件夹，自动列数排列，双击预览并在预览中滚轮缩放。
    /// </summary>
    public partial class ScreenshotGalleryView : UserControl
    {
        private const int ThumbnailDecodeWidth = 360;
        private const double MinItemWidth = 125;
        private const double ItemGap = 12;
        private const int MaxColumns = 6;

        private readonly List<VersionInfo> _versions = new List<VersionInfo>();
        private List<ScreenshotItem> _items = new List<ScreenshotItem>();
        private bool _suppressVersionChange;
        private int _loadGeneration;
        private CancellationTokenSource _loadCts;
        private bool _languageSubscribed;
        private string _emptyKind;
        private string _errorMessage = "";
        private string _lastFolder = "";
        private string _preferredVersionName;
        private bool _isLoading;
        private bool _embeddedMode;
        private bool _useFixedFolder;
        private string _fixedFolder = "";

        /// <summary>截图读取完成后触发，参数为图片数量；供版本设置页更新标题与统计。</summary>
        public event Action<int> ScreenshotsLoaded;

        private bool _previewOpen;
        private int _previewIndex = -1;
        private int _previewLoadGeneration;
        private BitmapSource _previewBitmap;
        private string _previewFileName = "";
        private long _previewFileSize;
        private int _previewPixelWidth;
        private int _previewPixelHeight;
        private double _previewZoom = 1.0;
        private double _previewOffsetX;
        private double _previewOffsetY;
        private bool _previewFitMode = true;
        private bool _previewDragging;
        private Point _previewDragStart;
        private double _previewDragStartX;
        private double _previewDragStartY;

        public ScreenshotGalleryView()
        {
            InitializeComponent();
            Loaded += ScreenshotGalleryView_Loaded;
            Unloaded += ScreenshotGalleryView_Unloaded;
            ApplyLanguage();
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

        private void ScreenshotGalleryView_Loaded(object sender, RoutedEventArgs e)
        {
            if (!_languageSubscribed)
            {
                LanguageManager.LanguageChanged += OnLanguageChanged;
                _languageSubscribed = true;
            }
            ApplyLanguage();
            UpdateScreenshotGridLayout();
        }

        /// <summary>版本设置页嵌入模式：隐藏本页的大标题/版本选择器和统计条，只保留截图网格与预览遮罩。</summary>
        public void ConfigureEmbedded()
        {
            _embeddedMode = true;
            HeaderPanel.Visibility = Visibility.Collapsed;
            GalleryInfoBar.Visibility = Visibility.Collapsed;
            GalleryCard.Margin = new Thickness(0);
            GalleryCard.BorderThickness = new Thickness(0);
            GalleryCard.CornerRadius = new CornerRadius(0);
            GalleryCard.Effect = null;
            ScreenshotList.Margin = new Thickness(0);
        }

        /// <summary>显示指定截图文件夹（版本设置页使用）。</summary>
        public void ShowForFolder(string folder)
        {
            _useFixedFolder = true;
            _fixedFolder = folder ?? "";
            LoadScreenshots();
        }

        public void RefreshScreenshots()
        {
            LoadScreenshots();
        }

        public string CurrentFolderPath
        {
            get { return _lastFolder ?? ""; }
        }

        private void ScreenshotGalleryView_Unloaded(object sender, RoutedEventArgs e)
        {
            if (_languageSubscribed)
            {
                LanguageManager.LanguageChanged -= OnLanguageChanged;
                _languageSubscribed = false;
            }
            ClosePreview();
        }

        private void OnLanguageChanged()
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                try { ApplyLanguage(); }
                catch (Exception ex) { App.AppLog.RecordCaught(ex, "ScreenshotGalleryView.OnLanguageChanged"); }
            }));
        }

        private void ApplyLanguage()
        {
            PageTitle.Text = Loc("截图", "Screenshots", "截圖");
            PageSubtitle.Text = Loc("浏览版本截图 · 双击预览 · 滚轮缩放",
                "Browse version screenshots · Double-click to preview · Scroll to zoom",
                "瀏覽版本截圖 · 雙擊預覽 · 滾輪縮放");
            VersionLabel.Text = Loc("版本", "Version", "版本");
            RefreshButton.Content = Loc("刷新", "Refresh", "重新整理");
            OpenFolderButton.Content = Loc("打开文件夹", "Open Folder", "開啟資料夾");
            HintText.Text = Loc("双击图片预览", "Double-click to preview", "雙擊圖片預覽");
            LoadingText.Text = Loc("正在读取截图...", "Loading screenshots...", "正在讀取截圖...");
            PreviewFitButton.Content = Loc("适应窗口", "Fit window", "符合視窗");
            PreviewActualButton.Content = "1:1";
            PreviewPrevButton.ToolTip = Loc("上一张（←）", "Previous (←)", "上一張（←）");
            PreviewNextButton.ToolTip = Loc("下一张（→）", "Next (→)", "下一張（→）");
            PreviewCloseButton.ToolTip = Loc("关闭（Esc）", "Close (Esc)", "關閉（Esc）");
            PreviewLoadingText.Text = Loc("正在加载大图...", "Loading full image...", "正在載入大圖...");
            RefreshStateTexts();
            UpdateCountText();
            if (_previewOpen) UpdatePreviewChrome();
        }

        // ===================== 版本与截图数据 =====================

        /// <summary>由外部（LaunchView）在版本列表变化时调用。</summary>
        public void UpdateVersions(List<VersionInfo> versions)
        {
            _versions.Clear();
            if (versions != null) _versions.AddRange(versions);
            if (VersionCombo == null) return;

            string keep = null;
            var selected = VersionCombo.SelectedItem as VersionInfo;
            if (selected != null) keep = selected.Name;
            if (string.IsNullOrEmpty(keep)) keep = _preferredVersionName;
            if (string.IsNullOrEmpty(keep)) keep = App.Config.CurrentVersion;

            _suppressVersionChange = true;
            try
            {
                VersionCombo.ItemsSource = null;
                VersionCombo.ItemsSource = _versions;
                VersionInfo target = FindVersion(keep);
                if (target == null) target = FindVersion(App.Config.CurrentVersion);
                if (target == null && _versions.Count > 0) target = _versions[0];
                VersionCombo.SelectedItem = target;
            }
            finally { _suppressVersionChange = false; }

            if (IsVisible) LoadScreenshots();
            else if (_versions.Count == 0)
            {
                _items = new List<ScreenshotItem>();
                ScreenshotList.ItemsSource = null;
                _lastFolder = "";
                _emptyKind = "noversion";
                _isLoading = false;
                ShowEmptyOnly();
                RefreshStateTexts();
                UpdateCountText();
            }
        }

        /// <summary>进入截图页时调用；versionName 为空时回退到当前默认版本。</summary>
        public void ShowForVersion(string versionName)
        {
            if (!string.IsNullOrEmpty(versionName)) _preferredVersionName = versionName;
            string wanted = versionName;
            if (string.IsNullOrEmpty(wanted)) wanted = _preferredVersionName;
            VersionInfo target = FindVersion(wanted);
            if (target == null) target = FindVersion(App.Config.CurrentVersion);
            if (target == null && _versions.Count > 0) target = _versions[0];
            if (target == null)
            {
                _items = new List<ScreenshotItem>();
                ScreenshotList.ItemsSource = null;
                _lastFolder = "";
                _emptyKind = "noversion";
                _isLoading = false;
                ShowEmptyOnly();
                RefreshStateTexts();
                UpdateCountText();
                return;
            }

            _suppressVersionChange = true;
            try { VersionCombo.SelectedItem = target; }
            finally { _suppressVersionChange = false; }
            LoadScreenshots();
        }

        private VersionInfo FindVersion(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            for (int i = 0; i < _versions.Count; i++)
                if (string.Equals(_versions[i].Name, name, StringComparison.OrdinalIgnoreCase))
                    return _versions[i];
            return null;
        }

        private static string ResolveScreenshotDirectory(VersionInfo version)
        {
            bool isolated = false;
            try { isolated = SettingsManager.GetIsolationGameData(); }
            catch { isolated = false; }

            string gameDir = App.Config != null && App.Config.GameDir != null ? App.Config.GameDir : "";
            string dataDir = isolated && version != null ? version.FolderPath : gameDir;
            if (string.IsNullOrEmpty(dataDir))
            {
                if (version != null && !string.IsNullOrEmpty(version.FolderPath)) dataDir = version.FolderPath;
                else if (version != null && !string.IsNullOrEmpty(version.Name) && !string.IsNullOrEmpty(gameDir))
                    dataDir = Path.Combine(gameDir, "versions", version.Name);
                else dataDir = gameDir;
            }
            if (string.IsNullOrEmpty(dataDir)) return "";
            return Path.Combine(dataDir, "screenshots");
        }

        private void VersionCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressVersionChange) return;
            var version = VersionCombo.SelectedItem as VersionInfo;
            if (version != null) _preferredVersionName = version.Name;
            LoadScreenshots();
        }

        private void RefreshButton_Click(object sender, RoutedEventArgs e)
        {
            LoadScreenshots();
        }

        private async void LoadScreenshots()
        {
            int generation = ++_loadGeneration;
            if (_loadCts != null)
            {
                try { _loadCts.Cancel(); }
                catch { }
            }
            _loadCts = new CancellationTokenSource();
            CancellationToken token = _loadCts.Token;
            try
            {
                ClosePreview();
                var version = _useFixedFolder ? null : (VersionCombo.SelectedItem as VersionInfo);
                _items = new List<ScreenshotItem>();
                ScreenshotList.ItemsSource = null;
                _emptyKind = null;
                _errorMessage = "";

                if (!_useFixedFolder && version == null)
                {
                    _lastFolder = "";
                    _isLoading = false;
                    _emptyKind = "noversion";
                    OpenFolderButton.IsEnabled = false;
                    ShowEmptyOnly();
                    RefreshStateTexts();
                    UpdateCountText();
                    if (ScreenshotsLoaded != null) ScreenshotsLoaded(0);
                    return;
                }

                _lastFolder = _useFixedFolder ? (_fixedFolder ?? "") : ResolveScreenshotDirectory(version);
                string folder = _lastFolder;
                _isLoading = true;
                LoadingState.Visibility = Visibility.Visible;
                EmptyState.Visibility = Visibility.Collapsed;
                ScreenshotList.Visibility = Visibility.Collapsed;
                OpenFolderButton.IsEnabled = Directory.Exists(_lastFolder);
                RefreshStateTexts();
                UpdateCountText();

                List<ScreenshotItem> loaded = await Task.Run(
                    () => LoadScreenshotItems(folder, token), token);
                if (generation != _loadGeneration || token.IsCancellationRequested) return;

                _items = loaded;
                ScreenshotList.ItemsSource = _items;
                _isLoading = false;
                LoadingState.Visibility = Visibility.Collapsed;
                if (_items.Count == 0)
                {
                    _emptyKind = "empty";
                    ShowEmptyOnly();
                }
                else
                {
                    EmptyState.Visibility = Visibility.Collapsed;
                    ScreenshotList.Visibility = Visibility.Visible;
                }
                RefreshStateTexts();
                UpdateCountText();
                UpdateScreenshotGridLayout();
                if (ScreenshotsLoaded != null) ScreenshotsLoaded(_items.Count);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                if (generation != _loadGeneration) return;
                _isLoading = false;
                App.AppLog.RecordCaught(ex, "ScreenshotGalleryView.LoadScreenshots");
                _emptyKind = "error";
                _errorMessage = ex.Message;
                ShowEmptyOnly();
                RefreshStateTexts();
                UpdateCountText();
                if (ScreenshotsLoaded != null) ScreenshotsLoaded(0);
            }
        }

        private static List<ScreenshotItem> LoadScreenshotItems(string dir, CancellationToken token)
        {
            var items = new List<ScreenshotItem>();
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return items;

            var files = new DirectoryInfo(dir).GetFiles()
                .Where(f => IsSupportedImage(f.Extension))
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .ThenByDescending(f => f.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
            foreach (FileInfo file in files)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    BitmapImage thumb = DecodeBitmap(file.FullName, ThumbnailDecodeWidth);
                    if (thumb == null) continue;
                    items.Add(new ScreenshotItem
                    {
                        FilePath = file.FullName,
                        FileName = file.Name,
                        Caption = Path.GetFileNameWithoutExtension(file.Name),
                        MetaText = file.LastWriteTime.ToString("yyyy-MM-dd HH:mm") + " · " + FormatSize(file.Length),
                        Modified = file.LastWriteTime,
                        SizeBytes = file.Length,
                        Thumbnail = thumb,
                    });
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                {
                    App.AppLog.RecordCaught(ex, "ScreenshotGalleryView 读取截图失败: " + file.FullName);
                }
            }
            return items;
        }

        private static bool IsSupportedImage(string extension)
        {
            extension = (extension ?? "").ToLowerInvariant();
            return extension == ".png" || extension == ".jpg" || extension == ".jpeg" ||
                   extension == ".bmp" || extension == ".gif" || extension == ".tif" || extension == ".tiff";
        }

        private static BitmapImage DecodeBitmap(string path, int decodeWidth)
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            bmp.UriSource = new Uri(path, UriKind.Absolute);
            if (decodeWidth > 0) bmp.DecodePixelWidth = decodeWidth;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }

        private static string FormatSize(long bytes)
        {
            if (bytes < 1024) return bytes.ToString() + " B";
            double kb = bytes / 1024.0;
            if (kb < 1024) return kb.ToString("0.#") + " KB";
            double mb = kb / 1024.0;
            if (mb < 1024) return mb.ToString("0.##") + " MB";
            return (mb / 1024.0).ToString("0.##") + " GB";
        }

        private void UpdateCountText()
        {
            if (CountText == null) return;
            if (_isLoading)
            {
                CountText.Text = Loc("正在读取...", "Loading...", "正在讀取...");
                return;
            }
            if (_items.Count == 0)
            {
                CountText.Text = Loc("0 张截图", "0 screenshots", "0 張截圖");
                return;
            }
            CountText.Text = F(Loc("{0} 张截图", "{0} screenshot(s)", "{0} 張截圖"), _items.Count);
        }

        private void RefreshStateTexts()
        {
            FolderText.Text = string.IsNullOrEmpty(_lastFolder) ? "" : _lastFolder;
            FolderText.ToolTip = _lastFolder;
            if (_emptyKind == "noversion")
            {
                EmptyTitle.Text = Loc("没有可用版本", "No versions available", "沒有可用版本");
                EmptySubtitle.Text = Loc("请先在版本管理中添加或安装版本。",
                    "Add or install a version first.", "請先在版本管理中新增或安裝版本。");
            }
            else if (_emptyKind == "empty")
            {
                EmptyTitle.Text = Loc("这个版本还没有截图", "No screenshots for this version", "這個版本還沒有截圖");
                EmptySubtitle.Text = F(
                    Loc("进入游戏按 F2 截图，或把截图放入：\n{0}", "Press F2 in-game to take screenshots, or place them in:\n{0}",
                        "進入遊戲按 F2 截圖，或把截圖放入：\n{0}"),
                    _lastFolder);
            }
            else if (_emptyKind == "error")
            {
                EmptyTitle.Text = Loc("读取截图失败", "Failed to read screenshots", "讀取截圖失敗");
                EmptySubtitle.Text = _errorMessage ?? "";
            }
            OpenFolderButton.IsEnabled = !string.IsNullOrEmpty(_lastFolder) && Directory.Exists(_lastFolder);
        }

        private void ShowEmptyOnly()
        {
            if (LoadingState != null) LoadingState.Visibility = Visibility.Collapsed;
            if (ScreenshotList != null) ScreenshotList.Visibility = Visibility.Collapsed;
            if (EmptyState != null) EmptyState.Visibility = Visibility.Visible;
        }

        private void ScreenshotList_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            UpdateScreenshotGridLayout();
        }

        private void UpdateScreenshotGridLayout()
        {
            if (ScreenshotList == null) return;
            double available = ScreenshotList.ActualWidth - 24.0;
            if (available < 80.0) available = Math.Max(80.0, ActualWidth - 110.0);
            int columns = Math.Max(1, (int)Math.Floor((available + ItemGap) / (MinItemWidth + ItemGap)));
            if (columns > MaxColumns) columns = MaxColumns;
            double itemWidth = Math.Floor(available / columns) - ItemGap;
            if (itemWidth < 120.0) itemWidth = 120.0;
            if (itemWidth > 520.0) itemWidth = 520.0;
            double itemHeight = Math.Round(itemWidth * 9.0 / 16.0);
            if (_items == null) return;
            for (int i = 0; i < _items.Count; i++)
            {
                _items[i].ThumbnailWidth = itemWidth;
                _items[i].ThumbnailHeight = itemHeight;
            }
        }

        private void OpenFolderButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (string.IsNullOrEmpty(_lastFolder) || !Directory.Exists(_lastFolder))
                {
                    EmbeddedDialogHost.ShowMessage("截图",
                        Loc("这个版本还没有截图文件夹。\n进入游戏按 F2 截图后会自动创建。",
                            "No screenshot folder for this version yet.\nPress F2 in-game to create one.",
                            "這個版本還沒有截圖資料夾。\n進入遊戲按 F2 截圖後會自動建立。"));
                    return;
                }
                Process.Start(new ProcessStartInfo("explorer.exe", "\"" + _lastFolder + "\"")
                { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                App.AppLog.RecordCaught(ex, "ScreenshotGalleryView.OpenFolderButton_Click");
                EmbeddedDialogHost.ShowMessage("截图",
                    Loc("打开截图文件夹失败：\n" + ex.Message, "Failed to open screenshot folder:\n" + ex.Message,
                        "開啟截圖資料夾失敗：\n" + ex.Message));
            }
        }

        // ===================== 缩略图预览 =====================

        private void ScreenshotList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            try
            {
                var container = ItemsControl.ContainerFromElement(
                    ScreenshotList, e.OriginalSource as DependencyObject) as ListBoxItem;
                if (container == null) return;
                var item = container.DataContext as ScreenshotItem;
                if (item == null) return;
                int index = _items.IndexOf(item);
                if (index < 0) return;
                OpenPreviewAt(index);
                e.Handled = true;
            }
            catch (Exception ex)
            {
                App.AppLog.RecordCaught(ex, "ScreenshotGalleryView.ScreenshotList_MouseDoubleClick");
            }
        }

        private void OpenPreviewAt(int index)
        {
            if (index < 0 || index >= _items.Count) return;
            _previewOpen = true;
            _previewFitMode = true;
            PreviewOverlay.Visibility = Visibility.Visible;
            LoadPreviewAt(index);
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                if (!_previewOpen) return;
                FitPreview();
                PreviewOverlay.Focus();
                Keyboard.Focus(PreviewOverlay);
            }));
        }

        private async void LoadPreviewAt(int index)
        {
            if (index < 0 || index >= _items.Count) return;
            _previewIndex = index;
            int generation = ++_previewLoadGeneration;
            ScreenshotItem item = _items[index];
            _previewFileName = item.FileName ?? "";
            _previewFileSize = item.SizeBytes;
            _previewPixelWidth = 0;
            _previewPixelHeight = 0;
            _previewBitmap = item.Thumbnail;
            PreviewImage.Source = _previewBitmap;
            if (item.Thumbnail != null)
            {
                _previewPixelWidth = item.Thumbnail.PixelWidth;
                _previewPixelHeight = item.Thumbnail.PixelHeight;
            }
            _previewZoom = 1.0;
            _previewFitMode = true;
            UpdatePreviewChrome();
            PreviewLoadingText.Visibility = Visibility.Visible;
            ApplyPreviewTransform();
            FitPreview();

            try
            {
                BitmapImage full = await Task.Run(() => DecodeBitmap(item.FilePath, 0));
                if (!_previewOpen || generation != _previewLoadGeneration) return;
                _previewBitmap = full;
                PreviewImage.Source = full;
                _previewPixelWidth = full.PixelWidth;
                _previewPixelHeight = full.PixelHeight;
                PreviewLoadingText.Visibility = Visibility.Collapsed;
                UpdatePreviewChrome();
                if (_previewFitMode) FitPreview();
            }
            catch (Exception ex)
            {
                if (!_previewOpen || generation != _previewLoadGeneration) return;
                PreviewLoadingText.Visibility = Visibility.Collapsed;
                App.AppLog.RecordCaught(ex, "ScreenshotGalleryView 加载预览失败: " + item.FilePath);
                PreviewMeta.Text = Loc("大图加载失败，当前显示缩略图",
                    "Failed to load full image; showing thumbnail", "大圖載入失敗，目前顯示縮圖");
            }
        }

        private void UpdatePreviewChrome()
        {
            if (!_previewOpen || _previewIndex < 0 || _previewIndex >= _items.Count) return;
            PreviewTitle.Text = _previewFileName ?? "";
            string details = "";
            if (_previewPixelWidth > 0 && _previewPixelHeight > 0)
                details = _previewPixelWidth + " × " + _previewPixelHeight;
            string size = FormatSize(_previewFileSize);
            if (string.IsNullOrEmpty(details)) details = size;
            else details = details + " · " + size;
            PreviewMeta.Text = F(
                Loc("第 {0} / {1} 张 · {2}", "{0} / {1} · {2}", "第 {0} / {1} 張 · {2}"),
                _previewIndex + 1, _items.Count, details);
            PreviewPrevButton.IsEnabled = _previewIndex > 0;
            PreviewNextButton.IsEnabled = _previewIndex < _items.Count - 1;
            PreviewZoomText.Text = Math.Round(_previewZoom * 100.0) + "%";
        }

        private void FitPreview()
        {
            if (!_previewOpen || _previewBitmap == null ||
                _previewPixelWidth <= 0 || _previewPixelHeight <= 0) return;
            double viewWidth = PreviewViewport.ActualWidth;
            double viewHeight = PreviewViewport.ActualHeight;
            if (viewWidth <= 1.0 || viewHeight <= 1.0) return;
            double fit = Math.Min(viewWidth / _previewPixelWidth, viewHeight / _previewPixelHeight) * 0.96;
            if (fit < 0.05) fit = 0.05;
            _previewZoom = fit;
            _previewOffsetX = (viewWidth - _previewPixelWidth * _previewZoom) / 2.0;
            _previewOffsetY = (viewHeight - _previewPixelHeight * _previewZoom) / 2.0;
            _previewFitMode = true;
            ApplyPreviewTransform();
        }

        private void ActualSizePreview()
        {
            if (!_previewOpen || _previewBitmap == null) return;
            _previewFitMode = false;
            _previewZoom = 1.0;
            _previewOffsetX = (PreviewViewport.ActualWidth - _previewPixelWidth) / 2.0;
            _previewOffsetY = (PreviewViewport.ActualHeight - _previewPixelHeight) / 2.0;
            ApplyPreviewTransform();
        }

        private void ApplyPreviewTransform()
        {
            PreviewScale.ScaleX = _previewZoom;
            PreviewScale.ScaleY = _previewZoom;
            PreviewTranslate.X = _previewOffsetX;
            PreviewTranslate.Y = _previewOffsetY;
            PreviewZoomText.Text = Math.Round(_previewZoom * 100.0) + "%";
        }

        private void ZoomAt(double viewX, double viewY, double factor)
        {
            if (!_previewOpen || _previewBitmap == null) return;
            double next = _previewZoom * factor;
            if (next < 0.05) next = 0.05;
            if (next > 16.0) next = 16.0;
            if (Math.Abs(next - _previewZoom) < 0.0001) return;
            double imageX = (viewX - _previewOffsetX) / _previewZoom;
            double imageY = (viewY - _previewOffsetY) / _previewZoom;
            _previewZoom = next;
            _previewOffsetX = viewX - imageX * next;
            _previewOffsetY = viewY - imageY * next;
            _previewFitMode = false;
            ApplyPreviewTransform();
        }

        public void ClosePreview()
        {
            if (!_previewOpen && PreviewOverlay.Visibility != Visibility.Visible) return;
            _previewOpen = false;
            _previewLoadGeneration++;
            _previewIndex = -1;
            _previewDragging = false;
            try { PreviewViewport.ReleaseMouseCapture(); }
            catch { }
            PreviewOverlay.Visibility = Visibility.Collapsed;
            PreviewImage.Source = null;
            PreviewLoadingText.Visibility = Visibility.Collapsed;
            _previewBitmap = null;
            if (ScreenshotList != null && ScreenshotList.Visibility == Visibility.Visible)
                ScreenshotList.Focus();
        }

        private void PreviewOverlay_KeyDown(object sender, KeyEventArgs e)
        {
            if (!_previewOpen) return;
            switch (e.Key)
            {
                case Key.Escape:
                    ClosePreview(); e.Handled = true; break;
                case Key.Left:
                    if (_previewIndex > 0) { LoadPreviewAt(_previewIndex - 1); e.Handled = true; }
                    break;
                case Key.Right:
                    if (_previewIndex < _items.Count - 1) { LoadPreviewAt(_previewIndex + 1); e.Handled = true; }
                    break;
                case Key.OemPlus:
                case Key.Add:
                    ZoomAt(PreviewViewport.ActualWidth / 2.0, PreviewViewport.ActualHeight / 2.0, 1.2);
                    e.Handled = true; break;
                case Key.OemMinus:
                case Key.Subtract:
                    ZoomAt(PreviewViewport.ActualWidth / 2.0, PreviewViewport.ActualHeight / 2.0, 1.0 / 1.2);
                    e.Handled = true; break;
                case Key.D0:
                case Key.NumPad0:
                    _previewFitMode = true; FitPreview(); e.Handled = true; break;
                case Key.D1:
                case Key.NumPad1:
                    ActualSizePreview(); e.Handled = true; break;
            }
        }

        private void PreviewOverlay_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (!_previewOpen) return;
            Point p = e.GetPosition(PreviewViewport);
            if (p.X < 0 || p.Y < 0 || p.X > PreviewViewport.ActualWidth || p.Y > PreviewViewport.ActualHeight) return;
            ZoomAt(p.X, p.Y, e.Delta > 0 ? 1.2 : 1.0 / 1.2);
            e.Handled = true;
        }

        private void PreviewViewport_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (!_previewOpen) return;
            _previewDragging = true;
            _previewDragStart = e.GetPosition(PreviewViewport);
            _previewDragStartX = _previewOffsetX;
            _previewDragStartY = _previewOffsetY;
            PreviewViewport.CaptureMouse();
            e.Handled = true;
        }

        private void PreviewViewport_MouseMove(object sender, MouseEventArgs e)
        {
            if (!_previewDragging) return;
            Point p = e.GetPosition(PreviewViewport);
            _previewOffsetX = _previewDragStartX + (p.X - _previewDragStart.X);
            _previewOffsetY = _previewDragStartY + (p.Y - _previewDragStart.Y);
            _previewFitMode = false;
            ApplyPreviewTransform();
            e.Handled = true;
        }

        private void PreviewViewport_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (!_previewDragging) return;
            _previewDragging = false;
            PreviewViewport.ReleaseMouseCapture();
            e.Handled = true;
        }

        private void PreviewViewport_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (_previewOpen && _previewFitMode) FitPreview();
        }

        private void PreviewPrevButton_Click(object sender, RoutedEventArgs e)
        {
            if (_previewIndex > 0) LoadPreviewAt(_previewIndex - 1);
        }

        private void PreviewNextButton_Click(object sender, RoutedEventArgs e)
        {
            if (_previewIndex < _items.Count - 1) LoadPreviewAt(_previewIndex + 1);
        }

        private void PreviewFitButton_Click(object sender, RoutedEventArgs e)
        {
            _previewFitMode = true;
            FitPreview();
        }

        private void PreviewActualButton_Click(object sender, RoutedEventArgs e)
        {
            ActualSizePreview();
        }

        private void PreviewCloseButton_Click(object sender, RoutedEventArgs e)
        {
            ClosePreview();
        }
    }

    public sealed class ScreenshotItem : INotifyPropertyChanged
    {
        public string FilePath { get; set; }
        public string FileName { get; set; }
        public string Caption { get; set; }
        public string MetaText { get; set; }
        public DateTime Modified { get; set; }
        public long SizeBytes { get; set; }
        public BitmapSource Thumbnail { get; set; }

        private double _thumbnailWidth = 280;
        private double _thumbnailHeight = 158;

        public double ThumbnailWidth
        {
            get { return _thumbnailWidth; }
            set
            {
                if (Math.Abs(_thumbnailWidth - value) < 0.01) return;
                _thumbnailWidth = value;
                OnPropertyChanged("ThumbnailWidth");
            }
        }

        public double ThumbnailHeight
        {
            get { return _thumbnailHeight; }
            set
            {
                if (Math.Abs(_thumbnailHeight - value) < 0.01) return;
                _thumbnailHeight = value;
                OnPropertyChanged("ThumbnailHeight");
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;

        private void OnPropertyChanged(string propertyName)
        {
            var handler = PropertyChanged;
            if (handler != null) handler(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
