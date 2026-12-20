using Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    /// <summary>百宝箱：可滚动的工具侧边栏 + 右侧工具内容。</summary>
    public partial class ToolboxView : UserControl
    {
        private readonly List<AudioAssetItem> _allSounds = new List<AudioAssetItem>();
        private bool _loading;
        private bool _scanned;
        private bool _exporting;
        private bool _officialBusy;
        private bool _officialRunning;
        private DispatcherTimer _officialWatchTimer;

        public ToolboxView()
        {
            InitializeComponent();

            // 官启工具：持续检测官方启动器进程，运行中时给本页按钮上功能锁。
            _officialWatchTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(1000)
            };
            _officialWatchTimer.Tick += (s, e) => RefreshOfficialLauncherState();
            _officialWatchTimer.Start();
            RefreshOfficialLauncherState();

            Loaded += (s, e) =>
            {
                if (!_scanned && !_loading)
                    _ = LoadSoundsAsync();
            };
            LanguageManager.LanguageChanged += OnLanguageChanged;
        }

        private void OnLanguageChanged()
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                ApplyFilter();
            }));
        }

        private void ToolboxNav_Checked(object sender, RoutedEventArgs e)
        {
            var rb = sender as RadioButton;
            if (rb == null || ExtractPanel == null) return;

            string tag = rb.Tag as string;
            bool showOfficial = string.Equals(tag, "Official", StringComparison.OrdinalIgnoreCase);

            ExtractPanel.Visibility = showOfficial ? Visibility.Collapsed : Visibility.Visible;
            if (OfficialPanel != null)
                OfficialPanel.Visibility = showOfficial ? Visibility.Visible : Visibility.Collapsed;
        }

        // ============================================================
        //  扫描 assets/indexes 下的音效资源
        // ============================================================

        private async Task LoadSoundsAsync()
        {
            if (_loading) return;
            _loading = true;

            if (LoadingPanel != null) LoadingPanel.Visibility = Visibility.Visible;
            if (EmptyText != null) EmptyText.Visibility = Visibility.Collapsed;

            try
            {
                var list = await Task.Run(() => ScanSounds());

                Brush existsBrush = new SolidColorBrush(Color.FromRgb(0x10, 0xB9, 0x81));
                Brush missingBrush = new SolidColorBrush(Color.FromRgb(0xE5, 0x39, 0x35));
                existsBrush.Freeze();
                missingBrush.Freeze();
                string existsText = LanguageManager.Get("Toolbox.Exists");
                string missingText = LanguageManager.Get("Toolbox.Missing");
                foreach (var a in list)
                {
                    a.StatusText = a.Exists ? existsText : missingText;
                    a.StatusBrush = a.Exists ? existsBrush : missingBrush;
                }

                _allSounds.Clear();
                _allSounds.AddRange(list);
                _scanned = true;

                if (LoadingPanel != null) LoadingPanel.Visibility = Visibility.Collapsed;
                ApplyFilter();
            }
            catch (Exception ex)
            {
                if (LoadingPanel != null) LoadingPanel.Visibility = Visibility.Collapsed;
                EmbeddedDialogHost.ShowMessage(LanguageManager.Get("Toolbox.Title"),
                    LanguageManager.Get("Toolbox.ScanFailed") + "\n" + ex.Message);
            }
            finally
            {
                _loading = false;
            }
        }

        private static List<AudioAssetItem> ScanSounds()
        {
            var result = new List<AudioAssetItem>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            string indexesDir = System.IO.Path.Combine(App.minecraftPath, "assets", "indexes");
            if (!Directory.Exists(indexesDir))
                throw new DirectoryNotFoundException(indexesDir);

            var indexFiles = Directory.GetFiles(indexesDir, "*.json")
                .OrderByDescending(f => File.GetLastWriteTimeUtc(f));

            var ser = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };

            foreach (var indexFile in indexFiles)
            {
                Dictionary<string, object> root;
                try { root = ser.Deserialize<Dictionary<string, object>>(File.ReadAllText(indexFile)); }
                catch { continue; }

                var objects = JsonHelper.GetObject(root, "objects");
                if (objects == null) continue;

                foreach (var kv in objects)
                {
                    string key = kv.Key;
                    if (string.IsNullOrEmpty(key)) continue;
                    if (!key.StartsWith("minecraft/sounds/", StringComparison.OrdinalIgnoreCase)) continue;
                    if (!key.EndsWith(".ogg", StringComparison.OrdinalIgnoreCase)) continue;
                    if (!seen.Add(key)) continue;

                    var obj = kv.Value as Dictionary<string, object>;
                    if (obj == null) continue;
                    string hash = JsonHelper.GetString(obj, "hash");
                    if (string.IsNullOrEmpty(hash) || hash.Length < 2) continue;

                    string objectPath = System.IO.Path.Combine(App.minecraftPath, "assets", "objects",
                        hash.Substring(0, 2), hash);
                    bool exists = false;
                    try { exists = File.Exists(objectPath) && new FileInfo(objectPath).Length > 0; } catch { }

                    string baseName = GetBaseName(key);
                    string display = baseName.Length > 0
                        ? char.ToUpperInvariant(baseName[0]) + baseName.Substring(1) : baseName;

                    string category = "other";
                    if (key.StartsWith("minecraft/sounds/records/", StringComparison.OrdinalIgnoreCase))
                        category = "records";
                    else if (key.StartsWith("minecraft/sounds/music/game/", StringComparison.OrdinalIgnoreCase))
                        category = "music";

                    result.Add(new AudioAssetItem
                    {
                        AssetKey = key,
                        DisplayName = display,
                        Category = category,
                        ObjectPath = objectPath,
                        Exists = exists,
                        SizeText = FormatSize(JsonHelper.GetLong(obj, "size", 0)),
                    });
                }
            }

            return result.OrderBy(a => a.AssetKey, StringComparer.OrdinalIgnoreCase).ToList();
        }

        private static string GetBaseName(string key)
        {
            int slash = key.LastIndexOf('/');
            string name = slash >= 0 ? key.Substring(slash + 1) : key;
            int dot = name.LastIndexOf('.');
            if (dot > 0) name = name.Substring(0, dot);
            return name;
        }

        private static string FormatSize(long bytes)
        {
            if (bytes <= 0) return "";
            if (bytes < 1024) return bytes + " B";
            if (bytes < 1024 * 1024) return (bytes / 1024.0).ToString("0.#") + " KB";
            return (bytes / (1024.0 * 1024.0)).ToString("0.##") + " MB";
        }

        // ============================================================
        //  过滤 / 选择
        // ============================================================

        private void ApplyFilter()
        {
            if (!_scanned || SoundList == null) return;

            string keyword = (SearchBox != null ? SearchBox.Text : null) ?? "";
            keyword = keyword.Trim().Replace(' ', '_').ToLowerInvariant();

            string category = "all";
            if (CategoryBox != null)
            {
                var item = CategoryBox.SelectedItem as ComboBoxItem;
                if (item != null && item.Tag is string) category = (string)item.Tag;
            }

            var filtered = new List<AudioAssetItem>();
            foreach (var a in _allSounds)
            {
                if (category != "all" && !string.Equals(a.Category, category, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (keyword.Length > 0 &&
                    a.AssetKey.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) < 0 &&
                    a.DisplayName.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) < 0)
                    continue;
                filtered.Add(a);
            }

            SoundList.ItemsSource = filtered;
            EmptyText.Visibility = filtered.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            UpdateSelectionCount();
        }

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            ApplyFilter();
        }

        private void CategoryBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            ApplyFilter();
        }

        private void SoundList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            UpdateSelectionCount();
        }

        private void UpdateSelectionCount()
        {
            if (SelectionText == null || SoundList == null) return;
            int total = SoundList.Items.Count;
            int selected = SoundList.SelectedItems.Count;
            SelectionText.Text = string.Format(LanguageManager.Get("Toolbox.Count"), total, selected);
        }

        private void SelectAll_Click(object sender, RoutedEventArgs e)
        {
            if (SoundList != null) SoundList.SelectAll();
            UpdateSelectionCount();
        }

        private void ClearSelection_Click(object sender, RoutedEventArgs e)
        {
            if (SoundList != null) SoundList.UnselectAll();
            UpdateSelectionCount();
        }

        // ============================================================
        //  导出 MP3
        // ============================================================

        private async void ExportButton_Click(object sender, RoutedEventArgs e)
        {
            if (_exporting) return;

            var selected = new List<AudioAssetItem>();
            if (SoundList != null)
            {
                foreach (var it in SoundList.SelectedItems)
                {
                    var a = it as AudioAssetItem;
                    if (a != null) selected.Add(a);
                }
            }

            if (selected.Count == 0)
            {
                EmbeddedDialogHost.ShowMessage(LanguageManager.Get("Toolbox.Title"),
                    LanguageManager.Get("Toolbox.NoSelection"));
                return;
            }

            string saveFolder;
            using (var dlg = new System.Windows.Forms.FolderBrowserDialog())
            {
                dlg.Description = LanguageManager.Get("Toolbox.ChooseFolder");
                dlg.ShowNewFolderButton = true;
                if (dlg.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
                saveFolder = dlg.SelectedPath;
            }

            await ExportAsync(selected, saveFolder);
        }

        private async Task ExportAsync(List<AudioAssetItem> selected, string saveFolder)
        {
            _exporting = true;
            if (ExportButton != null) ExportButton.IsEnabled = false;
            if (ExportStatusText != null)
                ExportStatusText.Text = LanguageManager.Get("Toolbox.Exporting");

            var group = TaskCenter.Instance.CreateGroup(string.Format(
                LanguageManager.Get("Toolbox.ExportTaskName"), selected.Count));
            group.State = TaskState.Running;
            group.IsIndeterminate = false;
            group.SummaryText = TaskText.Summary(TaskState.Running);
            group.AppendLogs(new[] { "[MP3] -> " + saveFolder });

            var cts = new CancellationTokenSource();
            group.Cancellation = cts;

            var stages = new List<SubTaskItem>();
            foreach (var s in selected) stages.Add(group.AddStage(s.DisplayName, 1));
            TaskCenter.Instance.NotifyStateChanged();

            int success = 0, failedCount = 0;
            var errors = new List<string>();
            var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            try
            {
                await Task.Run(() =>
                {
                    for (int i = 0; i < selected.Count; i++)
                    {
                        cts.Token.ThrowIfCancellationRequested();
                        var item = selected[i];
                        var stage = stages[i];

                        try
                        {
                            if (!File.Exists(item.ObjectPath))
                                throw new FileNotFoundException("找不到资源文件", item.ObjectPath);

                            string fileName = item.DisplayName + ".mp3";
                            int suffix = 2;
                            while (usedNames.Contains(fileName))
                            {
                                fileName = item.DisplayName + " (" + suffix + ").mp3";
                                suffix++;
                            }
                            usedNames.Add(fileName);

                            string outputPath = System.IO.Path.Combine(saveFolder, fileName);
                            group.UpdateStage(stage, 0.05, null);
                            OGGToMP3.ConvertOggToMp3(item.ObjectPath, outputPath, 192);

                            group.CompleteStage(stage);
                            Interlocked.Increment(ref success);
                            group.AppendLogs(new[] { "[MP3] " + item.AssetKey + " -> " + fileName });
                        }
                        catch (OperationCanceledException) { throw; }
                        catch (Exception ex)
                        {
                            Interlocked.Increment(ref failedCount);
                            group.FailStage(stage, ex.Message);
                            lock (errors) errors.Add(item.DisplayName + ": " + ex.Message);
                            group.AppendLogs(new[] { "[MP3] 失败 " + item.AssetKey + ": " + ex.Message });
                        }
                    }
                });
            }
            catch (OperationCanceledException)
            {
                return; // TaskGroup.Cancel 已经把任务标成取消
            }
            catch (Exception ex)
            {
                Interlocked.Increment(ref failedCount);
                errors.Add(ex.Message);
            }
            finally
            {
                _exporting = false;
                if (ExportButton != null) ExportButton.IsEnabled = true;
                if (ExportStatusText != null) ExportStatusText.Text = "";
            }

            if (failedCount > 0)
            {
                group.State = TaskState.Failed;
                group.SummaryText = TaskText.Summary(TaskState.Failed);
            }
            else
            {
                group.OverallProgress = 1;
                group.State = TaskState.Success;
                group.SummaryText = TaskText.Summary(TaskState.Success);
            }
            TaskCenter.Instance.NotifyStateChanged();

            string msg = string.Format(LanguageManager.Get("Toolbox.Exported"), success, failedCount);
            if (errors.Count > 0)
            {
                msg += "\n\n" + string.Format(LanguageManager.Get("Toolbox.ExportErrors"),
                    string.Join("\n", errors.Take(5).ToArray()));
            }

            EmbeddedDialogHost.ShowMessage(LanguageManager.Get("Toolbox.ExportedTitle"), msg);
        }

        // ============================================================
        //  官启工具
        // ============================================================

        private void UpdateOfficialButtonsEnabled()
        {
            bool enabled = !_officialBusy && !_officialRunning;
            if (MigrateButton != null) MigrateButton.IsEnabled = enabled;
            if (ImportOfficialButton != null) ImportOfficialButton.IsEnabled = enabled;
            if (ExportOfficialButton != null) ExportOfficialButton.IsEnabled = enabled;
            if (FixOfficialButton != null) FixOfficialButton.IsEnabled = enabled;
        }

        /// <summary>每秒刷新：官启运行中则显示提示横幅并禁用本页全部操作按钮。</summary>
        private void RefreshOfficialLauncherState()
        {
            bool running = false;
            try { running = OfficialLauncherTools.IsOfficialLauncherRunning(); }
            catch { }

            if (_officialRunning != running)
            {
                _officialRunning = running;
                if (OfficialRunningBanner != null)
                    OfficialRunningBanner.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
            }

            if (OfficialStatusText != null)
            {
                if (running)
                    OfficialStatusText.Text = LanguageManager.Get("Toolbox.Official.CloseOfficialFirst");
                else if (_officialBusy)
                    OfficialStatusText.Text = LanguageManager.Get("Toolbox.Official.Busy");
                else
                    OfficialStatusText.Text = "";
            }

            UpdateOfficialButtonsEnabled();
        }

        /// <summary>按钮点击时的二次保护：即使状态刚变化也不允许在官启运行时开始操作。</summary>
        private bool EnsureOfficialLauncherClosed()
        {
            RefreshOfficialLauncherState();
            if (!_officialRunning) return true;

            EmbeddedDialogHost.ShowMessage(LanguageManager.Get("Toolbox.Official.Title"),
                LanguageManager.Get("Toolbox.Official.CloseOfficialFirst"));
            return false;
        }

        private async Task RunOfficialActionAsync(string taskName,
            Func<Action<string>, OfficialToolResult> work,
            Func<OfficialToolResult, string> formatSuccess)
        {
            if (_officialBusy || _officialRunning) return;
            _officialBusy = true;
            UpdateOfficialButtonsEnabled();
            if (OfficialStatusText != null) OfficialStatusText.Text = LanguageManager.Get("Toolbox.Official.Busy");

            var group = TaskCenter.Instance.CreateGroup(taskName);
            group.State = TaskState.Running;
            group.IsIndeterminate = true;
            group.SummaryText = TaskText.Summary(TaskState.Running);
            var stage = group.AddStage(taskName, 1);
            TaskCenter.Instance.NotifyStateChanged();

            try
            {
                var result = await Task.Run(() => work(msg => group.AppendLogs(new[] { msg })));

                group.CompleteStage(stage);
                group.IsIndeterminate = false;
                group.OverallProgress = 1;

                if (result.Errors.Count > 0)
                {
                    group.State = TaskState.Failed;
                    group.SummaryText = TaskText.Summary(TaskState.Failed);
                }
                else
                {
                    group.State = TaskState.Success;
                    group.SummaryText = TaskText.Summary(TaskState.Success);
                }
                TaskCenter.Instance.NotifyStateChanged();

                string message = formatSuccess(result);
                if (result.Errors.Count > 0)
                {
                    message += "\n\n" + string.Format(
                        LanguageManager.Get("Toolbox.Official.PartialErrors"),
                        string.Join("\n", result.Errors.Take(6).ToArray()));
                }

                EmbeddedDialogHost.ShowMessage(taskName, message);
            }
            catch (Exception ex)
            {
                group.FailStage(stage, ex.Message);
                group.IsIndeterminate = false;
                group.State = TaskState.Failed;
                group.SummaryText = TaskText.Summary(TaskState.Failed);
                TaskCenter.Instance.NotifyStateChanged();

                EmbeddedDialogHost.ShowMessage(LanguageManager.Get("Dialog.Error"),
                    LanguageManager.Get("Toolbox.Official.Error") + "\n" + ex.Message);
            }
            finally
            {
                _officialBusy = false;
                RefreshOfficialLauncherState();
            }
        }

        private static bool IsOfficialDirectoryMigrated(string officialDir)
        {
            try { return (File.GetAttributes(officialDir) & FileAttributes.ReparsePoint) != 0; }
            catch { return false; }
        }

        private async void MigrateDataSource_Click(object sender, RoutedEventArgs e)
        {
            if (_officialBusy) return;
            if (!EnsureOfficialLauncherClosed()) return;

            string officialDir = OfficialLauncherTools.GetOfficialDir();
            if (!Directory.Exists(officialDir))
            {
                EmbeddedDialogHost.ShowMessage(LanguageManager.Get("Toolbox.Official.Migrate.Title"),
                    LanguageManager.Get("Toolbox.Official.NotExists") + "\n" + officialDir);
                return;
            }
            if (IsOfficialDirectoryMigrated(officialDir))
            {
                EmbeddedDialogHost.ShowMessage(LanguageManager.Get("Toolbox.Official.Migrate.Title"),
                    LanguageManager.Get("Toolbox.Official.AlreadyMigrated"));
                return;
            }

            string chosen;
            using (var dlg = new System.Windows.Forms.FolderBrowserDialog())
            {
                dlg.Description = LanguageManager.Get("Toolbox.Official.Migrate.Choose");
                dlg.ShowNewFolderButton = true;
                if (dlg.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
                chosen = dlg.SelectedPath;
            }

            string target = string.Equals(
                Path.GetFileName(chosen.TrimEnd('\\', '/')), ".minecraft", StringComparison.OrdinalIgnoreCase)
                ? chosen
                : Path.Combine(chosen, ".minecraft");

            if (Directory.Exists(target) && Directory.GetFileSystemEntries(target).Length > 0)
            {
                EmbeddedDialogHost.ShowMessage(LanguageManager.Get("Toolbox.Official.Migrate.Title"),
                    LanguageManager.Get("Toolbox.Official.DestNotEmpty") + "\n" + target);
                return;
            }

            await RunOfficialActionAsync(
                LanguageManager.Get("Toolbox.Official.TaskMigrate"),
                log => OfficialLauncherTools.MigrateGameData(officialDir, target, log),
                r => string.Format(LanguageManager.Get("Toolbox.Official.MigrateDone"),
                    r.TargetPath, officialDir));
        }

        private async void ImportOfficial_Click(object sender, RoutedEventArgs e)
        {
            if (_officialBusy) return;
            if (!EnsureOfficialLauncherClosed()) return;
            string officialDir = OfficialLauncherTools.GetOfficialDir();

            await RunOfficialActionAsync(
                LanguageManager.Get("Toolbox.Official.TaskImport"),
                log => OfficialLauncherTools.ImportCurrentMinecraft(officialDir, log),
                r => string.Format(LanguageManager.Get("Toolbox.Official.ImportDone"),
                    r.FilesCopied, r.VersionsChecked, r.ProfilesAdded));
        }

        private async void ExportOfficial_Click(object sender, RoutedEventArgs e)
        {
            if (_officialBusy) return;
            if (!EnsureOfficialLauncherClosed()) return;

            string officialDir = OfficialLauncherTools.GetOfficialDir();
            if (!Directory.Exists(officialDir))
            {
                EmbeddedDialogHost.ShowMessage(LanguageManager.Get("Toolbox.Official.Export.Title"),
                    LanguageManager.Get("Toolbox.Official.NotExists") + "\n" + officialDir);
                return;
            }

            string chosen;
            using (var dlg = new System.Windows.Forms.FolderBrowserDialog())
            {
                dlg.Description = LanguageManager.Get("Toolbox.Official.Export.Choose");
                dlg.ShowNewFolderButton = true;
                if (dlg.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
                chosen = dlg.SelectedPath;
            }

            string target = string.Equals(
                Path.GetFileName(chosen.TrimEnd('\\', '/')), ".minecraft", StringComparison.OrdinalIgnoreCase)
                ? chosen
                : Path.Combine(chosen, ".minecraft");

            if (Directory.Exists(target) && Directory.GetFileSystemEntries(target).Length > 0)
            {
                EmbeddedDialogHost.ShowMessage(LanguageManager.Get("Toolbox.Official.Export.Title"),
                    LanguageManager.Get("Toolbox.Official.DestNotEmpty") + "\n" + target);
                return;
            }

            await RunOfficialActionAsync(
                LanguageManager.Get("Toolbox.Official.TaskExport"),
                log => OfficialLauncherTools.ExportOfficialMinecraft(officialDir, target, log),
                r => string.Format(LanguageManager.Get("Toolbox.Official.ExportDone"), r.FilesCopied));
        }

        private async void FixOfficial_Click(object sender, RoutedEventArgs e)
        {
            if (_officialBusy) return;
            if (!EnsureOfficialLauncherClosed()) return;
            string officialDir = OfficialLauncherTools.GetOfficialDir();

            await RunOfficialActionAsync(
                LanguageManager.Get("Toolbox.Official.TaskFix"),
                log => OfficialLauncherTools.FixVersionDisplay(officialDir, log),
                r => string.Format(LanguageManager.Get("Toolbox.Official.FixDone"),
                    r.VersionsChecked, r.ProfilesAdded));
        }

        public class AudioAssetItem
        {
            public string AssetKey { get; set; }
            public string DisplayName { get; set; }
            public string Category { get; set; }
            public string ObjectPath { get; set; }
            public bool Exists { get; set; }
            public string SizeText { get; set; }
            public string StatusText { get; set; }
            public Brush StatusBrush { get; set; }
        }
    }
}
