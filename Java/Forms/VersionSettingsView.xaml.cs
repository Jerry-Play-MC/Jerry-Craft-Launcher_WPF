using Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    /// <summary>
    /// 版本设置内嵌页：按分类浏览该版本的游戏数据目录
    /// （光影 / 资源包 / 模组 / 存档 / 日志 / 崩溃报告 / 备份）。
    /// 目前只做"看得见"：列出所有条目、打开文件夹、双击用系统默认方式打开。
    /// </summary>
    public partial class VersionSettingsView : UserControl
    {
        /// <summary>点「返回」时通知宿主收起本页。</summary>
        public event EventHandler BackRequested;

        public class Category
        {
            // WPF 绑定只认属性，不认字段，所以这里必须是 get/set 属性
            public string Dir { get; set; }
            public string Display { get; set; }
            public bool IsServers { get; set; }
            public override string ToString() { return Display; }
        }

        public class Entry
        {
            public string Name { get; set; }
            public string FullPath { get; set; }
            public bool IsDirectory { get; set; }
            public string SizeText { get; set; }
            public string ModifiedText { get; set; }
        }

        private readonly List<Category> _categories = new List<Category>();
        private List<MultiplayerServer> _servers = new List<MultiplayerServer>();
        private bool _suppress;
        private bool _firstBuild = true;
        private string _versionName;
        private string _versionFolder;

        public VersionSettingsView()
        {
            InitializeComponent();

            BuildCategories();
            LanguageManager.LanguageChanged += OnLanguageChanged;
        }

        /// <summary>显示某个版本的数据目录。</summary>
        public void ShowVersion(string versionName, string versionFolder)
        {
            _versionName = versionName;
            _versionFolder = versionFolder;

            TitleText.Text = versionName;

            // 默认停在「模组」，多数人点设置就是来管 Mod 的
            if (CategoryList.SelectedIndex < 0)
                CategoryList.SelectedIndex = 2;

            Refresh();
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
            _categories.Add(new Category { Dir = "shaderpacks", Display = L("VersionSettings.Shaders") });
            _categories.Add(new Category { Dir = "resourcepacks", Display = L("VersionSettings.ResourcePacks") });
            _categories.Add(new Category { Dir = "mods", Display = L("VersionSettings.Mods") });
            _categories.Add(new Category { Dir = "saves", Display = L("VersionSettings.Saves") });
            _categories.Add(new Category { Dir = "logs", Display = L("VersionSettings.Logs") });
            _categories.Add(new Category { Dir = "crash-reports", Display = L("VersionSettings.CrashReports") });
            _categories.Add(new Category { Dir = "backups", Display = L("VersionSettings.Backups") });

            // 特殊分类：不是目录，读 servers.dat
            _categories.Add(new Category
            {
                Dir = "",
                Display = L("VersionSettings.Servers"),
                IsServers = true,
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
            catch { }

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

            EntryHeader.Visibility = serverMode ? Visibility.Collapsed : Visibility.Visible;
            EntryList.Visibility = serverMode ? Visibility.Collapsed : Visibility.Visible;
            ServerListBox.Visibility = serverMode ? Visibility.Visible : Visibility.Collapsed;
            AddServerButton.Visibility = serverMode ? Visibility.Visible : Visibility.Collapsed;
            EmptyText.Visibility = Visibility.Collapsed;
            ServerEmptyText.Visibility = Visibility.Collapsed;

            if (serverMode)
            {
                RefreshServers();
                return;
            }

            string targetDir = GetCurrentDir();
            PathText.Text = targetDir;

            var entries = new List<Entry>();

            try
            {
                if (Directory.Exists(targetDir))
                {
                    foreach (var d in Directory.GetDirectories(targetDir))
                    {
                        entries.Add(new Entry
                        {
                            Name = Path.GetFileName(d),
                            FullPath = d,
                            IsDirectory = true,
                            SizeText = "",
                            ModifiedText = Directory.GetLastWriteTime(d).ToString("yyyy-MM-dd HH:mm"),
                        });
                    }

                    foreach (var f in Directory.GetFiles(targetDir))
                    {
                        var info = new FileInfo(f);
                        entries.Add(new Entry
                        {
                            Name = info.Name,
                            FullPath = f,
                            IsDirectory = false,
                            SizeText = FormatSize(info.Length),
                            ModifiedText = info.LastWriteTime.ToString("yyyy-MM-dd HH:mm"),
                        });
                    }
                }
            }
            catch (Exception ex)
            {
                App.AppLog.recordLog(App.AppLog.LogLevel.Warn,
                    "[VersionSettings] 读取目录失败: " + ex.Message);
            }

            entries = entries
                .OrderByDescending(e => e.IsDirectory)
                .ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            EntryList.ItemsSource = null;
            EntryList.ItemsSource = entries;

            EmptyText.Visibility = entries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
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

        private void AddServer_Click(object sender, RoutedEventArgs e)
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

        private void ServerDelete_Click(object sender, RoutedEventArgs e)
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
                BuildCategories();
                Refresh();
            });
        }

        private void CategoryList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppress) return;
            Refresh();
        }

        private void Refresh_Click(object sender, RoutedEventArgs e)
        {
            Refresh();
        }

        private void Back_Click(object sender, RoutedEventArgs e)
        {
            BackRequested?.Invoke(this, EventArgs.Empty);
        }

        private void OpenFolder_Click(object sender, RoutedEventArgs e)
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

        /// <summary>双击条目：文件夹用资源管理器打开，文件用系统默认程序打开。</summary>
        private void EntryList_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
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
    }
}
