using Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages;
using Microsoft.Win32;
using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using static Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    public partial class ModVersionsWindow : UserControl
    {
        /// <summary>点「返回」时通知宿主收起本页。</summary>
        public event EventHandler BackRequested;

        /// <summary>点前置条目时通知宿主打开另一个 Mod 的详情页。</summary>
        public event EventHandler<OpenModEventArgs> OpenModRequested;

        private readonly string _modId;
        private readonly ModProjectType _projectType;
        private readonly string _minecraftDir;
        private readonly string _currentVersion;

        /// <summary>整合包封面地址（Modrinth 上常是 WEBP），安装时存到 Launcher Setting\version\&lt;版本名&gt;\。</summary>
        private readonly string _iconUrl;

        /// <summary>窗口标题用的整合包名（任务栏里也用它）。</summary>
        private readonly string _title;
        private readonly string _description;

        private List<ModVersion> _allVersions = new List<ModVersion>();

        private bool _loading;

        public ModVersionsWindow(string modId, ModProjectType type, string title,
            string iconUrl = null, string description = null)
        {
            InitializeComponent();

            _modId = modId;
            _projectType = type;
            _minecraftDir = MinecraftCore.GetMinecraftDir();
            _currentVersion = App.Config.CurrentVersion;
            _iconUrl = iconUrl;
            _description = description;

            // 优先用本地译名表把 mod 名转成 "中文 (英文)" 展示
            string display = string.IsNullOrEmpty(title) ? modId : title;
            string zh = ModTranslationService.GetChineseName(title);
            if (!string.IsNullOrEmpty(zh) && zh != title)
                display = zh + " (" + title + ")";

            _title = display;
            TitleText.Text = LanguageManager.Get("ModVersions.TitlePrefix") + display;
            ModTitleText.Text = display;
            ModDescriptionText.Text = description ?? "";
            ModDescriptionText.Visibility = string.IsNullOrEmpty(description)
                ? Visibility.Collapsed : Visibility.Visible;

            _ = LoadHeaderIconAsync();

            Loaded += (s, e) => _ = LoadVersionsAsync();
        }

        private async Task LoadHeaderIconAsync()
        {
            if (string.IsNullOrEmpty(_iconUrl)) return;

            try
            {
                string url = _iconUrl;
                var bmp = await Task.Run(() =>
                {
                    try
                    {
                        using (var wc = new WebClient())
                        {
                            wc.Headers.Add("User-Agent", "JerryStudioLauncher/1.0");
                            byte[] data = wc.DownloadData(url);
                            return WebPHelper.DecodeToBitmapSource(data, null);
                        }
                    }
                    catch (Exception __jclEx) {
                        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Mod/ModVersionsWindow.xaml.cs:98");
 return null; }
                });

                if (bmp != null) ModIcon.Source = bmp;
            }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Mod/ModVersionsWindow.xaml.cs:103");
 }
        }

        private void OpenWebsite_Click(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            if (string.IsNullOrEmpty(_modId)) return;

            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "https://modrinth.com/mod/" + Uri.EscapeDataString(_modId),
                    UseShellExecute = true,
                });
            }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Mod/ModVersionsWindow.xaml.cs:118");
 }
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Mod/ModVersionsWindow.xaml.cs:110 OpenWebsite_Click");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Mod/ModVersionsWindow.xaml.cs:110 OpenWebsite_Click");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Mod/ModVersionsWindow.xaml.cs:110 OpenWebsite_Click");
        }
    }
}

        private async Task LoadVersionsAsync()
        {
            if (_loading) return;
            _loading = true;

            StatusText.Text = LanguageManager.Get("ModVersions.Loading");
            RowList.ItemsSource = new List<InstallRow>();
            SearchBox.IsEnabled = false;

            try
            {
                var list = await Task.Run(() => ModApiService.GetModVersions(_modId));
                _allVersions = list ?? new List<ModVersion>();

                if (_allVersions.Count == 0)
                {
                    StatusText.Text = LanguageManager.Get("ModVersions.CountZero");
                    return;
                }

                BuildRows();
            }
            catch (Exception ex)
            {
                App.AppLog.recordLog(App.AppLog.LogLevel.Error, "[ModVersions] 加载版本失败: " + ex.Message);
                StatusText.Text = LanguageManager.Get("Download.Failure") + "：" + ex.Message;
            }
            finally
            {
                _loading = false;
                SearchBox.IsEnabled = true;
            }
        }

        /// <summary>
        /// 按「Minecraft 版本 + 加载器」组合生成安装行：
        /// 每行一个下拉框，里面是符合该组合的全部 Mod 版本（内部固定按发布时间降序）。
        /// </summary>
        private void BuildRows()
        {
            string search = (SearchBox.Text ?? "").Trim().ToLowerInvariant();

            var versions = (_allVersions ?? new List<ModVersion>())
                .Where(v => string.IsNullOrEmpty(search) ||
                            (v.VersionNumber ?? "").ToLowerInvariant().Contains(search))
                .OrderByDescending(v => v.DatePublished)
                .ToList();

            var rows = new List<InstallRow>();

            bool groupByLoader = _projectType == ModProjectType.Mod ||
                                 _projectType == ModProjectType.Modpack;

            var combos = new Dictionary<string, InstallRow>(StringComparer.OrdinalIgnoreCase);

            foreach (var v in versions)
            {
                if (v.GameVersions == null || v.GameVersions.Count == 0) continue;

                foreach (var gv in v.GameVersions)
                {
                    if (string.IsNullOrEmpty(gv)) continue;

                    if (groupByLoader)
                    {
                        if (v.Loaders == null || v.Loaders.Count == 0) continue;

                        foreach (var ld in v.Loaders)
                        {
                            if (string.IsNullOrEmpty(ld)) continue;
                            if (ld.Equals("datapack", StringComparison.OrdinalIgnoreCase)) continue;

                            string key = gv + "|" + ld;
                            InstallRow row;
                            if (!combos.TryGetValue(key, out row))
                            {
                                row = new InstallRow
                                {
                                    Title = gv + "   ·   " + DisplayLoader(ld),
                                    Subtitle = "",
                                    MinecraftVersion = gv,
                                    LoaderType = ld,
                                    AllowDeps = _projectType == ModProjectType.Mod,
                                    Versions = new List<ModVersion>(),
                                };
                                combos[key] = row;
                                rows.Add(row);
                            }

                            row.Versions.Add(v);
                        }
                    }
                    else
                    {
                        InstallRow row;
                        if (!combos.TryGetValue(gv, out row))
                        {
                            row = new InstallRow
                            {
                                Title = gv,
                                Subtitle = "",
                                MinecraftVersion = gv,
                                AllowDeps = false,
                                Versions = new List<ModVersion>(),
                            };
                            combos[gv] = row;
                            rows.Add(row);
                        }

                        row.Versions.Add(v);
                    }
                }
            }

            if (rows.Count == 0)
            {
                rows.Add(new InstallRow
                {
                    Title = LanguageManager.Get("ModVersions.AllVersions"),
                    Subtitle = "",
                    Versions = versions,
                    SelectedVersion = versions.Count > 0 ? versions[0] : null,
                });
            }
            else
            {
                foreach (var row in rows)
                {
                    row.Versions = row.Versions
                        .OrderByDescending(v => v.DatePublished)
                        .ToList();
                    row.Subtitle = string.Format(
                        LanguageManager.Get("ModVersions.VersionCount"), row.Versions.Count);
                    row.SelectedVersion = row.Versions[0];
                }

                // 行顺序：Minecraft 版本降序，同版本按加载器名
                rows.Sort((a, b) =>
                {
                    int mc = CompareMinecraftVersions(b.MinecraftVersion, a.MinecraftVersion);
                    if (mc != 0) return mc;
                    return string.Compare(a.LoaderType ?? "", b.LoaderType ?? "",
                                          StringComparison.OrdinalIgnoreCase);
                });
            }

            foreach (var row in rows)
            {
                row.Links = row.Versions
                    .Select(v => new VersionLink { Version = v, Row = row })
                    .ToList();
            }

            _rows = rows;
            RowList.ItemsSource = rows;

            if (CountText != null)
            {
                CountText.Text = string.Format(
                    LanguageManager.Get("ModVersions.CountInfo"),
                    _allVersions.Count, versions.Count);
            }
        }

        private List<InstallRow> _rows = new List<InstallRow>();

        /// <summary>版本列表页里的一行：某个 Mod 版本 + 它所属的 MC/加载器组。</summary>
        public class VersionLink
        {
            public ModVersion Version { get; set; }
            public InstallRow Row { get; set; }
        }
        private readonly Dictionary<string, ImageSource> _depIconCache =
            new Dictionary<string, ImageSource>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, List<ModVersion>> _depVersionsCache =
            new Dictionary<string, List<ModVersion>>(StringComparer.OrdinalIgnoreCase);
        private int _depGeneration;

        private void OnRowSelectedVersionChanged(object sender, EventArgs e)
        {
            RecomputePageDependencies();
        }

        /// <summary>
        /// 页面级前置依赖：先显示直接依赖，再异步展开所有子孙依赖（合并到必须/可选里）。
        /// </summary>
        private void RecomputePageDependencies()
        {
            int generation = ++_depGeneration;

            var required = new Dictionary<string, DependencyEntry>(StringComparer.OrdinalIgnoreCase);
            var optional = new Dictionary<string, DependencyEntry>(StringComparer.OrdinalIgnoreCase);

            foreach (var row in _rows)
            {
                var deps = row.SelectedVersion != null ? row.SelectedVersion.Dependencies : null;
                if (deps == null) continue;

                foreach (var dep in deps)
                {
                    if (dep == null) continue;
                    if (string.IsNullOrEmpty(dep.ProjectId) && string.IsNullOrEmpty(dep.FileName))
                        continue;

                    string title = !string.IsNullOrEmpty(dep.FileName) ? dep.FileName : dep.ProjectId;
                    string key = !string.IsNullOrEmpty(dep.ProjectId) ? dep.ProjectId : title;

                    Dictionary<string, DependencyEntry> target;
                    if (dep.IsRequired) target = required;
                    else if (dep.IsOptional) target = optional;
                    else continue;

                    if (!target.ContainsKey(key))
                    {
                        ImageSource icon = null;
                        if (!string.IsNullOrEmpty(dep.ProjectId))
                            _depIconCache.TryGetValue(dep.ProjectId, out icon);

                        target[key] = new DependencyEntry
                        {
                            ProjectId = dep.ProjectId,
                            Title = title,
                            Icon = icon,
                        };
                    }
                }
            }

            ApplyPageDependencyLists(required.Values.ToList(), optional.Values.ToList());

            _ = ExpandTransitiveDependenciesAsync(generation);
        }

        private void ApplyPageDependencyLists(List<DependencyEntry> requiredList,
            List<DependencyEntry> optionalList)
        {
            RequiredDepsList.ItemsSource = requiredList;
            OptionalDepsList.ItemsSource = optionalList;

            RequiredDepsPanel.Visibility = requiredList.Count > 0
                ? Visibility.Visible : Visibility.Collapsed;
            OptionalDepsPanel.Visibility = optionalList.Count > 0
                ? Visibility.Visible : Visibility.Collapsed;

            _ = ResolvePageDependencyTitlesAsync(requiredList, optionalList);
        }

        private async Task ResolvePageDependencyTitlesAsync(List<DependencyEntry> required,
            List<DependencyEntry> optional)
        {
            var all = new List<DependencyEntry>();
            all.AddRange(required);
            all.AddRange(optional);

            var ids = all
                .Where(d => !string.IsNullOrEmpty(d.ProjectId) && d.Title == d.ProjectId)
                .Select(d => d.ProjectId)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            foreach (var id in ids)
            {
                string title = null;
                try { title = await Task.Run(() => ModApiService.GetProjectTitle(id)); }
                catch (Exception __jclEx) {
                    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Mod/ModVersionsWindow.xaml.cs:385");
 }

                if (!string.IsNullOrEmpty(title))
                {
                    foreach (var d in all)
                    {
                        if (string.Equals(d.ProjectId, id, StringComparison.OrdinalIgnoreCase))
                            d.Title = title;
                    }
                }

                // 图标也一起取（WebP/PNG 都能解），并缓存，切换版本时不用重复下载
                ImageSource icon = null;
                _depIconCache.TryGetValue(id, out icon);

                if (icon == null)
                {
                    try
                    {
                        string iconUrl = await Task.Run(() => ModApiService.GetProjectIconUrl(id));
                        if (!string.IsNullOrEmpty(iconUrl))
                        {
                            icon = await Task.Run(() =>
                            {
                                try
                                {
                                    using (var wc = new WebClient())
                                    {
                                        wc.Headers.Add("User-Agent", "JerryStudioLauncher/1.0");
                                        byte[] data = wc.DownloadData(iconUrl);
                                        return WebPHelper.DecodeToBitmapSource(data, null);
                                    }
                                }
                                catch (Exception __jclEx) {
                                    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Mod/ModVersionsWindow.xaml.cs:418");
 return null; }
                            });

                            if (icon != null) _depIconCache[id] = icon;
                        }
                    }
                    catch (Exception __jclEx) {
                        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Mod/ModVersionsWindow.xaml.cs:424");
 }
                }

                if (icon != null)
                {
                    foreach (var d in all)
                    {
                        if (string.Equals(d.ProjectId, id, StringComparison.OrdinalIgnoreCase))
                            d.Icon = icon;
                    }
                }
            }
        }

        /// <summary>把直接依赖递归展开成完整依赖树，合并到页面顶部列表。</summary>
        private async Task ExpandTransitiveDependenciesAsync(int generation)
        {
            var required = new Dictionary<string, DepNode>(StringComparer.OrdinalIgnoreCase);
            var optional = new Dictionary<string, DepNode>(StringComparer.OrdinalIgnoreCase);

            foreach (var row in _rows)
            {
                var nodes = await ResolveTransitiveDependenciesAsync(row);
                if (generation != _depGeneration) return;

                foreach (var node in nodes)
                {
                    if (string.IsNullOrEmpty(node.ProjectId)) continue;

                    if (node.Required)
                    {
                        required[node.ProjectId] = node;
                        optional.Remove(node.ProjectId);
                    }
                    else if (!required.ContainsKey(node.ProjectId) &&
                             !optional.ContainsKey(node.ProjectId))
                    {
                        optional[node.ProjectId] = node;
                    }
                }
            }

            if (generation != _depGeneration) return;

            ApplyPageDependencyLists(NodesToEntries(required), NodesToEntries(optional));
        }

        private List<DependencyEntry> NodesToEntries(Dictionary<string, DepNode> nodes)
        {
            var list = new List<DependencyEntry>();
            foreach (var n in nodes.Values)
            {
                ImageSource icon = null;
                _depIconCache.TryGetValue(n.ProjectId, out icon);

                list.Add(new DependencyEntry
                {
                    ProjectId = n.ProjectId,
                    Title = n.Title,
                    Icon = icon,
                });
            }
            return list;
        }

        /// <summary>
        /// 递归解析依赖树：Iris → Sodium → Fabric API。
        /// 若依赖声明了具体版本（version_id），直接用该版本读它的依赖；
        /// 否则取符合该 MC 版本 + 加载器的最新版本。
        /// </summary>
        private Task<List<DepNode>> ResolveTransitiveDependenciesAsync(InstallRow row)
        {
            if (row == null || row.SelectedVersion == null)
                return Task.FromResult(new List<DepNode>());

            return ResolveTransitiveDependenciesAsync(row.SelectedVersion,
                row.MinecraftVersion, row.LoaderType);
        }

        private async Task<List<DepNode>> ResolveTransitiveDependenciesAsync(ModVersion root,
            string mcVersion, string loaderType)
        {
            var result = new List<DepNode>();
            if (root == null) return result;

            var visited = new Dictionary<string, DepNode>(StringComparer.OrdinalIgnoreCase);
            var queue = new Queue<DepSeed>();

            Action<ModDependency, bool, int> enqueue = (dep, parentRequired, depth) =>
            {
                if (dep == null || string.IsNullOrEmpty(dep.ProjectId) || depth > 6) return;
                if (!dep.IsRequired && !dep.IsOptional) return;

                queue.Enqueue(new DepSeed
                {
                    Id = dep.ProjectId,
                    VersionId = dep.VersionId,
                    Title = !string.IsNullOrEmpty(dep.FileName) ? dep.FileName : dep.ProjectId,
                    Required = parentRequired && dep.IsRequired,
                    Depth = depth,
                });
            };

            if (root.Dependencies != null)
            {
                foreach (var dep in root.Dependencies)
                    enqueue(dep, true, 1);
            }

            while (queue.Count > 0 && result.Count < 64)
            {
                var seed = queue.Dequeue();

                DepNode existing;
                if (visited.TryGetValue(seed.Id, out existing))
                {
                    if (seed.Required && !existing.Required) existing.Required = true;
                    continue;
                }

                ModVersion version = null;

                // 依赖里写死了版本号 → 直接用那个版本
                if (!string.IsNullOrEmpty(seed.VersionId))
                    version = await GetVersionByIdAsync(seed.VersionId);

                // 没写版本号（或取不到）→ 找符合当前 MC + 加载器的最新版本
                if (version == null)
                {
                    var versions = await GetDependencyVersionsAsync(seed.Id);
                    version = PickDependencyVersion(versions, mcVersion, loaderType);
                }

                var node = new DepNode
                {
                    ProjectId = seed.Id,
                    Title = seed.Title,
                    Version = version,
                    Required = seed.Required,
                };

                visited[seed.Id] = node;
                result.Add(node);

                if (seed.Depth < 6 && version != null && version.Dependencies != null)
                {
                    foreach (var child in version.Dependencies)
                        enqueue(child, seed.Required, seed.Depth + 1);
                }
            }

            return result;
        }

        private async Task<List<ModVersion>> GetDependencyVersionsAsync(string projectId)
        {
            List<ModVersion> list;
            if (_depVersionsCache.TryGetValue(projectId, out list)) return list;

            try { list = await Task.Run(() => ModApiService.GetModVersions(projectId)); }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Mod/ModVersionsWindow.xaml.cs:584");
 list = new List<ModVersion>(); }

            _depVersionsCache[projectId] = list;
            return list;
        }

        private readonly Dictionary<string, ModVersion> _depVersionByIdCache =
            new Dictionary<string, ModVersion>(StringComparer.OrdinalIgnoreCase);

        private async Task<ModVersion> GetVersionByIdAsync(string versionId)
        {
            ModVersion version;
            if (_depVersionByIdCache.TryGetValue(versionId, out version)) return version;

            try { version = await Task.Run(() => ModApiService.GetVersionById(versionId)); }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Mod/ModVersionsWindow.xaml.cs:599");
 version = null; }

            if (version != null) _depVersionByIdCache[versionId] = version;
            return version;
        }

        private class DepNode
        {
            public string ProjectId;
            public string Title;
            public ModVersion Version;
            public bool Required;
        }

        private class DepSeed
        {
            public string Id;
            public string VersionId;
            public string Title;
            public bool Required;
            public int Depth;
        }

        /// <summary>前置的项目 id 只有 id 时，异步换成可读标题（失败就保留 id）。</summary>
        private async Task ResolveDependencyTitlesAsync(List<InstallRow> rows)
        {
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in rows)
            {
                foreach (var d in row.RequiredDeps)
                    if (!string.IsNullOrEmpty(d.ProjectId) && d.Title == d.ProjectId) ids.Add(d.ProjectId);
                foreach (var d in row.OptionalDeps)
                    if (!string.IsNullOrEmpty(d.ProjectId) && d.Title == d.ProjectId) ids.Add(d.ProjectId);
            }

            foreach (var id in ids)
            {
                string title = null;
                try { title = await Task.Run(() => ModApiService.GetProjectTitle(id)); }
                catch (Exception __jclEx) {
                    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Mod/ModVersionsWindow.xaml.cs:638");
 }

                if (string.IsNullOrEmpty(title)) continue;

                foreach (var row in rows)
                {
                    foreach (var d in row.RequiredDeps)
                        if (string.Equals(d.ProjectId, id, StringComparison.OrdinalIgnoreCase)) d.Title = title;
                    foreach (var d in row.OptionalDeps)
                        if (string.Equals(d.ProjectId, id, StringComparison.OrdinalIgnoreCase)) d.Title = title;
                }
            }
        }

        // ===================== 版本号页面 =====================

        private InstallRow _detailRow;
        private ModVersion _detailVersion;

        private void VersionRow_Click(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            var link = (sender as Button)?.Tag as VersionLink;
            if (link == null || link.Version == null || link.Row == null) return;

            _detailRow = link.Row;
            _detailVersion = link.Version;

            DetailTitle.Text = _detailVersion.VersionNumber;
            DetailSubtitle.Text = (link.Row.Title ?? "") + "   ·   " + _detailVersion.DateText;
            DetailStatusText.Text = "";
            RequiredDepsList.ItemsSource = null;
            OptionalDepsList.ItemsSource = null;
            RequiredDepsPanel.Visibility = Visibility.Collapsed;
            OptionalDepsPanel.Visibility = Visibility.Collapsed;
            NoDependenciesText.Visibility = Visibility.Collapsed;
            DependenciesLoadingPanel.Visibility = Visibility.Visible;

            VersionDetailPanel.Visibility = Visibility.Visible;
            UiTransition.Play(VersionDetailPanel);

            _ = LoadDetailDependenciesAsync(_detailVersion, link.Row);
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Mod/ModVersionsWindow.xaml.cs:675 VersionRow_Click");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Mod/ModVersionsWindow.xaml.cs:675 VersionRow_Click");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Mod/ModVersionsWindow.xaml.cs:675 VersionRow_Click");
        }
    }
}

        private void GroupExpander_Expanded(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            var expander = sender as Expander;
            var row = expander != null ? expander.DataContext as InstallRow : null;
            if (row == null) return;

            // 最多同时只展开一个「游戏版本 + 加载器」组
            foreach (var other in _rows)
            {
                if (!ReferenceEquals(other, row))
                    other.IsExpanded = false;
            }
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Mod/ModVersionsWindow.xaml.cs:699 GroupExpander_Expanded");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Mod/ModVersionsWindow.xaml.cs:699 GroupExpander_Expanded");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Mod/ModVersionsWindow.xaml.cs:699 GroupExpander_Expanded");
        }
    }
}

        private async Task LoadDetailDependenciesAsync(ModVersion version, InstallRow row)
        {
            var nodes = await ResolveTransitiveDependenciesAsync(version, row.MinecraftVersion, row.LoaderType);

            // 期间用户可能返回或换了版本
            if (!ReferenceEquals(_detailVersion, version) ||
                VersionDetailPanel.Visibility != Visibility.Visible)
                return;

            var required = new List<DependencyEntry>();
            var optional = new List<DependencyEntry>();

            foreach (var node in nodes)
            {
                ImageSource icon = null;
                _depIconCache.TryGetValue(node.ProjectId, out icon);

                var entry = new DependencyEntry
                {
                    ProjectId = node.ProjectId,
                    Title = node.Title,
                    Icon = icon,
                };

                if (node.Required) required.Add(entry);
                else optional.Add(entry);
            }

            RequiredDepsList.ItemsSource = required;
            OptionalDepsList.ItemsSource = optional;
            RequiredDepsPanel.Visibility = required.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            OptionalDepsPanel.Visibility = optional.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

            DependenciesLoadingPanel.Visibility = Visibility.Collapsed;
            NoDependenciesText.Visibility = (required.Count + optional.Count == 0)
                ? Visibility.Visible
                : Visibility.Collapsed;

            _ = ResolvePageDependencyTitlesAsync(required, optional);
        }

        private void DetailBack_Click(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            VersionDetailPanel.Visibility = Visibility.Collapsed;
            _detailRow = null;
            _detailVersion = null;
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Mod/ModVersionsWindow.xaml.cs:754 DetailBack_Click");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Mod/ModVersionsWindow.xaml.cs:754 DetailBack_Click");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Mod/ModVersionsWindow.xaml.cs:754 DetailBack_Click");
        }
    }
}

        private async void DetailDownload_Click(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            if (_detailRow == null || _detailVersion == null) return;

            // Mod：先选实例，下载一次后复制到各实例
            if (_projectType == ModProjectType.Mod)
            {
                var dirs = PromptInstanceTargets();
                if (dirs == null) return;

                await DownloadVersionFilesAsync(_detailRow, _detailVersion, false, dirs);
                return;
            }

            // 其它类型保持单文件保存框
            var version = _detailVersion;
            string url = version.Files != null && version.Files.Count > 0
                ? version.Files[0].Url : null;
            if (string.IsNullOrEmpty(url))
            {
                LanguageManager.ShowWarning("ModVersions.NoFile");
                return;
            }

            string fileName = version.Files[0].Filename
                ?? (_modId + "-" + version.VersionNumber + ".jar");

            if (_projectType == ModProjectType.Modpack)
            {
                HandleModpackDownload(version, url, fileName);
                return;
            }

            string savePath = PromptSavePath(_projectType, fileName,
                _detailRow.MinecraftVersion, _detailRow.LoaderType);
            if (string.IsNullOrEmpty(savePath)) return;

            HandleSimpleDownloadToPath(version, url, savePath);
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Mod/ModVersionsWindow.xaml.cs:761 DetailDownload_Click");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Mod/ModVersionsWindow.xaml.cs:761 DetailDownload_Click");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Mod/ModVersionsWindow.xaml.cs:761 DetailDownload_Click");
        }
    }
}

        private async void DetailCompleteDeps_Click(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            if (_detailRow == null || _detailVersion == null) return;

            // 非 Mod 类型没有依赖概念，补全下载就等于下载本体
            if (_projectType != ModProjectType.Mod)
            {
                DetailDownload_Click(sender, e);
                return;
            }

            var dirs = PromptInstanceTargets();
            if (dirs == null) return;

            await DownloadVersionFilesAsync(_detailRow, _detailVersion, true, dirs);
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Mod/ModVersionsWindow.xaml.cs:801 DetailCompleteDeps_Click");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Mod/ModVersionsWindow.xaml.cs:801 DetailCompleteDeps_Click");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Mod/ModVersionsWindow.xaml.cs:801 DetailCompleteDeps_Click");
        }
    }
}

        private void SaveAs_Click(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            if (_detailRow == null || _detailVersion == null) return;

            var version = _detailVersion;
            string url = version.Files != null && version.Files.Count > 0
                ? version.Files[0].Url : null;
            if (string.IsNullOrEmpty(url))
            {
                LanguageManager.ShowWarning("ModVersions.NoFile");
                return;
            }

            string fileName = version.Files[0].Filename
                ?? (_modId + "-" + version.VersionNumber + ".jar");

            string savePath = PromptSavePath(_projectType, fileName,
                _detailRow.MinecraftVersion, _detailRow.LoaderType);
            if (string.IsNullOrEmpty(savePath)) return;

            HandleSimpleDownloadToPath(version, url, savePath);
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Mod/ModVersionsWindow.xaml.cs:818 SaveAs_Click");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Mod/ModVersionsWindow.xaml.cs:818 SaveAs_Click");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Mod/ModVersionsWindow.xaml.cs:818 SaveAs_Click");
        }
    }
}

        private async void SaveAllAs_Click(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            if (_detailRow == null || _detailVersion == null) return;

            using (var dlg = new System.Windows.Forms.FolderBrowserDialog())
            {
                dlg.Description = LanguageManager.Get("ModVersions.SaveAllAsTitle");
                dlg.SelectedPath = Path.Combine(_minecraftDir, "mods");

                if (dlg.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;

                var dirs = new List<string> { dlg.SelectedPath };
                await DownloadVersionFilesAsync(_detailRow, _detailVersion,
                    _projectType == ModProjectType.Mod, dirs);
            }
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Mod/ModVersionsWindow.xaml.cs:841 SaveAllAs_Click");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Mod/ModVersionsWindow.xaml.cs:841 SaveAllAs_Click");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Mod/ModVersionsWindow.xaml.cs:841 SaveAllAs_Click");
        }
    }
}

        /// <summary>选择要为哪些实例安装（可多选，只下载一次，之后复制）。</summary>
        private List<string> PromptInstanceTargets()
        {
            if (_detailRow == null) return null;

            string mc = _detailRow.MinecraftVersion;
            string loader = _detailRow.LoaderType ?? "vanilla";

            var locals = LocalVersionScanner.Scan()
                .Where(lv => string.Equals(lv.MinecraftVersion, mc, StringComparison.OrdinalIgnoreCase)
                          && string.Equals(lv.LoaderType ?? "vanilla", loader, StringComparison.OrdinalIgnoreCase))
                .ToList();

            var checks = new List<CheckBox>();
            var panel = new StackPanel { Width = 380 };

            panel.Children.Add(new TextBlock
            {
                Text = LanguageManager.Get("ModVersions.SelectInstances"),
                FontSize = 11,
                Foreground = new SolidColorBrush(Color.FromRgb(0x88, 0x88, 0x88)),
                Margin = new Thickness(0, 0, 0, 6),
                TextWrapping = TextWrapping.Wrap,
            });

            foreach (var lv in locals)
            {
                var cb = new CheckBox
                {
                    Content = lv.DisplayText + "   ·   " + lv.Name,
                    IsChecked = true,
                    Margin = new Thickness(0, 2, 0, 2),
                    Tag = lv,
                };
                checks.Add(cb);
                panel.Children.Add(cb);
            }

            var global = new CheckBox
            {
                Content = LanguageManager.Get("ModVersions.GlobalMods"),
                IsChecked = locals.Count == 0,
                Margin = new Thickness(0, 2, 0, 2),
                Tag = null,
            };
            checks.Add(global);
            panel.Children.Add(global);

            var ok = EmbeddedDialogHost.ShowContent(
                LanguageManager.Get("ModVersions.SelectInstancesTitle"), panel,
                LanguageManager.Get("Dialog.Ok"), LanguageManager.Get("Dialog.Cancel"));

            if (ok != true) return null;

            var dirs = new List<string>();
            foreach (var cb in checks)
            {
                if (cb.IsChecked != true) continue;

                var lv = cb.Tag as LocalVersionInfo;
                string dir = lv != null
                    ? Path.Combine(lv.FolderPath, "mods")
                    : Path.Combine(_minecraftDir, "mods");

                if (!dirs.Contains(dir, StringComparer.OrdinalIgnoreCase))
                    dirs.Add(dir);
            }

            if (dirs.Count == 0)
            {
                LanguageManager.ShowWarning("ModVersions.NoInstanceSelected");
                return null;
            }

            return dirs;
        }

        /// <summary>
        /// 下载一次（含可选依赖），再复制到每个选中的实例 mods 目录。
        /// 已存在的同名文件跳过。
        /// </summary>
        private async Task DownloadVersionFilesAsync(InstallRow row, ModVersion version,
            bool includeDeps, List<string> targetDirs)
        {
            if (row == null || version == null || targetDirs == null || targetDirs.Count == 0)
                return;

            var nodes = includeDeps
                ? await ResolveTransitiveDependenciesAsync(version, row.MinecraftVersion, row.LoaderType)
                : new List<DepNode>();

            var plans = new List<DepPlan>();
            AddPlan(plans, version, _modId);

            foreach (var node in nodes)
                AddPlan(plans, node.Version, node.ProjectId);

            if (plans.Count == 0)
            {
                LanguageManager.ShowWarning("ModVersions.NoFile");
                return;
            }

            string stage = Path.Combine(App.tempPath,
                "JCL_ModStage_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(stage);

            var group = TaskCenter.Instance.CreateGroup(string.Format(
                TaskText.Get("Task.InstallFile", "安装 {0}"), _title));
            group.State = TaskState.Running;
            group.IsIndeterminate = false;
            group.SummaryText = TaskText.Summary(TaskState.Running);
            group.AppendLogs(new[]
            {
                "[Mod] " + version.VersionNumber,
                "[Mod] targets: " + string.Join("; ", targetDirs.ToArray()),
            });
            TaskCenter.Instance.NotifyStateChanged();

            int failed = 0;
            var errors = new List<string>();
            object errLock = new object();
            var tasks = new List<Task>();

            for (int i = 0; i < plans.Count; i++)
            {
                var plan = plans[i];
                var stageItem = group.AddStage(plan.FileName, 1);

                tasks.Add(Task.Run(async () =>
                {
                    Action<double> progress = frac =>
                        group.UpdateStage(stageItem, frac, (int)(frac * 100) + "%");

                    string dest = Path.Combine(stage, plan.FileName);

                    bool ok = await DownloadWithProgressAsync(
                        ModApiService.GetMirrorUrl(plan.Url), dest, plan.VersionNumber, progress, plan.Sha1);

                    if (!ok)
                        ok = await DownloadWithProgressAsync(
                            plan.Url, dest, plan.VersionNumber, progress, plan.Sha1);

                    if (ok)
                    {
                        group.CompleteStage(stageItem);
                    }
                    else
                    {
                        Interlocked.Increment(ref failed);
                        lock (errLock) errors.Add(plan.FileName);
                    }
                }));
            }

            await Task.WhenAll(tasks);

            try
            {
                if (failed == 0)
                {
                    var copyStage = group.AddStage(
                        TaskText.Get("Task.Stage.CopyToInstances", "复制到实例"), 1);

                    int copied = 0, skippedFiles = 0;

                    foreach (var dir in targetDirs)
                    {
                        try { Directory.CreateDirectory(dir); } catch (Exception __jclEx) {
    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Mod/ModVersionsWindow.xaml.cs:1008");
 continue; }

                        foreach (var plan in plans)
                        {
                            string src = Path.Combine(stage, plan.FileName);
                            string dst = Path.Combine(dir, plan.FileName);

                            try
                            {
                                if (!File.Exists(src)) continue;
                                if (File.Exists(dst)) { skippedFiles++; continue; }
                                File.Copy(src, dst, false);
                                copied++;
                            }
                            catch (Exception ex)
                            {
                                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(ex, "Java/Mod/ModVersionsWindow.xaml.cs:1022");

                                lock (errLock)
                                    errors.Add(plan.FileName + " -> " + dir + ": " + ex.Message);
                            }
                        }
                    }

                    group.CompleteStage(copyStage);
                    group.AppendLogs(new[]
                    {
                        "[Mod] copied " + copied + ", skipped " + skippedFiles
                    });

                    group.OverallProgress = 1;
                    group.State = TaskState.Success;
                    group.SummaryText = TaskText.Summary(TaskState.Success);
                    TaskCenter.Instance.NotifyStateChanged();

                    if (DetailStatusText != null)
                    {
                        DetailStatusText.Text = string.Format(
                            LanguageManager.Get("ModVersions.InstallDoneTo"), copied);
                    }
                }
                else
                {
                    group.State = TaskState.Failed;
                    group.SummaryText = TaskText.Summary(TaskState.Failed);
                    group.AppendLogs(new[] { "[Mod] failed: " + string.Join(", ", errors.ToArray()) });
                    TaskCenter.Instance.NotifyStateChanged();

                    LanguageManager.ShowError("ModVersions.DepsFailed",
                        string.Join(", ", errors.ToArray()));
                }
            }
            finally
            {
                try { Directory.Delete(stage, true); } catch (Exception __jclEx) {
    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Mod/ModVersionsWindow.xaml.cs:1060");
 }
            }
        }

        private static void AddPlan(List<DepPlan> plans, ModVersion version, string fallbackId)
        {
            if (version == null || version.Files == null || version.Files.Count == 0) return;
            if (string.IsNullOrEmpty(version.Files[0].Url)) return;

            string fileName = version.Files[0].Filename
                ?? (fallbackId + "-" + version.VersionNumber + ".jar");

            foreach (var p in plans)
            {
                if (string.Equals(p.FileName, fileName, StringComparison.OrdinalIgnoreCase))
                    return;
            }

            plans.Add(new DepPlan
            {
                Url = version.Files[0].Url,
                FileName = fileName,
                VersionNumber = version.VersionNumber,
                Sha1 = version.Files[0].Sha1,
            });
        }

        private void Dependency_Click(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {
            var entry = (sender as Button)?.Tag as DependencyEntry;
            if (entry == null || string.IsNullOrEmpty(entry.ProjectId)) return;

            var handler = OpenModRequested;
            if (handler != null)
            {
                handler(this, new OpenModEventArgs
                {
                    ModId = entry.ProjectId,
                    Title = entry.Title,
                    Type = ModProjectType.Mod,
                });
            }
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Mod/ModVersionsWindow.xaml.cs:1111 Dependency_Click");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Mod/ModVersionsWindow.xaml.cs:1111 Dependency_Click");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Mod/ModVersionsWindow.xaml.cs:1111 Dependency_Click");
        }
    }
}

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_loading) return;
            if (_allVersions == null || _allVersions.Count == 0) return;
            BuildRows();
        }

        private void RowInstall_Click(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            var row = (sender as Button)?.Tag as InstallRow;
            if (row == null) return;

            var version = row.SelectedVersion;
            if (version == null && row.Versions != null && row.Versions.Count > 0)
                version = row.Versions[0];

            if (version == null)
            {
                LanguageManager.ShowInfo("ModVersions.SelectOne");
                return;
            }

            string url = version.Files != null && version.Files.Count > 0
                ? version.Files[0].Url : null;
            if (string.IsNullOrEmpty(url))
            {
                LanguageManager.ShowWarning("ModVersions.NoFile");
                return;
            }

            string fileName = version.Files[0].Filename
                ?? (_modId + "-" + version.VersionNumber + ".jar");

            // 整合包走原来的“安装整个版本”流程，不弹单文件保存框
            if (_projectType == ModProjectType.Modpack)
            {
                HandleModpackDownload(version, url, fileName);
                return;
            }

            // Mod / 资源包 / 光影 / 数据包：弹保存对话框，默认目录按版本隔离设置决定
            string savePath = PromptSavePath(_projectType, fileName, row.MinecraftVersion, row.LoaderType);
            if (string.IsNullOrEmpty(savePath)) return;

            HandleSimpleDownloadToPath(version, url, savePath);
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Mod/ModVersionsWindow.xaml.cs:1134 RowInstall_Click");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Mod/ModVersionsWindow.xaml.cs:1134 RowInstall_Click");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Mod/ModVersionsWindow.xaml.cs:1134 RowInstall_Click");
        }
    }
}


        /// <summary>
        /// 一键补全前置：先看目标 mods 里有没有同名文件，有就跳过；
        /// 剩下的（必须 + 可选）并行下载，进度全部显示在任务页。
        /// </summary>
        private async void RowCompleteDeps_Click(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            var row = (sender as Button)?.Tag as InstallRow;
            if (row == null) return;
            await CompleteDependenciesAsync(row);
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Mod/ModVersionsWindow.xaml.cs:1179 RowCompleteDeps_Click");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Mod/ModVersionsWindow.xaml.cs:1179 RowCompleteDeps_Click");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Mod/ModVersionsWindow.xaml.cs:1179 RowCompleteDeps_Click");
        }
    }
}

        /// <summary>补全当前版本的所有前置（含子孙依赖），进度进任务页。</summary>
        private async Task CompleteDependenciesAsync(InstallRow row)
        {
            if (row == null) return;

            if (row.SelectedVersion == null)
            {
                LanguageManager.ShowInfo("ModVersions.SelectOne");
                return;
            }

            string targetDir = GetDefaultInstallDir(ModProjectType.Mod, row.MinecraftVersion, row.LoaderType);
            if (string.IsNullOrEmpty(targetDir))
                return;

            try { if (!Directory.Exists(targetDir)) Directory.CreateDirectory(targetDir); }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Mod/ModVersionsWindow.xaml.cs:1178");
 }

            var group = TaskCenter.Instance.CreateGroup(string.Format(
                TaskText.Get("Task.CompleteDeps", "补齐前置：{0}"),
                string.IsNullOrEmpty(_title) ? _modId : _title));
            group.State = TaskState.Running;
            group.IsIndeterminate = true;
            group.SummaryText = TaskText.Summary(TaskState.Running);
            group.AppendLogs(new[] { "[Deps] target: " + targetDir, "[Deps] 解析依赖树…" });
            TaskCenter.Instance.NotifyStateChanged();

            var nodes = await ResolveTransitiveDependenciesAsync(row);
            if (nodes.Count == 0)
            {
                group.IsIndeterminate = false;
                group.State = TaskState.Success;
                group.SummaryText = TaskText.Summary(TaskState.Success);
                group.AppendLogs(new[] { "[Deps] 没有前置" });
                TaskCenter.Instance.NotifyStateChanged();
                LanguageManager.ShowInfo("ModVersions.NoDeps");
                return;
            }

            var plans = new List<DepPlan>();
            int skipped = 0;

            // 补全下载 = 用户选中的 Mod 本身 + 全部子孙依赖
            var selfVersion = row.SelectedVersion;
            if (selfVersion != null && selfVersion.Files != null && selfVersion.Files.Count > 0 &&
                !string.IsNullOrEmpty(selfVersion.Files[0].Url))
            {
                string selfName = selfVersion.Files[0].Filename
                    ?? (_modId + "-" + selfVersion.VersionNumber + ".jar");
                string selfPath = Path.Combine(targetDir, selfName);

                if (File.Exists(selfPath))
                {
                    skipped++;
                    group.AppendLogs(new[] { "[Deps] 已存在，跳过: " + selfName });
                }
                else
                {
                    plans.Add(new DepPlan
                    {
                        Url = selfVersion.Files[0].Url,
                        FileName = selfName,
                        SavePath = selfPath,
                        VersionNumber = selfVersion.VersionNumber,
                        Sha1 = selfVersion.Files[0].Sha1,
                    });
                }
            }

            foreach (var node in nodes)
            {
                var version = node.Version;
                if (version == null || version.Files == null || version.Files.Count == 0 ||
                    string.IsNullOrEmpty(version.Files[0].Url))
                {
                    group.AppendLogs(new[] { "[Deps] 没有匹配版本，跳过: " + node.Title });
                    continue;
                }

                string fileName = version.Files[0].Filename
                    ?? (node.ProjectId + "-" + version.VersionNumber + ".jar");
                string savePath = Path.Combine(targetDir, fileName);

                // 同名 Mod 已存在 → 跳过
                if (File.Exists(savePath))
                {
                    skipped++;
                    group.AppendLogs(new[] { "[Deps] 已存在，跳过: " + fileName });
                    continue;
                }

                plans.Add(new DepPlan
                {
                    Url = version.Files[0].Url,
                    FileName = fileName,
                    SavePath = savePath,
                    VersionNumber = version.VersionNumber,
                    Sha1 = version.Files[0].Sha1,
                });
            }

            if (plans.Count == 0)
            {
                group.IsIndeterminate = false;
                group.OverallProgress = 1;
                group.State = TaskState.Success;
                group.SummaryText = TaskText.Summary(TaskState.Success);
                TaskCenter.Instance.NotifyStateChanged();
                StatusText.Text = string.Format(
                    LanguageManager.Get("ModVersions.AllDepsExist"), skipped);
                return;
            }

            group.IsIndeterminate = false;
            var stages = new List<SubTaskItem>();
            foreach (var p in plans)
                stages.Add(group.AddStage(p.FileName, 1));

            int failed = 0;
            var errors = new List<string>();
            object errLock = new object();
            var tasks = new List<Task>();

            for (int i = 0; i < plans.Count; i++)
            {
                var plan = plans[i];
                var stage = stages[i];

                tasks.Add(Task.Run(async () =>
                {
                    Action<double> progress = frac =>
                        group.UpdateStage(stage, frac, (int)(frac * 100) + "%");

                    bool ok = await DownloadWithProgressAsync(
                        ModApiService.GetMirrorUrl(plan.Url), plan.SavePath, plan.VersionNumber, progress, plan.Sha1);
                    if (!ok)
                        ok = await DownloadWithProgressAsync(
                            plan.Url, plan.SavePath, plan.VersionNumber, progress, plan.Sha1);

                    if (ok)
                    {
                        group.CompleteStage(stage);
                    }
                    else
                    {
                        Interlocked.Increment(ref failed);
                        lock (errLock) errors.Add(plan.FileName);
                    }
                }));
            }

            await Task.WhenAll(tasks);

            if (failed == 0)
            {
                group.OverallProgress = 1;
                group.State = TaskState.Success;
                group.SummaryText = TaskText.Summary(TaskState.Success);
                TaskCenter.Instance.NotifyStateChanged();

                StatusText.Text = string.Format(
                    LanguageManager.Get("ModVersions.DepsDone"), plans.Count);
            }
            else
            {
                group.State = TaskState.Failed;
                group.SummaryText = TaskText.Summary(TaskState.Failed);
                string list = string.Join(", ", errors.ToArray());
                group.AppendLogs(new[] { "[Deps] failed: " + list });
                TaskCenter.Instance.NotifyStateChanged();

                LanguageManager.ShowError("ModVersions.DepsFailed", list);
            }
        }

        private static ModVersion PickDependencyVersion(List<ModVersion> versions, InstallRow row)
        {
            string mc = row != null ? row.MinecraftVersion : null;
            string loader = row != null ? row.LoaderType : null;

            if (string.IsNullOrEmpty(mc) && row != null && row.SelectedVersion != null)
            {
                mc = row.SelectedVersion.GameVersions != null && row.SelectedVersion.GameVersions.Count > 0
                    ? row.SelectedVersion.GameVersions[0] : null;
                loader = row.SelectedVersion.Loaders != null && row.SelectedVersion.Loaders.Count > 0
                    ? row.SelectedVersion.Loaders[0] : loader;
            }

            return PickDependencyVersion(versions, mc, loader);
        }

        private static ModVersion PickDependencyVersion(List<ModVersion> versions, string mc, string loader)
        {
            if (versions == null || versions.Count == 0) return null;

            var ordered = versions.OrderByDescending(v => v.DatePublished).ToList();

            if (string.IsNullOrEmpty(mc)) return ordered[0];

            foreach (var v in ordered)
            {
                bool mcOk = v.GameVersions == null || v.GameVersions.Count == 0 ||
                            v.GameVersions.Any(g => string.Equals(g, mc, StringComparison.OrdinalIgnoreCase));
                if (!mcOk) continue;

                string loaderLower = (loader ?? "vanilla").ToLowerInvariant();
                bool loaderOk = v.Loaders == null || v.Loaders.Count == 0 ||
                                v.Loaders.Any(l => string.Equals(l, loaderLower, StringComparison.OrdinalIgnoreCase));
                if (!loaderOk) continue;

                return v;
            }

            return null;
        }

        private class DepPlan
        {
            public string Url;
            public string FileName;
            public string SavePath;
            public string VersionNumber;
            public string Sha1;
        }

        private static string DisplayLoader(string loader)
        {
            if (string.IsNullOrEmpty(loader)) return "";

            switch (loader.ToLowerInvariant())
            {
                case "forge": return "Forge";
                case "neoforge": return "NeoForge";
                case "fabric": return "Fabric";
                case "quilt": return "Quilt";
                case "liteloader": return "LiteLoader";
                default:
                    return char.ToUpperInvariant(loader[0]) + loader.Substring(1);
            }
        }

        private static int CompareMinecraftVersions(string a, string b)
        {
            var pa = ParseNumericParts(a);
            var pb = ParseNumericParts(b);

            int n = Math.Max(pa.Count, pb.Count);
            for (int i = 0; i < n; i++)
            {
                int x = i < pa.Count ? pa[i] : 0;
                int y = i < pb.Count ? pb[i] : 0;
                if (x != y) return x.CompareTo(y);
            }

            return string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
        }

        private static List<int> ParseNumericParts(string s)
        {
            var parts = new List<int>();
            if (string.IsNullOrEmpty(s)) return parts;

            int cur = 0;
            bool has = false;

            foreach (char c in s)
            {
                if (c >= '0' && c <= '9')
                {
                    cur = cur * 10 + (c - '0');
                    has = true;
                }
                else if (has)
                {
                    parts.Add(cur);
                    cur = 0;
                    has = false;
                }
            }

            if (has) parts.Add(cur);
            return parts;
        }

        private static bool MatchModRequirements(LocalVersionInfo local, ModVersion mod)
        {
            if (local == null || mod == null) return false;

            if (mod.GameVersions != null && mod.GameVersions.Count > 0)
            {
                bool hit = false;
                foreach (var g in mod.GameVersions)
                {
                    if (string.Equals(g, local.MinecraftVersion,
                            StringComparison.OrdinalIgnoreCase))
                    { hit = true; break; }
                }
                if (!hit) return false;
            }

            if (mod.Loaders != null && mod.Loaders.Count > 0)
            {
                string loaderLower = (local.LoaderType ?? "vanilla").ToLowerInvariant();
                bool hit = false;
                foreach (var l in mod.Loaders)
                {
                    if (string.Equals(l, loaderLower, StringComparison.OrdinalIgnoreCase))
                    { hit = true; break; }
                }
                if (!hit) return false;
            }

            return true;
        }

        private void HandleSimpleDownloadToPath(ModVersion version, string url, string savePath)
        {
            if (string.IsNullOrEmpty(savePath)) return;

            string fileName = Path.GetFileName(savePath);

            // 单文件下载也进任务页：一个任务组 + 一个下载阶段
            var group = TaskCenter.Instance.CreateGroup(string.Format(
                TaskText.Get("Task.InstallFile", "安装 {0}"), fileName));
            group.AppendLogs(new[] { "[Download] " + savePath });
            TaskCenter.Instance.NotifyStateChanged();

            _ = RunSingleFileTaskAsync(group, version, url, savePath);

            StatusText.Text = LanguageManager.Get("ModVersions.Queued");
        }

        /// <summary>
        /// 保存对话框：默认目录按「版本隔离」设置决定。
        /// 隔离开启 → versions\&lt;对应 MC 版本&gt;\mods（资源包/光影同理）；
        /// 隔离关闭 → .minecraft\mods（资源包/光影同理）。
        /// </summary>
        private string PromptSavePath(ModProjectType type, string fileName, string mcVersion, string loaderType)
        {
            string dir = GetDefaultInstallDir(type, mcVersion, loaderType);

            try
            {
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);
            }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Mod/ModVersionsWindow.xaml.cs:1508");
 }

            string ext = Path.GetExtension(fileName);
            var dlg = new SaveFileDialog
            {
                Title = LanguageManager.Get("ModVersions.ChooseSavePath"),
                FileName = fileName,
                InitialDirectory = dir,
                AddExtension = true,
                OverwritePrompt = true,
                Filter = string.IsNullOrEmpty(ext)
                    ? "All files (*.*)|*.*"
                    : ext.TrimStart('.').ToUpperInvariant() + " files (*" + ext + ")|*" + ext
                      + "|All files (*.*)|*.*",
            };

            Window owner = Window.GetWindow(this);
            bool? ok = owner != null ? dlg.ShowDialog(owner) : dlg.ShowDialog();
            return ok == true ? dlg.FileName : null;
        }

        /// <summary>按项目类型 + 版本隔离设置算出默认安装目录。</summary>
        /// <summary>
        /// 按项目类型 + 版本隔离设置算出默认目录。
        /// 隔离开启时必须匹配到「同 MC 版本 + 同加载器」的本地实例（Mod），
        /// 匹配不到就按未隔离处理，落到全局目录。
        /// </summary>
        private string GetDefaultInstallDir(ModProjectType type, string mcVersion, string loaderType)
        {
            string version = !string.IsNullOrEmpty(mcVersion) ? mcVersion : _currentVersion;

            if (type == ModProjectType.DataPack)
            {
                // 数据包默认放进第一个存档的 datapacks 里
                string saves = Path.Combine(_minecraftDir, "saves");
                try
                {
                    if (Directory.Exists(saves))
                    {
                        var worlds = Directory.GetDirectories(saves);
                        if (worlds.Length > 0)
                            return Path.Combine(worlds[0], "datapacks");
                    }
                }
                catch (Exception __jclEx) {
                    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Mod/ModVersionsWindow.xaml.cs:1552");
 }
                return saves;
            }

            bool isolated = SettingsManager.GetIsolationGameData();

            if (isolated && !string.IsNullOrEmpty(version))
            {
                var locals = LocalVersionScanner.Scan();

                LocalVersionInfo match = null;

                if (type == ModProjectType.Mod)
                {
                    // 必须同时匹配 Minecraft 版本 + 加载器（原版实例不能装 Forge/Fabric 模组）
                    match = locals.FirstOrDefault(lv =>
                        string.Equals(lv.MinecraftVersion, version, StringComparison.OrdinalIgnoreCase) &&
                        (string.IsNullOrEmpty(loaderType) ||
                         string.Equals(lv.LoaderType ?? "vanilla", loaderType, StringComparison.OrdinalIgnoreCase)));
                }
                else
                {
                    // 资源包/光影不区分加载器，按 Minecraft 版本找实例即可
                    match = locals.FirstOrDefault(lv =>
                        string.Equals(lv.MinecraftVersion, version, StringComparison.OrdinalIgnoreCase));
                }

                if (match != null)
                {
                    switch (type)
                    {
                        case ModProjectType.Mod: return Path.Combine(match.FolderPath, "mods");
                        case ModProjectType.ResourcePack: return Path.Combine(match.FolderPath, "resourcepacks");
                        case ModProjectType.Shader: return Path.Combine(match.FolderPath, "shaderpacks");
                    }
                }

                // ★ 容错：隔离开启但找不到符合条件的实例 → 按未隔离处理
            }

            switch (type)
            {
                case ModProjectType.Mod: return Path.Combine(_minecraftDir, "mods");
                case ModProjectType.ResourcePack: return Path.Combine(_minecraftDir, "resourcepacks");
                case ModProjectType.Shader: return Path.Combine(_minecraftDir, "shaderpacks");
            }

            return _minecraftDir;
        }

        private async Task RunSingleFileTaskAsync(TaskGroup group, ModVersion version,
            string url, string savePath)
        {
            try
            {
                group.State = TaskState.Running;
                group.IsIndeterminate = false;
                group.SummaryText = TaskText.Summary(TaskState.Running);

                var stage = group.AddStage(
                    TaskText.Get("Task.Stage.DownloadFile", "下载文件"), 1);
                group.UpdateStage(stage, 0.01, null);

                Action<double> progress = frac =>
                    group.UpdateStage(stage, frac, (int)(frac * 100) + "%");

                string expectedSha1 = version.Files != null && version.Files.Count > 0
                    ? version.Files[0].Sha1 : null;

                bool ok = await DownloadWithProgressAsync(
                    ModApiService.GetMirrorUrl(url), savePath, version.VersionNumber, progress, expectedSha1);

                if (!ok)
                    ok = await DownloadWithProgressAsync(url, savePath, version.VersionNumber, progress, expectedSha1);

                if (!ok)
                    throw new Exception(LanguageManager.Get("ModVersions.AllSourcesFailed"));

                group.CompleteStage(stage);
                group.OverallProgress = 1;
                group.State = TaskState.Success;
                group.SummaryText = TaskText.Summary(TaskState.Success);
                TaskCenter.Instance.NotifyStateChanged();
            }
            catch (Exception ex)
            {
                group.State = TaskState.Failed;
                group.SummaryText = TaskText.Summary(TaskState.Failed);
                group.AppendLogs(new[] { "[Download] failed: " + ex.Message });
                TaskCenter.Instance.NotifyStateChanged();
                App.AppLog.recordLog(App.AppLog.LogLevel.Error,
                    "[Download] 单文件下载失败: " + ex.Message);
            }
        }

        /// <summary>
        /// 点击整合包的下载按钮：不再弹目录选择框，直接把安装丢进任务栏（Tasks），
        /// 统一装到 .minecraft\versions，窗口只提示「已加入任务」。
        /// </summary>
        private void HandleModpackDownload(ModVersion version, string url, string fileName)
        {
            if (string.IsNullOrEmpty(url))
            {
                LanguageManager.ShowWarning("ModVersions.DownloadFailed");
                return;
            }

            string cacheDir = Path.Combine(App.cachePath, "ModPack");
            if (!Directory.Exists(cacheDir)) Directory.CreateDirectory(cacheDir);
            string cachedFilePath = Path.Combine(cacheDir, fileName);

            string extractTarget = Path.Combine(_minecraftDir, "versions");
            Directory.CreateDirectory(extractTarget);

            var group = TaskCenter.Instance.CreateGroup(string.Format(
                TaskText.Get("Task.InstallPack", "Install modpack {0}"),
                string.IsNullOrEmpty(_title) ? fileName : _title));
            group.State = TaskState.Running;
            group.IsIndeterminate = true;
            group.SummaryText = TaskText.Summary(TaskState.Running);
            group.AppendLogs(new[]
            {
                "[Modpack] target: " + extractTarget,
            });
            TaskCenter.Instance.NotifyStateChanged();

            bool cached = false;
            try { cached = File.Exists(cachedFilePath) && new FileInfo(cachedFilePath).Length > 0; }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Mod/ModVersionsWindow.xaml.cs:1680");
 }

            if (cached)
            {
                group.AppendLogs(new[] { LanguageManager.Get("ModVersions.UsingCached") + fileName });
                _ = RunModpackTaskAsync(group, version, cachedFilePath, extractTarget, null);
            }
            else
            {
                _ = RunModpackTaskAsync(group, version, cachedFilePath, extractTarget, url);
            }

            StatusText.Text = LanguageManager.Get("ModVersions.PackQueued");
        }

        /// <summary>
        /// 整合包安装任务：下载 → 解析 → 安装加载器 → 复制文件 → 下载内容 → 补依赖。
        /// 全程只更新任务组（Tasks 页），不依赖窗口是否还开着。
        /// </summary>
        private async Task RunModpackTaskAsync(TaskGroup group, ModVersion version,
            string savePath, string extractTarget, string downloadUrl)
        {
            try
            {
                if (!string.IsNullOrEmpty(downloadUrl))
                {
                    var stage = group.AddStage(
                        TaskText.Get("Task.Stage.DownloadPack", "Download modpack"), 30);
                    group.UpdateStage(stage, 0.01, null);

                    bool ok = false;
                    Action<double> progress = frac =>
                        group.UpdateStage(stage, frac, (int)(frac * 100) + "%");

                    string mirror = ModApiService.GetMirrorUrl(downloadUrl);
                    string packSha1 = version.Files != null && version.Files.Count > 0
                        ? version.Files[0].Sha1 : null;

                    ok = await DownloadFileMultithreadedAsync(
                        mirror, savePath, version.VersionNumber, onProgress: progress, expectedSha1: packSha1);
                    if (!ok && !string.Equals(mirror, downloadUrl, StringComparison.OrdinalIgnoreCase))
                        ok = await DownloadFileMultithreadedAsync(
                            downloadUrl, savePath, version.VersionNumber, onProgress: progress, expectedSha1: packSha1);

                    if (!ok)
                        throw new Exception(LanguageManager.Get("ModVersions.PackDownloadFailed"));

                    group.CompleteStage(stage);
                }

                await ProcessModpackAsync(group, savePath, version, extractTarget);

                group.IsIndeterminate = false;
                group.OverallProgress = 1;
                group.State = TaskState.Success;
                group.SummaryText = TaskText.Summary(TaskState.Success);
                TaskCenter.Instance.NotifyStateChanged();
            }
            catch (Exception ex)
            {
                App.AppLog.recordLog(App.AppLog.LogLevel.Error,
                    "[Modpack] 安装任务失败: " + ex.Message);

                group.IsIndeterminate = false;
                group.State = TaskState.Failed;
                group.SummaryText = TaskText.Summary(TaskState.Failed);
                group.AppendLogs(new[] { "[Modpack] failed: " + ex.Message });
                TaskCenter.Instance.NotifyStateChanged();

                Dispatcher.Invoke(() =>
                    LanguageManager.ShowError("ModVersions.ModpackDownloadFailed", ex.Message));
            }
        }

        /// <summary>
        /// 用 VersionInstaller 安装游戏本体 / 加载器，并把它内部的详细阶段
        /// （获取版本清单、下载依赖库、下载资源文件、运行 Forge 处理器……）挂到同一个任务组，
        /// 这样整合包任务里的子任务提示和正常安装 Minecraft 完全一致。
        /// </summary>
        private async Task InstallGameAsync(TaskGroup group, string loaderArg, string mcVersion)
        {
            int rc = await VersionInstaller.RunAsync(
                "client", loaderArg, mcVersion, _minecraftDir, "none",
                log: line => group.AppendLogs(new[] { line }),
                group: group);

            if (rc != 0)
                throw new Exception("安装游戏文件失败（返回码 " + rc + "）");
        }

        /// <summary>
        /// 单文件下载：交给 SmartDownloader（多线程分段 + 慢速中断 + 重试）。
        /// </summary>
        private async Task<bool> DownloadWithProgressAsync(string url, string savePath, string versionNumber,
            Action<double> onProgress = null, string expectedSha1 = null)
        {
            bool ok = await SmartDownloader.DownloadAsync(url, savePath, onProgress, default(CancellationToken), null, expectedSha1);
            if (!ok)
            {
                App.AppLog.recordLog(App.AppLog.LogLevel.Warn,
                    $"[Download] {versionNumber} 下载失败: {url}");
            }
            return ok;
        }

        /// <summary>
        /// 大文件（整合包等）下载：同样交给 SmartDownloader 处理分段与重试。
        /// </summary>
        private async Task<bool> DownloadFileMultithreadedAsync(string url, string savePath, string versionNumber,
            int threadCount = 4, Action<double> onProgress = null, string expectedSha1 = null)
        {
            return await SmartDownloader.DownloadAsync(url, savePath, onProgress, default(CancellationToken), null, expectedSha1);
        }

        /// <summary>
        /// 带进度回调的单线程下载 (用于单个 Mod 下载)
        /// </summary>
        private async Task<bool> DownloadWithProgressAsyncLegacy(string url, string savePath, string versionNumber,
            Action<double> onProgress = null)
        {
            try
            {
                using (var wc = new WebClient())
                {
                    wc.Headers.Add("User-Agent", "JerryStudioLauncher/1.0");
                    int lastLoggedPct = -1;

                    wc.DownloadProgressChanged += (s, e) =>
                    {
                        long total = e.TotalBytesToReceive;
                        long received = e.BytesReceived;
                        int pct = total > 0 ? (int)(received * 100 / total) : 0;

                        if (onProgress != null && total > 0)
                            onProgress((double)received / total);

                        if (pct >= lastLoggedPct + 10 || pct == 100)
                        {
                            lastLoggedPct = pct;
                            App.AppLog.recordLog(App.AppLog.LogLevel.Info,
                                $"[Download] {versionNumber} 进度: {pct}% ({FormatSize(received)} / {FormatSize(total)})");
                        }

                        Dispatcher.BeginInvoke(new Action(() =>
                        {
                            if (total > 0)
                            {
                                StatusText.Text = string.Format(
                                    LanguageManager.Get("ModVersions.Downloading"),
                                    versionNumber, pct, FormatSize(received), FormatSize(total));
                            }
                            else
                            {
                                StatusText.Text = string.Format(
                                    LanguageManager.Get("ModVersions.DownloadingNoTotal"),
                                    versionNumber, FormatSize(received));
                            }
                        }));
                    };

                    await wc.DownloadFileTaskAsync(url, savePath);
                    return true;
                }
            }
            catch (Exception ex)
            {
                App.AppLog.recordLog(App.AppLog.LogLevel.Warn,
                    $"[Download] {versionNumber} 下载节点异常: {ex.Message}");
                try { if (File.Exists(savePath)) File.Delete(savePath); } catch (Exception __jclEx) {
    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Mod/ModVersionsWindow.xaml.cs:1848");
 }
                return false;
            }
        }

        /// <summary>
        /// 多线程分块下载大文件（用于整合包本体）
        /// </summary>
        private async Task<bool> DownloadFileMultithreadedAsyncLegacy(string url, string savePath, string versionNumber, int threadCount = 4, Action<double> onProgress = null)
        {
            try
            {
                long fileSize = 0;
                var headReq = (HttpWebRequest)WebRequest.Create(url);
                headReq.Method = "HEAD";
                headReq.UserAgent = "JerryStudioLauncher/1.0";
                using (var resp = (HttpWebResponse)await headReq.GetResponseAsync())
                {
                    fileSize = resp.ContentLength;
                }

                if (fileSize < 5 * 1024 * 1024)
                    return await DownloadWithProgressAsync(url, savePath, versionNumber);

                long partSize = fileSize / threadCount;
                var tasks = new List<Task>();

                long[] partProgress = new long[threadCount];
                long totalReceived = 0;
                var progressLock = new object();
                var lastLogTime = DateTime.Now;

                for (int i = 0; i < threadCount; i++)
                {
                    int index = i;
                    long start = index * partSize;
                    long end = (index == threadCount - 1) ? fileSize - 1 : (start + partSize - 1);

                    tasks.Add(Task.Run(async () =>
                    {
                        string tempPartPath = savePath + ".part" + index;
                        var req = (HttpWebRequest)WebRequest.Create(url);
                        req.UserAgent = "JerryStudioLauncher/1.0";
                        req.AddRange(start, end);

                        using (var resp = (HttpWebResponse)await req.GetResponseAsync())
                        using (var stream = resp.GetResponseStream())
                        using (var fs = new FileStream(tempPartPath, FileMode.Create, FileAccess.Write))
                        {
                            byte[] buffer = new byte[8192];
                            int read;
                            while ((read = await stream.ReadAsync(buffer, 0, buffer.Length)) > 0)
                            {
                                await fs.WriteAsync(buffer, 0, read);

                                lock (progressLock)
                                {
                                    partProgress[index] += read;
                                    totalReceived = partProgress.Sum();

                                    if ((DateTime.Now - lastLogTime).TotalMilliseconds > 200 || totalReceived == fileSize)
                                    {
                                        lastLogTime = DateTime.Now;
                                        int pct = (int)(totalReceived * 100 / fileSize);

                                        // 给任务栏用的进度（0~1），有回调才转
                                        if (onProgress != null)
                                        {
                                            double frac = fileSize > 0
                                                ? (double)totalReceived / fileSize : 0;
                                            try { onProgress(frac); } catch (Exception __jclEx) {
    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Mod/ModVersionsWindow.xaml.cs:1918");
 }
                                        }

                                        Dispatcher.BeginInvoke(new Action(() =>
                                        {
                                            StatusText.Text = string.Format(
                                                LanguageManager.Get("ModVersions.Downloading"),
                                                versionNumber, pct, FormatSize(totalReceived), FormatSize(fileSize));
                                        }));
                                    }
                                }
                            }
                        }
                    }));
                }

                await Task.WhenAll(tasks);

                using (var finalFs = new FileStream(savePath, FileMode.Create, FileAccess.Write))
                {
                    for (int i = 0; i < threadCount; i++)
                    {
                        string tempPartPath = savePath + ".part" + i;
                        using (var partFs = new FileStream(tempPartPath, FileMode.Open, FileAccess.Read))
                        {
                            await partFs.CopyToAsync(finalFs);
                        }
                        File.Delete(tempPartPath);
                    }
                }

                return true;
            }
            catch (Exception ex)
            {
                App.AppLog.recordLog(App.AppLog.LogLevel.Warn, $"[多线程下载] 失败，降级为单线程: {ex.Message}");
                for (int i = 0; i < threadCount; i++)
                    try { File.Delete(savePath + ".part" + i); } catch (Exception __jclEx) {
    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Mod/ModVersionsWindow.xaml.cs:1955");
 }

                return await DownloadWithProgressAsync(url, savePath, versionNumber);
            }
        }

        private static string FormatSize(long bytes)
        {
            if (bytes < 1024) return bytes + " B";
            if (bytes < 1024 * 1024) return (bytes / 1024.0).ToString("F1") + " KB";
            if (bytes < 1024L * 1024 * 1024)
                return (bytes / 1024.0 / 1024).ToString("F1") + " MB";
            return (bytes / 1024.0 / 1024 / 1024).ToString("F2") + " GB";
        }

        // ============================================================
        //   整合包处理
        // ============================================================

        /// <summary>
        /// 把整合包封面存到启动器数据目录：Launcher Setting\version\&lt;版本名&gt;\icon.*
        /// Modrinth 返回的图标常是 WEBP，这里按原始字节保存（不转码），
        /// 显示时由 VersionIconResolver + WebPHelper 解码。
        /// 图标失败不影响整合包安装，只记日志。
        /// </summary>
        private void SaveModpackIcon(string versionName)
        {
            try
            {
                string iconUrl = _iconUrl;
                if (string.IsNullOrEmpty(iconUrl))
                {
                    // 兜底：窗口没带图标地址时，从 Modrinth 项目接口取一次
                    iconUrl = ModApiService.GetProjectIconUrl(_modId);
                }

                if (string.IsNullOrEmpty(iconUrl))
                {
                    App.AppLog.recordLog(App.AppLog.LogLevel.Warn,
                        "[Modpack] 没有图标地址，跳过封面保存: " + versionName);
                    return;
                }

                byte[] data = ModApiService.DownloadBytes(iconUrl);
                if (data == null || data.Length == 0)
                {
                    App.AppLog.recordLog(App.AppLog.LogLevel.Warn,
                        "[Modpack] 图标下载为空: " + iconUrl);
                    return;
                }

                string path = VersionIconStore.Save(versionName, data);
                App.AppLog.recordLog(App.AppLog.LogLevel.Info,
                    "[Modpack] 图标已保存: " + (path ?? "(失败)"));
            }
            catch (Exception ex)
            {
                App.AppLog.recordLog(App.AppLog.LogLevel.Warn,
                    "[Modpack] 保存图标失败: " + ex.Message);
            }
        }

        private async Task ProcessModpackAsync(TaskGroup group, string filePath, ModVersion version,
            string extractTarget)
        {
            await Task.Run(async () =>
            {
                try
                {
                    string extractTemp = Path.Combine(App.tempPath, "modpack_extract_" + Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(extractTemp);

                    string overridesDir = Path.Combine(extractTemp, "overrides");

                    ExtractZipSafely(filePath, extractTemp);

                    string indexJsonPath = Path.Combine(extractTemp, "modrinth.index.json");
                    if (File.Exists(indexJsonPath))
                    {
                        var stageParse = group.AddStage(
                            TaskText.Get("Task.Stage.ParsePack", "Parse modpack"), 2);
                        group.UpdateStage(stageParse, 0.2, null);

                        string json = File.ReadAllText(indexJsonPath);
                        var ser = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
                        var index = ser.Deserialize<Dictionary<string, object>>(json);
                        if (index == null) throw new Exception("modrinth.index.json 解析失败");

                        group.CompleteStage(stageParse);

                        var deps = JsonHelper.GetObject(index, "dependencies");
                        string mcVersion = JsonHelper.GetString(deps, "minecraft");

                        string loaderType = "vanilla";
                        string loaderVersion = null;

                        string neo = JsonHelper.GetString(deps, "neoforge");
                        string forge = JsonHelper.GetString(deps, "forge");
                        string fabric = JsonHelper.GetString(deps, "fabric-loader");
                        string quilt = JsonHelper.GetString(deps, "quilt-loader");

                        if (!string.IsNullOrEmpty(neo))
                        {
                            loaderType = "neoforge"; loaderVersion = neo;
                        }
                        else if (!string.IsNullOrEmpty(forge))
                        {
                            loaderType = "forge"; loaderVersion = forge;
                            if (!loaderVersion.Contains("-"))
                                loaderVersion = mcVersion + "-" + loaderVersion;
                        }
                        else if (!string.IsNullOrEmpty(fabric))
                        {
                            loaderType = "fabric"; loaderVersion = fabric;
                        }
                        else if (!string.IsNullOrEmpty(quilt))
                        {
                            loaderType = "quilt"; loaderVersion = quilt;
                        }

                        if (loaderType == "vanilla" && version.Loaders != null &&
                            version.Loaders.Count > 0)
                        {
                            string apiLoader = version.Loaders.FirstOrDefault(l =>
                                l.Equals("fabric", StringComparison.OrdinalIgnoreCase) ||
                                l.Equals("forge", StringComparison.OrdinalIgnoreCase) ||
                                l.Equals("quilt", StringComparison.OrdinalIgnoreCase) ||
                                l.Equals("neoforge", StringComparison.OrdinalIgnoreCase));
                            if (!string.IsNullOrEmpty(apiLoader))
                            {
                                loaderType = apiLoader.ToLowerInvariant();
                                loaderVersion = "latest";
                            }
                        }

                        string modsDirForDetection = Path.Combine(overridesDir, "mods");
                        if (loaderType == "vanilla" && Directory.Exists(modsDirForDetection))
                        {
                            foreach (var jar in Directory.GetFiles(modsDirForDetection, "*.jar"))
                            {
                                string fn = Path.GetFileName(jar).ToLowerInvariant();
                                if (fn.Contains("fabric") || fn.Contains("fabric-api") ||
                                    fn.Contains("sodium") || fn.Contains("iris"))
                                { loaderType = "fabric"; loaderVersion = "latest"; break; }
                                if (fn.Contains("quilt"))
                                { loaderType = "quilt"; loaderVersion = "latest"; break; }
                                if (fn.Contains("neoforge"))
                                { loaderType = "neoforge"; loaderVersion = "latest"; break; }
                                if (fn.Contains("forge"))
                                { loaderType = "forge"; loaderVersion = "latest"; break; }
                            }
                        }

                        if (string.IsNullOrEmpty(mcVersion))
                            throw new Exception("无法从 modrinth.index.json 中解析 Minecraft 版本号");

                        string versionId = null;
                        string originalLoaderType = loaderType;
                        string loaderArg = null;
                        Task installTask = null;

                        group.AppendLogs(new[]
                        {
                            "[Modpack] install game files: " + mcVersion + " + " + loaderType
                        });

                        if (loaderVersion == "latest")
                        {
                            string latest = GetLatestLoaderVersion(loaderType, mcVersion);
                            if (!string.IsNullOrEmpty(latest))
                            {
                                loaderVersion = latest;
                            }
                            else
                            {
                                versionId = mcVersion;
                                loaderArg = "Vanilla";
                            }
                        }

                        if (loaderVersion != "latest" && !string.IsNullOrEmpty(loaderVersion) &&
                            loaderType != "vanilla")
                        {
                            switch (loaderType)
                            {
                                case "forge":
                                    loaderArg = "Forge[" + ExtractForgeShort(loaderVersion) + "]";
                                    break;
                                case "fabric":
                                    loaderArg = "Fabric[" + loaderVersion + "]";
                                    break;
                                case "quilt":
                                    loaderArg = "Quilt[" + loaderVersion + "]";
                                    break;
                                case "neoforge":
                                    loaderArg = "NeoForge[" + loaderVersion + "]";
                                    break;
                                default:
                                    loaderArg = "Vanilla";
                                    break;
                            }

                            versionId = GuessVersionId(loaderType, loaderVersion, mcVersion);
                        }
                        else if (string.IsNullOrEmpty(versionId))
                        {
                            // 没识别出加载器版本（或本来就是原版整合包）：至少把原版本体装好
                            versionId = mcVersion;
                            if (string.IsNullOrEmpty(loaderArg)) loaderArg = "Vanilla";
                        }

                        if (string.IsNullOrEmpty(loaderArg)) loaderArg = "Vanilla";

                        // 先启动「安装游戏 + 加载器」，但先不 await：
                        // 它的阶段会立刻挂进任务组，同时下面的整合包文件下载与它并行跑。
                        installTask = InstallGameAsync(group, loaderArg, mcVersion);

                        group.IsIndeterminate = false;
                        var stageCopy = group.AddStage(
                            TaskText.Get("Task.Stage.CopyPackFiles", "Copy pack files"), 5);
                        var stageFiles = group.AddStage(
                            TaskText.Get("Task.Stage.DownloadPackFiles", "Download pack files"), 40);
                        var stageDeps = group.AddStage(
                            TaskText.Get("Task.Stage.InstallDependencies", "Install dependencies"), 5);

                        string packName = JsonHelper.GetString(index, "name") ?? "Modpack";
                        foreach (char c in Path.GetInvalidFileNameChars())
                            packName = packName.Replace(c, '_');
                        if (string.IsNullOrEmpty(packName) || packName.Trim().Length == 0)
                            packName = "Modpack_" + Guid.NewGuid().ToString("N").Substring(0, 8);

                        // 顺手把整合包封面存到 Launcher Setting\version\<版本名>\，版本管理列表直接读
                        SaveModpackIcon(packName);

                        string packDir = Path.Combine(extractTarget, packName);
                        Directory.CreateDirectory(packDir);

                        if (Directory.Exists(overridesDir))
                            CopyDirectory(overridesDir, packDir, true);
                        else
                        {
                            foreach (var dir in Directory.GetDirectories(extractTemp))
                            {
                                string dn = Path.GetFileName(dir);
                                if (dn != "overrides" && dn != "META-INF")
                                    CopyDirectory(dir, packDir, true);
                            }
                            foreach (var file in Directory.GetFiles(extractTemp))
                            {
                                string fn = Path.GetFileName(file);
                                if (fn != "modrinth.index.json")
                                    File.Copy(file, Path.Combine(packDir, fn), true);
                            }
                        }

                        string modsDir = Path.Combine(packDir, "mods");
                        group.CompleteStage(stageCopy);
                        CleanCorruptedFiles(modsDir);

                        var downloadTasks = new List<DownloadTaskWithSha>();
                        var filesArr = JsonHelper.GetArray(index, "files");
                        if (filesArr != null)
                        {
                            foreach (var fileEntry in filesArr)
                            {
                                string path = JsonHelper.GetString(fileEntry, "path");
                                var downloads = JsonHelper.GetArray(fileEntry, "downloads");
                                string downloadUrl = downloads != null && downloads.Count > 0
                                    ? Convert.ToString(downloads[0]) : null;
                                if (string.IsNullOrEmpty(path) || string.IsNullOrEmpty(downloadUrl))
                                    continue;

                                var hashes = JsonHelper.GetObject(fileEntry, "hashes");
                                string sha1 = JsonHelper.GetString(hashes, "sha1");
                                if (string.IsNullOrEmpty(sha1))
                                    sha1 = JsonHelper.GetString(fileEntry, "sha1");

                                string targetPath = Path.Combine(packDir,
                                    path.Replace('/', Path.DirectorySeparatorChar));
                                string targetDir = Path.GetDirectoryName(targetPath);
                                if (!Directory.Exists(targetDir))
                                    Directory.CreateDirectory(targetDir);

                                if (File.Exists(targetPath) && IsValidJarFile(targetPath, sha1))
                                    continue;

                                downloadTasks.Add(new DownloadTaskWithSha
                                {
                                    Url = downloadUrl,
                                    SavePath = targetPath,
                                    FileName = Path.GetFileName(path),
                                    ExpectedSha1 = sha1
                                });
                            }
                        }

                        // 整合包文件下载与「安装游戏 + 加载器」并行：两边都先启动，再统一等待
                        Task downloadTask = DownloadPackFilesAsync(group, stageFiles, downloadTasks);
                        await Task.WhenAll(installTask, downloadTask);

                        // 安装完成后才有加载器 profile：生成整合包版本 json / jar
                        if (versionId != null)
                        {
                            string loaderDir = Path.Combine(
                                Path.Combine(_minecraftDir, "versions"), versionId);
                            string loaderJsonPath = Path.Combine(loaderDir, versionId + ".json");
                            if (File.Exists(loaderJsonPath))
                            {
                                string loaderJson = File.ReadAllText(loaderJsonPath);
                                var ser2 = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
                                var jsonObj = ser2.Deserialize<Dictionary<string, object>>(loaderJson);
                                if (jsonObj != null)
                                {
                                    jsonObj["id"] = packName;

                                    // 只有加载器 profile 才需要 inheritsFrom；原版本体直接复制，避免自己继承自己
                                    if (!string.Equals(versionId, mcVersion, StringComparison.OrdinalIgnoreCase) &&
                                        !jsonObj.ContainsKey("inheritsFrom"))
                                        jsonObj["inheritsFrom"] = mcVersion;
                                    File.WriteAllText(Path.Combine(packDir, packName + ".json"),
                                        ser2.Serialize(jsonObj), Encoding.UTF8);
                                }
                            }

                            string loaderJar = Path.Combine(loaderDir, versionId + ".jar");
                            string targetJar = Path.Combine(packDir, packName + ".jar");
                            if (File.Exists(loaderJar) && !File.Exists(targetJar))
                                File.Copy(loaderJar, targetJar, true);
                        }

                        CleanCorruptedFiles(modsDir);

                        group.UpdateStage(stageDeps, 0.01, null);
                        await DownloadMissingDependenciesAsync(packDir, mcVersion, originalLoaderType);
                        group.CompleteStage(stageDeps);

                        try { Directory.Delete(extractTemp, true); } catch (Exception __jclEx) {
    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Mod/ModVersionsWindow.xaml.cs:2291");
 }

                        group.AppendLogs(new[] { "[Modpack] installed: " + packDir });
                        this.Dispatcher.Invoke(() =>
                            LanguageManager.ShowInfo("ModVersions.Installed", packDir, packName));
                    }
                    else
                    {
                        // fallback ...
                        foreach (var dir in Directory.GetDirectories(extractTemp))
                        {
                            if (Path.GetFileName(dir) != "META-INF")
                                CopyDirectory(dir, extractTarget, true);
                        }
                        foreach (var file in Directory.GetFiles(extractTemp))
                        {
                            if (Path.GetFileName(file) != "modrinth.index.json")
                                File.Copy(file, Path.Combine(extractTarget, Path.GetFileName(file)), true);
                        }
                        try { Directory.Delete(extractTemp, true); } catch (Exception __jclEx) {
    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Mod/ModVersionsWindow.xaml.cs:2310");
 }
                        this.Dispatcher.Invoke(() =>
                            LanguageManager.ShowWarning("ModVersions.ExtractedNoIndex"));
                    }
                }
                catch (Exception ex)
                {
                    // 不在这里弹窗收尾：交给 RunModpackTaskAsync 统一把任务组标记失败
                    App.AppLog.recordLog(App.AppLog.LogLevel.Error,
                        "[Modpack] 处理整合包时崩溃: " + ex.ToString());
                    throw;
                }
            });
        }

        /// <summary>
        /// 下载整合包内部文件（32 并发 + 失败重试），进度更新到任务组的 stage 上。
        /// 与「安装游戏 + 加载器」并行执行时互不影响。
        /// </summary>
        private async Task DownloadPackFilesAsync(TaskGroup group, SubTaskItem stage,
            List<DownloadTaskWithSha> downloadTasks)
        {
            int total = downloadTasks.Count;
            if (total == 0)
            {
                group.SkipStage(stage, "0 files");
                return;
            }

            group.UpdateStage(stage, 0, null);
            group.AppendLogs(new[]
            {
                string.Format(LanguageManager.Get("ModVersions.DownloadingFile"), 0, total, "")
            });

            App.AppLog.recordLog(App.AppLog.LogLevel.Info,
                $"[Modpack] 开始异步下载内部文件，共 {total} 个");

            int completed = 0;
            int failedCount = 0;
            var failedFiles = new List<string>();
            object lockFailed = new object();

            // 【核心提速】32 个并发任务；单个文件内部再按大小自动分段
            using (var semaphore = new SemaphoreSlim(24))
            {
                var asyncTasks = new List<Task>();

                foreach (var task in downloadTasks)
                {
                    asyncTasks.Add(Task.Run(async () =>
                    {
                        await semaphore.WaitAsync();
                        try
                        {
                            bool ok = await DownloadFileWithRetryAsync(
                                task.Url, task.SavePath, task.ExpectedSha1, 3);

                            if (ok)
                            {
                                int current = Interlocked.Increment(ref completed);

                                // 降低 UI 更新频率 (每完成 5 个或最后几个才更新)
                                if (current % 5 == 0 || current >= total - 5)
                                {
                                    group.UpdateStage(stage,
                                        (double)current / total,
                                        current + "/" + total);
                                }
                            }
                            else
                            {
                                lock (lockFailed) failedFiles.Add(task.FileName);
                                Interlocked.Increment(ref failedCount);
                            }
                        }
                        catch (Exception ex)
                        {
                            App.AppLog.recordLog(App.AppLog.LogLevel.Error,
                                $"[Modpack] 下载 {task.FileName} 异常: {ex.Message}");
                            lock (lockFailed) failedFiles.Add(task.FileName);
                            Interlocked.Increment(ref failedCount);
                        }
                        finally
                        {
                            semaphore.Release();
                        }
                    }));
                }

                await Task.WhenAll(asyncTasks);
            }

            group.CompleteStage(stage);
            group.AppendLogs(new[]
            {
                string.Format(LanguageManager.Get("ModVersions.Progress"), completed, failedCount)
            });

            if (failedFiles.Count > 0)
            {
                var finalFailed = new List<string>();
                var retryTasks = downloadTasks.Where(t => failedFiles.Contains(t.FileName)).ToList();

                foreach (var t in retryTasks)
                {
                    // 失败重试改用同步或直接跑异步
                    bool ok = await DownloadFileWithRetryAsync(t.Url, t.SavePath, t.ExpectedSha1, 2);
                    if (!ok) finalFailed.Add(t.FileName);
                }

                if (finalFailed.Count > 0)
                {
                    App.AppLog.recordLog(App.AppLog.LogLevel.Warn,
                        $"[Modpack] 部分文件最终下载失败: {string.Join(", ", finalFailed.ToArray())}");
                    Dispatcher.Invoke(() =>
                        LanguageManager.ShowWarning("ModVersions.Incomplete",
                            string.Join("\n", finalFailed.ToArray())));
                }
            }
        }

        /// <summary>
        /// 【核心提速】异步的带校验与重试的下载方法
        /// </summary>
        private async Task<bool> DownloadFileWithRetryAsync(string url, string savePath, string expectedSha1 = null, int maxRetries = 3)
        {
            string dir = Path.GetDirectoryName(savePath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            if (File.Exists(savePath) && IsValidJarFile(savePath, expectedSha1))
                return true;

            if (File.Exists(savePath))
            {
                try { File.Delete(savePath); } catch (Exception __jclEx) {
    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Mod/ModVersionsWindow.xaml.cs:2446");
 }
            }

            for (int attempt = 0; attempt < maxRetries; attempt++)
            {
                string currentUrl = (attempt % 2 == 0) ? ModApiService.GetMirrorUrl(url) : url;
                try
                {
                    // 统一走 SmartDownloader：镜像不支持分段时自动单流，慢速会自动中断重试
                    bool ok = await SmartDownloader.DownloadAsync(currentUrl, savePath);

                    if (ok && IsValidJarFile(savePath, expectedSha1)) return true;

                    try { File.Delete(savePath); } catch (Exception __jclEx) {
    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Mod/ModVersionsWindow.xaml.cs:2459");
 }
                }
                catch (Exception __jclEx) {
                    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Mod/ModVersionsWindow.xaml.cs:2461");

                    try { if (File.Exists(savePath)) File.Delete(savePath); } catch (Exception __jclInnerEx) {
    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclInnerEx, "Java/Mod/ModVersionsWindow.xaml.cs:2463");
 }
                }

                if (attempt < maxRetries - 1)
                    await Task.Delay(1000 * (attempt + 1));
            }

            return false;
        }

        private async Task DownloadMissingDependenciesAsync(string packDir, string mcVersion, string loaderType)
        {
            string modsDir = Path.Combine(packDir, "mods");
            if (!Directory.Exists(modsDir)) return;

            CleanCorruptedFiles(modsDir);

            var installed = new HashSet<string>();
            foreach (var file in Directory.GetFiles(modsDir, "*.jar"))
            {
                string id = ExtractModIdFromJar(file);
                if (!string.IsNullOrEmpty(id)) installed.Add(id);
            }

            var missing = new HashSet<string>();
            foreach (var file in Directory.GetFiles(modsDir, "*.jar"))
            {
                var deps = ExtractDependenciesFromJar(file);
                foreach (var dep in deps)
                {
                    if (dep == "minecraft" || dep == "java"
                        || dep == "fabricloader" || dep == "forge") continue;
                    if (!installed.Contains(dep)) missing.Add(dep);
                }
            }

            if (loaderType.Equals("fabric", StringComparison.OrdinalIgnoreCase))
            {
                bool hasFabricApiModules = missing.Any(d =>
                    d.StartsWith("fabric-") &&
                    !d.Equals("fabricloader", StringComparison.OrdinalIgnoreCase) &&
                    !d.Equals("fabric-carpet", StringComparison.OrdinalIgnoreCase) &&
                    !d.Equals("fabric-language-kotlin", StringComparison.OrdinalIgnoreCase));

                if (hasFabricApiModules && !installed.Contains("fabric-api"))
                {
                    string url = SearchAndGetDownloadUrl("fabric-api", mcVersion, loaderType);
                    if (!string.IsNullOrEmpty(url))
                    {
                        string savePath = Path.Combine(modsDir, "fabric-api-latest.jar");
                        if (await DownloadFileWithRetryAsync(url, savePath, null, 3))
                        {
                            installed.Add("fabric-api");
                            missing.RemoveWhere(d =>
                                d.StartsWith("fabric-") &&
                                !d.Equals("fabricloader", StringComparison.OrdinalIgnoreCase) &&
                                !d.Equals("fabric-carpet", StringComparison.OrdinalIgnoreCase) &&
                                !d.Equals("fabric-language-kotlin", StringComparison.OrdinalIgnoreCase));
                        }
                    }
                }
            }

            foreach (var modId in missing)
            {
                try
                {
                    string url = SearchAndGetDownloadUrl(modId, mcVersion, loaderType);
                    if (string.IsNullOrEmpty(url)) continue;

                    string savePath = Path.Combine(modsDir, modId + "-" + mcVersion + ".jar");
                    await DownloadFileWithRetryAsync(url, savePath, null, 3);
                }
                catch (Exception __jclEx) {
                    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Mod/ModVersionsWindow.xaml.cs:2536");
 }
            }

            CleanCorruptedFiles(modsDir);
        }

        private string GetLatestLoaderVersion(string loaderType, string mcVersion)
        {
            try
            {
                string url;
                switch (loaderType.ToLowerInvariant())
                {
                    case "forge":
                        url = "https://bmclapi2.bangbang93.com/maven/net/minecraftforge/forge/maven-metadata.xml";
                        break;
                    case "fabric":
                        url = "https://meta.fabricmc.net/v2/versions/loader/" + mcVersion;
                        break;
                    case "quilt":
                        url = "https://meta.quiltmc.org/v3/versions/loader/" + mcVersion;
                        break;
                    case "neoforge":
                        url = "https://bmclapi2.bangbang93.com/maven/net/neoforged/neoforge/maven-metadata.xml";
                        break;
                    default: return null;
                }

                using (var wc = new WebClient())
                {
                    string data = wc.DownloadString(url);

                    if (loaderType == "forge" || loaderType == "neoforge")
                    {
                        string prefix = loaderType == "forge"
                            ? mcVersion + "-"
                            : (mcVersion.StartsWith("1.")
                                ? mcVersion.Substring(2) + "."
                                : mcVersion + ".");

                        var matches = Regex.Matches(data, @"<version>([^<]+)</version>");
                        string best = null;
                        foreach (Match m in matches)
                        {
                            string v = m.Groups[1].Value;
                            if (!v.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                            if (v.Contains("-pre") || v.Contains("-beta") || v.Contains("-alpha"))
                                continue;
                            if (best == null || string.Compare(v, best) > 0) best = v;
                        }
                        if (best != null && loaderType == "forge")
                            return best.Substring(prefix.Length);
                        return best;
                    }
                    else
                    {
                        var ser = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
                        var arr = ser.Deserialize<System.Collections.ArrayList>(data);
                        if (arr != null && arr.Count > 0)
                        {
                            var loader = JsonHelper.GetObject(arr[0], "loader");
                            return JsonHelper.GetString(loader, "version");
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                App.AppLog.recordLog(App.AppLog.LogLevel.Warn, "[整合包] 获取 " + loaderType + " 最新版本失败：" + ex.Message);
            }
            return null;
        }

        private static string GuessVersionId(string loaderType, string loaderVersion, string mcVersion)
        {
            switch (loaderType.ToLowerInvariant())
            {
                case "forge": return mcVersion + "-forge-" + ExtractForgeShort(loaderVersion);
                case "neoforge": return loaderVersion;
                case "fabric": return "fabric-loader-" + loaderVersion + "-" + mcVersion;
                case "quilt": return "quilt-loader-" + loaderVersion + "-" + mcVersion;
                default: return mcVersion;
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

        private string SearchAndGetDownloadUrl(string modId, string mcVersion, string loaderType)
        {
            try
            {
                string searchUrl = "https://api.modrinth.com/v2/search?query="
                    + Uri.EscapeDataString(modId) + "&limit=1";

                var ser = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };

                using (var client = new WebClient())
                {
                    string json = client.DownloadString(searchUrl);
                    var root = ser.Deserialize<Dictionary<string, object>>(json);
                    var hits = JsonHelper.GetArray(root, "hits");
                    if (hits == null || hits.Count == 0) return null;

                    string projectId = JsonHelper.GetString(hits[0], "project_id");
                    if (string.IsNullOrEmpty(projectId)) return null;

                    string versionsUrl = "https://api.modrinth.com/v2/project/"
                        + projectId + "/version";
                    string versionsJson = client.DownloadString(versionsUrl);
                    var versions = ser.Deserialize<ArrayList>(versionsJson);
                    if (versions == null) return null;

                    foreach (var version in versions)
                    {
                        var gameVersions = JsonHelper.GetArray(version, "game_versions");
                        var loaders = JsonHelper.GetArray(version, "loaders");
                        if (gameVersions == null || loaders == null) continue;

                        bool hitVersion = false;
                        foreach (var g in gameVersions)
                            if (Convert.ToString(g) == mcVersion) { hitVersion = true; break; }
                        if (!hitVersion) continue;

                        bool hitLoader = false;
                        foreach (var l in loaders)
                            if (Convert.ToString(l).Equals(loaderType,
                                StringComparison.OrdinalIgnoreCase)) { hitLoader = true; break; }
                        if (!hitLoader) continue;

                        var files = JsonHelper.GetArray(version, "files");
                        if (files == null || files.Count == 0) continue;

                        foreach (var f in files)
                            if (JsonHelper.GetBool(f, "primary"))
                                return JsonHelper.GetString(f, "url");

                        return JsonHelper.GetString(files[0], "url");
                    }
                }
            }
            catch (Exception ex)
            {
                App.AppLog.recordLog(App.AppLog.LogLevel.Warn, "[搜索] " + modId + " 失败：" + ex.Message);
            }
            return null;
        }

        private string ExtractModIdFromJar(string jarPath)
        {
            try
            {
                using (var zip = ZipFile.OpenRead(jarPath))
                {
                    var fabricEntry = zip.GetEntry("fabric.mod.json");
                    if (fabricEntry != null)
                    {
                        using (var stream = fabricEntry.Open())
                        using (var reader = new StreamReader(stream))
                        {
                            var ser = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
                            var obj = ser.Deserialize<Dictionary<string, object>>(reader.ReadToEnd());
                            return JsonHelper.GetString(obj, "id");
                        }
                    }

                    var forgeEntry = zip.GetEntry("META-INF/mods.toml");
                    if (forgeEntry != null)
                    {
                        using (var stream = forgeEntry.Open())
                        using (var reader = new StreamReader(stream))
                        {
                            string toml = reader.ReadToEnd();
                            var m = Regex.Match(toml, @"modId\s*=\s*""([^""]+)""");
                            if (m.Success) return m.Groups[1].Value;
                        }
                    }
                }
            }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Mod/ModVersionsWindow.xaml.cs:2721");
 }
            return null;
        }

        private List<string> ExtractDependenciesFromJar(string jarPath)
        {
            var deps = new List<string>();
            try
            {
                using (var zip = ZipFile.OpenRead(jarPath))
                {
                    var forgeEntry = zip.GetEntry("META-INF/mods.toml");
                    if (forgeEntry != null)
                    {
                        using (var stream = forgeEntry.Open())
                        using (var reader = new StreamReader(stream))
                        {
                            string toml = reader.ReadToEnd();
                            var ms = Regex.Matches(toml,
                                @"^\[+dependencies\.([\w.]+)\]+\s*$", RegexOptions.Multiline);
                            foreach (Match m in ms)
                                if (m.Groups.Count > 1) deps.Add(m.Groups[1].Value);
                        }
                    }

                    var fabricEntry = zip.GetEntry("fabric.mod.json");
                    if (fabricEntry != null)
                    {
                        using (var stream = fabricEntry.Open())
                        using (var reader = new StreamReader(stream))
                        {
                            var ser = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
                            var obj = ser.Deserialize<Dictionary<string, object>>(reader.ReadToEnd());
                            var depends = JsonHelper.GetObject(obj, "depends");
                            if (depends != null)
                            {
                                foreach (var kv in depends)
                                {
                                    if (kv.Key != "minecraft" && kv.Key != "java"
                                        && kv.Key != "fabricloader")
                                        deps.Add(kv.Key);
                                }
                            }
                        }
                    }
                }
            }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Mod/ModVersionsWindow.xaml.cs:2768");
 }
            return deps;
        }

        private bool IsValidJarFile(string filePath, string expectedSha1 = null)
        {
            try
            {
                if (!File.Exists(filePath)) return false;

                if (!string.IsNullOrEmpty(expectedSha1))
                {
                    using (var fs = File.OpenRead(filePath))
                    using (var sha1 = SHA1.Create())
                    {
                        byte[] hash = sha1.ComputeHash(fs);
                        string actual = BitConverter.ToString(hash).Replace("-", "").ToLower();
                        if (!actual.Equals(expectedSha1, StringComparison.OrdinalIgnoreCase))
                            return false;
                    }
                }

                using (var zip = ZipFile.OpenRead(filePath))
                {
                    return true;
                }
            }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Mod/ModVersionsWindow.xaml.cs:2795");
 return false; }
        }

        private void CleanCorruptedFiles(string directory)
        {
            if (!Directory.Exists(directory)) return;
            foreach (var file in Directory.GetFiles(directory, "*.jar"))
            {
                if (!IsValidJarFile(file))
                {
                    try { File.Delete(file); } catch (Exception __jclEx) {
    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Mod/ModVersionsWindow.xaml.cs:2805");
 }
                }
            }
        }

        private static void ExtractZipSafely(string zipPath, string targetDir)
        {
            if (!Directory.Exists(targetDir))
                Directory.CreateDirectory(targetDir);

            using (var zip = ZipFile.OpenRead(zipPath))
            {
                foreach (var entry in zip.Entries)
                {
                    if (string.IsNullOrEmpty(entry.Name)) continue;

                    string dest = Path.Combine(targetDir,
                        entry.FullName.Replace('/', Path.DirectorySeparatorChar));
                    string destDir = Path.GetDirectoryName(dest);
                    if (!Directory.Exists(destDir))
                        Directory.CreateDirectory(destDir);

                    try { entry.ExtractToFile(dest, true); }
                    catch (Exception __jclEx) {
                        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Mod/ModVersionsWindow.xaml.cs:2828");
 }
                }
            }
        }

        private static void CopyDirectory(string sourceDir, string targetDir, bool overwrite)
        {
            if (!Directory.Exists(sourceDir)) return;
            if (!Directory.Exists(targetDir)) Directory.CreateDirectory(targetDir);

            foreach (var file in Directory.GetFiles(sourceDir))
                File.Copy(file, Path.Combine(targetDir, Path.GetFileName(file)), overwrite);
            foreach (var dir in Directory.GetDirectories(sourceDir))
                CopyDirectory(dir, Path.Combine(targetDir, Path.GetFileName(dir)), overwrite);
        }

        private void Close_Click(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            // 在版本号页面时先返回版本列表
            if (VersionDetailPanel != null && VersionDetailPanel.Visibility == Visibility.Visible)
            {
                DetailBack_Click(sender, e);
                return;
            }

            BackRequested?.Invoke(this, EventArgs.Empty);
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Mod/ModVersionsWindow.xaml.cs:2905 Close_Click");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Mod/ModVersionsWindow.xaml.cs:2905 Close_Click");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Mod/ModVersionsWindow.xaml.cs:2905 Close_Click");
        }
    }
}

        public class OpenModEventArgs : EventArgs
        {
            public string ModId { get; set; }
            public string Title { get; set; }
            public string IconUrl { get; set; }
            public string Description { get; set; }
            public ModProjectType Type { get; set; }
        }

        /// <summary>前置依赖的展示条目（可点击打开对应 Mod 详情页）。</summary>
        public class DependencyEntry : INotifyPropertyChanged
        {
            private string _title;
            private ImageSource _icon;

            public string ProjectId { get; set; }

            public string Title
            {
                get { return _title; }
                set
                {
                    if (_title == value) return;
                    _title = value;
                    var h = PropertyChanged;
                    if (h != null) h(this, new PropertyChangedEventArgs("Title"));
                }
            }

            public ImageSource Icon
            {
                get { return _icon; }
                set
                {
                    if (ReferenceEquals(_icon, value)) return;
                    _icon = value;
                    var h = PropertyChanged;
                    if (h != null) h(this, new PropertyChangedEventArgs("Icon"));
                }
            }

            public event PropertyChangedEventHandler PropertyChanged;
        }

        /// <summary>
        /// 安装行：一个「Minecraft 版本 + 加载器」组合。
        /// 下拉框里是该组合可用的全部 Mod 版本（内部按发布时间降序），
        /// 行下面列出当前所选版本的必须前置 / 可选前置。
        /// </summary>
        public class InstallRow : INotifyPropertyChanged
        {
            private ModVersion _selectedVersion;

            public string Title { get; set; }
            public string Subtitle { get; set; }
            public string TargetDir { get; set; }
            public string MinecraftVersion { get; set; }
            public string LoaderType { get; set; }
            public bool AllowDeps { get; set; }
            public List<ModVersion> Versions { get; set; }

            /// <summary>版本列表页里展示的版本行（版本 + 所属组）。</summary>
            public List<VersionLink> Links { get; set; } = new List<VersionLink>();

            private bool _isExpanded;
            public bool IsExpanded
            {
                get { return _isExpanded; }
                set
                {
                    if (_isExpanded == value) return;
                    _isExpanded = value;
                    Raise("IsExpanded");
                }
            }

            public List<DependencyEntry> RequiredDeps { get; private set; }
            public List<DependencyEntry> OptionalDeps { get; private set; }

            public bool HasRequiredDeps { get { return RequiredDeps != null && RequiredDeps.Count > 0; } }
            public bool HasOptionalDeps { get { return OptionalDeps != null && OptionalDeps.Count > 0; } }
            public bool HasDeps
            {
                get
                {
                    return AllowDeps &&
                           ((RequiredDeps != null && RequiredDeps.Count > 0) ||
                            (OptionalDeps != null && OptionalDeps.Count > 0));
                }
            }

            public InstallRow()
            {
                RequiredDeps = new List<DependencyEntry>();
                OptionalDeps = new List<DependencyEntry>();
            }

            public ModVersion SelectedVersion
            {
                get { return _selectedVersion; }
                set
                {
                    _selectedVersion = value;
                    BuildDependencies();
                    Raise("SelectedVersion");
                    Raise("RequiredDeps");
                    Raise("OptionalDeps");
                    Raise("HasRequiredDeps");
                    Raise("HasOptionalDeps");
                    Raise("HasDeps");

                    var changed = SelectedVersionChanged;
                    if (changed != null) changed(this, EventArgs.Empty);
                }
            }

            private void BuildDependencies()
            {
                RequiredDeps = new List<DependencyEntry>();
                OptionalDeps = new List<DependencyEntry>();

                var deps = _selectedVersion != null ? _selectedVersion.Dependencies : null;
                if (deps == null) return;

                foreach (var dep in deps)
                {
                    if (dep == null) continue;
                    if (string.IsNullOrEmpty(dep.ProjectId) && string.IsNullOrEmpty(dep.FileName))
                        continue;

                    string title = !string.IsNullOrEmpty(dep.FileName)
                        ? dep.FileName
                        : dep.ProjectId;

                    var entry = new DependencyEntry
                    {
                        ProjectId = dep.ProjectId,
                        Title = title,
                    };

                    if (dep.IsRequired) RequiredDeps.Add(entry);
                    else if (dep.IsOptional) OptionalDeps.Add(entry);
                }
            }

            public event PropertyChangedEventHandler PropertyChanged;

            /// <summary>下拉框换了版本时触发（页面级前置依赖需要跟着刷新）。</summary>
            public event EventHandler SelectedVersionChanged;

            private void Raise(string name)
            {
                var h = PropertyChanged;
                if (h != null) h(this, new PropertyChangedEventArgs(name));
            }
        }

        private class DownloadTaskWithSha
        {
            public string Url { get; set; }
            public string SavePath { get; set; }
            public string FileName { get; set; }
            public string ExpectedSha1 { get; set; }
        }
    }
}
