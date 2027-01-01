using Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    /// <summary>
    /// 版本设置内嵌页：按分类浏览该版本的游戏数据目录
    /// （光影 / 资源包 / 模组 / 存档 / 日志 / 崩溃报告 / 备份 / 截图）。
    /// 目前只做"看得见"：列出所有条目、打开文件夹、双击用系统默认方式打开。
    /// </summary>
    public partial class VersionSettingsView : UserControl
    {
        /// <summary>点「返回」时通知宿主收起本页。</summary>
        public event EventHandler BackRequested;

        public class Category : INotifyPropertyChanged
        {
            // WPF 绑定只认属性，不认字段，所以这里必须是 get/set 属性
            public string Dir { get; set; }
            public string Display { get; set; }
            public bool IsServers { get; set; }
            public bool IsScreenshots { get; set; }
            public string Badge { get; set; }
            public Brush AccentBrush { get; set; }
            private int _count;
            public int Count
            {
                get { return _count; }
                set
                {
                    if (_count == value) return;
                    _count = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Count"));
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("CountText"));
                }
            }
            public string CountText { get { return _count > 0 ? _count.ToString() : ""; } }
            public event PropertyChangedEventHandler PropertyChanged;
            public override string ToString() { return Display; }
        }

        public class Entry
        {
            public string Name { get; set; }
            public string FullPath { get; set; }
            public bool IsDirectory { get; set; }
            public string SizeText { get; set; }
            public string ModifiedText { get; set; }
            public string SubText { get; set; }
            public string BadgeText { get; set; }
            public Brush AccentBrush { get; set; }
            public ImageBrush IconBrush { get; set; }
            public Visibility IconVisibility { get; set; }
            public Visibility BadgeVisibility { get; set; }
            public DateTime Modified { get; set; }
        }

        private readonly List<Category> _categories = new List<Category>();
        private List<MultiplayerServer> _servers = new List<MultiplayerServer>();
        private bool _suppress;
        private bool _firstBuild = true;
        private string _versionName;
        private string _versionFolder;
        private List<Entry> _allEntries = new List<Entry>();
        private static string _copiedSavePath;
        private static string _copiedSaveName;
        private static string _copiedSaveVersion;
        private bool _isRefreshing;

        public VersionSettingsView()
        {
            InitializeComponent();

            ScreenshotGallery.ConfigureEmbedded();
            ScreenshotGallery.ScreenshotsLoaded += OnScreenshotsLoaded;
            AttachContextMenus();
            UpdateStaticTexts();
            BuildCategories();
            LanguageManager.LanguageChanged += OnLanguageChanged;
        }

        /// <summary>显示某个版本的数据目录。</summary>
        public void ShowVersion(string versionName, string versionFolder)
        {
            _versionName = versionName;
            _versionFolder = versionFolder;

            TitleText.Text = versionName;
            ApplyHeaderIcon();
            if (SearchBox != null)
            {
                SearchBox.Text = "";
            }

            // 默认停在「模组」，多数人点设置就是来管 Mod 的
            if (CategoryList.SelectedIndex < 0)
                CategoryList.SelectedIndex = 2;

            Refresh();
        }

        private static string Loc(string zh, string en, string tw = null)
        {
            string lang = LanguageManager.Current ?? "";
            if (lang.StartsWith("zh-TW", StringComparison.OrdinalIgnoreCase)) return tw ?? zh;
            if (lang.StartsWith("zh", StringComparison.OrdinalIgnoreCase)) return zh;
            return en;
        }

        private static Brush HexBrush(string color)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
            brush.Freeze();
            return brush;
        }

        private static string L(string key)
        {
            string text = LanguageManager.Get(key);
            return string.Equals(text, key, StringComparison.Ordinal) ? key : text;
        }

        private void BuildCategories()
        {
            int index = CategoryList.SelectedIndex;
            if (index < 0) index = 0;

            // 第一次默认停在「模组」，多数人点设置就是来管 Mod 的
            if (_firstBuild) index = 2;
            _firstBuild = false;

            _categories.Clear();
            _categories.Add(new Category { Dir = "shaderpacks", Display = L("VersionSettings.Shaders"), Badge = "S", AccentBrush = HexBrush("#8B5CF6") });
            _categories.Add(new Category { Dir = "resourcepacks", Display = L("VersionSettings.ResourcePacks"), Badge = "R", AccentBrush = HexBrush("#F59E0B") });
            _categories.Add(new Category { Dir = "mods", Display = L("VersionSettings.Mods"), Badge = "M", AccentBrush = HexBrush("#4F46E5") });
            _categories.Add(new Category { Dir = "saves", Display = L("VersionSettings.Saves"), Badge = "W", AccentBrush = HexBrush("#10B981") });
            _categories.Add(new Category { Dir = "logs", Display = L("VersionSettings.Logs"), Badge = "L", AccentBrush = HexBrush("#0EA5E9") });
            _categories.Add(new Category { Dir = "crash-reports", Display = L("VersionSettings.CrashReports"), Badge = "!", AccentBrush = HexBrush("#EF4444") });
            _categories.Add(new Category { Dir = "backups", Display = L("VersionSettings.Backups"), Badge = "B", AccentBrush = HexBrush("#14B8A6") });

            // 特殊分类：不是目录，读 servers.dat
            _categories.Add(new Category
            {
                Dir = "",
                Display = L("VersionSettings.Servers"),
                IsServers = true,
                Badge = "N",
                AccentBrush = HexBrush("#6366F1"),
            });
            _categories.Add(new Category
            {
                Dir = "screenshots",
                Display = L("VersionSettings.Screenshots"),
                IsScreenshots = true,
                Badge = "P",
                AccentBrush = HexBrush("#0891B2"),
            });

            _suppress = true;
            try
            {
                CategoryList.ItemsSource = null;
                CategoryList.ItemsSource = _categories;
                CategoryList.SelectedIndex = Math.Min(index, _categories.Count - 1);
            }
            finally
            {
                _suppress = false;
            }
        }

        /// <summary>
        /// 该版本实际的数据目录：
        ///   开版本隔离 → versions\&lt;版本名&gt;
        ///   没开隔离   → .minecraft
        /// </summary>
        private string GetVersionGameDir()
        {
            bool isolated = false;
            try { isolated = SettingsManager.GetIsolationGameData(); }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Forms/VersionSettingsView.xaml.cs:125");
 }

            if (isolated && !string.IsNullOrEmpty(_versionFolder))
                return _versionFolder;

            return App.Config.GameDir;
        }

        private string GetCurrentDir()
        {
            var category = CategoryList.SelectedItem as Category;
            string dirName = category != null ? category.Dir : "mods";
            return Path.Combine(GetVersionGameDir(), dirName);
        }

        private void Refresh()
        {
            if (string.IsNullOrEmpty(_versionName)) return;
            if (EntryList == null || PathText == null || EmptyText == null) return;

            var category = CategoryList.SelectedItem as Category;
            bool serverMode = category != null && category.IsServers;
            bool screenshotMode = category != null && category.IsScreenshots;
            UpdateCleanupButtonState(category, 0);

            EntryHeader.Visibility = serverMode ? Visibility.Collapsed : Visibility.Visible;
            EntryList.Visibility = serverMode ? Visibility.Collapsed : Visibility.Visible;
            ServerListBox.Visibility = serverMode ? Visibility.Visible : Visibility.Collapsed;
            AddServerButton.Visibility = serverMode ? Visibility.Visible : Visibility.Collapsed;
            EmptyText.Visibility = Visibility.Collapsed;
            ServerEmptyText.Visibility = Visibility.Collapsed;
            if (category != null && CategoryTitle != null)
                CategoryTitle.Text = category.Display;
            OpenTelemetryButton.Visibility = !serverMode && category != null &&
                string.Equals(category.Dir, "logs", StringComparison.OrdinalIgnoreCase)
                ? Visibility.Visible : Visibility.Collapsed;

            if (screenshotMode)
            {
                string shotDir = Path.Combine(GetVersionGameDir(), "screenshots");
                PathText.Text = shotDir;
                PathText.ToolTip = shotDir;
                EntryHeader.Visibility = Visibility.Collapsed;
                EntryList.Visibility = Visibility.Collapsed;
                ServerListBox.Visibility = Visibility.Collapsed;
                AddServerButton.Visibility = Visibility.Collapsed;
                EmptyText.Visibility = Visibility.Collapsed;
                ServerEmptyText.Visibility = Visibility.Collapsed;
                OpenTelemetryButton.Visibility = Visibility.Collapsed;
                if (SearchArea != null) SearchArea.Visibility = Visibility.Collapsed;
                if (FooterBar != null) FooterBar.Visibility = Visibility.Collapsed;
                if (CategorySubtitle != null)
                    CategorySubtitle.Text = Loc("正在读取截图...", "Loading screenshots...", "正在讀取截圖...");
                ScreenshotGallery.Visibility = Visibility.Visible;
                ScreenshotGallery.ShowForFolder(shotDir);
                UpdateCategoryCounts();
                return;
            }

            if (SearchArea != null) SearchArea.Visibility = Visibility.Visible;
            if (FooterBar != null) FooterBar.Visibility = Visibility.Visible;
            ScreenshotGallery.ClosePreview();
            ScreenshotGallery.Visibility = Visibility.Collapsed;

            if (serverMode)
            {
                RefreshServers();
                if (CategorySubtitle != null)
                    CategorySubtitle.Text = Loc("共 " + _servers.Count + " 个服务器 · 点击下方按钮添加或管理",
                        _servers.Count + " servers · add or manage below",
                        "共 " + _servers.Count + " 個伺服器 · 點擊下方按鈕新增或管理");
                UpdateCategoryCounts();
                return;
            }

            string targetDir = GetCurrentDir();
            PathText.Text = targetDir;
            PathText.ToolTip = targetDir;

            var entries = new List<Entry>();
            bool isSaves = category != null &&
                string.Equals(category.Dir, "saves", StringComparison.OrdinalIgnoreCase);
            bool isLogs = category != null &&
                string.Equals(category.Dir, "logs", StringComparison.OrdinalIgnoreCase);

            try
            {
                if (Directory.Exists(targetDir))
                {
                    foreach (var d in Directory.GetDirectories(targetDir))
                    {
                        if (isLogs && string.Equals(Path.GetFileName(d), "telemetry", StringComparison.OrdinalIgnoreCase))
                            continue; // telemetry 有独立入口，不作为普通日志文件夹显示
                        entries.Add(CreateEntry(d, true, category));
                    }

                    foreach (var f in Directory.GetFiles(targetDir))
                        entries.Add(CreateEntry(f, false, category));
                }
            }
            catch (Exception ex)
            {
                App.AppLog.recordLog(App.AppLog.LogLevel.Warn,
                    "[VersionSettings] 读取目录失败: " + ex.Message);
            }

            if (isSaves)
                entries = entries.OrderByDescending(e => e.Modified).ToList();
            else
                entries = entries.OrderByDescending(e => e.IsDirectory)
                    .ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList();

            _allEntries = entries;
            UpdateCleanupButtonState(category, _allEntries.Count);
            ApplyEntryFilter();
            UpdateCategoryCounts();

            string hint = isSaves
                ? Loc("右键存档可复制；切换到其他版本后在空白处右键粘贴。",
                    "Right-click a save to copy it; paste from the blank area of any version.",
                    "右鍵存檔可複製；切換到其他版本後在空白處右鍵貼上。")
                : Loc("右键条目可打开位置、复制路径、重命名或删除。",
                    "Right-click an item to open its location, copy path, rename or delete it.",
                    "右鍵項目可開啟位置、複製路徑、重新命名或刪除。");
            if (StatusText != null) StatusText.Text = hint;
        }

        // ---------- 服务器（servers.dat） ----------

        private void RefreshServers()
        {
            string error;
            _servers = ServerListStore.Load(GetVersionGameDir(), out error);

            PathText.Text = ServerListStore.GetPath(GetVersionGameDir());

            ServerListBox.ItemsSource = null;
            ServerListBox.ItemsSource = _servers;

            ServerEmptyText.Visibility = _servers.Count == 0
                ? Visibility.Visible
                : Visibility.Collapsed;

            if (!string.IsNullOrEmpty(error))
                App.AppLog.recordLog(App.AppLog.LogLevel.Warn,
                    "[VersionSettings] 读取 servers.dat 失败: " + error);
        }

        private void ServerEdit_Click(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            var btn = sender as Button;
            var server = btn != null ? btn.DataContext as MultiplayerServer : null;
            if (server == null) return;

            string name, ip;
            if (!ShowServerEditor(L("VersionSettings.EditServer"), server.Name, server.Ip,
                    out name, out ip))
                return;

            string error;
            if (!ServerListStore.Update(GetVersionGameDir(), server.Index, name, ip, out error))
            {
                LanguageManager.ShowError("VersionSettings.ServerSaveFailed", error ?? "");
                return;
            }

            Refresh();
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Forms/VersionSettingsView.xaml.cs:236 ServerEdit_Click");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Forms/VersionSettingsView.xaml.cs:236 ServerEdit_Click");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Forms/VersionSettingsView.xaml.cs:236 ServerEdit_Click");
    }
        }
        }
        // ===================== 新版文件区：图标、搜索、右键菜单、复制粘贴 =====================

        private void UpdateStaticTexts()
        {
            if (NavTitle != null) NavTitle.Text = Loc("内容管理", "Contents", "內容管理");
            if (ContextHintText != null)
                ContextHintText.Text = Loc(
                    "右键存档可复制；在任意版本空白处右键可粘贴存档。",
                    "Right-click a save to copy it; right-click a blank area in any version to paste.",
                    "右鍵存檔可複製；在任意版本空白處右鍵可貼上存檔。");
            if (SearchPlaceholder != null)
                SearchPlaceholder.Text = Loc("搜索当前分类...", "Search this category...", "搜尋目前分類...");
            if (OpenTelemetryButton != null)
            {
                OpenTelemetryButton.Content = Loc("遥测记录", "Telemetry", "遙測記錄");
                OpenTelemetryButton.ToolTip = Loc("在资源管理器中打开 logs\\telemetry（Minecraft 遥测事件记录）",
                    "Open logs\\telemetry in Explorer (Minecraft telemetry events)",
                    "在檔案總管中開啟 logs\\telemetry（Minecraft 遙測事件記錄）");
            }
            if (StatusText != null && string.IsNullOrEmpty(StatusText.Text))
                StatusText.Text = Loc("右键条目可打开位置、复制路径、重命名或删除。",
                    "Right-click an item to open its location, copy path, rename or delete it.",
                    "右鍵項目可開啟位置、複製路徑、重新命名或刪除。");
        }

        private void ApplyHeaderIcon()
        {
            try
            {
                var icon = VersionIconResolver.Load(_versionFolder);
                if (icon != null && HeaderIconImage != null)
                {
                    var brush = new ImageBrush(icon) { Stretch = Stretch.UniformToFill };
                    brush.Freeze();
                    HeaderIconImage.Background = brush;
                    HeaderIconImage.Visibility = Visibility.Visible;
                    HeaderIconInitial.Visibility = Visibility.Collapsed;
                }
                else if (HeaderIconImage != null)
                {
                    HeaderIconImage.Visibility = Visibility.Collapsed;
                    HeaderIconInitial.Visibility = Visibility.Visible;
                    string n = string.IsNullOrEmpty(_versionName) ? "V" : _versionName.Substring(0, 1).ToUpperInvariant();
                    HeaderIconInitial.Text = n;
                }
            }
            catch (Exception ex) { App.AppLog.RecordCaught(ex, "VersionSettingsView.ApplyHeaderIcon"); }
        }

        private void OpenTelemetryButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                string telemetryDir = Path.Combine(GetVersionGameDir(), "logs", "telemetry");
                if (!Directory.Exists(telemetryDir))
                {
                    EmbeddedDialogHost.ShowMessage(Loc("遥测记录", "Telemetry", "遙測記錄"),
                        Loc("这个版本还没有 telemetry 遥测记录文件夹。", "This version has no telemetry folder yet.",
                            "這個版本還沒有 telemetry 遙測記錄資料夾。"));
                    return;
                }
                OpenDirectory(telemetryDir);
            }
            catch (Exception ex) { App.AppLog.RecordCaught(ex, "VersionSettingsView.OpenTelemetryButton_Click"); }
        }

        private Entry CreateEntry(string path, bool isDirectory, Category category)
        {
            string name = Path.GetFileName(path);
            DateTime modified;
            try
            {
                modified = isDirectory ? Directory.GetLastWriteTime(path) : File.GetLastWriteTime(path);
            }
            catch { modified = DateTime.MinValue; }
            string categoryDir = category != null ? (category.Dir ?? "") : "";
            var entry = new Entry
            {
                Name = name,
                FullPath = path,
                IsDirectory = isDirectory,
                Modified = modified,
                ModifiedText = modified == DateTime.MinValue ? "—" : modified.ToString("yyyy-MM-dd HH:mm"),
                IconVisibility = Visibility.Collapsed,
                BadgeVisibility = Visibility.Visible,
            };

            if (isDirectory)
            {
                entry.AccentBrush = category != null && category.AccentBrush != null
                    ? category.AccentBrush : HexBrush("#64748B");
                entry.BadgeText = category != null && !string.IsNullOrEmpty(category.Badge) ? category.Badge : "D";
                int childCount = CountChildEntries(path);
                if (string.Equals(categoryDir, "saves", StringComparison.OrdinalIgnoreCase))
                {
                    entry.SizeText = SafeDirectorySizeText(path);
                    entry.SubText = Loc("存档 · " + childCount + " 项", "Save · " + childCount + " items",
                        "存檔 · " + childCount + " 項");
                    var saveIcon = LoadSaveIconBrush(path);
                    if (saveIcon != null)
                    {
                        entry.IconBrush = saveIcon;
                        entry.IconVisibility = Visibility.Visible;
                        entry.BadgeVisibility = Visibility.Collapsed;
                    }
                }
                else
                {
                    entry.SizeText = "文件夹";
                    entry.SubText = Loc("文件夹 · " + childCount + " 项", "Folder · " + childCount + " items",
                        "資料夾 · " + childCount + " 項");
                }
            }
            else
            {
                bool disabledMod = string.Equals(categoryDir, "mods", StringComparison.OrdinalIgnoreCase) &&
                    name.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase);
                string ext = Path.GetExtension(name).ToLowerInvariant();
                if (disabledMod) ext = Path.GetExtension(name.Substring(0, name.Length - ".disabled".Length)).ToLowerInvariant();
                try { entry.SizeText = FormatSize(new FileInfo(path).Length); }
                catch { entry.SizeText = "—"; }
                if (disabledMod)
                {
                    entry.BadgeText = "OFF";
                    entry.AccentBrush = HexBrush("#9CA3AF");
                    entry.SubText = Loc("已禁用", "Disabled", "已停用");
                }
                else
                {
                    string badge = ext.Length > 1 ? ext.Substring(1).ToUpperInvariant() : "FILE";
                    if (badge.Length > 4) badge = badge.Substring(0, 4);
                    entry.BadgeText = badge;
                    entry.AccentBrush = HexBrush(ExtAccent(ext));
                    entry.SubText = ext.Length > 1
                        ? ext.Substring(1).ToUpperInvariant() + Loc(" 文件", " file", " 檔案")
                        : Loc("文件", "File", "檔案");
                }
            }
            return entry;
        }

        private static string ExtAccent(string ext)
        {
            switch (ext)
            {
                case ".jar":
                case ".zip":
                    return "#8B5CF6";
                case ".log":
                case ".txt":
                    return "#0EA5E9";
                case ".png":
                case ".jpg":
                case ".jpeg":
                    return "#10B981";
                case ".json":
                case ".toml":
                case ".yml":
                case ".yaml":
                    return "#0F766E";
                case ".dat":
                case ".nbt":
                    return "#F59E0B";
                default:
                    return "#64748B";
            }
        }

        private static ImageBrush LoadSaveIconBrush(string saveDir)
        {
            foreach (var candidate in new[] { "icon.png", "icon.jpg", "icon.jpeg", "icon.webp" })
            {
                try
                {
                    string path = Path.Combine(saveDir, candidate);
                    if (!File.Exists(path) || new FileInfo(path).Length == 0) continue;
                    var image = VersionIconResolver.LoadFromFile(path);
                    if (image == null) continue;
                    var brush = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
                    brush.Freeze();
                    return brush;
                }
                catch (Exception ex)
                {
                    App.AppLog.RecordCaught(ex, "VersionSettingsView.LoadSaveIconBrush: " + candidate);
                }
            }
            return null;
        }

        private static int CountChildEntries(string dir)
        {
            try { return Directory.Exists(dir) ? Directory.GetFileSystemEntries(dir).Length : 0; }
            catch { return 0; }
        }

        private static string SafeDirectorySizeText(string dir)
        {
            try { return FormatSize(GetDirectorySize(dir)); }
            catch { return "—"; }
        }

        private static long GetDirectorySize(string dir)
        {
            long total = 0;
            try
            {
                foreach (var f in Directory.GetFiles(dir))
                {
                    try { total += new FileInfo(f).Length; } catch { }
                }
                foreach (var sub in Directory.GetDirectories(dir))
                {
                    try
                    {
                        if ((File.GetAttributes(sub) & FileAttributes.ReparsePoint) != 0) continue;
                    }
                    catch { continue; }
                    total += GetDirectorySize(sub);
                }
            }
            catch { }
            return total;
        }

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (SearchPlaceholder != null)
                SearchPlaceholder.Visibility = string.IsNullOrEmpty(SearchBox.Text)
                    ? Visibility.Visible : Visibility.Collapsed;
            ApplyEntryFilter();
        }

        private void ApplyEntryFilter()
        {
            if (EntryList == null) return;
            string keyword = SearchBox != null ? (SearchBox.Text ?? "").Trim() : "";
            var filtered = string.IsNullOrEmpty(keyword)
                ? _allEntries
                : _allEntries.Where(e =>
                    (e.Name ?? "").IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            EntryList.ItemsSource = null;
            EntryList.ItemsSource = filtered;
            if (EmptyText != null)
                EmptyText.Visibility = filtered.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (CategorySubtitle != null)
            {
                CategorySubtitle.Text = string.IsNullOrEmpty(keyword)
                    ? F(Loc("共 {0} 项 · 右键查看更多操作", "{0} items · right-click for more", "共 {0} 項 · 右鍵查看更多操作"), filtered.Count)
                    : F(Loc("找到 {0} / {1} 项", "Found {0} of {1} items", "找到 {0} / {1} 項"), filtered.Count, _allEntries.Count);
            }
        }

        private void UpdateCategoryCounts()
        {
            foreach (var category in _categories)
            {
                try
                {
                    if (category.IsServers) category.Count = _servers != null ? _servers.Count : 0;
                    else if (category.IsScreenshots)
                        category.Count = CountScreenshotImages(Path.Combine(GetVersionGameDir(), category.Dir));
                    else
                    {
                        string dir = Path.Combine(GetVersionGameDir(), category.Dir);
                        int count = CountChildEntries(dir);
                        if (string.Equals(category.Dir, "logs", StringComparison.OrdinalIgnoreCase) &&
                            Directory.Exists(Path.Combine(dir, "telemetry")))
                            count = Math.Max(0, count - 1);
                        category.Count = count;
                    }
                }
                catch { category.Count = 0; }
            }
        }

        private static int CountScreenshotImages(string dir)
        {
            try
            {
                if (!Directory.Exists(dir)) return 0;
                int count = 0;
                foreach (string file in Directory.GetFiles(dir))
                {
                    string ext = Path.GetExtension(file).ToLowerInvariant();
                    if (ext == ".png" || ext == ".jpg" || ext == ".jpeg" ||
                        ext == ".bmp" || ext == ".gif" || ext == ".tif" || ext == ".tiff")
                        count++;
                }
                return count;
            }
            catch { return 0; }
        }

        private void OnScreenshotsLoaded(int count)
        {
            var category = CategoryList.SelectedItem as Category;
            if (category == null || !category.IsScreenshots) return;
            if (CategorySubtitle != null)
                CategorySubtitle.Text = F(
                    Loc("共 {0} 张截图 · 双击预览 · 滚轮缩放",
                        "{0} screenshot(s) · double-click to preview · scroll to zoom",
                        "共 {0} 張截圖 · 雙擊預覽 · 滾輪縮放"), count);
            category.Count = count;
        }

        private static string F(string format, params object[] args)
        {
            try { return string.Format(format, args); }
            catch { return format; }
        }

        // ---------- 右键菜单 ----------

        private void AttachContextMenus()
        {
            try
            {
                EntryList.ContextMenu = CreateStyledContextMenu();
                EntryList.ContextMenuOpening += EntryList_ContextMenuOpening;
                RootArea.ContextMenu = CreateStyledContextMenu();
                RootArea.ContextMenuOpening += RootArea_ContextMenuOpening;
            }
            catch (Exception ex) { App.AppLog.RecordCaught(ex, "VersionSettingsView.AttachContextMenus"); }
        }

        private static ContextMenu CreateStyledContextMenu()
        {
            var menu = new ContextMenu();
            try
            {
                var style = Application.Current != null
                    ? Application.Current.TryFindResource("ModernContextMenuStyle") as Style : null;
                if (style != null) menu.Style = style;
            }
            catch (Exception ex) { App.AppLog.RecordCaught(ex, "VersionSettingsView.CreateStyledContextMenu"); }
            return menu;
        }

        private static void StyleMenuItem(MenuItem item)
        {
            if (item == null) return;
            try
            {
                var style = Application.Current != null
                    ? Application.Current.TryFindResource("ModernMenuItemStyle") as Style : null;
                if (style != null) item.Style = style;
            }
            catch (Exception ex) { App.AppLog.RecordCaught(ex, "VersionSettingsView.StyleMenuItem"); }
        }

        private static void AddMenuSeparator(ItemsControl menu)
        {
            var separator = new Separator();
            try
            {
                var style = Application.Current != null
                    ? Application.Current.TryFindResource("ModernMenuSeparatorStyle") as Style : null;
                if (style != null) separator.Style = style;
            }
            catch { }
            menu.Items.Add(separator);
        }

        private Entry GetEntryFromSource(object source)
        {
            DependencyObject d = source as DependencyObject ?? Mouse.DirectlyOver as DependencyObject;
            while (d != null && !(d is ListBoxItem))
                d = VisualTreeHelper.GetParent(d);
            var item = d as ListBoxItem;
            return item != null ? item.DataContext as Entry : null;
        }

        private void EntryList_ContextMenuOpening(object sender, ContextMenuEventArgs e)
        {
            try
            {
                var menu = EntryList.ContextMenu;
                if (menu == null) return;
                menu.Items.Clear();
                var entry = GetEntryFromSource(e.OriginalSource);
                if (entry != null) PopulateEntryMenu(menu, entry);
                else PopulatePasteMenu(menu);
            }
            catch (Exception ex) { App.AppLog.RecordCaught(ex, "VersionSettingsView.EntryList_ContextMenuOpening"); }
        }

        private void RootArea_ContextMenuOpening(object sender, ContextMenuEventArgs e)
        {
            try
            {
                var menu = RootArea.ContextMenu;
                if (menu == null) return;
                menu.Items.Clear();
                PopulatePasteMenu(menu);
            }
            catch (Exception ex) { App.AppLog.RecordCaught(ex, "VersionSettingsView.RootArea_ContextMenuOpening"); }
        }

        private static MenuItem AddMenuItem(ItemsControl menu, string header, Action click, bool enabled = true)
        {
            var item = new MenuItem { Header = header, IsEnabled = enabled };
            StyleMenuItem(item);
            if (enabled && click != null)
                item.Click += (s, a) => { try { click(); } catch (Exception ex) { App.AppLog.RecordCaught(ex, "VersionSettingsView 菜单操作: " + header); } };
            menu.Items.Add(item);
            return item;
        }

        private bool HasCopiedSave
        {
            get { return !string.IsNullOrEmpty(_copiedSavePath) && Directory.Exists(_copiedSavePath); }
        }

        private void PopulatePasteMenu(ItemsControl menu)
        {
            bool has = HasCopiedSave;
            var item = new MenuItem
            {
                Header = has
                    ? F(Loc("粘贴存档「{0}」", "Paste Save \"{0}\"", "貼上存檔「{0}」"), _copiedSaveName)
                    : Loc("粘贴存档（剪贴板为空）", "Paste Save (clipboard empty)", "貼上存檔（剪貼簿為空）"),
                IsEnabled = has,
            };
            StyleMenuItem(item);
            if (has)
            {
                item.ToolTip = F(Loc("来源版本：{0}", "From version: {0}", "來源版本：{0}"), _copiedSaveVersion);
                item.Click += (s, a) => { try { PasteCopiedSave(); } catch (Exception ex) { App.AppLog.RecordCaught(ex, "VersionSettingsView.PasteCopiedSave"); } };
            }
            menu.Items.Add(item);
            if (has)
            {
                var forget = AddMenuItem(menu, Loc("清除剪贴板中的存档", "Clear copied save", "清除剪貼簿中的存檔"), () =>
                {
                    _copiedSavePath = null; _copiedSaveName = null; _copiedSaveVersion = null;
                    SetStatus(Loc("已清除保存的存档剪贴板。", "Copied save was cleared.", "已清除複製的存檔。"));
                });
            }
            AddMenuSeparator(menu);
            var category = CategoryList.SelectedItem as Category;
            if (category != null && string.Equals(category.Dir, "logs", StringComparison.OrdinalIgnoreCase))
            {
                AddMenuItem(menu, Loc("清理日志（保留遥测记录）", "Clear Logs (keep telemetry)", "清理日誌（保留遙測記錄）"),
                    CleanupCurrentCategory);
                AddMenuSeparator(menu);
            }
            else if (category != null && string.Equals(category.Dir, "crash-reports", StringComparison.OrdinalIgnoreCase))
            {
                AddMenuItem(menu, Loc("清理崩溃报告", "Clear Crash Reports", "清理崩潰報告"), CleanupCurrentCategory);
                AddMenuSeparator(menu);
            }
            AddMenuItem(menu, Loc("刷新此目录", "Refresh", "重新整理"), Refresh);
        }

        private void PopulateEntryMenu(ItemsControl menu, Entry entry)
        {
            var category = CategoryList.SelectedItem as Category;
            string categoryDir = category != null ? category.Dir : "";

            if (category != null && category.IsServers) return;
            if (string.Equals(categoryDir, "saves", StringComparison.OrdinalIgnoreCase) && entry.IsDirectory)
            {
                AddMenuItem(menu, Loc("编辑存档 NBT", "Edit Save NBT", "編輯存檔 NBT"), () => OpenSaveNbtEditor(entry));
                AddMenuItem(menu, Loc("复制存档", "Copy Save", "複製存檔"), () => CopySaveEntry(entry));
                AddMenuSeparator(menu);
            }
            if (string.Equals(categoryDir, "mods", StringComparison.OrdinalIgnoreCase) && !entry.IsDirectory)
            {
                bool disabled = entry.Name.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase);
                AddMenuItem(menu, disabled ? Loc("启用此模组", "Enable Mod", "啟用此模組")
                                           : Loc("禁用此模组", "Disable Mod", "停用此模組"),
                    () => ToggleMod(entry));
                AddMenuSeparator(menu);
            }

            AddMenuItem(menu, Loc("打开所在位置", "Show in Explorer", "開啟所在位置"), () => OpenEntryLocation(entry));
            if (entry.IsDirectory)
                AddMenuItem(menu, Loc("打开文件夹", "Open Folder", "開啟資料夾"), () => OpenDirectory(entry.FullPath));
            AddMenuItem(menu, Loc("重命名", "Rename", "重新命名"), () => RenameEntry(entry));
            AddMenuItem(menu, Loc("复制完整路径", "Copy Full Path", "複製完整路徑"), () => CopyEntryPath(entry));
            AddMenuSeparator(menu);
            var delete = new MenuItem { Header = Loc("删除", "Delete", "刪除"), Foreground = HexBrush("#DC2626") };
            StyleMenuItem(delete);
            delete.Click += (s, a) => { try { DeleteEntry(entry); } catch (Exception ex) { App.AppLog.RecordCaught(ex, "VersionSettingsView.DeleteEntry"); } };
            menu.Items.Add(delete);
        }

        private void CopySaveEntry(Entry entry)
        {
            if (entry == null || !entry.IsDirectory || !Directory.Exists(entry.FullPath)) return;
            _copiedSavePath = entry.FullPath;
            _copiedSaveName = entry.Name;
            _copiedSaveVersion = _versionName;
            string msg = F(Loc("已复制存档「{0}」。切换到其他版本后，在空白处右键选择「粘贴存档」。",
                "Copied save \"{0}\". Open another version and right-click a blank area to paste.",
                "已複製存檔「{0}」。切換到其他版本後，在空白處右鍵選擇「貼上存檔」。"), entry.Name);
            SetStatus(msg);
            App.AppLog.recordLog(App.AppLog.LogLevel.Info, "[VersionSettings] 复制存档: " + entry.FullPath);
        }

        private void OpenSaveNbtEditor(Entry entry)
        {
            if (entry == null || !entry.IsDirectory) return;
            if (SaveEditorView == null) return;
            SaveEditorView.ShowSave(entry.Name, entry.FullPath);
            UiTransition.PlaySlideIn(SaveEditorView, 24, 0, 220);
        }

        private void SaveEditorView_BackRequested(object sender, EventArgs e)
        {
            try
            {
                UiTransition.CollapseAnimated(SaveEditorView, 24, 0, 180, () =>
                {
                    try { Refresh(); } catch (Exception ex) { App.AppLog.RecordCaught(ex, "VersionSettingsView 返回存档列表刷新失败"); }
                });
            }
            catch (Exception ex) { App.AppLog.RecordCaught(ex, "VersionSettingsView.SaveEditorView_BackRequested"); }
        }

        private void SaveEditorView_Saved(object sender, EventArgs e)
        {
            try { Refresh(); }
            catch (Exception ex) { App.AppLog.RecordCaught(ex, "VersionSettingsView.SaveEditorView_Saved"); }
        }

        private void PasteCopiedSave()
        {
            if (!HasCopiedSave)
            {
                EmbeddedDialogHost.ShowMessage(Loc("粘贴存档", "Paste Save", "貼上存檔"),
                    Loc("剪贴板里没有存档。请先在存档列表右键一个存档选择「复制存档」。",
                        "Clipboard has no save. Right-click a save and choose Copy Save first.",
                        "剪貼簿裡沒有存檔。請先在存檔列表右鍵一個存檔選擇「複製存檔」。"));
                return;
            }
            string source = _copiedSavePath;
            string name = _copiedSaveName;
            if (string.IsNullOrEmpty(name)) name = Path.GetFileName(source.TrimEnd('\\', '/'));
            string savesRoot = Path.Combine(GetVersionGameDir(), "saves");
            Directory.CreateDirectory(savesRoot);
            string dest = Path.Combine(savesRoot, name);
            if (string.Equals(Path.GetFullPath(source), Path.GetFullPath(dest), StringComparison.OrdinalIgnoreCase))
            {
                EmbeddedDialogHost.ShowMessage(Loc("粘贴存档", "Paste Save", "貼上存檔"),
                    Loc("不能把存档粘贴回它自己。请切换到其他版本，或在同一版本中先复制一份。",
                        "You cannot paste a save onto itself. Switch versions or duplicate it first.",
                        "不能把存檔貼回它自己。請切換到其他版本，或在同一版本中先複製一份。"));
                return;
            }

            bool overwrite = false;
            if (Directory.Exists(dest) || File.Exists(dest))
            {
                string choice = EmbeddedDialogHost.ShowThreeWay(
                    Loc("粘贴存档", "Paste Save", "貼上存檔"),
                    F(Loc("当前版本已存在同名存档「{0}」，请选择处理方式。",
                        "A save named \"{0}\" already exists in this version. What would you like to do?",
                        "目前版本已存在同名存檔「{0}」，請選擇處理方式。"), name),
                    Loc("覆盖", "Overwrite", "覆蓋"),
                    Loc("保留两份", "Keep Both", "保留兩份"),
                    Loc("取消", "Cancel", "取消"));
                if (string.IsNullOrEmpty(choice) || choice == "cancel") return;
                if (choice == "primary")
                {
                    overwrite = true;
                    if (Directory.Exists(dest)) Directory.Delete(dest, true);
                    else File.Delete(dest);
                }
                else if (choice == "secondary")
                {
                    string baseName = name;
                    int n = 2;
                    do { dest = Path.Combine(savesRoot, baseName + " (" + n++ + ")"); }
                    while (Directory.Exists(dest) || File.Exists(dest));
                }
            }

            CopyDirectoryRecursive(source, dest);
            App.AppLog.recordLog(App.AppLog.LogLevel.Info,
                "[VersionSettings] 粘贴存档: " + source + " -> " + dest + (overwrite ? " (覆盖)" : ""));
            var savesCat = _categories.FirstOrDefault(c => string.Equals(c.Dir, "saves", StringComparison.OrdinalIgnoreCase));
            if (savesCat != null && !ReferenceEquals(CategoryList.SelectedItem, savesCat))
                CategoryList.SelectedItem = savesCat;
            else
                Refresh();
            SetStatus(F(Loc("已粘贴存档「{0}」。", "Pasted save \"{0}\".", "已貼上存檔「{0}」。"),
                Path.GetFileName(dest)));
        }

        private static void CopyDirectoryRecursive(string src, string dst)
        {
            Directory.CreateDirectory(dst);
            foreach (var file in Directory.GetFiles(src))
                File.Copy(file, Path.Combine(dst, Path.GetFileName(file)), true);
            foreach (var sub in Directory.GetDirectories(src))
            {
                try
                {
                    if ((File.GetAttributes(sub) & FileAttributes.ReparsePoint) != 0) continue;
                }
                catch { continue; }
                CopyDirectoryRecursive(sub, Path.Combine(dst, Path.GetFileName(sub)));
            }
        }

        private void OpenEntryLocation(Entry entry)
        {
            try
            {
                if (entry == null || string.IsNullOrEmpty(entry.FullPath)) return;
                if (entry.IsDirectory) OpenDirectory(entry.FullPath);
                else if (File.Exists(entry.FullPath) || Directory.Exists(entry.FullPath))
                    Process.Start("explorer.exe", "/select,\"" + entry.FullPath + "\"");
            }
            catch (Exception ex)
            {
                App.AppLog.RecordCaught(ex, "VersionSettingsView.OpenEntryLocation");
                SetStatus(Loc("打开位置失败：", "Cannot open location: ", "開啟位置失敗：") + ex.Message);
            }
        }

        private void OpenDirectory(string path)
        {
            try { Process.Start("explorer.exe", "\"" + path + "\""); }
            catch (Exception ex)
            {
                App.AppLog.RecordCaught(ex, "VersionSettingsView.OpenDirectory");
                SetStatus(Loc("打开文件夹失败：", "Cannot open folder: ", "開啟資料夾失敗：") + ex.Message);
            }
        }

        private void CopyEntryPath(Entry entry)
        {
            try
            {
                Clipboard.SetText(entry.FullPath ?? "");
                SetStatus(Loc("已复制路径：", "Path copied: ", "已複製路徑：") + entry.FullPath);
            }
            catch (Exception ex)
            {
                App.AppLog.RecordCaught(ex, "VersionSettingsView.CopyEntryPath");
            }
        }

        private void ToggleMod(Entry entry)
        {
            if (entry == null || entry.IsDirectory) return;
            bool disabled = entry.Name.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase);
            string newPath = disabled
                ? entry.FullPath.Substring(0, entry.FullPath.Length - ".disabled".Length)
                : entry.FullPath + ".disabled";
            if (File.Exists(newPath) || Directory.Exists(newPath))
            {
                EmbeddedDialogHost.ShowMessage(Loc("模组", "Mod", "模組"),
                    Loc("目标文件已存在：\n", "Target file already exists:\n", "目標檔案已存在：\n") + newPath);
                return;
            }
            if (disabled) File.Move(entry.FullPath, newPath);
            else File.Move(entry.FullPath, newPath);
            Refresh();
            SetStatus(disabled
                ? F(Loc("已启用模组「{0}」。", "Enabled mod \"{0}\".", "已啟用模組「{0}」。"), entry.Name.Substring(0, entry.Name.Length - ".disabled".Length))
                : F(Loc("已禁用模组「{0}」。", "Disabled mod \"{0}\".", "已停用模組「{0}」。"), entry.Name));
        }

        private void DeleteEntry(Entry entry)
        {
            if (entry == null) return;
            bool ok = EmbeddedDialogHost.Confirm(
                Loc("删除条目", "Delete Item", "刪除項目"),
                F(Loc("确定永久删除「{0}」吗？\n\n{1}\n\n此操作不可撤销。",
                    "Permanently delete \"{0}\"?\n\n{1}\n\nThis cannot be undone.",
                    "確定永久刪除「{0}」嗎？\n\n{1}\n\n此操作無法復原。"), entry.Name, entry.FullPath));
            if (!ok) return;
            try
            {
                if (entry.IsDirectory) Directory.Delete(entry.FullPath, true);
                else File.Delete(entry.FullPath);
                App.AppLog.recordLog(App.AppLog.LogLevel.Info, "[VersionSettings] 已删除: " + entry.FullPath);
                Refresh();
                SetStatus(F(Loc("已删除「{0}」。", "Deleted \"{0}\".", "已刪除「{0}」。"), entry.Name));
            }
            catch (Exception ex)
            {
                App.AppLog.RecordCaught(ex, "VersionSettingsView.DeleteEntry");
                EmbeddedDialogHost.ShowMessage(Loc("删除条目", "Delete Item", "刪除項目"),
                    Loc("删除失败：\n", "Delete failed:\n", "刪除失敗：\n") + ex.Message);
            }
        }

        private static string ShowInputDialog(string title, string hint, string initial)
        {
            var box = new TextBox
            {
                Text = initial ?? "",
                Height = 36,
                FontSize = 13,
                Margin = new Thickness(0, 8, 0, 0),
                VerticalContentAlignment = VerticalAlignment.Center,
                Padding = new Thickness(8, 0, 8, 0),
            };
            var style = Application.Current.TryFindResource("InputTextBoxStyle") as Style;
            if (style != null) box.Style = style;
            box.Loaded += (s, e) => { try { box.Focus(); box.SelectAll(); } catch { } };
            var panel = new StackPanel { Width = 390 };
            panel.Children.Add(new TextBlock
            {
                Text = hint,
                FontSize = 12,
                Foreground = HexBrush("#555555"),
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 19,
            });
            panel.Children.Add(box);
            bool? ok = EmbeddedDialogHost.ShowContent(title, panel, Loc("确定", "OK"), Loc("取消", "Cancel"));
            return ok == true ? (box.Text ?? "").Trim() : null;
        }

        private void RenameEntry(Entry entry)
        {
            if (entry == null) return;
            string newName = ShowInputDialog(Loc("重命名", "Rename", "重新命名"),
                Loc("输入新的名称：", "Enter a new name:", "輸入新的名稱："), entry.Name);
            if (newName == null || string.Equals(newName, entry.Name, StringComparison.Ordinal)) return;
            var currentCategory = CategoryList.SelectedItem as Category;
            if (currentCategory != null && currentCategory.IsServers) return;
            if (currentCategory != null &&
                string.Equals(currentCategory.Dir, "saves", StringComparison.OrdinalIgnoreCase) &&
                entry.IsDirectory)
            {
                RenameSaveEntry(entry, newName);
                return;
            }
            if (string.IsNullOrEmpty(newName) || newName == "." || newName == ".." ||
                newName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            {
                EmbeddedDialogHost.ShowMessage(Loc("重命名", "Rename", "重新命名"),
                    Loc("名称无效，包含 Windows 不允许的字符。", "Invalid name: it contains characters not allowed on Windows.",
                        "名稱無效，包含 Windows 不允許的字元。"));
                return;
            }
            string dir = Path.GetDirectoryName(entry.FullPath);
            string dest = Path.Combine(dir ?? "", newName);
            if (File.Exists(dest) || Directory.Exists(dest))
            {
                EmbeddedDialogHost.ShowMessage(Loc("重命名", "Rename", "重新命名"),
                    Loc("已存在同名条目。", "An item with this name already exists.", "已存在同名項目。"));
                return;
            }
            try
            {
                if (entry.IsDirectory) Directory.Move(entry.FullPath, dest);
                else File.Move(entry.FullPath, dest);
                Refresh();
                SetStatus(F(Loc("已重命名为「{0}」。", "Renamed to \"{0}\".", "已重新命名為「{0}」。"), newName));
            }
            catch (Exception ex)
            {
                App.AppLog.RecordCaught(ex, "VersionSettingsView.RenameEntry");
                EmbeddedDialogHost.ShowMessage(Loc("重命名", "Rename", "重新命名"),
                    Loc("重命名失败：\n", "Rename failed:\n", "重新命名失敗：\n") + ex.Message);
            }
        }

        /// <summary>存档条目的重命名：文件夹、level.dat、level.dat_old 必须同步。</summary>
        private void RenameSaveEntry(Entry entry, string newDisplayName)
        {
            try
            {
                string folderName = SaveWorldRename.SanitizeFolderName(newDisplayName);
                if (string.Equals(folderName, entry.Name, StringComparison.Ordinal)) return;
                if (!File.Exists(Path.Combine(entry.FullPath, "level.dat")))
                {
                    EmbeddedDialogHost.ShowMessage(Loc("重命名存档", "Rename Save", "重新命名存檔"),
                        Loc("这个文件夹里没有 level.dat，不是有效的存档。", "This folder has no level.dat and is not a valid save.",
                            "這個資料夾裡沒有 level.dat，不是有效的存檔。"));
                    return;
                }
                string newPath = SaveWorldRename.RenameSave(entry.FullPath, folderName);
                string newFolder = Path.GetFileName(newPath.TrimEnd('\\', '/'));
                Refresh();
                var target = _allEntries.FirstOrDefault(e => string.Equals(e.Name, newFolder, StringComparison.OrdinalIgnoreCase));
                if (target != null) EntryList.SelectedItem = target;
                SetStatus(F(Loc("已重命名为「{0}」：存档文件夹、level.dat、level.dat_old / level.dat.old 已同步更新。",
                    "Renamed to \"{0}\": folder, level.dat and level.dat_old / level.dat.old were updated together.",
                    "已重新命名為「{0}」：存檔資料夾、level.dat、level.dat_old / level.dat.old 已同步更新。"), newFolder));
                App.AppLog.recordLog(App.AppLog.LogLevel.Info,
                    "[VersionSettings] 存档重命名同步完成: " + entry.Name + " -> " + newFolder);
            }
            catch (Exception ex)
            {
                App.AppLog.RecordCaught(ex, "VersionSettingsView.RenameSaveEntry");
                EmbeddedDialogHost.ShowMessage(Loc("重命名存档", "Rename Save", "重新命名存檔"),
                    Loc("重命名存档失败：\n", "Rename save failed:\n", "重新命名存檔失敗：\n") + ex.Message);
            }
        }

        private void UpdateCleanupButtonState(Category category, int itemCount)
        {
            if (CleanupButton == null) return;
            bool isLogs = category != null &&
                string.Equals(category.Dir, "logs", StringComparison.OrdinalIgnoreCase);
            bool isCrash = category != null &&
                string.Equals(category.Dir, "crash-reports", StringComparison.OrdinalIgnoreCase);
            bool show = !isServers(category) && (isLogs || isCrash);
            CleanupButton.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            CleanupButton.IsEnabled = show && itemCount > 0;
            if (isLogs)
            {
                CleanupButton.Content = Loc("清理日志", "Clear Logs", "清理日誌");
                CleanupButton.ToolTip = Loc("清理当前版本的普通日志（保留 telemetry 遥测记录）",
                    "Clear normal logs for this version (keeps telemetry)", "清理目前版本的普通日誌（保留 telemetry 遙測記錄）");
            }
            else if (isCrash)
            {
                CleanupButton.Content = Loc("清理崩溃报告", "Clear Crash Reports", "清理崩潰報告");
                CleanupButton.ToolTip = Loc("清理当前版本的崩溃报告", "Clear crash reports for this version", "清理目前版本的崩潰報告");
            }
        }

        private static bool isServers(Category category)
        {
            return category != null && category.IsServers;
        }

        private void CleanupButton_Click(object sender, RoutedEventArgs e)
        {
            try { CleanupCurrentCategory(); }
            catch (Exception ex)
            {
                App.AppLog.RecordCaught(ex, "VersionSettingsView.CleanupButton_Click");
                EmbeddedDialogHost.ShowMessage(Loc("清理", "Clean", "清理"), ex.Message);
            }
        }

        private void CleanupCurrentCategory()
        {
            var category = CategoryList.SelectedItem as Category;
            if (category == null) return;
            bool isLogs = string.Equals(category.Dir, "logs", StringComparison.OrdinalIgnoreCase);
            bool isCrash = string.Equals(category.Dir, "crash-reports", StringComparison.OrdinalIgnoreCase);
            if (!isLogs && !isCrash) return;

            string root = GetCurrentDir();
            if (!Directory.Exists(root))
            {
                EmbeddedDialogHost.ShowMessage(isLogs ? Loc("清理日志", "Clear Logs", "清理日誌") : Loc("清理崩溃报告", "Clear Crash Reports", "清理崩潰報告"),
                    Loc("目录不存在。", "The folder does not exist.", "目錄不存在。"));
                return;
            }
            var targets = new List<string>();
            foreach (var path in Directory.GetFileSystemEntries(root))
            {
                // telemetry 是独立的遥测记录入口，清理普通日志时绝不删除。
                if (isLogs && string.Equals(Path.GetFileName(path), "telemetry", StringComparison.OrdinalIgnoreCase))
                    continue;
                targets.Add(path);
            }
            if (targets.Count == 0)
            {
                EmbeddedDialogHost.ShowMessage(isLogs ? Loc("清理日志", "Clear Logs", "清理日誌") : Loc("清理崩溃报告", "Clear Crash Reports", "清理崩潰報告"),
                    Loc("当前没有可清理的日志。", "There are no logs to clear.", "目前沒有可清理的日誌。"));
                return;
            }

            long totalBytes = 0;
            foreach (var path in targets)
            {
                try { totalBytes += Directory.Exists(path) ? GetDirectorySize(path) : new FileInfo(path).Length; }
                catch { }
            }
            string title = isLogs ? Loc("清理日志", "Clear Logs", "清理日誌")
                : Loc("清理崩溃报告", "Clear Crash Reports", "清理崩潰報告");
            string message = F(Loc(
                "确定清理「{0}」里的{1}吗？\n\n将删除 {2} 个条目，预计释放 {3}。\n{4}\n\n此操作不可撤销。",
                "Clear {1} from \"{0}\"?\n\nDelete {2} items and free about {3}.\n{4}\n\nThis cannot be undone.",
                "確定清理「{0}」裡的{1}嗎？\n\n將刪除 {2} 個項目，預計釋放 {3}。\n{4}\n\n此操作無法復原。"),
                root, isLogs ? Loc("普通日志", "normal logs", "普通日誌") : Loc("崩溃报告", "crash reports", "崩潰報告"),
                targets.Count, FormatSize(totalBytes),
                isLogs ? Loc("telemetry 遥测记录会保留，不会被清理。", "Telemetry records are kept and will not be deleted.", "telemetry 遙測記錄會保留，不會被清理。")
                       : Loc("如果游戏正在运行，被占用的文件会被跳过。", "If the game is running, locked files will be skipped.", "如果遊戲正在執行，被佔用的檔案會被略過。"));
            if (!EmbeddedDialogHost.Confirm(title, message)) return;

            int deleted = 0, skipped = 0;
            long freed = 0;
            foreach (var path in targets)
            {
                try
                {
                    bool isDir = Directory.Exists(path);
                    long size = isDir ? GetDirectorySize(path) : (new FileInfo(path).Length);
                    if (isDir) Directory.Delete(path, true);
                    else File.Delete(path);
                    deleted++;
                    freed += size;
                }
                catch (Exception ex)
                {
                    skipped++;
                    App.AppLog.recordLog(App.AppLog.LogLevel.Warn,
                        "[VersionSettings] 清理日志项失败（可能正在使用）: " + path + " | " + ex.Message);
                }
            }

            App.AppLog.recordLog(App.AppLog.LogLevel.Info,
                "[VersionSettings] 清理 " + title + ": 删除 " + deleted + " 项，释放 " + FormatSize(freed) + "，跳过 " + skipped + " 项; 目录=" + root);
            Refresh();
            string summary = F(Loc("已清理 {0} 项，释放 {1}。", "Cleared {0} items, freed {1}.", "已清理 {0} 項，釋放 {1}。"),
                deleted, FormatSize(freed));
            if (skipped > 0)
                summary += F(Loc(" {0} 项可能被游戏占用，已跳过。", " {0} items were locked and skipped.", " {0} 項可能被遊戲佔用，已略過。"), skipped);
            if (isLogs)
                summary += Loc(" 已保留 telemetry 遥测记录。", " Telemetry records were kept.", " 已保留 telemetry 遙測記錄。");
            SetStatus(summary);
            EmbeddedDialogHost.ShowMessage(title, summary);
        }

        private void SetStatus(string text)
        {
            if (StatusText != null) StatusText.Text = text ?? "";
        }

        private void AddServer_Click(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            string name, ip;
            if (!ShowServerEditor(L("VersionSettings.AddServer"), "", "", out name, out ip))
                return;

            string error;
            if (!ServerListStore.Add(GetVersionGameDir(), name, ip, out error))
            {
                LanguageManager.ShowError("VersionSettings.ServerSaveFailed", error ?? "");
                return;
            }

            Refresh();
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Forms/VersionSettingsView.xaml.cs:257 AddServer_Click");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Forms/VersionSettingsView.xaml.cs:257 AddServer_Click");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Forms/VersionSettingsView.xaml.cs:257 AddServer_Click");
        }
    }
}

        private void ServerDelete_Click(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            var btn = sender as Button;
            var server = btn != null ? btn.DataContext as MultiplayerServer : null;
            if (server == null) return;

            string display = string.IsNullOrEmpty(server.Name) ? server.Ip : server.Name;
            string message = string.Format(L("VersionSettings.DeleteServerConfirm"), display);

            if (!EmbeddedDialogHost.Confirm(L("VersionSettings.DeleteServerTitle"), message))
                return;

            string error;
            if (!ServerListStore.Delete(GetVersionGameDir(), server.Index, out error))
            {
                LanguageManager.ShowError("VersionSettings.ServerDeleteFailed", error ?? "");
                return;
            }

            Refresh();
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Forms/VersionSettingsView.xaml.cs:273 ServerDelete_Click");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Forms/VersionSettingsView.xaml.cs:273 ServerDelete_Click");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Forms/VersionSettingsView.xaml.cs:273 ServerDelete_Click");
        }
    }
}

        /// <summary>
        /// 内嵌编辑/添加弹窗：两个输入框（服务器名称 / 服务器地址）。
        /// 用的是 EmbeddedDialogHost 的通用内容接口，以后别的页面也能照这个写法复用。
        /// </summary>
        private bool ShowServerEditor(string title, string initialName, string initialIp,
            out string newName, out string newIp)
        {
            newName = initialName ?? "";
            newIp = initialIp ?? "";

            var panel = new StackPanel { Width = 360 };

            panel.Children.Add(CreateFieldLabel(L("VersionSettings.ServerName")));
            var nameBox = CreateInputBox(initialName, 12);
            panel.Children.Add(nameBox);

            panel.Children.Add(CreateFieldLabel(L("VersionSettings.ServerAddress")));
            var ipBox = CreateInputBox(initialIp, 0);
            panel.Children.Add(ipBox);

            var ok = EmbeddedDialogHost.ShowContent(
                title, panel,
                L("Dialog.Ok"), L("Dialog.Cancel"));

            if (ok != true) return false;

            string name = (nameBox.Text ?? "").Trim();
            string ip = (ipBox.Text ?? "").Trim();

            if (name.Length == 0 || ip.Length == 0)
            {
                EmbeddedDialogHost.ShowMessage(
                    title,
                    L("VersionSettings.ServerFieldsRequired"));
                return false;
            }

            newName = name;
            newIp = ip;
            return true;
        }

        private static TextBlock CreateFieldLabel(string text)
        {
            return new TextBlock
            {
                Text = text,
                FontSize = 11,
                Foreground = new SolidColorBrush(Color.FromRgb(0x88, 0x88, 0x88)),
                Margin = new Thickness(0, 0, 0, 4),
            };
        }

        private static TextBox CreateInputBox(string value, double bottomMargin)
        {
            var box = new TextBox
            {
                Text = value ?? "",
                Height = 34,
                FontSize = 13,
                Padding = new Thickness(8, 0, 8, 0),
                VerticalContentAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 0, bottomMargin),
            };

            var style = Application.Current != null
                ? Application.Current.TryFindResource("InputTextBoxStyle") as Style
                : null;
            if (style != null) box.Style = style;

            return box;
        }

        private static string FormatSize(long bytes)
        {
            if (bytes < 1024) return bytes + " B";
            if (bytes < 1024L * 1024) return (bytes / 1024.0).ToString("F1") + " KB";
            if (bytes < 1024L * 1024 * 1024) return (bytes / 1024.0 / 1024).ToString("F1") + " MB";
            return (bytes / 1024.0 / 1024 / 1024).ToString("F2") + " GB";
        }

        private void OnLanguageChanged()
        {
            Dispatcher.Invoke(() =>
            {
                UpdateStaticTexts();
                BuildCategories();
                Refresh();
            });
        }

        private void CategoryList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            if (_suppress) return;
            Refresh();
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Forms/VersionSettingsView.xaml.cs:385 CategoryList_SelectionChanged");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Forms/VersionSettingsView.xaml.cs:385 CategoryList_SelectionChanged");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Forms/VersionSettingsView.xaml.cs:385 CategoryList_SelectionChanged");
        }
    }
}

        private void Refresh_Click(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            Refresh();
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Forms/VersionSettingsView.xaml.cs:391 Refresh_Click");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Forms/VersionSettingsView.xaml.cs:391 Refresh_Click");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Forms/VersionSettingsView.xaml.cs:391 Refresh_Click");
        }
    }
}

        private void Back_Click(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            BackRequested?.Invoke(this, EventArgs.Empty);
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Forms/VersionSettingsView.xaml.cs:396 Back_Click");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Forms/VersionSettingsView.xaml.cs:396 Back_Click");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Forms/VersionSettingsView.xaml.cs:396 Back_Click");
        }
    }
}

        private void OpenFolder_Click(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            var category = CategoryList.SelectedItem as Category;
            bool serverMode = category != null && category.IsServers;

            // 服务器分类打开的是游戏目录（servers.dat 所在处）
            string dir = serverMode ? GetVersionGameDir() : GetCurrentDir();

            try
            {
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                Process.Start("explorer.exe", "\"" + dir + "\"");
            }
            catch (Exception ex)
            {
                App.AppLog.recordLog(App.AppLog.LogLevel.Warn,
                    "[VersionSettings] 打开文件夹失败: " + ex.Message);
                LanguageManager.ShowError("VersionSettings.OpenFailed", ex.Message);
            }
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Forms/VersionSettingsView.xaml.cs:401 OpenFolder_Click");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Forms/VersionSettingsView.xaml.cs:401 OpenFolder_Click");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Forms/VersionSettingsView.xaml.cs:401 OpenFolder_Click");
        }
    }
}

        /// <summary>双击条目：文件夹用资源管理器打开，文件用系统默认程序打开。</summary>
        private void EntryList_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            var entry = EntryList.SelectedItem as Entry;
            if (entry == null) return;

            try
            {
                if (entry.IsDirectory)
                    Process.Start("explorer.exe", "\"" + entry.FullPath + "\"");
                else
                    Process.Start(entry.FullPath);
            }
            catch (Exception ex)
            {
                App.AppLog.recordLog(App.AppLog.LogLevel.Warn,
                    "[VersionSettings] 打开条目失败: " + ex.Message);
            }
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Forms/VersionSettingsView.xaml.cs:423 EntryList_MouseDoubleClick");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Forms/VersionSettingsView.xaml.cs:423 EntryList_MouseDoubleClick");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Forms/VersionSettingsView.xaml.cs:423 EntryList_MouseDoubleClick");
        }
    }
}
    }
}
