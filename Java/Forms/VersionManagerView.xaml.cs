using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages;
using Microsoft.Win32;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    /// <summary>
    /// 版本中心：卡片式列表 + 搜索筛选排序 + 右侧实例详情面板。
    /// 支持设为默认、启动、版本设置、重命名、复制、打开目录、导出 ZIP 备份和删除。
    /// </summary>
    public partial class VersionManagerView : UserControl
    {
        public event Action<string> DefaultRequested;
        public event Action<string, string> SettingsRequested;
        public event Action<string> LaunchRequested;
        public event Action RefreshRequested;
        public event Action ImportRequested;

        private class OptionItem
        {
            public string Key { get; set; }
            public string Label { get; set; }
            public override string ToString() { return Label; }
        }

        private class VersionStat
        {
            public string Name;
            public string FolderPath;
            public string Loader;
            public string McVersion;
            public string JavaText;
            public string Summary;
            public int ModCount;
            public int SaveCount;
            public int ResourcePackCount;
            public int ScreenshotCount;
            public long SizeBytes;
            public DateTime Modified;
            public bool Healthy;
        }

        public ObservableCollection<VersionManagerItem> VisibleItems { get; } =
            new ObservableCollection<VersionManagerItem>();

        private List<VersionInfo> _versions = new List<VersionInfo>();
        private List<VersionManagerItem> _allItems = new List<VersionManagerItem>();
        private bool _uiReady;
        private bool _suppressOptions;
        private bool _busy;
        private bool _repairRunning;
        private int _loadGeneration;
        private string _selectedName;
        private string _pendingSelectName;

        public VersionManagerView()
        {
            InitializeComponent();
            VersionListBox.ItemsSource = VisibleItems;
            _uiReady = true;
            ApplyLanguage();
            LanguageManager.LanguageChanged += OnLanguageChanged;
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

        // ===================== 与 LaunchView 的对接 =====================

        public void UpdateVersions(List<VersionInfo> versions)
        {
            _versions = versions != null ? new List<VersionInfo>(versions) : new List<VersionInfo>();
            if (_uiReady) _ = ReloadDetailsAsync();
        }

        /// <summary>每次进入版本中心时重新统计 Mod/存档/大小等详情。</summary>
        public void NotifyShown()
        {
            if (_uiReady && _versions.Count > 0) _ = ReloadDetailsAsync();
        }

        private void ApplyLanguage()
        {
            HubTitle.Text = Loc("版本中心", "Version Hub", "版本中心");
            HubSubtitle.Text = Loc("管理每个 Minecraft 实例的核心文件、模组、存档与启动偏好",
                "Manage every Minecraft instance's core files, mods, saves and launch preferences",
                "管理每個 Minecraft 實例的核心檔案、模組、存檔與啟動偏好");
            RefreshButton.Content = Loc("刷新", "Refresh", "重新整理");
            HeaderSettingsButton.Content = Loc("版本设置", "Version Settings", "版本設定");
            ImportButton.Content = Loc("导入版本", "Import Version", "匯入版本");
            SummaryTotalLabel.Text = Loc("版本总数", "Versions", "版本總數");
            SummaryModdedLabel.Text = Loc("加载器实例", "Modded", "載入器實例");
            SummarySizeLabel.Text = Loc("版本占用", "Version Size", "版本佔用");
            SummaryDefaultLabel.Text = Loc("当前默认版本", "Current Default", "目前預設版本");
            SearchPlaceholder.Text = Loc("搜索版本名、加载器或 Minecraft 版本...",
                "Search name, loader or Minecraft version...", "搜尋版本名稱、載入器或 Minecraft 版本...");
            EmptyTitle.Text = Loc("没有找到匹配的版本", "No matching versions", "找不到符合的版本");
            EmptySubtitle.Text = Loc("试试更换搜索词或筛选条件", "Try a different search or filter",
                "試試更換搜尋詞或篩選條件");
            ClearFiltersButton.Content = Loc("清除筛选", "Clear filters", "清除篩選");
            LoadingText.Text = Loc("正在读取版本详情...", "Reading version details...", "正在讀取版本詳情...");
            DetailEmptyText.Text = Loc("选择一个版本查看详情", "Select a version to inspect it",
                "選擇一個版本查看詳情");
            DetailDefaultBadgeText.Text = Loc("当前默认", "Default", "目前預設");
            DetailModsLabel.Text = Loc("模组", "Mods", "模組");
            DetailSavesLabel.Text = Loc("存档", "Saves", "存檔");
            DetailPacksLabel.Text = Loc("资源包", "Resource Packs", "資源包");
            DetailScreenshotsLabel.Text = Loc("截图", "Screenshots", "截圖");
            DetailMcLabel.Text = "Minecraft";
            DetailJavaLabel.Text = Loc("Java 要求", "Java", "Java 要求");
            DetailSizeLabel.Text = Loc("占用空间", "Size", "佔用空間");
            DetailModifiedLabel.Text = Loc("最近修改", "Modified", "最近修改");
            DetailPathLabel.Text = Loc("版本目录", "Folder", "版本目錄");
            LaunchButton.Content = Loc("启动此版本", "Launch this version", "啟動此版本");
            if (RepairButton != null)
                RepairButton.Content = Loc("一键补全文件", "Verify & Repair Files", "一鍵補全檔案");
            SettingsButton.Content = Loc("版本设置", "Version Settings", "版本設定");
            RenameButton.Content = Loc("重命名", "Rename", "重新命名");
            CloneButton.Content = Loc("复制版本", "Clone Version", "複製版本");
            OpenFolderButton.Content = Loc("打开目录", "Open Folder", "開啟目錄");
            ExportButton.Content = Loc("导出备份", "Export ZIP Backup", "匯出備份");
            DeleteButton.Content = Loc("删除版本", "Delete Version", "刪除版本");
            DetailTipText.Text = Loc(
                "删除仅移除版本目录，不会清理共享 libraries / assets。导出前请确认版本未在运行。",
                "Deleting removes only the version folder, not shared libraries/assets. Close the game before exporting.",
                "刪除僅移除版本目錄，不會清理共用 libraries / assets。匯出前請確認版本未在執行。");
            BuildOptions();
            if (_uiReady && _allItems.Count > 0)
            {
                _ = ReloadDetailsAsync();
            }
            UpdateSummary();
        }

        private void OnLanguageChanged()
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                try { ApplyLanguage(); }
                catch (Exception ex)
                {
                    App.AppLog.RecordCaught(ex, "VersionManagerView.OnLanguageChanged");
                }
            }));
        }

        private void BuildOptions()
        {
            string filterKey = (FilterBox.SelectedItem as OptionItem)?.Key ?? "all";
            string sortKey = (SortBox.SelectedItem as OptionItem)?.Key ?? "default";
            _suppressOptions = true;
            try
            {
                FilterBox.ItemsSource = new[]
                {
                    new OptionItem { Key = "all", Label = Loc("全部类型", "All types", "全部類型") },
                    new OptionItem { Key = "vanilla", Label = Loc("原版", "Vanilla", "原版") },
                    new OptionItem { Key = "modded", Label = Loc("加载器版本", "Modded", "載入器版本") },
                    new OptionItem { Key = "forge", Label = "Forge" },
                    new OptionItem { Key = "neoforge", Label = "NeoForge" },
                    new OptionItem { Key = "fabric", Label = "Fabric" },
                    new OptionItem { Key = "quilt", Label = "Quilt" },
                    new OptionItem { Key = "optifine", Label = "OptiFine" },
                    new OptionItem { Key = "other", Label = Loc("其他", "Other", "其他") },
                };
                SortBox.ItemsSource = new[]
                {
                    new OptionItem { Key = "default", Label = Loc("排序：默认优先", "Sort: Default first", "排序：預設優先") },
                    new OptionItem { Key = "name", Label = Loc("排序：名称", "Sort: Name", "排序：名稱") },
                    new OptionItem { Key = "modified", Label = Loc("排序：最近修改", "Sort: Recently modified", "排序：最近修改") },
                    new OptionItem { Key = "size", Label = Loc("排序：占用空间", "Sort: Size", "排序：佔用空間") },
                };
                SelectOption(FilterBox, filterKey, 0);
                SelectOption(SortBox, sortKey, 0);
            }
            finally { _suppressOptions = false; }
        }

        private static void SelectOption(ComboBox box, string key, int fallbackIndex)
        {
            var items = box.ItemsSource as OptionItem[];
            int index = 0;
            if (items != null)
            {
                for (int i = 0; i < items.Length; i++)
                    if (items[i].Key == key) { index = i; break; }
            }
            box.SelectedIndex = items != null && index < items.Length ? index : fallbackIndex;
        }

        // ===================== 数据加载 =====================

        private static bool SafeIsolationEnabled()
        {
            try { return SettingsManager.GetIsolationGameData(); }
            catch (Exception ex)
            {
                App.AppLog.RecordCaught(ex, "VersionManagerView 读取版本隔离设置失败");
                return true;
            }
        }

        private async Task ReloadDetailsAsync()
        {
            int generation = ++_loadGeneration;
            var snapshot = _versions.ToList();
            string gameDir = App.Config.GameDir;
            bool isolated = SafeIsolationEnabled();
            string currentDefault = App.Config.CurrentVersion;
            LoadingState.Visibility = Visibility.Visible;
            try
            {
                var stats = await Task.Run(() =>
                {
                    var list = new List<VersionStat>();
                    foreach (var v in snapshot)
                    {
                        try { list.Add(BuildStat(v, isolated, gameDir)); }
                        catch (Exception ex)
                        {
                            App.AppLog.RecordCaught(ex, "VersionManagerView 读取版本详情失败: " + v.Name);
                            list.Add(BuildFallbackStat(v));
                        }
                    }
                    return list;
                });
                if (generation != _loadGeneration) return;
                _allItems = stats.Select(s => CreateItem(s, currentDefault)).ToList();
                LoadingState.Visibility = Visibility.Collapsed;
                ApplyFilter(true);
            }
            catch (Exception ex)
            {
                App.AppLog.RecordCaught(ex, "VersionManagerView 加载版本详情失败");
                LoadingState.Visibility = Visibility.Collapsed;
            }
        }

        private static VersionStat BuildFallbackStat(VersionInfo v)
        {
            return new VersionStat
            {
                Name = v.Name ?? "",
                FolderPath = v.FolderPath,
                Loader = "Vanilla",
                McVersion = v.Name ?? "",
                JavaText = "—",
                Summary = v.Name ?? "",
                Healthy = !string.IsNullOrEmpty(v.JsonPath) && File.Exists(v.JsonPath) &&
                          !string.IsNullOrEmpty(v.JarPath) && File.Exists(v.JarPath),
            };
        }

        private static VersionStat BuildStat(VersionInfo v, bool isolated, string gameDir)
        {
            var stat = new VersionStat
            {
                Name = v.Name ?? "",
                FolderPath = v.FolderPath,
                Healthy = !string.IsNullOrEmpty(v.JsonPath) && File.Exists(v.JsonPath) &&
                          !string.IsNullOrEmpty(v.JarPath) && File.Exists(v.JarPath),
            };

            string jsonText = "";
            Dictionary<string, object> root = null;
            try
            {
                if (!string.IsNullOrEmpty(v.JsonPath) && File.Exists(v.JsonPath))
                {
                    jsonText = File.ReadAllText(v.JsonPath);
                    var ser = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
                    root = ser.Deserialize<Dictionary<string, object>>(jsonText);
                }
            }
            catch (Exception ex)
            {
                App.AppLog.RecordCaught(ex, "VersionManagerView 解析版本 JSON 失败: " + v.JsonPath);
            }

            stat.Loader = DetectLoader(v.Name, jsonText);
            stat.McVersion = ResolveMcVersion(v.Name, stat.Loader, root);
            int javaMajor = ReadJavaMajor(root, stat.McVersion);
            stat.JavaText = javaMajor > 0 ? "Java " + javaMajor : "—";

            string dataDir = isolated ? v.FolderPath : gameDir;
            stat.ModCount = CountFiles(Path.Combine(dataDir, "mods"));
            stat.SaveCount = CountDirectories(Path.Combine(dataDir, "saves"));
            stat.ResourcePackCount = CountEntries(Path.Combine(dataDir, "resourcepacks"));
            stat.ScreenshotCount = CountFiles(Path.Combine(dataDir, "screenshots"));
            stat.SizeBytes = GetDirectorySize(v.FolderPath);
            try
            {
                stat.Modified = Directory.Exists(v.FolderPath)
                    ? Directory.GetLastWriteTime(v.FolderPath)
                    : (File.Exists(v.JsonPath) ? File.GetLastWriteTime(v.JsonPath) : DateTime.MinValue);
            }
            catch { stat.Modified = DateTime.MinValue; }

            var parts = new List<string>();
            parts.Add("Minecraft " + (stat.McVersion == "—" ? stat.Name : stat.McVersion));
            parts.Add(stat.Loader == "Vanilla" ? Loc("原版", "Vanilla") : stat.Loader);
            if (stat.ModCount > 0) parts.Add(stat.ModCount + " Mod");
            if (stat.SaveCount > 0) parts.Add(stat.SaveCount + " " + Loc("存档", "saves"));
            stat.Summary = string.Join(" · ", parts);
            return stat;
        }

        private static string GetStr(Dictionary<string, object> d, string key)
        {
            if (d == null || !d.ContainsKey(key) || d[key] == null) return null;
            return Convert.ToString(d[key]);
        }

        private static string DetectLoader(string name, string jsonText)
        {
            string n = (name ?? "").ToLowerInvariant();
            string j = (jsonText ?? "").ToLowerInvariant();
            if (n.Contains("legacyfabric") || j.Contains("legacyfabric")) return "LegacyFabric";
            if (n.Contains("neoforge") || j.Contains("net.neoforged")) return "NeoForge";
            if (n.Contains("quilt") || j.Contains("org.quiltmc")) return "Quilt";
            if (n.Contains("fabric") || j.Contains("net.fabricmc")) return "Fabric";
            if (n.Contains("labymod") || j.Contains("labymod")) return "LabyMod";
            if (n.Contains("liteloader")) return "LiteLoader";
            if (n.Contains("forge") || j.Contains("net.minecraftforge")) return "Forge";
            if (n.Contains("optifine") || j.Contains("optifine")) return "OptiFine";
            if (j.Contains("net.neoforged")) return "NeoForge";
            return "Vanilla";
        }

        private static readonly Regex VersionNumberRegex =
            new Regex(@"\d+\.\d+(?:\.\d+)?", RegexOptions.Compiled);

        private static string ResolveMcVersion(string name, string loader, Dictionary<string, object> root)
        {
            string inherits = GetStr(root, "inheritsFrom");
            if (!string.IsNullOrEmpty(inherits)) return inherits;
            string n = name ?? "";
            var matches = VersionNumberRegex.Matches(n);
            if (matches.Count == 0)
                return loader == "Vanilla" ? n : "—";

            if (loader == "Fabric" || loader == "Quilt" || loader == "LegacyFabric")
                return matches[matches.Count - 1].Value;

            if (loader == "NeoForge")
            {
                string[] parts = matches[0].Value.Split('.');
                if (parts.Length >= 2)
                {
                    int first;
                    if (int.TryParse(parts[0], out first))
                    {
                        // 1.21.1 对应 NeoForge 21.1.x；新式年份版本 26.4.1.x 直接取前三段。
                        if (first >= 23)
                            return string.Join(".", parts.Take(3).ToArray());
                        if (first >= 20 && first <= 30 && parts.Length == 3)
                            return "1." + parts[0] + "." + parts[1];
                        return string.Join(".", parts.Take(3).ToArray());
                    }
                }
            }

            if (loader == "LabyMod")
            {
                foreach (Match m in matches)
                {
                    if (m.Value.StartsWith("1.", StringComparison.Ordinal) || m.Value.StartsWith("26.", StringComparison.Ordinal))
                        return m.Value;
                }
            }

            return matches[0].Value;
        }

        private static int ReadJavaMajor(Dictionary<string, object> root, string mcVersion)
        {
            try
            {
                if (root != null && root.ContainsKey("javaVersion"))
                {
                    var jv = root["javaVersion"] as Dictionary<string, object>;
                    if (jv != null && jv.ContainsKey("majorVersion"))
                    {
                        int major;
                        if (int.TryParse(Convert.ToString(jv["majorVersion"]), out major))
                            return major;
                    }
                }
            }
            catch { }
            try
            {
                if (string.IsNullOrEmpty(mcVersion) || mcVersion == "—") return 0;
                if (mcVersion.StartsWith("26.") || mcVersion.StartsWith("25."))
                    return 21;
                var ver = Version.Parse(mcVersion);
                if (ver.Major == 1)
                {
                    if (ver.Minor >= 20 && ver.Build >= 5) return 21;
                    if (ver.Minor >= 17) return 17;
                    if (ver.Minor >= 1) return 8;
                }
            }
            catch { }
            return 0;
        }

        private static int CountFiles(string dir)
        {
            try { return Directory.Exists(dir) ? Directory.GetFiles(dir).Length : 0; }
            catch { return 0; }
        }

        private static int CountDirectories(string dir)
        {
            try { return Directory.Exists(dir) ? Directory.GetDirectories(dir).Length : 0; }
            catch { return 0; }
        }

        private static int CountEntries(string dir)
        {
            try { return Directory.Exists(dir) ? Directory.GetFileSystemEntries(dir).Length : 0; }
            catch { return 0; }
        }

        private static long GetDirectorySize(string dir)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return 0;
            long total = 0;
            try
            {
                foreach (var file in Directory.GetFiles(dir))
                {
                    try { total += new FileInfo(file).Length; } catch { }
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

        private static string FormatSize(long bytes)
        {
            if (bytes >= 1024L * 1024 * 1024) return (bytes / 1024.0 / 1024 / 1024).ToString("0.##") + " GB";
            if (bytes >= 1024L * 1024) return (bytes / 1024.0 / 1024).ToString("0.##") + " MB";
            if (bytes >= 1024) return (bytes / 1024.0).ToString("0.#") + " KB";
            return bytes + " B";
        }

        private static void GetLoaderColors(string loader, out Brush accent, out Brush bg, out Brush fg)
        {
            switch (loader)
            {
                case "Forge":
                    accent = Hex("#F97316"); bg = Hex("#FFF7ED"); fg = Hex("#C2410C"); break;
                case "NeoForge":
                    accent = Hex("#10B981"); bg = Hex("#ECFDF5"); fg = Hex("#047857"); break;
                case "Fabric":
                    accent = Hex("#C59A63"); bg = Hex("#FEF3C7"); fg = Hex("#92400E"); break;
                case "Quilt":
                    accent = Hex("#8B5CF6"); bg = Hex("#F3E8FF"); fg = Hex("#6D28D9"); break;
                case "OptiFine":
                    accent = Hex("#0EA5E9"); bg = Hex("#E0F2FE"); fg = Hex("#0369A1"); break;
                case "LegacyFabric":
                    accent = Hex("#EC4899"); bg = Hex("#FCE7F3"); fg = Hex("#9D174D"); break;
                case "LabyMod":
                    accent = Hex("#6366F1"); bg = Hex("#E0E7FF"); fg = Hex("#4338CA"); break;
                case "LiteLoader":
                    accent = Hex("#14B8A6"); bg = Hex("#CCFBF1"); fg = Hex("#0F766E"); break;
                default:
                    accent = Hex("#4F46E5"); bg = Hex("#EEF0FF"); fg = Hex("#4338CA"); break;
            }
        }

        private static Brush Hex(string color)
        {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
            b.Freeze();
            return b;
        }

        private static string InitialFor(string loader)
        {
            switch (loader)
            {
                case "NeoForge": return "NF";
                case "Forge": return "F";
                case "Fabric": return "Fb";
                case "Quilt": return "Q";
                case "OptiFine": return "OF";
                case "LegacyFabric": return "LF";
                case "LabyMod": return "LM";
                case "LiteLoader": return "LL";
                default: return "V";
            }
        }

        private VersionManagerItem CreateItem(VersionStat stat, string currentDefault)
        {
            ImageBrush iconBrush = null;
            try
            {
                var icon = VersionIconResolver.Load(stat.FolderPath);
                if (icon != null)
                {
                    iconBrush = new ImageBrush(icon) { Stretch = Stretch.UniformToFill };
                    iconBrush.Freeze();
                }
            }
            catch (Exception ex) { App.AppLog.RecordCaught(ex, "VersionManagerView 读取版本图标失败"); }

            Brush accent, bg, fg;
            GetLoaderColors(stat.Loader, out accent, out bg, out fg);
            return new VersionManagerItem
            {
                Name = stat.Name,
                FolderPath = stat.FolderPath,
                Loader = stat.Loader,
                McVersion = stat.McVersion,
                TypeInitial = InitialFor(stat.Loader),
                Summary = stat.Summary,
                SizeBytes = stat.SizeBytes,
                SizeText = FormatSize(stat.SizeBytes),
                Modified = stat.Modified,
                ModifiedText = stat.Modified == DateTime.MinValue ? "—" : stat.Modified.ToString("MM-dd HH:mm"),
                JavaText = stat.JavaText,
                ModCount = stat.ModCount,
                SaveCount = stat.SaveCount,
                ResourcePackCount = stat.ResourcePackCount,
                ScreenshotCount = stat.ScreenshotCount,
                Healthy = stat.Healthy,
                IsDefault = string.Equals(stat.Name, currentDefault, StringComparison.OrdinalIgnoreCase),
                AccentBrush = accent,
                LoaderBackground = bg,
                LoaderForeground = fg,
                IconBrush = iconBrush,
                IconVisibility = iconBrush != null ? Visibility.Visible : Visibility.Collapsed,
                BadgeVisibility = iconBrush != null ? Visibility.Collapsed : Visibility.Visible,
                DefaultBadgeText = Loc("默认", "Default", "預設"),
                SettingsText = Loc("版本设置", "Settings", "版本設定"),
            };
        }

        // ===================== 搜索 / 筛选 / 排序 =====================

        private void ApplyFilter(bool preserveSelection)
        {
            if (!_uiReady) return;
            string search = (SearchBox.Text ?? "").Trim();
            string filter = (FilterBox.SelectedItem as OptionItem)?.Key ?? "all";
            string sort = (SortBox.SelectedItem as OptionItem)?.Key ?? "default";
            IEnumerable<VersionManagerItem> query = _allItems;

            if (!string.IsNullOrEmpty(search))
            {
                query = query.Where(i =>
                    (i.Name ?? "").IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    (i.Loader ?? "").IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    (i.McVersion ?? "").IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0);
            }
            switch (filter)
            {
                case "vanilla": query = query.Where(i => i.Loader == "Vanilla"); break;
                case "modded": query = query.Where(i => i.Loader != "Vanilla"); break;
                case "forge": query = query.Where(i => i.Loader == "Forge"); break;
                case "neoforge": query = query.Where(i => i.Loader == "NeoForge"); break;
                case "fabric": query = query.Where(i => i.Loader == "Fabric"); break;
                case "quilt": query = query.Where(i => i.Loader == "Quilt"); break;
                case "optifine": query = query.Where(i => i.Loader == "OptiFine"); break;
                case "other": query = query.Where(i =>
                    i.Loader != "Vanilla" && i.Loader != "Forge" && i.Loader != "NeoForge" &&
                    i.Loader != "Fabric" && i.Loader != "Quilt" && i.Loader != "OptiFine"); break;
            }
            switch (sort)
            {
                case "name":
                    query = query.OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase); break;
                case "modified":
                    query = query.OrderByDescending(i => i.Modified); break;
                case "size":
                    query = query.OrderByDescending(i => i.SizeBytes); break;
                default:
                    query = query.OrderByDescending(i => i.IsDefault)
                                 .ThenByDescending(i => i.Modified)
                                 .ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase); break;
            }

            string keep = !string.IsNullOrEmpty(_pendingSelectName) ? _pendingSelectName : _selectedName;
            var list = query.ToList();
            VisibleItems.Clear();
            foreach (var item in list) VisibleItems.Add(item);

            VersionManagerItem target = null;
            if (!string.IsNullOrEmpty(keep))
                target = list.FirstOrDefault(i => string.Equals(i.Name, keep, StringComparison.OrdinalIgnoreCase));
            if (target == null && !string.IsNullOrEmpty(_pendingSelectName))
                target = list.FirstOrDefault(i => string.Equals(i.Name, _pendingSelectName, StringComparison.OrdinalIgnoreCase));
            if (target == null && preserveSelection)
                target = list.FirstOrDefault(i => i.IsDefault) ?? list.FirstOrDefault();
            _pendingSelectName = null;

            VersionListBox.SelectedItem = target;
            _selectedName = target != null ? target.Name : null;
            ShowDetail(target);
            EmptyState.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            UpdateSummary();
            ResultCountText.Text = F(Loc("显示 {0} / {1} 个版本", "Showing {0} of {1} versions", "顯示 {0} / {1} 個版本"),
                list.Count, _allItems.Count);
        }

        private void UpdateSummary()
        {
            SummaryTotalValue.Text = _allItems.Count.ToString();
            SummaryModdedValue.Text = _allItems.Count(i => i.Loader != "Vanilla").ToString();
            long total = 0;
            foreach (var item in _allItems) total += item.SizeBytes;
            SummarySizeValue.Text = FormatSize(total);
            var def = _allItems.FirstOrDefault(i => i.IsDefault);
            SummaryDefaultValue.Text = def != null ? def.Name
                : Loc("未选择", "Not selected", "未選擇");
            if (def == null)
                SummaryDefaultValue.ToolTip = null;
            else
                SummaryDefaultValue.ToolTip = def.Name;
        }

        private void ShowDetail(VersionManagerItem item)
        {
            if (item == null)
            {
                DetailContentPanel.Visibility = Visibility.Collapsed;
                DetailScroll.Visibility = Visibility.Collapsed;
                DetailEmptyText.Visibility = Visibility.Visible;
                HeaderSettingsButton.IsEnabled = false;
                return;
            }
            DetailEmptyText.Visibility = Visibility.Collapsed;
            DetailContentPanel.Visibility = Visibility.Visible;
            DetailScroll.Visibility = Visibility.Visible;
            HeaderSettingsButton.IsEnabled = true;

            DetailName.Text = item.Name;
            DetailLoaderText.Text = item.Loader;
            DetailLoaderBorder.Background = item.LoaderBackground;
            DetailLoaderText.Foreground = item.LoaderForeground;
            DetailDefaultBadge.Visibility = item.IsDefault ? Visibility.Visible : Visibility.Collapsed;
            DetailIconBorder.Background = item.AccentBrush;
            DetailIconInitial.Text = item.TypeInitial;
            DetailIconInitial.Visibility = item.BadgeVisibility;
            DetailIconImage.Background = item.IconBrush;
            DetailIconImage.Visibility = item.IconVisibility;
            DetailStatusText.Text = item.Healthy
                ? Loc("核心文件完整，可以启动", "Core files intact", "核心檔案完整，可以啟動")
                : Loc("核心文件缺失，建议重新安装或修复", "Core files missing", "核心檔案缺失，建議重新安裝或修復");
            DetailStatusText.Foreground = Hex(item.Healthy ? "#15803D" : "#B91C1C");
            DetailModsValue.Text = item.ModCount.ToString();
            DetailSavesValue.Text = item.SaveCount.ToString();
            DetailPacksValue.Text = item.ResourcePackCount.ToString();
            DetailScreenshotsValue.Text = item.ScreenshotCount.ToString();
            DetailMcValue.Text = item.McVersion ?? "—";
            DetailJavaValue.Text = item.JavaText ?? "—";
            DetailSizeValue.Text = item.SizeText ?? "—";
            DetailModifiedValue.Text = item.Modified == DateTime.MinValue ? "—" : item.Modified.ToString("yyyy-MM-dd HH:mm");
            DetailPathValue.Text = item.FolderPath ?? "";
            DetailPathValue.ToolTip = item.FolderPath;
            SetDefaultButton.IsEnabled = !item.IsDefault;
            SetDefaultButton.Content = item.IsDefault
                ? Loc("当前默认", "Current default", "目前預設")
                : Loc("设为默认", "Set as default", "設為預設");
        }

        // ===================== 控件事件 =====================

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (SearchPlaceholder != null)
                SearchPlaceholder.Visibility = string.IsNullOrEmpty(SearchBox.Text) ? Visibility.Visible : Visibility.Collapsed;
            if (_uiReady && !_suppressOptions) ApplyFilter(true);
        }

        private void FilterBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_uiReady && !_suppressOptions) ApplyFilter(true);
        }

        private void SortBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_uiReady && !_suppressOptions) ApplyFilter(true);
        }

        private void ClearFiltersButton_Click(object sender, RoutedEventArgs e)
        {
            SearchBox.Text = "";
            if (FilterBox.Items.Count > 0) FilterBox.SelectedIndex = 0;
            ApplyFilter(false);
        }

        private void VersionListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            var item = VersionListBox.SelectedItem as VersionManagerItem;
            _selectedName = item != null ? item.Name : null;
            ShowDetail(item);
        }

        private void VersionListBox_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            var item = VersionListBox.SelectedItem as VersionManagerItem;
            if (item != null) RaiseSettingsFor(item);
        }

        private void RefreshButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                LoadingState.Visibility = Visibility.Visible;
                if (RefreshRequested != null) RefreshRequested();
                else _ = ReloadDetailsAsync();
            }
            catch (Exception ex) { App.AppLog.RecordCaught(ex, "VersionManagerView 刷新失败"); }
        }

        private void ImportButton_Click(object sender, RoutedEventArgs e)
        {
            try { if (ImportRequested != null) ImportRequested(); }
            catch (Exception ex) { App.AppLog.RecordCaught(ex, "VersionManagerView 导入失败"); }
        }

        private void SetDefaultButton_Click(object sender, RoutedEventArgs e)
        {
            var item = VersionListBox.SelectedItem as VersionManagerItem;
            if (item == null || item.IsDefault) return;
            if (DefaultRequested != null) DefaultRequested(item.Name);
            foreach (var i in _allItems) i.IsDefault = string.Equals(i.Name, item.Name, StringComparison.OrdinalIgnoreCase);
            ApplyFilter(true);
            UpdateSummary();
        }

        private void LaunchButton_Click(object sender, RoutedEventArgs e)
        {
            var item = VersionListBox.SelectedItem as VersionManagerItem;
            if (item == null) return;
            try { if (LaunchRequested != null) LaunchRequested(item.Name); }
            catch (Exception ex) { App.AppLog.RecordCaught(ex, "VersionManagerView 启动版本失败"); }
        }

        private async void RepairButton_Click(object sender, RoutedEventArgs e)
        {
            var item = VersionListBox.SelectedItem as VersionManagerItem;
            if (item == null || _busy || _repairRunning) return;
            _repairRunning = true;
            string gameDir = App.Config.GameDir;
            var cts = new CancellationTokenSource();
            var group = TaskCenter.Instance.CreateGroup(string.Format(
                Loc("补全版本文件 · {0}", "Repair version files · {0}", "補全版本檔案 · {0}"), item.Name));
            group.State = TaskState.Running;
            group.IsIndeterminate = true;
            group.SummaryText = TaskText.Summary(TaskState.Running);
            group.Cancellation = cts;
            var stage = group.AddStage("检查并补全版本文件", 1);
            TaskCenter.Instance.NotifyStateChanged();
            VersionRepairResult result = null;
            long[] lastProgressTick = { 0 };
            int[] shownProgress = { 0, 0 };
            Action<int, int> onRepairProgress = (done, total) =>
            {
                long now = Environment.TickCount;
                long prev = Interlocked.Read(ref lastProgressTick[0]);
                if (now - prev < 100 && done < total) return;
                if (Interlocked.CompareExchange(ref lastProgressTick[0], now, prev) != prev) return;
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    try
                    {
                        if (done < shownProgress[0]) return;
                        shownProgress[0] = done;
                        shownProgress[1] = total;
                        string progressText = "已补全 " + done + "/" + total;
                        group.IsIndeterminate = false;
                        group.UpdateStage(stage, total > 0 ? (double)done / total : 0, progressText);
                        if (group.State == TaskState.Running)
                            group.SummaryText = progressText;
                    }
                    catch { }
                }));
            };
            try
            {
                result = await Task.Run(() => VersionRepairService.Repair(
                    item.Name, item.FolderPath, gameDir,
                    msg =>
                    {
                        if (string.IsNullOrEmpty(msg)) return;
                        group.AppendLogs(new[] { msg });
                    },
                    cts.Token, onRepairProgress));

                if (result == null)
                    throw new Exception("补全失败：没有返回结果。");
                group.IsIndeterminate = false;
                App.AppLog.recordLog(App.AppLog.LogLevel.Info,
                    "[VersionHub] 一键补全文件完成: " + item.Name + " | " + result.Summary);
                _selectedName = item.Name;
                RaiseRefresh();

                if (result.Failed == 0)
                {
                    string doneText = "已补全 " + result.Completed + "/" + result.Checked;
                    group.UpdateStage(stage, 1, doneText);
                    group.CompleteStage(stage);
                    group.OverallProgress = 1;
                    group.State = TaskState.Success;
                    group.SummaryText = doneText;
                }
                else
                {
                    group.FailStage(stage, result.Summary);
                    group.OverallProgress = 1;
                    group.State = TaskState.Failed;
                    group.SummaryText = "已补全 " + result.Completed + "/" + result.Checked;
                }
                TaskCenter.Instance.NotifyStateChanged();
                ShowMessage("一键补全文件", result.ToDisplayMessage());
            }
            catch (OperationCanceledException)
            {
                group.IsIndeterminate = false;
                group.FailStage(stage, "已取消");
                group.State = TaskState.Failed;
                group.SummaryText = TaskText.Summary(TaskState.Failed);
                TaskCenter.Instance.NotifyStateChanged();
            }
            catch (Exception ex)
            {
                group.IsIndeterminate = false;
                group.FailStage(stage, ex.Message);
                if (group.State != TaskState.Failed)
                    group.State = TaskState.Failed;
                group.SummaryText = TaskText.Summary(TaskState.Failed);
                TaskCenter.Instance.NotifyStateChanged();
                App.AppLog.RecordCaught(ex, "VersionManagerView.RepairButton_Click");
                ShowMessage("一键补全文件", Loc("补全失败：\n" + ex.Message, "Repair failed:\n" + ex.Message));
            }
            finally
            {
                _repairRunning = false;
                cts.Dispose();
                group.Cancellation = null;
            }
        }

        private void SettingsButton_Click(object sender, RoutedEventArgs e)
        {
            var item = VersionListBox.SelectedItem as VersionManagerItem;
            if (item == null) return;
            RaiseSettingsFor(item);
        }

        private void CardSettingsButton_Click(object sender, RoutedEventArgs e)
        {
            var button = sender as Button;
            var item = button != null ? button.DataContext as VersionManagerItem : null;
            if (item == null) return;
            RaiseSettingsFor(item);
        }

        private void RaiseSettingsFor(VersionManagerItem item)
        {
            if (item == null) return;
            try { if (SettingsRequested != null) SettingsRequested(item.Name, item.FolderPath); }
            catch (Exception ex) { App.AppLog.RecordCaught(ex, "VersionManagerView 打开版本设置失败"); }
        }

        private void OpenFolderButton_Click(object sender, RoutedEventArgs e)
        {
            var item = VersionListBox.SelectedItem as VersionManagerItem;
            if (item == null) return;
            try
            {
                if (!Directory.Exists(item.FolderPath))
                {
                    ShowMessage("打开目录", Loc("版本目录不存在：\n" + item.FolderPath,
                        "Version folder does not exist:\n" + item.FolderPath));
                    return;
                }
                Process.Start(new ProcessStartInfo("explorer.exe", "\"" + item.FolderPath + "\"")
                { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                App.AppLog.RecordCaught(ex, "VersionManagerView 打开目录失败");
                ShowMessage("打开目录", ex.Message);
            }
        }

        private static void ShowMessage(string title, string message)
        {
            EmbeddedDialogHost.ShowMessage(title, message);
        }

        // ===================== 重命名 / 复制 / 删除 / 导出 =====================

        private static string ShowNameDialog(string title, string hint, string initial)
        {
            TextBox box = new TextBox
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
                Foreground = Hex("#555555"),
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 19,
            });
            panel.Children.Add(box);

            bool? ok = EmbeddedDialogHost.ShowContent(title, panel,
                Loc("确定", "OK"), Loc("取消", "Cancel"));
            return ok == true ? (box.Text ?? "").Trim() : null;
        }

        private string ValidateNewName(string name, string oldName)
        {
            if (string.IsNullOrEmpty(name))
                return Loc("版本名称不能为空。", "Version name cannot be empty.");
            if (name.Length > 100)
                return Loc("版本名称不能超过 100 个字符。", "Version name cannot be longer than 100 characters.");
            if (name == "." || name == ".." || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                return Loc("版本名称包含 Windows 不允许的字符。", "The name contains characters that are invalid on Windows.");
            if (name.EndsWith(".", StringComparison.Ordinal) || name.EndsWith(" ", StringComparison.Ordinal))
                return Loc("版本名称不能以句点或空格结尾。", "The name cannot end with a dot or space.");
            if (!string.Equals(name, oldName, StringComparison.OrdinalIgnoreCase) &&
                Directory.Exists(Path.Combine(GetVersionsRoot(), name)))
                return F(Loc("已存在同名版本：{0}", "A version with this name already exists: {0}"), name);
            return null;
        }

        private static string GetVersionsRoot()
        {
            return Path.Combine(App.Config.GameDir, "versions");
        }

        private void RenameButton_Click(object sender, RoutedEventArgs e)
        {
            var item = VersionListBox.SelectedItem as VersionManagerItem;
            if (item == null) return;
            try
            {
                string newName = ShowNameDialog(
                    Loc("重命名版本", "Rename Version"),
                    Loc("输入新的版本名称。版本目录以及目录内的 JSON / jar 文件名会一起更新。",
                        "Enter a new version name. The folder and its JSON/jar file names will be updated."),
                    item.Name);
                if (newName == null || string.Equals(newName, item.Name, StringComparison.Ordinal)) return;
                string error = ValidateNewName(newName, item.Name);
                if (error != null) { ShowMessage("重命名版本", error); return; }

                string oldDir = Path.Combine(GetVersionsRoot(), item.Name);
                string newDir = Path.Combine(GetVersionsRoot(), newName);
                if (!Directory.Exists(oldDir))
                {
                    ShowMessage("重命名版本", Loc("原版本目录不存在：\n" + oldDir,
                        "The original version folder does not exist:\n" + oldDir));
                    return;
                }

                Directory.Move(oldDir, newDir);
                try
                {
                    UpdateVersionIdentity(newDir, item.Name, newName);
                }
                catch (Exception inner)
                {
                    App.AppLog.RecordCaught(inner, "VersionManagerView 重命名版本内容失败，尝试回滚");
                    try { Directory.Move(newDir, oldDir); } catch { }
                    throw;
                }

                App.AppLog.recordLog(App.AppLog.LogLevel.Info,
                    "[VersionHub] 版本重命名: " + item.Name + " -> " + newName);
                if (string.Equals(App.Config.CurrentVersion, item.Name, StringComparison.OrdinalIgnoreCase))
                {
                    try { SettingsManager.SetCurrentVersion(newName); } catch (Exception sex) { App.AppLog.RecordCaught(sex, "重命名后更新设置失败"); }
                    App.Config.CurrentVersion = newName;
                    if (DefaultRequested != null) DefaultRequested(newName);
                }
                _pendingSelectName = newName;
                _selectedName = newName;
                RaiseRefresh();
            }
            catch (Exception ex)
            {
                App.AppLog.RecordCaught(ex, "VersionManagerView 重命名版本失败");
                ShowMessage("重命名版本", Loc("重命名失败：\n" + ex.Message, "Rename failed:\n" + ex.Message));
            }
        }

        private static void UpdateVersionIdentity(string dir, string oldName, string newName)
        {
            string oldJson = Path.Combine(dir, oldName + ".json");
            string newJson = Path.Combine(dir, newName + ".json");
            string oldJar = Path.Combine(dir, oldName + ".jar");
            string newJar = Path.Combine(dir, newName + ".jar");

            if (File.Exists(oldJson) && !string.Equals(oldJson, newJson, StringComparison.OrdinalIgnoreCase))
                File.Move(oldJson, newJson);
            if (File.Exists(oldJar) && !string.Equals(oldJar, newJar, StringComparison.OrdinalIgnoreCase))
                File.Move(oldJar, newJar);

            if (File.Exists(newJson))
            {
                var ser = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
                var root = ser.Deserialize<Dictionary<string, object>>(File.ReadAllText(newJson));
                if (root != null)
                {
                    root["id"] = newName;
                    root["jar"] = newName;
                    string inherits = GetStr(root, "inheritsFrom");
                    if (string.Equals(inherits, oldName, StringComparison.OrdinalIgnoreCase))
                        root["inheritsFrom"] = newName;
                    string text = ser.Serialize(root);
                    File.WriteAllText(newJson, text, new UTF8Encoding(false));
                }
            }
        }

        private async void CloneButton_Click(object sender, RoutedEventArgs e)
        {
            var item = VersionListBox.SelectedItem as VersionManagerItem;
            if (item == null || _busy) return;
            try
            {
                string suggested = item.Name + "-Copy";
                int suffix = 2;
                while (Directory.Exists(Path.Combine(GetVersionsRoot(), suggested)))
                    suggested = item.Name + "-Copy" + suffix++;
                string newName = ShowNameDialog(
                    Loc("复制版本", "Clone Version"),
                    Loc("将为这个版本创建一个完整副本（包含版本目录里的模组、存档、配置等）。\n输入新版本名称：",
                        "Create a complete copy of this version, including mods, saves and configs inside its folder.\nEnter a new name:"),
                    suggested);
                if (newName == null) return;
                string error = ValidateNewName(newName, item.Name);
                if (error != null) { ShowMessage("复制版本", error); return; }
                if (string.Equals(newName, item.Name, StringComparison.OrdinalIgnoreCase)) return;

                string srcDir = Path.Combine(GetVersionsRoot(), item.Name);
                string dstDir = Path.Combine(GetVersionsRoot(), newName);
                if (!Directory.Exists(srcDir))
                {
                    ShowMessage("复制版本", Loc("原版本目录不存在：\n" + srcDir,
                        "The source version folder does not exist:\n" + srcDir));
                    return;
                }

                SetBusy(true, Loc("正在复制版本...", "Copying version..."));
                try
                {
                    await Task.Run(() =>
                    {
                        CopyDirectoryRecursive(srcDir, dstDir);
                        try { UpdateVersionIdentity(dstDir, item.Name, newName); }
                        catch
                        {
                            try { Directory.Delete(dstDir, true); } catch { }
                            throw;
                        }
                    });
                }
                finally { SetBusy(false, ""); }

                App.AppLog.recordLog(App.AppLog.LogLevel.Info,
                    "[VersionHub] 已复制版本: " + item.Name + " -> " + newName);
                _pendingSelectName = newName;
                _selectedName = newName;
                ShowMessage("复制版本", F(Loc("版本「{0}」已复制为「{1}」。", "Version \"{0}\" was cloned to \"{1}\"."),
                    item.Name, newName));
                RaiseRefresh();
            }
            catch (Exception ex)
            {
                App.AppLog.RecordCaught(ex, "VersionManagerView 复制版本失败");
                ShowMessage("复制版本", Loc("复制版本失败：\n" + ex.Message, "Clone failed:\n" + ex.Message));
            }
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

        private void DeleteButton_Click(object sender, RoutedEventArgs e)
        {
            var item = VersionListBox.SelectedItem as VersionManagerItem;
            if (item == null) return;
            try
            {
                string dir = Path.Combine(GetVersionsRoot(), item.Name);
                string message = F(Loc("确定要删除版本「{0}」吗？\n\n将永久删除版本目录：\n{1}\n\n",
                    "Delete version \"{0}\"?\n\nThis permanently removes the version folder:\n{1}\n\n"),
                    item.Name, dir)
                    + Loc("其中包含 " + item.ModCount + " 个 Mod、" + item.SaveCount + " 个存档，占用 " + item.SizeText + "。\n\n",
                        "It contains " + item.ModCount + " mods, " + item.SaveCount + " saves and uses " + item.SizeText + ".\n\n")
                    + (item.IsDefault
                        ? Loc("这是当前默认版本，删除后启动器会自动切换到其他可用版本。\n\n", "This is the current default version; the launcher will switch to another version.\n\n")
                        : "")
                    + Loc("删除版本目录不可撤销；共享的 libraries 和 assets 不会被清理。",
                        "This cannot be undone. Shared libraries and assets are not deleted.");
                if (!EmbeddedDialogHost.Confirm("删除版本", message)) return;

            var deepResult = VersionDeepCleaner.DeleteVersionAndClean(App.Config.GameDir, item.Name, dir);
            if (deepResult == null && Directory.Exists(dir))
                Directory.Delete(dir, true);
            if (deepResult != null)
                App.AppLog.recordLog(App.AppLog.LogLevel.Info,
                    $"[VersionHub] 深度清理: 库 {deepResult.Libraries}，资源索引 {deepResult.AssetIndexes}，资源对象 {deepResult.AssetObjects}，释放 {deepResult.FreedBytes} 字节");
            App.AppLog.recordLog(App.AppLog.LogLevel.Info, "[VersionHub] 已删除版本: " + item.Name);
                _selectedName = null;
                RaiseRefresh();
            }
            catch (Exception ex)
            {
                App.AppLog.RecordCaught(ex, "VersionManagerView 删除版本失败");
                ShowMessage("删除版本", Loc("删除失败：\n" + ex.Message, "Delete failed:\n" + ex.Message));
            }
        }

        private async void ExportButton_Click(object sender, RoutedEventArgs e)
        {
            var item = VersionListBox.SelectedItem as VersionManagerItem;
            if (item == null || _busy) return;
            try
            {
                string srcDir = Path.Combine(GetVersionsRoot(), item.Name);
                if (!Directory.Exists(srcDir))
                {
                    ShowMessage("导出备份", Loc("版本目录不存在：\n" + srcDir,
                        "The version folder does not exist:\n" + srcDir));
                    return;
                }
                var dlg = new SaveFileDialog
                {
                    Title = Loc("导出版本 ZIP 备份", "Export Version ZIP Backup"),
                    Filter = Loc("ZIP 压缩包|*.zip", "ZIP archive|*.zip"),
                    FileName = SafeFileName(item.Name) + "-backup.zip",
                    AddExtension = true,
                    DefaultExt = ".zip",
                };
                if (dlg.ShowDialog() != true) return;
                string destZip = dlg.FileName;
                string tempZip = Path.Combine(Path.GetTempPath(),
                    "jcl-version-export-" + Guid.NewGuid().ToString("N") + ".zip");
                SetBusy(true, Loc("正在打包版本备份...", "Packaging version backup..."));
                try
                {
                    await Task.Run(() =>
                    {
                        ZipFile.CreateFromDirectory(srcDir, tempZip, CompressionLevel.Optimal, false);
                        File.Copy(tempZip, destZip, true);
                    });
                }
                finally
                {
                    try { if (File.Exists(tempZip)) File.Delete(tempZip); } catch { }
                    SetBusy(false, "");
                }
                App.AppLog.recordLog(App.AppLog.LogLevel.Info,
                    "[VersionHub] 已导出 ZIP 备份: " + item.Name + " -> " + destZip);
                ShowMessage("导出备份", F(Loc("版本「{0}」已导出到：\n{1}", "Version \"{0}\" exported to:\n{1}"),
                    item.Name, destZip));
            }
            catch (Exception ex)
            {
                App.AppLog.RecordCaught(ex, "VersionManagerView 导出备份失败");
                ShowMessage("导出备份", Loc("导出备份失败：\n" + ex.Message, "Export failed:\n" + ex.Message));
            }
        }

        private static string SafeFileName(string name)
        {
            foreach (char c in Path.GetInvalidFileNameChars())
                name = name.Replace(c, '_');
            return string.IsNullOrEmpty(name) ? "version" : name;
        }

        private void SetBusy(bool busy, string text)
        {
            _busy = busy;
            BusyText.Text = text ?? "";
            BusyOverlay.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
            if (busy) LoadingState.Visibility = Visibility.Collapsed;
        }

        private void RaiseRefresh()
        {
            try
            {
                if (RefreshRequested != null) RefreshRequested();
                else _ = ReloadDetailsAsync();
            }
            catch (Exception ex) { App.AppLog.RecordCaught(ex, "VersionManagerView 请求刷新失败"); }
        }
    }

    public class VersionManagerItem : INotifyPropertyChanged
    {
        private bool _isDefault;
        public string Name { get; set; }
        public string FolderPath { get; set; }
        public string Loader { get; set; }
        public string McVersion { get; set; }
        public string TypeInitial { get; set; }
        public string Summary { get; set; }
        public string SizeText { get; set; }
        public string ModifiedText { get; set; }
        public string JavaText { get; set; }
        public long SizeBytes { get; set; }
        public DateTime Modified { get; set; }
        public int ModCount { get; set; }
        public int SaveCount { get; set; }
        public int ResourcePackCount { get; set; }
        public int ScreenshotCount { get; set; }
        public bool Healthy { get; set; }
        public Brush AccentBrush { get; set; }
        public Brush LoaderBackground { get; set; }
        public Brush LoaderForeground { get; set; }
        public ImageBrush IconBrush { get; set; }
        public Visibility IconVisibility { get; set; }
        public Visibility BadgeVisibility { get; set; }
        public string DefaultBadgeText { get; set; }
        public string SettingsText { get; set; }
        public Visibility DefaultVisibility
        {
            get { return _isDefault ? Visibility.Visible : Visibility.Collapsed; }
        }
        public bool IsDefault
        {
            get { return _isDefault; }
            set
            {
                if (_isDefault == value) return;
                _isDefault = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("IsDefault"));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("DefaultVisibility"));
            }
        }
        public event PropertyChangedEventHandler PropertyChanged;
    }
}
