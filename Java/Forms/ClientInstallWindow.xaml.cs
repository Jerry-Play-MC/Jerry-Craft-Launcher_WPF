using Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    public partial class ClientInstallView : UserControl
    {
        // ===================== 事件（供 DownloadView 订阅） =====================
        public event EventHandler BackRequested;
        public event EventHandler InstallStarted;
        public event EventHandler InstallCompleted;

        // ===================== 日志缓冲（防止高并发打爆 UI 线程） =====================
        private readonly object _logBufLock = new object();
        private readonly List<string> _logBuf = new List<string>();
        private bool _logFlushScheduled;
        private DateTime _lastLogFlush = DateTime.MinValue;
        private const int LOG_FLUSH_INTERVAL_MS = 16;

        // ===================== 加载器相关常量 =====================
        private static readonly string[] LoaderTypes = {
            "Vanilla", "Forge", "NeoForge", "Fabric", "LegacyFabric", "Quilt", "LabyMod"
        };

        private static readonly HashSet<string> LoadersIncompatibleWithOptifine =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "NeoForge", "Fabric", "LegacyFabric", "Quilt", "LabyMod"
            };

        private static readonly HashSet<string> LoadersCompatibleWithLiteLoader =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "Vanilla", "Forge"
            };

        private static readonly HashSet<string> LoadersWithoutVersionChoice =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "LabyMod"
            };

        private const string BMCL_BASE = "https://bmclapi2.bangbang93.com";
        private const string FORGE_MAVEN = "https://maven.minecraftforge.net";
        private const string NEOFORGE_MAVEN = "https://maven.neoforged.net/releases";

        // ===================== 内部模型 =====================
        private class LoaderVersionEntry
        {
            public string Version { get; set; }
            public string Display { get; set; }
            public override string ToString() { return Display; }
        }

        private class OptiFineItem
        {
            public string McVersion { get; set; }
            public string Patch { get; set; }
            public string Type { get; set; }
            public string FileName { get; set; }
            public string Forge { get; set; }

            public bool IsForgeUniversal
            {
                get
                {
                    if (string.IsNullOrEmpty(Forge)) return false;
                    return Forge.Equals("N/A", StringComparison.OrdinalIgnoreCase);
                }
            }

            public string Display
            {
                get
                {
                    string name = string.IsNullOrEmpty(Type) ? Patch : Type + "_" + Patch;
                    if (IsForgeUniversal) return name;
                    if (string.IsNullOrEmpty(Forge)) return name;
                    return name + " (" + LanguageManager.Get("ClientInstall.WithForge")
                        + " " + ExtractForgeShort(Forge) + ")";
                }
            }

            public override string ToString() { return Display; }
        }

        private class LoaderVersionResult
        {
            public List<string> Versions = new List<string>();
            public string Error;
        }

        // ===================== 状态 =====================
        private string _gameVersion = "";
        private List<OptiFineItem> _allOptifine = new List<OptiFineItem>();
        private bool _loadingOptifine;
        private bool _suppressEvents;

        // 上次拉取版本列表时使用的数据源（官方/镜像），用于设置变化后判断是否需要重拉
        private string _lastVersionSource = VersionSourceHelper.PowerFor(VersionSourceHelper.CategoryLoaderVersion);

        private readonly Dictionary<string, LoaderVersionResult> _loaderVersionCache =
            new Dictionary<string, LoaderVersionResult>(StringComparer.OrdinalIgnoreCase);
        private bool _loadingLoaderVersions;
        private string _loadingLoaderName;
        private string _loadingLoaderGameVersion;
        private int _loaderVersionRequestId;
        private string _lastLoaderVersionError;

        private int _activeInstalls;
        private readonly HashSet<string> _runningInstalls =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, TaskGroup> _installGroups =
            new Dictionary<string, TaskGroup>(StringComparer.OrdinalIgnoreCase);
        private TextWriter _originalOut;
        private TextWriter _originalErr;
        private LogWriter _uiWriter;

        // ★ 当前正在执行的 TaskGroup（供日志写入）
        private TaskGroup _currentTaskGroup;

        // 安装页状态栏刷新定时器
        private DispatcherTimer _installStatusTimer;

        public bool IsInstalling { get { return _activeInstalls > 0; } }

        // ===================== 构造函数 =====================
        public ClientInstallView()
        {
            InitializeComponent();

            _suppressEvents = true;
            LoaderBox.ItemsSource = LoaderTypes;
            LoaderBox.SelectedIndex = 0;
            _suppressEvents = false;

            LoaderVersionBox.IsEnabled = false;

            // 设置里切换「官方源 / 镜像源」后，已加载的版本列表要跟着重新拉取
            Loaded += ClientInstallView_Loaded;
            Unloaded += ClientInstallView_Unloaded;
        }

        private void ClientInstallView_Loaded(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            SettingsManager.SettingsChanged -= OnSettingsChanged;   // 防重复订阅
            SettingsManager.SettingsChanged += OnSettingsChanged;

            // 离开这段时间里可能在设置页改过数据源，回到本页时补一次刷新
            if (!string.Equals(VersionSourceHelper.PowerFor(VersionSourceHelper.CategoryLoaderVersion), _lastVersionSource, StringComparison.Ordinal))
                OnSettingsChanged();
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Forms/ClientInstallWindow.xaml.cs:152 ClientInstallView_Loaded");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Forms/ClientInstallWindow.xaml.cs:152 ClientInstallView_Loaded");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Forms/ClientInstallWindow.xaml.cs:152 ClientInstallView_Loaded");
        }
    }
}

        private void ClientInstallView_Unloaded(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            SettingsManager.SettingsChanged -= OnSettingsChanged;
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Forms/ClientInstallWindow.xaml.cs:162 ClientInstallView_Unloaded");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Forms/ClientInstallWindow.xaml.cs:162 ClientInstallView_Unloaded");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Forms/ClientInstallWindow.xaml.cs:162 ClientInstallView_Unloaded");
        }
    }
}

        private void OnSettingsChanged()
        {
            string source = VersionSourceHelper.PowerFor(VersionSourceHelper.CategoryLoaderVersion);
            if (string.Equals(source, _lastVersionSource, StringComparison.Ordinal)) return;
            _lastVersionSource = source;

            Dispatcher.Invoke(() =>
            {
                _loaderVersionCache.Clear();

                string loader = LoaderBox.SelectedItem as string;
                if (string.IsNullOrEmpty(loader) || string.IsNullOrEmpty(_gameVersion)) return;
                if (LoadersWithoutVersionChoice.Contains(loader)) return;
                if ("Vanilla".Equals(loader, StringComparison.OrdinalIgnoreCase)) return;

                _ = LoadLoaderVersionsAsync(loader);
            });
        }

        // ===================== 公开 API =====================
        public async void SetGameVersion(string gameVersion)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            gameVersion = gameVersion ?? "";

            bool sameVersion = string.Equals(_gameVersion, gameVersion, StringComparison.Ordinal);
            _gameVersion = gameVersion;
            GameVersionBox.Text = _gameVersion;
            GameVersionDisplay.Text = _gameVersion;

            ResetState();

            if (!sameVersion)
            {
                await LoadOptifineListAsync();
            }
            else
            {
                RefreshOptifineDropdown();
                UpdateHints();
            }
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Forms/ClientInstallWindow.xaml.cs:187 SetGameVersion");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Forms/ClientInstallWindow.xaml.cs:187 SetGameVersion");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Forms/ClientInstallWindow.xaml.cs:187 SetGameVersion");
        }
    }
}

        // ===================== 重置状态 =====================
        private void ResetState()
        {
            _loaderVersionRequestId++;
            _loadingLoaderVersions = false;
            _loadingLoaderName = null;
            _loadingLoaderGameVersion = null;
            _suppressEvents = true;
            try
            {
                if (LoaderBox != null) LoaderBox.SelectedIndex = 0;

                if (LoaderVersionBox != null)
                {
                    LoaderVersionBox.ItemsSource = null;
                    LoaderVersionBox.IsEnabled = false;
                }

                if (LiteLoaderCheck != null) LiteLoaderCheck.IsChecked = false;
                if (OptifineCheck != null) OptifineCheck.IsChecked = false;

                if (OptifineVersionBox != null)
                {
                    OptifineVersionBox.ItemsSource = null;
                    OptifineVersionBox.IsEnabled = false;
                }
            }
            finally
            {
                _suppressEvents = false;
            }

            if (InstallStatusText != null) InstallStatusText.Text = "";

            UpdateHints();
        }

        // ===================== 加载器切换 =====================
        private void LoaderBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            if (_suppressEvents) return;
            if (LoaderBox == null) return;

            // 取消旧的版本列表请求在界面上的影响（结果仍会写入对应缓存键）。
            _loaderVersionRequestId++;
            _loadingLoaderVersions = false;
            _loadingLoaderName = null;
            _loadingLoaderGameVersion = null;

            string loader = LoaderBox.SelectedItem as string;

            bool isLabyMod = "LabyMod".Equals(loader, StringComparison.OrdinalIgnoreCase);
            bool incompatibleOptifine = LoadersIncompatibleWithOptifine.Contains(loader ?? "");
            bool incompatibleLiteLoader = !LoadersCompatibleWithLiteLoader.Contains(loader ?? "");
            bool isVanilla = "Vanilla".Equals(loader, StringComparison.OrdinalIgnoreCase);
            bool needsVersionChoice = !isVanilla && !LoadersWithoutVersionChoice.Contains(loader ?? "");

            _suppressEvents = true;
            try
            {
                if (incompatibleOptifine) OptifineCheck.IsChecked = false;
                OptifineCheck.IsEnabled = !incompatibleOptifine && !isLabyMod;
                if (OptifineCheck.IsChecked != true)
                    OptifineVersionBox.IsEnabled = false;

                if (incompatibleLiteLoader) LiteLoaderCheck.IsChecked = false;
                LiteLoaderCheck.IsEnabled = !incompatibleLiteLoader && !isLabyMod;

                LoaderVersionBox.SelectedItem = null;
                LoaderVersionBox.ItemsSource = null;
                _lastLoaderVersionError = null;

                LoaderVersionBox.IsEnabled = needsVersionChoice;

                if (isLabyMod)
                    LoaderVersionHint.Text = "LabyMod 会自动使用最新版本，无需选择";
            }
            finally
            {
                _suppressEvents = false;
            }

            RefreshOptifineDropdown();
            UpdateHints();

            if (needsVersionChoice)
                _ = LoadLoaderVersionsAsync(loader);
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Forms/ClientInstallWindow.xaml.cs:243 LoaderBox_SelectionChanged");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Forms/ClientInstallWindow.xaml.cs:243 LoaderBox_SelectionChanged");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Forms/ClientInstallWindow.xaml.cs:243 LoaderBox_SelectionChanged");
        }
    }
}

        private async Task LoadLoaderVersionsAsync(string loaderName)
        {
            if (string.IsNullOrEmpty(_gameVersion)) return;
            if ("Vanilla".Equals(loaderName, StringComparison.OrdinalIgnoreCase)) return;
            if (LoadersWithoutVersionChoice.Contains(loaderName)) return;

            // 数据源也进缓存键：切换「官方/镜像」后不会复用旧数据源的缓存
            string cacheKey = loaderName + "|" + _gameVersion + "|" + VersionSourceHelper.PowerFor(VersionSourceHelper.CategoryLoaderVersion);

            if (_loaderVersionCache.ContainsKey(cacheKey))
            {
                var cached = _loaderVersionCache[cacheKey];
                ApplyLoaderVersions(cached.Versions);
                _lastLoaderVersionError = cached.Error;
                UpdateHints();
                return;
            }

            _loadingLoaderVersions = true;
            _loadingLoaderName = loaderName;
            _loadingLoaderGameVersion = _gameVersion;
            int requestId = ++_loaderVersionRequestId;
            _lastLoaderVersionError = null;
            UpdateHints();

            LoaderVersionResult result = null;
            try
            {
                result = await Task.Run(() => FetchLoaderVersions(loaderName, _gameVersion));
            }
            catch (Exception ex)
            {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(ex, "Java/Forms/ClientInstallWindow.xaml.cs:315");

                System.Diagnostics.Debug.WriteLine(
                    "[ClientInstallView] 加载器版本列表获取异常: " + ex);
                result = new LoaderVersionResult { Error = ex.Message };
            }

            if (result == null) result = new LoaderVersionResult { Error = "Unknown" };

            _loaderVersionCache[cacheKey] = result;
            // 用户可能在请求期间切换了游戏版本/加载器；旧请求结果只进缓存，不覆盖当前页面的加载状态与列表。
            if (requestId != _loaderVersionRequestId) return;
            _loadingLoaderVersions = false;
            ApplyLoaderVersions(result.Versions);
            _lastLoaderVersionError = result.Error;
            UpdateHints();
        }

        private void ApplyLoaderVersions(List<string> versions)
        {
            if (LoaderVersionBox == null) return;

            var entries = new List<LoaderVersionEntry>();
            entries.Add(new LoaderVersionEntry
            {
                Version = null,
                Display = LanguageManager.Get("ClientInstall.LatestVersion")
            });
            foreach (var v in versions)
                entries.Add(new LoaderVersionEntry { Version = v, Display = v });

            _suppressEvents = true;
            try
            {
                LoaderVersionBox.ItemsSource = entries;
                LoaderVersionBox.SelectedIndex = 0;
            }
            finally
            {
                _suppressEvents = false;
            }
        }

        private void LoaderVersionBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            if (_suppressEvents) return;

            string loader = LoaderBox.SelectedItem as string;
            if ("Forge".Equals(loader, StringComparison.OrdinalIgnoreCase))
            {
                RefreshOptifineDropdown();
                UpdateHints();
            }
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Forms/ClientInstallWindow.xaml.cs:358 LoaderVersionBox_SelectionChanged");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Forms/ClientInstallWindow.xaml.cs:358 LoaderVersionBox_SelectionChanged");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Forms/ClientInstallWindow.xaml.cs:358 LoaderVersionBox_SelectionChanged");
        }
    }
}

        // ===================== 加载器版本拉取（静态方法，跑在后台线程） =====================
        /// <summary>
        /// 供其它页面（如服务端安装页）复用：取指定加载器在某 MC 版本下的版本号列表，
        /// 已按"最新在前"排序；失败时返回空列表，不抛异常。
        /// </summary>
        public static List<string> GetLoaderVersionList(string loaderName, string mcVersion)
        {
            try
            {
                var result = FetchLoaderVersions(loaderName, mcVersion);
                if (result == null || result.Versions == null) return new List<string>();
                return new List<string>(result.Versions);
            }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Forms/ClientInstallWindow.xaml.cs:381");

                return new List<string>();
            }
        }

        private static LoaderVersionResult FetchLoaderVersions(string loaderName, string mcVersion)
        {
            LoaderVersionResult result;
            switch (loaderName)
            {
                case "Forge": result = FetchForgeVersions(mcVersion); break;
                case "NeoForge": result = FetchNeoForgeVersions(mcVersion); break;
                case "Fabric": result = FetchFabricVersions(mcVersion); break;
                case "LegacyFabric": result = FetchLegacyFabricVersions(mcVersion); break;
                case "Quilt": result = FetchQuiltVersions(mcVersion); break;
                default: return new LoaderVersionResult { Error = "Unknown loader: " + loaderName };
            }

            // ★ 统一排序：数值大的在前，同数值时正式版在前，预发布版按标签/序号倒序
            SortLoaderVersionsDescending(result.Versions);
            return result;
        }

        private static void SortLoaderVersionsDescending(List<string> versions)
        {
            if (versions == null || versions.Count < 2) return;

            // OrderBy 是稳定排序：比较结果完全相同的版本保留接口返回的原始顺序，
            // 不会因为 List.Sort 的不稳定性而在两个次刷新之间乱跳。
            var sorted = versions.OrderBy(v => v, LoaderVersionComparer.Instance).ToList();

            versions.Clear();
            versions.AddRange(sorted);
        }

        private static LoaderVersionResult FetchForgeVersions(string mcVersion)
        {
            var result = new LoaderVersionResult();
            string[] urls = VersionSourceHelper.Build(
                FORGE_MAVEN + "/net/minecraftforge/forge/maven-metadata.xml",
                BMCL_BASE + "/maven/net/minecraftforge/forge/maven-metadata.xml",
                VersionSourceHelper.CategoryLoaderVersion);

            string xml = null;
            string lastError = null;
            foreach (var url in urls)
            {
                try { xml = DownloadString(url, 30000); if (!string.IsNullOrEmpty(xml)) break; }
                catch (Exception ex) {
                    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(ex, "Java/Forms/ClientInstallWindow.xaml.cs:429");
 lastError = ex.Message; }
            }

            if (string.IsNullOrEmpty(xml))
            {
                result.Error = LanguageManager.Get("ClientInstall.LoaderListFailed") + " Forge"
                    + (lastError != null ? ": " + lastError : "");
                return result;
            }

            try
            {
                string prefix = mcVersion + "-";
                var matches = Regex.Matches(xml, @"<version>([^<]+)</version>");
                foreach (Match m in matches)
                {
                    string v = m.Groups[1].Value;
                    if (!v.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                    if (v.IndexOf("-pre", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    if (v.IndexOf("-beta", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    if (v.IndexOf("-alpha", StringComparison.OrdinalIgnoreCase) >= 0) continue;

                    result.Versions.Add(v.Substring(prefix.Length));
                }
                // 排序统一在 FetchLoaderVersions 里做，这里不再单独排序
            }
            catch (Exception ex)
            {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(ex, "Java/Forms/ClientInstallWindow.xaml.cs:455");

                result.Error = LanguageManager.Get("ClientInstall.LoaderListFailed") + " Forge: "
                    + ex.Message;
            }

            return result;
        }

        private static LoaderVersionResult FetchNeoForgeVersions(string mcVersion)
        {
            var result = new LoaderVersionResult();
            string[] urls = VersionSourceHelper.Build(
                NEOFORGE_MAVEN + "/net/neoforged/neoforge/maven-metadata.xml",
                BMCL_BASE + "/maven/net/neoforged/neoforge/maven-metadata.xml",
                VersionSourceHelper.CategoryLoaderVersion);

            string xml = null;
            string lastError = null;
            foreach (var url in urls)
            {
                try { xml = DownloadString(url, 30000); if (!string.IsNullOrEmpty(xml)) break; }
                catch (Exception ex) {
                    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(ex, "Java/Forms/ClientInstallWindow.xaml.cs:476");
 lastError = ex.Message; }
            }

            if (string.IsNullOrEmpty(xml))
            {
                result.Error = LanguageManager.Get("ClientInstall.LoaderListFailed") + " NeoForge"
                    + (lastError != null ? ": " + lastError : "");
                return result;
            }

            try
            {
                string prefix;
                if (mcVersion.StartsWith("1."))
                    prefix = mcVersion.Substring(2) + ".";
                else
                    prefix = mcVersion + ".";

                var matches = Regex.Matches(xml, @"<version>([^<]+)</version>");
                foreach (Match m in matches)
                {
                    string v = m.Groups[1].Value;
                    if (!v.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                    if (v.IndexOf("-pre", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    if (v.IndexOf("-alpha", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    result.Versions.Add(v);
                }
                // 排序统一在 FetchLoaderVersions 里做，这里不再单独排序
            }
            catch (Exception ex)
            {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(ex, "Java/Forms/ClientInstallWindow.xaml.cs:505");

                result.Error = LanguageManager.Get("ClientInstall.LoaderListFailed") + " NeoForge: "
                    + ex.Message;
            }

            return result;
        }

        private static LoaderVersionResult FetchFabricVersions(string mcVersion)
        {
            var result = new LoaderVersionResult();
            try
            {
                string[] urls = VersionSourceHelper.Build(
                    "https://meta.fabricmc.net/v2/versions/loader/" + Uri.EscapeDataString(mcVersion),
                    BMCL_BASE + "/fabric-meta/v2/versions/loader/" + Uri.EscapeDataString(mcVersion),
                    VersionSourceHelper.CategoryLoaderVersion);
                string json = null;
                foreach (var url in urls)
                {
                    json = DownloadString(url, 15000);
                    if (!string.IsNullOrEmpty(json)) break;
                }
                if (string.IsNullOrEmpty(json))
                {
                    result.Error = LanguageManager.Get("ClientInstall.LoaderListFailed") + " Fabric";
                    return result;
                }

                var arr = new JavaScriptSerializer().Deserialize<ArrayList>(json);
                if (arr == null) return result;

                foreach (var item in arr)
                {
                    var dict = item as Dictionary<string, object>;
                    if (dict == null || !dict.ContainsKey("loader")) continue;
                    var loader = dict["loader"] as Dictionary<string, object>;
                    if (loader == null || !loader.ContainsKey("version")) continue;
                    string v = Convert.ToString(loader["version"]);
                    if (!string.IsNullOrEmpty(v)) result.Versions.Add(v);
                }
            }
            catch (Exception ex)
            {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(ex, "Java/Forms/ClientInstallWindow.xaml.cs:547");

                result.Error = LanguageManager.Get("ClientInstall.LoaderListFailed") + " Fabric: "
                    + ex.Message;
            }
            return result;
        }

        private static LoaderVersionResult FetchLegacyFabricVersions(string mcVersion)
        {
            var result = new LoaderVersionResult();
            try
            {
                string url = "https://meta.legacyfabric.net/v2/versions/loader/"
                           + Uri.EscapeDataString(mcVersion);
                string json = DownloadString(url, 20000);

                if (string.IsNullOrEmpty(json))
                {
                    result.Error = LanguageManager.Get("ClientInstall.LoaderListFailed") + " LegacyFabric";
                    return result;
                }

                var arr = new JavaScriptSerializer().Deserialize<ArrayList>(json);
                if (arr == null) return result;

                foreach (var item in arr)
                {
                    var dict = item as Dictionary<string, object>;
                    if (dict == null || !dict.ContainsKey("loader")) continue;
                    var loader = dict["loader"] as Dictionary<string, object>;
                    if (loader == null || !loader.ContainsKey("version")) continue;
                    string v = Convert.ToString(loader["version"]);
                    if (!string.IsNullOrEmpty(v)) result.Versions.Add(v);
                }
            }
            catch (Exception ex)
            {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(ex, "Java/Forms/ClientInstallWindow.xaml.cs:583");

                result.Error = LanguageManager.Get("ClientInstall.LoaderListFailed") + " LegacyFabric: "
                    + ex.Message;
            }
            return result;
        }

        private static LoaderVersionResult FetchQuiltVersions(string mcVersion)
        {
            var result = new LoaderVersionResult();
            try
            {
                string[] urls = VersionSourceHelper.Build(
                    "https://meta.quiltmc.org/v3/versions/loader/" + Uri.EscapeDataString(mcVersion),
                    BMCL_BASE + "/quilt-meta/v3/versions/loader/" + Uri.EscapeDataString(mcVersion),
                    VersionSourceHelper.CategoryLoaderVersion);
                string json = null;
                foreach (var url in urls)
                {
                    json = DownloadString(url, 15000);
                    if (!string.IsNullOrEmpty(json)) break;
                }
                if (string.IsNullOrEmpty(json))
                {
                    result.Error = LanguageManager.Get("ClientInstall.LoaderListFailed") + " Quilt";
                    return result;
                }

                var arr = new JavaScriptSerializer().Deserialize<ArrayList>(json);
                if (arr == null) return result;

                foreach (var item in arr)
                {
                    var dict = item as Dictionary<string, object>;
                    if (dict == null || !dict.ContainsKey("loader")) continue;
                    var loader = dict["loader"] as Dictionary<string, object>;
                    if (loader == null || !loader.ContainsKey("version")) continue;
                    string v = Convert.ToString(loader["version"]);
                    if (!string.IsNullOrEmpty(v)) result.Versions.Add(v);
                }
            }
            catch (Exception ex)
            {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(ex, "Java/Forms/ClientInstallWindow.xaml.cs:624");

                result.Error = LanguageManager.Get("ClientInstall.LoaderListFailed") + " Quilt: "
                    + ex.Message;
            }
            return result;
        }

        private static string DownloadString(string url, int timeoutMs)
        {
            ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = "Mozilla/5.0";
            req.Timeout = timeoutMs;
            req.ReadWriteTimeout = timeoutMs;
            req.AllowAutoRedirect = true;

            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var stream = resp.GetResponseStream())
            using (var reader = new StreamReader(stream, Encoding.UTF8))
                return reader.ReadToEnd();
        }

        // ===================== 加载器版本号比较器 =====================
        // 排序规则（结果自上而下）：
        //   1. 数值主干大的在前               0.30.0 > 0.29.0
        //   2. 主干相同，无字母的正式版在前    0.30.0 > 0.30.0-Beta-2
        //   3. 都是预发布版，逐段倒序          0.30.0-Beta-2 > 0.30.0-Beta-1
        //      字母段按字母倒序（RC > Beta > Alpha），数字段按数值倒序（10 在 2 前）
        private sealed class LoaderVersionComparer : IComparer<string>
        {
            public static readonly LoaderVersionComparer Instance = new LoaderVersionComparer();

            private static readonly char[] RestSeparators = { ' ', '-', '.', '_', '+', '~', ',' };

            private LoaderVersionComparer() { }

            public int Compare(string x, string y)
            {
                if (ReferenceEquals(x, y)) return 0;

                bool xEmpty = string.IsNullOrEmpty(x);
                bool yEmpty = string.IsNullOrEmpty(y);
                if (xEmpty || yEmpty)
                {
                    if (xEmpty && yEmpty) return 0;
                    return xEmpty ? 1 : -1;          // 空版本排最后
                }

                x = x.Trim();
                y = y.Trim();

                int xEnd, yEnd;
                List<long> xCore = ReadNumberCore(x, out xEnd);
                List<long> yCore = ReadNumberCore(y, out yEnd);

                // 1) 数值主干
                int cmp = CompareCoreDescending(xCore, yCore);
                if (cmp != 0) return cmp;

                // 2) 去掉主干后剩下的部分：空的（正式版）排前面
                string xRest = x.Substring(xEnd).Trim(RestSeparators);
                string yRest = y.Substring(yEnd).Trim(RestSeparators);

                if (xRest.Length == 0 || yRest.Length == 0)
                {
                    if (xRest.Length == 0 && yRest.Length == 0) return 0;
                    return xRest.Length == 0 ? -1 : 1;
                }

                // 3) 都是预发布版
                return CompareTokensDescending(Tokenize(xRest), Tokenize(yRest));
            }

            // 读取开头的 "数字.数字.数字..." 主干，返回各段数字与主干结束位置
            private static List<long> ReadNumberCore(string s, out int end)
            {
                var parts = new List<long>();
                long value = 0;
                bool hasDigit = false;

                int i = 0;
                for (; i < s.Length; i++)
                {
                    char c = s[i];
                    if (c >= '0' && c <= '9')
                    {
                        value = value > (long.MaxValue - 9) / 10
                            ? long.MaxValue
                            : value * 10 + (c - '0');
                        hasDigit = true;
                    }
                    else if (c == '.' && hasDigit)
                    {
                        parts.Add(value);
                        value = 0;
                        hasDigit = false;
                    }
                    else
                    {
                        break;
                    }
                }

                if (hasDigit) parts.Add(value);
                end = i;
                return parts;
            }

            // 主干逐段比较，数值大的在前；段数不足按 0 补齐（1.2 与 1.2.0 视为相同）
            private static int CompareCoreDescending(List<long> x, List<long> y)
            {
                int n = Math.Max(x.Count, y.Count);
                for (int i = 0; i < n; i++)
                {
                    long a = i < x.Count ? x[i] : 0;
                    long b = i < y.Count ? y[i] : 0;
                    if (a != b) return b.CompareTo(a);
                }
                return 0;
            }

            // 把 "Beta-2" / "beta.1" / "rc1" 切成字母段与数字段
            private static List<string> Tokenize(string s)
            {
                var tokens = new List<string>();
                int i = 0;
                while (i < s.Length)
                {
                    if (!char.IsLetterOrDigit(s[i])) { i++; continue; }

                    bool digits = s[i] >= '0' && s[i] <= '9';
                    int start = i++;
                    while (i < s.Length && char.IsLetterOrDigit(s[i]) &&
                           (s[i] >= '0' && s[i] <= '9') == digits)
                        i++;

                    tokens.Add(s.Substring(start, i - start));
                }
                return tokens;
            }

            private static int CompareTokensDescending(List<string> x, List<string> y)
            {
                int n = Math.Min(x.Count, y.Count);
                for (int i = 0; i < n; i++)
                {
                    long xv, yv;
                    bool xIsNum = TryParseNumber(x[i], out xv);
                    bool yIsNum = TryParseNumber(y[i], out yv);

                    int cmp;
                    if (xIsNum && yIsNum)
                        cmp = yv.CompareTo(xv);                                        // 数字大的在前
                    else if (xIsNum || yIsNum)
                        cmp = xIsNum ? -1 : 1;                                         // 数字段排在字母段前
                    else
                        cmp = string.Compare(y[i], x[i], StringComparison.OrdinalIgnoreCase); // 字母倒序

                    if (cmp != 0) return cmp;
                }

                // 前缀相同：段数多的更"大"（Beta-2 在 Beta 之前）
                return y.Count.CompareTo(x.Count);
            }

            private static bool TryParseNumber(string s, out long value)
            {
                value = 0;
                if (s.Length == 0) return false;

                for (int i = 0; i < s.Length; i++)
                {
                    char c = s[i];
                    if (c < '0' || c > '9') return false;
                    value = value > (long.MaxValue - 9) / 10
                        ? long.MaxValue
                        : value * 10 + (c - '0');
                }
                return true;
            }
        }

        // ===================== 复选框联动 =====================
        private void LiteLoaderCheck_Changed(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            if (_suppressEvents) return;
            if (LiteLoaderCheck == null) return;
            UpdateHints();
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Forms/ClientInstallWindow.xaml.cs:825 LiteLoaderCheck_Changed");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Forms/ClientInstallWindow.xaml.cs:825 LiteLoaderCheck_Changed");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Forms/ClientInstallWindow.xaml.cs:825 LiteLoaderCheck_Changed");
        }
    }
}

        private void OptifineCheck_Changed(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            if (_suppressEvents) return;
            if (OptifineCheck == null) return;

            bool want = OptifineCheck.IsChecked == true;
            string loader = LoaderBox.SelectedItem as string;

            _suppressEvents = true;
            try
            {
                if (want && LoadersIncompatibleWithOptifine.Contains(loader ?? ""))
                {
                    int idx = Array.IndexOf(LoaderTypes, "Forge");
                    if (idx >= 0) LoaderBox.SelectedIndex = idx;
                    loader = "Forge";
                }
                OptifineVersionBox.IsEnabled = want;
            }
            finally
            {
                _suppressEvents = false;
            }

            RefreshOptifineDropdown();
            UpdateHints();
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Forms/ClientInstallWindow.xaml.cs:832 OptifineCheck_Changed");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Forms/ClientInstallWindow.xaml.cs:832 OptifineCheck_Changed");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Forms/ClientInstallWindow.xaml.cs:832 OptifineCheck_Changed");
        }
    }
}

        private void OptifineVersionBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            if (_suppressEvents) return;
            if (OptifineVersionBox == null) return;

            var item = OptifineVersionBox.SelectedItem as OptiFineItem;
            if (item == null) return;

            string loader = LoaderBox.SelectedItem as string;

            _suppressEvents = true;
            try
            {
                if (!string.IsNullOrEmpty(item.Forge) && !item.IsForgeUniversal)
                {
                    if (!"Forge".Equals(loader, StringComparison.OrdinalIgnoreCase))
                    {
                        int idx = Array.IndexOf(LoaderTypes, "Forge");
                        if (idx >= 0) LoaderBox.SelectedIndex = idx;
                    }
                    string forgeShort = ExtractForgeShort(item.Forge);
                    SelectLoaderVersionByValue(forgeShort);
                }
                else if (item.IsForgeUniversal)
                {
                    if (!"Forge".Equals(loader, StringComparison.OrdinalIgnoreCase))
                    {
                        int idx = Array.IndexOf(LoaderTypes, "Forge");
                        if (idx >= 0) LoaderBox.SelectedIndex = idx;
                    }
                    SelectLoaderVersionByValue(null);
                }
                else
                {
                    if (!"Vanilla".Equals(loader, StringComparison.OrdinalIgnoreCase))
                    {
                        int idx = Array.IndexOf(LoaderTypes, "Vanilla");
                        if (idx >= 0) LoaderBox.SelectedIndex = idx;
                    }
                    SelectLoaderVersionByValue(null);
                }
            }
            finally
            {
                _suppressEvents = false;
            }

            UpdateHints();
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Forms/ClientInstallWindow.xaml.cs:860 OptifineVersionBox_SelectionChanged");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Forms/ClientInstallWindow.xaml.cs:860 OptifineVersionBox_SelectionChanged");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Forms/ClientInstallWindow.xaml.cs:860 OptifineVersionBox_SelectionChanged");
        }
    }
}

        private void SelectLoaderVersionByValue(string version)
        {
            var entries = LoaderVersionBox.ItemsSource as List<LoaderVersionEntry>;
            if (entries == null) return;

            bool prev = _suppressEvents;
            _suppressEvents = true;
            try
            {
                for (int i = 0; i < entries.Count; i++)
                {
                    if (string.Equals(entries[i].Version, version, StringComparison.OrdinalIgnoreCase))
                    {
                        LoaderVersionBox.SelectedIndex = i;
                        return;
                    }
                }
                LoaderVersionBox.SelectedIndex = 0;
            }
            finally
            {
                _suppressEvents = prev;
            }
        }

        private string GetSelectedLoaderVersion()
        {
            var entry = LoaderVersionBox.SelectedItem as LoaderVersionEntry;
            return entry != null ? entry.Version : null;
        }

        // ===================== 提示更新 =====================
        private void UpdateHints()
        {
            string loader = LoaderBox.SelectedItem as string;

            if (_loadingLoaderVersions)
            {
                LoaderVersionHint.Text = string.Format(
                    LanguageManager.Get("ClientInstall.LoadingVersionsDetailed"),
                    _loadingLoaderGameVersion ?? _gameVersion ?? "", _loadingLoaderName ?? loader ?? "");
            }
            else if (!string.IsNullOrEmpty(_lastLoaderVersionError))
            {
                LoaderVersionHint.Text = _lastLoaderVersionError;
            }
            else
            {
                switch (loader)
                {
                    case "Vanilla":
                        LoaderVersionHint.Text = LanguageManager.Get("ClientInstall.VanillaHint");
                        break;
                    case "Forge":
                        LoaderVersionHint.Text = LanguageManager.Get("ClientInstall.ForgeHint");
                        break;
                    case "NeoForge":
                    case "Fabric":
                    case "LegacyFabric":
                    case "Quilt":
                        LoaderVersionHint.Text = LanguageManager.Get("ClientInstall.LoaderHint");
                        break;
                    case "LabyMod":
                        LoaderVersionHint.Text = "LabyMod 会自动使用最新版本，无需选择";
                        break;
                }

                if (!"Vanilla".Equals(loader, StringComparison.OrdinalIgnoreCase) &&
                    !LoadersWithoutVersionChoice.Contains(loader ?? "") &&
                    LoaderVersionBox.ItemsSource != null)
                {
                    var entries = LoaderVersionBox.ItemsSource as List<LoaderVersionEntry>;
                    int count = entries != null ? entries.Count - 1 : 0;
                    if (count > 0)
                        LoaderVersionHint.Text += string.Format(
                            LanguageManager.Get("ClientInstall.LoadedCount"), count);
                    else
                        LoaderVersionHint.Text += LanguageManager.Get("ClientInstall.NoVersions");
                }
            }

            if (LiteLoaderHint != null && LiteLoaderCheck != null)
            {
                if (LiteLoaderCheck.IsChecked == true)
                {
                    if ("Forge".Equals(loader, StringComparison.OrdinalIgnoreCase))
                        LiteLoaderHint.Text = "将与 Forge 一起安装（合并为一个版本）";
                    else
                        LiteLoaderHint.Text = "将作为独立加载器安装";
                }
                else
                {
                    LiteLoaderHint.Text = "仅支持 Minecraft 1.12.2 及以下，可与 Forge 共存";
                }
            }

            if (OptifineCheck.IsChecked == true)
            {
                int count = OptifineVersionBox.ItemsSource == null
                    ? 0
                    : ((IEnumerable<object>)OptifineVersionBox.ItemsSource).Count();

                if (_loadingOptifine)
                    OptifineHint.Text = LanguageManager.Get("ClientInstall.OptifineLoading");
                else if (count == 0)
                    OptifineHint.Text = LanguageManager.Get("ClientInstall.OptifineNone");
                else
                    OptifineHint.Text = string.Format(
                        LanguageManager.Get("ClientInstall.OptifineLoaded"), count);
            }
            else
            {
                OptifineHint.Text = LanguageManager.Get("ClientInstall.OptifineHint");
            }
        }

        // ===================== OptiFine 列表 =====================
        private async Task LoadOptifineListAsync()
        {
            if (string.IsNullOrEmpty(_gameVersion)) return;

            _loadingOptifine = true;
            UpdateHints();

            string url = BMCL_BASE + "/optifine/" + Uri.EscapeDataString(_gameVersion);

            List<OptiFineItem> list = null;
            try
            {
                list = await Task.Run(() => FetchOptifineList(url));
            }
            catch (Exception ex)
            {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(ex, "Java/Forms/ClientInstallWindow.xaml.cs:1023");

                System.Diagnostics.Debug.WriteLine(
                    "[ClientInstallView] 加载 OptiFine 列表失败: " + ex);
            }

            _loadingOptifine = false;
            if (list == null) list = new List<OptiFineItem>();
            _allOptifine = list;

            RefreshOptifineDropdown();
            UpdateHints();
        }

        private static List<OptiFineItem> FetchOptifineList(string url)
        {
            var result = new List<OptiFineItem>();
            try
            {
                string json = DownloadString(url, 15000);
                if (string.IsNullOrEmpty(json)) return result;

                var arr = new JavaScriptSerializer().Deserialize<ArrayList>(json);
                if (arr == null) return result;

                foreach (var item in arr)
                {
                    var dict = item as Dictionary<string, object>;
                    if (dict == null) continue;

                    string patch = dict.ContainsKey("patch") ? Convert.ToString(dict["patch"]) : null;
                    if (string.IsNullOrEmpty(patch)) continue;

                    result.Add(new OptiFineItem
                    {
                        McVersion = dict.ContainsKey("mcversion") ? Convert.ToString(dict["mcversion"]) : "",
                        Patch = patch,
                        Type = dict.ContainsKey("type") ? Convert.ToString(dict["type"]) : "",
                        FileName = dict.ContainsKey("filename") ? Convert.ToString(dict["filename"]) : "",
                        Forge = dict.ContainsKey("forge") ? Convert.ToString(dict["forge"]) : "",
                    });
                }
            }
            catch (Exception ex)
            {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(ex, "Java/Forms/ClientInstallWindow.xaml.cs:1066");

                System.Diagnostics.Debug.WriteLine(
                    "[ClientInstallView] 解析 OptiFine 列表失败: " + ex);
            }

            result.Sort((a, b) => string.Compare(b.Patch, a.Patch, StringComparison.Ordinal));
            return result;
        }

        private void RefreshOptifineDropdown()
        {
            if (OptifineVersionBox == null) return;
            if (_allOptifine == null) return;

            string loader = LoaderBox.SelectedItem as string;

            List<OptiFineItem> filtered;

            if ("Forge".Equals(loader, StringComparison.OrdinalIgnoreCase))
            {
                string forgeShort = GetSelectedLoaderVersion();

                filtered = _allOptifine.Where(v =>
                {
                    if (string.IsNullOrEmpty(v.Forge)) return false;
                    if (v.IsForgeUniversal) return true;
                    if (string.IsNullOrEmpty(forgeShort)) return true;
                    return ExtractForgeShort(v.Forge)
                        .Equals(forgeShort, StringComparison.OrdinalIgnoreCase);
                }).ToList();
            }
            else
            {
                filtered = new List<OptiFineItem>(_allOptifine);
            }

            object prev = OptifineVersionBox.SelectedItem;

            _suppressEvents = true;
            try
            {
                OptifineVersionBox.ItemsSource = filtered;

                bool restored = false;
                if (prev != null)
                {
                    var same = filtered.FirstOrDefault(v =>
                        v.Patch == ((OptiFineItem)prev).Patch &&
                        v.Type == ((OptiFineItem)prev).Type);
                    if (same != null)
                    {
                        OptifineVersionBox.SelectedItem = same;
                        restored = true;
                    }
                }

                if (!restored && filtered.Count > 0)
                    OptifineVersionBox.SelectedIndex = 0;
                else if (filtered.Count == 0)
                    OptifineVersionBox.SelectedItem = null;
            }
            finally
            {
                _suppressEvents = false;
            }
        }

        private static string ExtractForgeShort(string forge)
        {
            if (string.IsNullOrEmpty(forge)) return "";
            int dash = forge.IndexOf('-');
            if (dash > 0 && dash < forge.Length - 1)
                return forge.Substring(dash + 1);
            return forge;
        }

        // ===================== 安装 =====================
        private void Install_Click(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            string gameVersion = (_gameVersion ?? "").Trim();
            string loaderName = LoaderBox.SelectedItem as string;
            string loaderVersion = (GetSelectedLoaderVersion() ?? "").Trim();
            bool withLiteLoader = LiteLoaderCheck.IsChecked == true;
            bool withOptifine = OptifineCheck.IsChecked == true;
            var optifineItem = OptifineVersionBox.SelectedItem as OptiFineItem;
            string optifineVersion = optifineItem != null ? optifineItem.Patch : "";

            if (string.IsNullOrEmpty(gameVersion))
            {
                LanguageManager.ShowInfo("ClientInstall.NoVersion");
                return;
            }

            if (string.IsNullOrEmpty(loaderName))
                loaderName = "Vanilla";

            bool isLabyMod = "LabyMod".Equals(loaderName, StringComparison.OrdinalIgnoreCase);

            if (withLiteLoader && !LoadersCompatibleWithLiteLoader.Contains(loaderName))
            {
                LanguageManager.ShowWarning("ClientInstall.OptifineConflict", loaderName);
                return;
            }

            if (withOptifine && LoadersIncompatibleWithOptifine.Contains(loaderName))
            {
                LanguageManager.ShowWarning("ClientInstall.OptifineConflict", loaderName);
                return;
            }

            string loaderType = loaderName;
            if (!string.IsNullOrEmpty(loaderVersion) &&
                !"Vanilla".Equals(loaderName, StringComparison.OrdinalIgnoreCase) &&
                !isLabyMod)
            {
                loaderType += "[" + loaderVersion + "]";
            }

            if (withLiteLoader)
                loaderType += "LiteLoader";

            if (withOptifine)
            {
                loaderType += "OptiFine";
                if (!string.IsNullOrEmpty(optifineVersion))
                    loaderType += "[" + optifineVersion + "]";
            }

            string gameDir = App.Config.GameDir;

            // 同一个「版本 + 加载器」不重复开任务，避免两个任务写同一个版本目录；
            // 不同版本之间允许同时安装。
            string installKey = gameVersion + "|" + loaderType;
            if (_runningInstalls.Contains(installKey))
            {
                TaskGroup existingGroup;
                bool stillActive = _installGroups.TryGetValue(installKey, out existingGroup) &&
                    existingGroup != null &&
                    TaskCenter.Instance.Groups.Contains(existingGroup) &&
                    (existingGroup.State == TaskState.Running || existingGroup.State == TaskState.Pending);
                if (stillActive)
                {
                    LanguageManager.ShowInfo("ClientInstall.AlreadyInstalling", gameVersion);
                    return;
                }
                // 任务已被右键删除 / 已取消但结束回调尚未到达：清掉陈旧占位，允许立即重试。
                if (existingGroup != null && existingGroup.State == TaskState.Running)
                {
                    try { existingGroup.Cancel(); } catch { }
                }
                _runningInstalls.Remove(installKey);
                _installGroups.Remove(installKey);
            }

            // ★ 建组（组名按界面语言）
            string groupName = "Vanilla".Equals(loaderName, StringComparison.OrdinalIgnoreCase)
                ? string.Format(TaskText.Get("Task.InstallGroup", "Install Minecraft {0}"), gameVersion)
                : string.Format(TaskText.Get("Task.InstallGroupWithLoader", "Install Minecraft {0} + {1}"),
                                gameVersion, loaderName);

            var group = TaskCenter.Instance.CreateGroup(groupName);
            group.State = TaskState.Running;
            group.IsIndeterminate = true;
            group.SummaryText = TaskText.Summary(TaskState.Running);
            TaskCenter.Instance.NotifyStateChanged();

            _currentTaskGroup = group;
            StartInstallStatusTimer(group);

            _activeInstalls++;
            _runningInstalls.Add(installKey);
            _installGroups[installKey] = group;
            InstallStatusText.Text = LanguageManager.Get("ClientInstall.Installing");
            InstallStatusText.Foreground = SetStatusBrush("#4F46E5");

            // 表单不再禁用：装 A 的同时可以切加载器装 B，各自进任务页

            try { InstallStarted?.Invoke(this, EventArgs.Empty); }
            catch (Exception ex)
            {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(ex, "Java/Forms/ClientInstallWindow.xaml.cs:1228");

                System.Diagnostics.Debug.WriteLine(
                    "[ClientInstallView] InstallStarted 事件处理失败: " + ex);
            }

            // ★ InstallCompleted 改到安装结束后再发（见 RunInstallAsync 的 finally）：
            //   这样安装页会留在前台显示实时状态，而不是一点安装就切回版本列表。

            // ★ 后台跑（不阻塞 UI）
            RunInstallAsync(group, loaderType, gameVersion, gameDir);
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Forms/ClientInstallWindow.xaml.cs:1165 Install_Click");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Forms/ClientInstallWindow.xaml.cs:1165 Install_Click");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Forms/ClientInstallWindow.xaml.cs:1165 Install_Click");
        }
    }
}

        // ★ 后台实际安装流程
        private async Task RunInstallAsync(TaskGroup group, string loaderType,
                                   string gameVersion, string gameDir)
        {
            bool success = false;
            string installKey = gameVersion + "|" + loaderType;
            var cts = new CancellationTokenSource();

            // 右键「取消」用：任务组持有同一个 cts
            group.Cancellation = cts;
            // 把 cts 存到 group 上，方便"取消"按钮用
            // （后面要加取消功能时直接从 group 拿）

            try
            {
                group.AppendLogs(new[]
                {
            "[Launcher] Begin install",
            "[Launcher] Version : " + gameVersion,
            "[Launcher] Loader  : " + loaderType,
            "[Launcher] Dir     : " + gameDir,
        });

                int rc = await VersionInstaller.RunAsync(
                    "client", loaderType, gameVersion, gameDir, "none",
                    log: line =>
                    {
                        group.AppendLogs(new[] { line });
                        UpdateInstallStatus(line);
                    },
                    group: group,
                    cts: cts);

                success = (rc == 0);
            }
            catch (Exception ex)
            {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(ex, "Java/Forms/ClientInstallWindow.xaml.cs:1276");

                group.AppendLogs(new[] { "[Launcher] Error: " + ex.Message });
            }
            finally
            {
                if (group.State != TaskState.Canceled)
                {
                    group.IsIndeterminate = false;
                    group.OverallProgress = success ? 1 : 0;
                    group.State = success ? TaskState.Success : TaskState.Failed;
                    group.SummaryText = TaskText.Summary(success ? TaskState.Success : TaskState.Failed);
                    TaskCenter.Instance.NotifyStateChanged();
                    if (success)
                    {
                        InstallStatusText.Foreground = SetStatusBrush("#15803D");
                    }
                    else
                    {
                        InstallStatusText.Foreground = SetStatusBrush("#DC2626");
                        if (string.IsNullOrWhiteSpace(InstallStatusText.Text))
                            InstallStatusText.Text = TaskText.Summary(TaskState.Failed);
                    }
                }

                _activeInstalls = Math.Max(0, _activeInstalls - 1);
                // 如果旧任务的 finally 晚于同一 key 的新任务，不能把新任务的占位一起删掉。
                TaskGroup mappedGroup;
                if (_installGroups.TryGetValue(installKey, out mappedGroup) &&
                    ReferenceEquals(mappedGroup, group))
                {
                    _installGroups.Remove(installKey);
                    _runningInstalls.Remove(installKey);
                }

                InstallButton.IsEnabled = true;
                CancelButton.IsEnabled = true;
                BackButton.IsEnabled = true;

                // 只有"当前组"结束时才停状态栏定时器：多任务并行时互不干扰
                if (ReferenceEquals(_currentTaskGroup, group))
                {
                    _currentTaskGroup = null;
                    StopInstallStatusTimer();
                }

                // 安装结束：通知 DownloadView（不再自动切页，允许继续装下一个）
                try { InstallCompleted?.Invoke(this, EventArgs.Empty); }
                catch (Exception ex)
                {
                    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(ex, "Java/Forms/ClientInstallWindow.xaml.cs:1307");

                    System.Diagnostics.Debug.WriteLine(
                        "[ClientInstallView] InstallCompleted 事件处理失败: " + ex);
                }
            }
        }

        /// <summary>
        /// 把安装器输出的最后一行显示到安装页状态栏，避免"原版下完了、加载器在装却一个字都没有"。
        /// </summary>
        private static Brush SetStatusBrush(string hex)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            brush.Freeze();
            return brush;
        }

        private void UpdateInstallStatus(string line)
        {
            if (InstallStatusText == null || string.IsNullOrEmpty(line)) return;

            // 进度行里带 \r，先拍平再显示
            string text = line.Replace('\r', ' ').Trim();
            if (text.Length == 0) return;

            if (Dispatcher.CheckAccess())
                InstallStatusText.Text = text;
            else
                Dispatcher.BeginInvoke(new Action(() => InstallStatusText.Text = text));
        }

        /// <summary>安装期间每 0.5 秒把任务组的"当前动作"（阶段名 + 进度）刷到状态栏。</summary>
        private void StartInstallStatusTimer(TaskGroup group)
        {
            StopInstallStatusTimer();

            _installStatusTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(500)
            };

            _installStatusTimer.Tick += (s, e) =>
            {
                if (group == null || InstallStatusText == null) return;

                string text = group.CurrentAction;
                if (!string.IsNullOrEmpty(text))
                    InstallStatusText.Text = text;
            };

            _installStatusTimer.Start();
        }

        private void StopInstallStatusTimer()
        {
            if (_installStatusTimer == null) return;

            _installStatusTimer.Stop();
            _installStatusTimer = null;
        }

        private void SetFormEnabled(bool enabled)
        {
            string loader = LoaderBox.SelectedItem as string;
            bool isVanilla = "Vanilla".Equals(loader, StringComparison.OrdinalIgnoreCase);
            bool isLabyMod = "LabyMod".Equals(loader, StringComparison.OrdinalIgnoreCase);
            bool needsVersionChoice = !isVanilla && !LoadersWithoutVersionChoice.Contains(loader ?? "");

            LoaderBox.IsEnabled = enabled;
            LoaderVersionBox.IsEnabled = enabled && needsVersionChoice;

            if (isLabyMod)
            {
                LiteLoaderCheck.IsEnabled = false;
                OptifineCheck.IsEnabled = false;
            }
            else
            {
                LiteLoaderCheck.IsEnabled = enabled &&
                    LoadersCompatibleWithLiteLoader.Contains(loader ?? "");
                OptifineCheck.IsEnabled = enabled &&
                    !LoadersIncompatibleWithOptifine.Contains(loader ?? "");
            }

            OptifineVersionBox.IsEnabled = enabled && OptifineCheck.IsChecked == true;
        }

        // ===================== 日志批量合并 =====================
        private void AppendLogLines(List<string> lines)
        {
            if (lines == null || lines.Count == 0) return;

            lock (_logBufLock)
            {
                _logBuf.AddRange(lines);
                if (_logFlushScheduled) return;
                _logFlushScheduled = true;
            }

            if (Dispatcher.CheckAccess())
                ScheduleLogFlush();
            else
                Dispatcher.BeginInvoke(DispatcherPriority.Background,
                    new Action(ScheduleLogFlush));
        }

        private void ScheduleLogFlush()
        {
            double elapsed = (DateTime.UtcNow - _lastLogFlush).TotalMilliseconds;
            if (elapsed >= LOG_FLUSH_INTERVAL_MS)
                FlushLogBuffer();
            else
            {
                var timer = new DispatcherTimer
                {
                    Interval = TimeSpan.FromMilliseconds(LOG_FLUSH_INTERVAL_MS - elapsed)
                };
                timer.Tick += (s, e) => { timer.Stop(); FlushLogBuffer(); };
                timer.Start();
            }
        }

        private void FlushLogBuffer()
        {
            List<string> batch;
            lock (_logBufLock)
            {
                if (_logBuf.Count == 0)
                {
                    _logFlushScheduled = false;
                    return;
                }

                batch = new List<string>(_logBuf);
                _logBuf.Clear();
                _logFlushScheduled = false;
            }

            _lastLogFlush = DateTime.UtcNow;
            DoAppendLogLines(batch);
        }

        private void DoAppendLogLines(List<string> lines)
        {
            if (lines == null || lines.Count == 0) return;

            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(
                    DispatcherPriority.Background,
                    new Action<List<string>>(DoAppendLogLines),
                    lines);
                return;
            }

            // 1) 写回原控制台（调试用）。注意安装期间 Console.Out 已被重定向，
            //    若仍写 Console.Out 会再次触发 AppendLogLines，形成死循环。
            try
            {
                var original = _originalOut;
                if (original != null && !ReferenceEquals(original, Console.Out))
                {
                    foreach (var line in lines)
                        original.WriteLine(line);
                    original.Flush();
                }
            }
            catch (Exception ex)
            {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(ex, "Java/Forms/ClientInstallWindow.xaml.cs:1468");

                System.Diagnostics.Debug.WriteLine(
                    "[ClientInstallView] 写回原控制台失败: " + ex.Message);
            }

            // 2) 写入当前 TaskGroup（任务页日志区的数据源）
            var g = _currentTaskGroup;
            if (g != null) g.AppendLogs(lines);
        }

        // ===================== 返回 / 取消 =====================
        private void Back_Click(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            // 安装中可以返回：任务继续在后台跑，进度去「任务」页看
            try { BackRequested?.Invoke(this, EventArgs.Empty); }
            catch (Exception ex)
            {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(ex, "Java/Forms/ClientInstallWindow.xaml.cs:1484");

                System.Diagnostics.Debug.WriteLine(
                    "[ClientInstallView] BackRequested 事件处理失败: " + ex);
            }
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Forms/ClientInstallWindow.xaml.cs:1509 Back_Click");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Forms/ClientInstallWindow.xaml.cs:1509 Back_Click");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Forms/ClientInstallWindow.xaml.cs:1509 Back_Click");
        }
    }
}

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            try { BackRequested?.Invoke(this, EventArgs.Empty); }
            catch (Exception ex)
            {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(ex, "Java/Forms/ClientInstallWindow.xaml.cs:1494");

                System.Diagnostics.Debug.WriteLine(
                    "[ClientInstallView] CancelRequested 事件处理失败: " + ex);
            }
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Forms/ClientInstallWindow.xaml.cs:1522 Cancel_Click");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Forms/ClientInstallWindow.xaml.cs:1522 Cancel_Click");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Forms/ClientInstallWindow.xaml.cs:1522 Cancel_Click");
        }
    }
}
    }
}
