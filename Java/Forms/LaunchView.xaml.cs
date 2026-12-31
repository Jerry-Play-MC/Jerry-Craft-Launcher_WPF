using Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    public partial class LaunchView : UserControl
    {
        private VersionScanner _scanner;
        private readonly List<string> _launchRawLog = new List<string>();
        private bool _launchHadFailure;
        private DateTime _launchStartedUtc;
        private string _launchGameDir;
        private LaunchErrorAnalysis _lastLaunchAnalysis;
        private int _avatarLoadVersion;

        // ★ 新增：版本管理面板的数据源
        public ObservableCollection<VersionItem> VersionItems { get; } =
            new ObservableCollection<VersionItem>();

        public LaunchView()
        {
            InitializeComponent();
            Loaded += LaunchView_Loaded;
            Unloaded += LaunchView_Unloaded;
            RoleManager.CurrentRoleChanged += OnCurrentRoleChanged;
            LanguageManager.LanguageChanged += OnLanguageChanged;

            // ★ 新增：绑定版本管理列表
            if (VersionManageListBox != null)
                VersionManageListBox.ItemsSource = VersionItems;
            if (VersionManager != null)
            {
                VersionManager.DefaultRequested += OnManagerDefaultRequested;
                VersionManager.SettingsRequested += OnManagerSettingsRequested;
                VersionManager.LaunchRequested += OnManagerLaunchRequested;
                VersionManager.RefreshRequested += OnManagerRefreshRequested;
                VersionManager.ImportRequested += OnManagerImportRequested;
            }
        }

        private void LaunchView_Loaded(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            SyncCurrentVersionFromSettings();   // ★ 先补上持久化的值
            if (_scanner == null)
            {
                _scanner = new VersionScanner();
                _scanner.VersionsChanged += OnVersionsChanged;
                _scanner.Start();
            }
            UpdateVersionLabel();
            UpdateAvatar();
            RefreshRoleList();
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Forms/LaunchView.xaml.cs:44 LaunchView_Loaded");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Forms/LaunchView.xaml.cs:44 LaunchView_Loaded");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Forms/LaunchView.xaml.cs:44 LaunchView_Loaded");
        }
    }
}

        private void LaunchView_Unloaded(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            if (_scanner != null)
            {
                _scanner.Stop();
                _scanner = null;
            }
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Forms/LaunchView.xaml.cs:58 LaunchView_Unloaded");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Forms/LaunchView.xaml.cs:58 LaunchView_Unloaded");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Forms/LaunchView.xaml.cs:58 LaunchView_Unloaded");
        }
    }
}

        private void OnLanguageChanged()
        {
            Dispatcher.Invoke(() =>
            {
                UpdateVersionLabel();
                UpdateAvatar();
            });
        }

        // ★ 修改：版本扫描完成后同步刷新“版本管理”面板
        private void OnVersionsChanged(List<VersionInfo> versions)
        {
            VersionList.ItemsSource = versions;

            string current = App.Config.CurrentVersion;
            bool exists = !string.IsNullOrEmpty(current)
                          && versions.Any(v => v.Name == current);

            if (!exists)
            {
                SetCurrentVersion(versions.Count > 0 ? versions[0].Name : null);   // ★
            }

            UpdateVersionLabel();
            RebuildVersionManageItems(versions);   // ★ 新增
            if (VersionManager != null) VersionManager.UpdateVersions(versions);
        }

        private void UpdateVersionLabel()
        {
            string v = App.Config.CurrentVersion;
            CurrentVersionText.Text = string.IsNullOrEmpty(v)
                ? LanguageManager.Get("Launch.NoVersion")
                : v;
        }

        // ★ 修改：加入 VersionManage 分支
        private void SubNav_Checked(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            var rb = sender as RadioButton;
            if (rb == null) return;
            if (HomePanel == null || RolesPanel == null || VersionManagePanel == null) return;

            switch (rb.Tag as string)
            {
                case "Home":
                    HomePanel.Visibility = Visibility.Visible;
                    RolesPanel.Visibility = Visibility.Collapsed;
                    VersionManagePanel.Visibility = Visibility.Collapsed;
                    HideVersionSettings();
                    break;
                case "Roles":
                    HomePanel.Visibility = Visibility.Collapsed;
                    RolesPanel.Visibility = Visibility.Visible;
                    VersionManagePanel.Visibility = Visibility.Collapsed;
                    HideVersionSettings();
                    RefreshRoleList();
                    break;
                case "VersionManage":
                    HomePanel.Visibility = Visibility.Collapsed;
                    RolesPanel.Visibility = Visibility.Collapsed;
                    VersionManagePanel.Visibility = Visibility.Visible;
                    HideVersionSettings();
                    if (VersionManager != null) VersionManager.NotifyShown();
                    break;
            }

            FrameworkElement visible = null;
            if (HomePanel.Visibility == Visibility.Visible) visible = HomePanel;
            else if (RolesPanel.Visibility == Visibility.Visible) visible = RolesPanel;
            else if (VersionManagePanel.Visibility == Visibility.Visible) visible = VersionManagePanel;

            if (visible != null)
            {
                if (ReferenceEquals(visible, VersionManagePanel) && VersionManager != null)
                    UiTransition.PlaySlideIn(VersionManager, 14, 3, 230);
                else
                    UiTransition.Play(visible, 8, 170);
            }
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Forms/LaunchView.xaml.cs:103 SubNav_Checked");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Forms/LaunchView.xaml.cs:103 SubNav_Checked");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Forms/LaunchView.xaml.cs:103 SubNav_Checked");
        }
    }
}

        private void OnCurrentRoleChanged()
        {
            Dispatcher.Invoke(UpdateAvatar);
        }

        private async void UpdateAvatar()
        {
            int version = ++_avatarLoadVersion;
            var role = RoleManager.Current;
            AvatarImage.Visibility = Visibility.Collapsed;
            AvatarImage.Source = null;
            AvatarText.Visibility = Visibility.Visible;
            AvatarBorder.CornerRadius = new CornerRadius(36);
            if (role == null)
            {
                AvatarText.Text = "?";
                RoleNameText.Text = LanguageManager.Get("Launch.NotLoggedIn");
                RoleTypeText.Text = "";
                AvatarBorder.Background = new SolidColorBrush(Color.FromRgb(0x99, 0x99, 0x99));
                return;
            }

            AvatarText.Text = role.Initial;
            RoleNameText.Text = role.Username;
            RoleTypeText.Text = role.Type == "Offline"
                ? LanguageManager.Get("Launch.RoleOffline")
                : role.Type == "Microsoft"
                ? LanguageManager.Get("Launch.RoleMicrosoft")
                : role.Type;
            AvatarBorder.Background = new SolidColorBrush(GetAvatarColor(role.Username));
            if (!role.IsMicrosoft || string.IsNullOrEmpty(role.Uuid)) return;
            try
            {
                string path = await PlayerAvatarService.GetAvatarFileAsync(role.Uuid);
                if (version != _avatarLoadVersion || !ReferenceEquals(RoleManager.Current, role)) return;
                var image = PlayerAvatarService.LoadBitmap(path);
                if (image == null) return;
                AvatarImage.Source = image;
                AvatarImage.Visibility = Visibility.Visible;
                AvatarText.Visibility = Visibility.Collapsed;
                AvatarBorder.CornerRadius = new CornerRadius(0);
                AvatarBorder.Background = Brushes.Transparent;
            }
            catch (Exception ex) { App.AppLog.RecordCaught(ex, "LaunchView.UpdateAvatar"); }
        }

        private static Color GetAvatarColor(string username)
        {
            if (string.IsNullOrEmpty(username))
                return Color.FromRgb(0x4F, 0x46, 0xE5);

            int hash = 0;
            foreach (char c in username) hash = hash * 31 + c;

            var colors = new[]
            {
                Color.FromRgb(0x4F, 0x46, 0xE5),
                Color.FromRgb(0xE5, 0x46, 0x7A),
                Color.FromRgb(0x10, 0xB9, 0x81),
                Color.FromRgb(0xF5, 0x9E, 0x0B),
                Color.FromRgb(0x8B, 0x5C, 0xF6),
                Color.FromRgb(0x06, 0xB6, 0xD4),
            };
            return colors[Math.Abs(hash) % colors.Length];
        }

        private void RefreshRoleList()
        {
            RoleListBox.ItemsSource = null;
            RoleListBox.ItemsSource = RoleManager.Roles.ToList();

            var current = RoleManager.Current;
            if (current != null)
            {
                var item = RoleManager.Roles.FirstOrDefault(r => r.Uuid == current.Uuid);
                if (item != null) RoleListBox.SelectedItem = item;
            }
            _ = LoadRoleAvatarsAsync();
        }

        private async Task LoadRoleAvatarsAsync()
        {
            var snapshot = RoleManager.Roles.ToList();
            foreach (var role in snapshot)
            {
                if (role == null || !role.IsMicrosoft || string.IsNullOrEmpty(role.Uuid)) continue;
                try
                {
                    string path = await PlayerAvatarService.GetAvatarFileAsync(role.Uuid);
                    var image = PlayerAvatarService.LoadBitmap(path);
                    if (image != null) role.AvatarImage = image;
                }
                catch (Exception ex) { App.AppLog.RecordCaught(ex, "LaunchView.LoadRoleAvatars"); }
            }
            if (RoleListBox != null) RoleListBox.Items.Refresh();
        }

        private async void RefreshAllRoles_Click(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            var btn = sender as Button;
            if (btn != null) btn.IsEnabled = false;

            try
            {
                var snapshot = RoleManager.Roles.ToList();

                int ok = 0, fail = 0;
                var refreshErrors = new List<string>();
                await Task.Run(() =>
                {
                    foreach (var role in snapshot)
                    {
                        if (!role.IsMicrosoft) continue;
                        if (string.IsNullOrEmpty(role.RefreshToken)) continue;

                        try
                        {
                            if (App.RefreshRoleToken(role)) ok++;
                            else fail++;
                        }
                        catch (Exception ex)
                        {
                            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(ex, "Java/Forms/LaunchView.xaml.cs:223");

                            fail++;
                            lock (refreshErrors) refreshErrors.Add(ex.Message);
                        }
                    }
                });

                RoleManager.NotifyCurrentChanged();
                RefreshRoleList();

                if (ok > 0 && fail == 0)
                    LanguageManager.ShowInfo("Launch.RefreshSuccess");
                else if (ok > 0 && fail > 0)
                    LanguageManager.ShowWarning("Launch.RefreshFailed");
                else if (fail > 0)
                {
                    LanguageManager.ShowWarning("Launch.RefreshFailed");
                    if (refreshErrors.Count > 0)
                        EmbeddedDialogHost.ShowMessage(LanguageManager.Get("Dialog.Error"),
                            string.Join("\n", refreshErrors.Take(3).ToArray()));
                }
            }
            finally
            {
                if (btn != null) btn.IsEnabled = true;
            }
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Forms/LaunchView.xaml.cs:200 RefreshAllRoles_Click");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Forms/LaunchView.xaml.cs:200 RefreshAllRoles_Click");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Forms/LaunchView.xaml.cs:200 RefreshAllRoles_Click");
        }
    }
}

        private async void RefreshRoleToken_Click(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            var btn = sender as Button;
            if (btn == null) return;

            var role = btn.DataContext as Role;
            if (role == null) return;

            if (!role.IsMicrosoft)
            {
                LanguageManager.ShowWarning("Launch.RefreshFailed");
                return;
            }

            btn.IsEnabled = false;
            string originalContent = btn.Content as string;

            try
            {
                btn.Content = LanguageManager.Get("Launch.RefreshingToken");

                bool ok = await Task.Run(() => App.RefreshRoleToken(role));

                if (ok)
                {
                    RoleManager.NotifyCurrentChanged();
                    RefreshRoleList();
                    LanguageManager.ShowInfo("Launch.RefreshSuccess");
                }
                else
                {
                    LanguageManager.ShowWarning("Launch.RefreshFailed");
                }
            }
            catch (Exception ex)
            {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(ex, "Java/Forms/LaunchView.xaml.cs:286");

                EmbeddedDialogHost.ShowMessage(LanguageManager.Get("Dialog.Error"),
                    LanguageManager.Get("Launch.RefreshFailed") + "\n" + ex.Message);
                System.Diagnostics.Debug.WriteLine(ex);
            }
            finally
            {
                btn.Content = originalContent;
                btn.IsEnabled = true;
            }
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Forms/LaunchView.xaml.cs:254 RefreshRoleToken_Click");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Forms/LaunchView.xaml.cs:254 RefreshRoleToken_Click");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Forms/LaunchView.xaml.cs:254 RefreshRoleToken_Click");
        }
    }
}

        private void RoleListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            var role = RoleListBox.SelectedItem as Role;
            if (role == null) return;
            RoleManager.SetCurrent(role);
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Forms/LaunchView.xaml.cs:303 RoleListBox_SelectionChanged");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Forms/LaunchView.xaml.cs:303 RoleListBox_SelectionChanged");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Forms/LaunchView.xaml.cs:303 RoleListBox_SelectionChanged");
        }
    }
}

        private void CreateRole_Click(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            App.PromptCreateRole(Window.GetWindow(this), isFirstUse: false);
            RefreshRoleList();
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Forms/LaunchView.xaml.cs:310 CreateRole_Click");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Forms/LaunchView.xaml.cs:310 CreateRole_Click");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Forms/LaunchView.xaml.cs:310 CreateRole_Click");
        }
    }
}

        private void VersionPickerButton_Click(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            VersionPopup.IsOpen = !VersionPopup.IsOpen;
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Forms/LaunchView.xaml.cs:316 VersionPickerButton_Click");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Forms/LaunchView.xaml.cs:316 VersionPickerButton_Click");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Forms/LaunchView.xaml.cs:316 VersionPickerButton_Click");
        }
    }
}

        private void VersionItem_Click(object sender, MouseButtonEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            var item = (sender as ListBoxItem)?.DataContext as VersionInfo;
            if (item == null) return;

            SetCurrentVersion(item.Name);
            UpdateVersionLabel();
            VersionPopup.IsOpen = false;

            foreach (var v in VersionItems)
                v.IsDefault = string.Equals(v.Name, item.Name, StringComparison.OrdinalIgnoreCase);

            e.Handled = true;
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Forms/LaunchView.xaml.cs:321 VersionItem_Click");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Forms/LaunchView.xaml.cs:321 VersionItem_Click");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Forms/LaunchView.xaml.cs:321 VersionItem_Click");
        }
    }
}

        // ============================================================
        //   ★ 启动按钮
        // ============================================================
        private async void LaunchButton_Click(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            string version = App.Config.CurrentVersion;
            if (string.IsNullOrEmpty(version))
            {
                LanguageManager.ShowInfo("Launch.NoVersionSelected");
                return;
            }

            var role = RoleManager.Current;
            if (role == null)
            {
                if (LanguageManager.Confirm("Launch.NoRoleConfirm"))
                {
                    App.PromptCreateRole(Window.GetWindow(this), isFirstUse: false);
                    RefreshRoleList();
                }
                return;
            }

            LaunchButton.IsEnabled = false;
            VersionPickerButton.IsEnabled = false;

            LaunchLogPanel.Visibility = Visibility.Visible;
            LaunchLogBox.Clear();
            _launchRawLog.Clear();
            _launchHadFailure = false;
            _lastLaunchAnalysis = null;
            _launchStartedUtc = DateTime.UtcNow;
            _launchGameDir = App.Config.GameDir;
            if (AnalyzeErrorButton != null)
            {
                AnalyzeErrorButton.Visibility = Visibility.Visible;
                AnalyzeErrorButton.IsEnabled = true;
            }

            try
            {
                string gameDir = App.Config.GameDir;
                string javaBaseDir = App.Config.JavaBaseDir;
                App.AppLog.recordLog(App.AppLog.LogLevel.Info,
                    "[启动] 点击启动版本=" + version + "，gameDir=" + gameDir + "，javaBaseDir=" + javaBaseDir);

                string versionJsonPath = Path.Combine(gameDir,
                                                      "versions", version, version + ".json");
                int requiredJava = GameLauncher
                    .DetectRequiredJavaMajor(versionJsonPath);

                bool hasJava = GameLauncher
                    .HasExactJava(requiredJava, javaBaseDir);

                if (!hasJava)
                {
                    bool confirm = EmbeddedDialogHost.Confirm(
                        $"需要下载 Java {requiredJava}",
                        $"运行「{version}」需要 Java {requiredJava}。\n" +
                        $"启动器尚未找到该版本（约 50 MB）。\n\n" +
                        $"是否现在下载？");

                    if (!confirm)
                        return;

                    CurrentVersionText.Text = $"正在下载 Java {requiredJava}...";
                    LaunchLogBox.AppendText($"[Launcher] 正在下载 Java {requiredJava}...{Environment.NewLine}");
                    LaunchLogBox.ScrollToEnd();

                    bool ok = await JavaRuntimeHelper.DownloadJavaAsync(requiredJava);
                    if (!ok)
                    {
                        LanguageManager.ShowError("Launch.Error",
                            $"Java {requiredJava} 下载失败，请检查网络后重试。");
                        return;
                    }

                    EmbeddedDialogHost.ShowMessage("下载成功",
                        $"Java {requiredJava} 下载完成，正在启动游戏...");
                }

                if (string.Equals(role.Type, "Microsoft", StringComparison.OrdinalIgnoreCase)
                    && MinecraftTokenHelper.IsExpired(role.AccessToken, 60))
                {
                    CurrentVersionText.Text = LanguageManager.Get("Launch.RefreshingToken");
                    LaunchLogBox.AppendText($"[Launcher] 正在刷新正版账号令牌...{Environment.NewLine}");
                    LaunchLogBox.ScrollToEnd();

                    bool ok = await Task.Run(() => App.RefreshRoleToken(role));
                    if (!ok)
                    {
                        LanguageManager.ShowWarning("Launch.RefreshFailed");
                        return;
                    }
                }

                bool isolated = SettingsManager.GetIsolationGameData();
                App.Config.Isolated = isolated;

                string userType = role.Type == "Microsoft" ? "msa" : "legacy";
                string accessToken = role.AccessToken;
                if (string.IsNullOrEmpty(accessToken))
                    accessToken = "0";

                var progress = new Progress<LaunchProgress>(p =>
                {
                    Dispatcher.Invoke(() => UpdateLaunchStatus(p));
                });

                int exitCode = await Task.Run(() =>
                    GameLauncher.Run(
                        "client",
                        gameDir,
                        version,
                        isolated,
                        javaBaseDir,
                        role.Username,
                        role.Uuid,
                        accessToken,
                        userType,
                        p => ((IProgress<LaunchProgress>)progress).Report(p)));

                if (exitCode != 0 || _launchHadFailure || GameLauncher.LastLaunchFailed)
                {
                    ShowLaunchErrorAnalysis(exitCode);
                }
            }
            catch (Exception ex)
            {
                App.AppLog.RecordCaught(ex, "LaunchButton_Click failed: version=" + version +
                    ", gameDir=" + App.Config.GameDir + ", javaBaseDir=" + App.Config.JavaBaseDir);
                _launchHadFailure = true;
                _launchRawLog.Add(ex.GetType().Name + ": " + ex.Message);
                if (!ShowLaunchErrorAnalysis(GameLauncher.LastExitCode >= 0 ? GameLauncher.LastExitCode : 1))
                {
                    LanguageManager.ShowError("Launch.Error",
                        ex.GetType().Name + ": " + ex.Message);
                }
            }
            finally
            {
                LaunchButton.IsEnabled = true;
                VersionPickerButton.IsEnabled = true;
            }
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Forms/LaunchView.xaml.cs:339 LaunchButton_Click");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Forms/LaunchView.xaml.cs:339 LaunchButton_Click");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Forms/LaunchView.xaml.cs:339 LaunchButton_Click");
        }
    }
}

        private void UpdateLaunchStatus(LaunchProgress p)
        {
            if (p == null) return;

            if (p.Phase == LaunchPhase.LogOutput)
            {
                AppendRawLaunchLog(p.Message);
                if (LaunchLogPanel.Visibility == Visibility.Visible)
                {
                    LaunchLogBox.AppendText(p.Message + Environment.NewLine);

                    if (LaunchLogBox.LineCount > 3000)
                    {
                        int index = LaunchLogBox.GetCharacterIndexFromLineIndex(500);
                        if (index > 0)
                            LaunchLogBox.Text = LaunchLogBox.Text.Substring(index);
                    }

                    LaunchLogBox.ScrollToEnd();
                }
                return;
            }

            CurrentVersionText.Text = p.Message;

            if (p.Phase == LaunchPhase.Stopped || p.Phase == LaunchPhase.Failed)
            {
                AppendRawLaunchLog("[Launcher] " + p.Message);
                if (p.ExitCode.HasValue)
                    GameLauncher.LastExitCode = p.ExitCode.Value;
                if (p.Phase == LaunchPhase.Failed)
                    _launchHadFailure = true;

                if (LaunchLogPanel.Visibility == Visibility.Visible)
                {
                    LaunchLogBox.AppendText($"[Launcher] {p.Message}{Environment.NewLine}");
                    LaunchLogBox.ScrollToEnd();
                }

                var timer = new DispatcherTimer
                {
                    Interval = TimeSpan.FromSeconds(3)
                };
                timer.Tick += (s, e) =>
                {
                    timer.Stop();
                    UpdateVersionLabel();
                };
                timer.Start();
            }
        }

        private void AppendRawLaunchLog(string line)
        {
            if (line == null) return;
            _launchRawLog.Add(line);
            if (_launchRawLog.Count > 8000)
                _launchRawLog.RemoveRange(0, 2000);
        }

        private void AnalyzeErrorButton_Click(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            int exitCode = GameLauncher.LastExitCode >= 0 ? GameLauncher.LastExitCode : 0;
            ShowLaunchErrorAnalysis(exitCode);
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Forms/LaunchView.xaml.cs:542 AnalyzeErrorButton_Click");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Forms/LaunchView.xaml.cs:542 AnalyzeErrorButton_Click");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Forms/LaunchView.xaml.cs:542 AnalyzeErrorButton_Click");
        }
    }
}

        private bool ShowLaunchErrorAnalysis(int exitCode)
        {
            try
            {
                string raw = string.Join("\n", _launchRawLog.ToArray());
                var analysis = LaunchErrorAnalyzer.AnalyzeLaunch(raw, exitCode,
                    _launchGameDir ?? App.Config.GameDir, _launchStartedUtc);
                _lastLaunchAnalysis = analysis;

                if (LaunchLogPanel.Visibility == Visibility.Visible && LaunchLogBox != null && analysis.HasFindings)
                {
                    LaunchLogBox.AppendText("[报错分析] " + analysis.Findings[0].Title + Environment.NewLine);
                    LaunchLogBox.ScrollToEnd();
                }

                var body = new TextBox
                {
                    Text = analysis.ReportText ?? "",
                    IsReadOnly = true,
                    IsReadOnlyCaretVisible = true,
                    TextWrapping = TextWrapping.Wrap,
                    AcceptsReturn = true,
                    BorderThickness = new Thickness(0),
                    Background = Brushes.Transparent,
                    Foreground = new SolidColorBrush(Color.FromRgb(0x44, 0x44, 0x44)),
                    FontFamily = new FontFamily("Consolas"),
                    FontSize = 12,
                    MinWidth = 420,
                    MaxWidth = 520,
                    MaxHeight = 380,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                    Padding = new Thickness(0)
                };

                EmbeddedDialogHost.ShowContent(
                    LanguageManager.Get("Launch.ErrorAnalysis.Title"), body,
                    LanguageManager.Get("Dialog.Ok"), null, false);
                return true;
            }
            catch (Exception ex)
            {
                App.AppLog.recordLog(App.AppLog.LogLevel.Warn, "[报错分析] 分析失败: " + ex.Message);
                return false;
            }
        }

        private void CloseLogButton_Click(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            LaunchLogPanel.Visibility = Visibility.Collapsed;
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Forms/LaunchView.xaml.cs:595 CloseLogButton_Click");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Forms/LaunchView.xaml.cs:595 CloseLogButton_Click");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Forms/LaunchView.xaml.cs:595 CloseLogButton_Click");
        }
    }
}

        // ============================================================
        //   ★ 版本管理面板
        // ============================================================

        // ---- 新版版本中心（VersionManagerView）事件联动 ----
        private void OnManagerDefaultRequested(string name)
        {
            try
            {
                SetCurrentVersion(name);
                UpdateVersionLabel();
                foreach (var v in VersionItems)
                    v.IsDefault = string.Equals(v.Name, name, StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception ex)
            {
                App.AppLog.RecordCaught(ex, "LaunchView: 版本中心设为默认失败");
            }
        }

        private void OnManagerSettingsRequested(string name, string folderPath)
        {
            try
            {
                if (VersionSettingsPanel == null) return;
                string folder = !string.IsNullOrEmpty(folderPath)
                    ? folderPath
                    : Path.Combine(App.Config.GameDir, "versions", name);
                VersionSettingsPanel.ShowVersion(name, folder);
                VersionSettingsPanel.Visibility = Visibility.Visible;
                UiTransition.PlaySlideIn(VersionSettingsPanel, 26, 0, 220);
            }
            catch (Exception ex)
            {
                App.AppLog.RecordCaught(ex, "LaunchView: 打开版本设置失败");
                EmbeddedDialogHost.ShowMessage(LanguageManager.Get("Dialog.Error"), ex.Message);
            }
        }

        private void OnManagerRefreshRequested()
        {
            try
            {
                if (_scanner != null) _scanner.ForceRefresh();
            }
            catch (Exception ex) { App.AppLog.RecordCaught(ex, "LaunchView: 版本中心刷新失败"); }
        }

        private void OnManagerImportRequested()
        {
            try { ImportVersion_Click(null, null); }
            catch (Exception ex) { App.AppLog.RecordCaught(ex, "LaunchView: 版本中心导入失败"); }
        }

        private void OnManagerLaunchRequested(string name)
        {
            try
            {
                SetCurrentVersion(name);
                UpdateVersionLabel();
                if (HomeNavRadio != null) HomeNavRadio.IsChecked = true;
                LaunchButton_Click(this, new RoutedEventArgs());
            }
            catch (Exception ex)
            {
                App.AppLog.RecordCaught(ex, "LaunchView: 版本中心启动版本失败");
                EmbeddedDialogHost.ShowMessage(LanguageManager.Get("Dialog.Error"), ex.Message);
            }
        }

        /// <summary>
        /// 把扫描到的 VersionInfo 列表映射为版本管理面板使用的 VersionItem。
        /// </summary>
        private void RebuildVersionManageItems(List<VersionInfo> versions)
        {
            string current = App.Config.CurrentVersion;
            VersionItems.Clear();

            if (versions != null)
            {
                foreach (var v in versions)
                {
                    string loader = DetectLoader(v);
                    var icon = VersionIconResolver.Load(v.FolderPath);

                    ImageBrush iconBrush = null;
                    if (icon != null)
                    {
                        // 用 ImageBrush 当 Border 背景，这样圆角能正确裁掉图片四角
                        iconBrush = new ImageBrush(icon) { Stretch = Stretch.UniformToFill };
                        iconBrush.Freeze();
                    }

                    VersionItems.Add(new VersionItem
                    {
                        Name = v.Name,
                        FolderPath = v.FolderPath,
                        Loader = loader,
                        TypeInitial = GuessTypeInitial(loader),
                        Detail = BuildVersionDetail(v, loader),
                        IsDefault = string.Equals(v.Name, current, StringComparison.OrdinalIgnoreCase),

                        // 有图就用图（HMCL 的 icon.png / PCL 的 PCL\Logo.png 等），没有才退回首字母色块
                        IconBrush = iconBrush,
                        IconVisibility = iconBrush != null ? Visibility.Visible : Visibility.Collapsed,
                        BadgeVisibility = iconBrush != null ? Visibility.Collapsed : Visibility.Visible,
                    });
                }
            }

            UpdateVersionCount();
        }

        private static string DetectLoader(VersionInfo v)
        {
            // 1) 优先读 json：判断顺序必须「越具体的加载器越先判断」
            try
            {
                if (!string.IsNullOrEmpty(v.JsonPath) && File.Exists(v.JsonPath))
                {
                    string json = File.ReadAllText(v.JsonPath).ToLowerInvariant();

                    if (json.Contains("net.neoforged")) return "NeoForge";
                    if (json.Contains("org.quiltmc")) return "Quilt";        // 必须排在 fabricmc 之前，Quilt有时候也会包含Fabric的库
                    if (json.Contains("net.fabricmc")) return "Fabric";
                    if (json.Contains("net.minecraftforge")) return "Forge";
                    if (json.Contains("optifine")) return "OptiFine";
                }
            }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Forms/LaunchView.xaml.cs:659");
 }

            // 2) json 读不到或没有标记时，用版本名兜底
            string name = v.Name?.ToLowerInvariant() ?? "";
            if (name.Contains("neoforge")) return "NeoForge";
            if (name.Contains("quilt")) return "Quilt";    // 同理
            if (name.Contains("fabric")) return "Fabric";
            if (name.Contains("forge")) return "Forge";
            if (name.Contains("optifine")) return "OptiFine";

            return "Vanilla";
        }

        private void UpdateVersionCount()
        {
            if (VersionCountText != null)
                VersionCountText.Text = VersionItems.Count.ToString();
        }

        /// <summary>
        /// 从版本 ID 猜加载器类型（纯启发式，只用于展示标签）。
        /// </summary>
        private static string GuessLoader(string name)
        {
            if (string.IsNullOrEmpty(name)) return "Vanilla";
            string n = name.ToLowerInvariant();
            if (n.Contains("neoforge")) return "NeoForge";
            if (n.Contains("forge")) return "Forge";
            if (n.Contains("fabric")) return "Fabric";
            if (n.Contains("quilt")) return "Quilt";
            if (n.Contains("optifine")) return "OptiFine";
            return "Vanilla";
        }

        private static string GuessTypeInitial(string loader)
        {
            switch (loader)
            {
                case "NeoForge": return "NF";
                case "Forge": return "F";
                case "Fabric": return "Fb";
                case "Quilt": return "Q";
                case "OptiFine": return "OF";
                default: return "V";
            }
        }

        private static string BuildVersionDetail(VersionInfo v, string loader)
        {
            // 从名字里抓 1.x.y
            string mcVer = "";
            foreach (var part in v.Name.Split(new[] { '-', '_', '+', ' ' },
                                              StringSplitOptions.RemoveEmptyEntries))
            {
                if (part.StartsWith("1.") && part.Length >= 3 && char.IsDigit(part[2]))
                {
                    mcVer = part;
                    break;
                }
            }

            if (string.IsNullOrEmpty(mcVer)) return v.Name;
            return loader == "Vanilla"
                ? $"Minecraft {mcVer} • 原版"
                : $"Minecraft {mcVer} • {loader}";
        }

        // ★ 刷新版本列表
        private void RefreshVersions_Click(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            // 强制重扫：版本名没变也要重建，否则换过图标的版本看不到变化
            _scanner?.ForceRefresh();
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Forms/LaunchView.xaml.cs:733 RefreshVersions_Click");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Forms/LaunchView.xaml.cs:733 RefreshVersions_Click");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Forms/LaunchView.xaml.cs:733 RefreshVersions_Click");
        }
    }
}

        // ★ 导入版本：选版本目录下的 {version}.json，然后整目录复制
        private void ImportVersion_Click(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "选择要导入的版本 JSON 文件",
                Filter = "版本描述文件|*.json|所有文件|*.*",
                CheckFileExists = true
            };

            if (dlg.ShowDialog() != true) return;

            string jsonPath = dlg.FileName;
            string srcDir = Path.GetDirectoryName(jsonPath);
            if (string.IsNullOrEmpty(srcDir) || !Directory.Exists(srcDir)) return;

            string versionName = Path.GetFileName(srcDir);
            string expectedJson = Path.Combine(srcDir, versionName + ".json");
            if (!File.Exists(expectedJson))
            {
                EmbeddedDialogHost.ShowMessage("导入版本",
                    $"所选目录中未找到「{versionName}.json」，可能不是有效的版本目录。");
                return;
            }

            string dst = Path.Combine(App.minecraftPath, "versions", versionName);
            if (Directory.Exists(dst))
            {
                EmbeddedDialogHost.ShowMessage("导入版本",
                    $"版本「{versionName}」已存在，请先删除后再导入。");
                return;
            }

            try
            {
                CopyDirectory(srcDir, dst);
                EmbeddedDialogHost.ShowMessage("导入版本",
                    $"版本「{versionName}」导入成功。");
                _scanner?.Refresh();      // ★ 交给 scanner 扫描，OnVersionsChanged 会重建列表
            }
            catch (Exception ex)
            {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(ex, "Java/Forms/LaunchView.xaml.cs:773");

                EmbeddedDialogHost.ShowMessage("导入版本",
                    "导入版本失败：\n" + ex.Message);
            }
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Forms/LaunchView.xaml.cs:740 ImportVersion_Click");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Forms/LaunchView.xaml.cs:740 ImportVersion_Click");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Forms/LaunchView.xaml.cs:740 ImportVersion_Click");
        }
    }
}

        private static void CopyDirectory(string src, string dst)
        {
            Directory.CreateDirectory(dst);
            foreach (var file in Directory.GetFiles(src))
            {
                File.Copy(file, Path.Combine(dst, Path.GetFileName(file)), true);
            }
            foreach (var dir in Directory.GetDirectories(src))
            {
                CopyDirectory(dir, Path.Combine(dst, Path.GetFileName(dir)));
            }
        }

        // ★ 设为默认
        private void SetDefaultVersion_Click(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            if (!(sender is Button btn) || !(btn.DataContext is VersionItem item))
                return;

            SetCurrentVersion(item.Name);
            UpdateVersionLabel();

            foreach (var v in VersionItems)
                v.IsDefault = string.Equals(v.Name, item.Name, StringComparison.OrdinalIgnoreCase);
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Forms/LaunchView.xaml.cs:802 SetDefaultVersion_Click");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Forms/LaunchView.xaml.cs:802 SetDefaultVersion_Click");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Forms/LaunchView.xaml.cs:802 SetDefaultVersion_Click");
        }
    }
}

        // ★ 版本设置：打开内嵌的版本设置页
        private void VersionSettings_Click(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            if (!(sender is Button btn) || !(btn.DataContext is VersionItem item))
                return;

            if (VersionSettingsPanel == null) return;

            string folder = !string.IsNullOrEmpty(item.FolderPath)
                ? item.FolderPath
                : Path.Combine(App.Config.GameDir, "versions", item.Name);

            VersionSettingsPanel.ShowVersion(item.Name, folder);
            VersionSettingsPanel.Visibility = Visibility.Visible;
            UiTransition.PlaySlideIn(VersionSettingsPanel, 26, 0, 220);
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Forms/LaunchView.xaml.cs:815 VersionSettings_Click");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Forms/LaunchView.xaml.cs:815 VersionSettings_Click");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Forms/LaunchView.xaml.cs:815 VersionSettings_Click");
        }
    }
}

        private void VersionSettingsPanel_BackRequested(object sender, EventArgs e)
        {
            try
            {
                UiTransition.CollapseAnimated(VersionSettingsPanel, 26, 0, 180,
                    () => { try { _scanner?.Refresh(); } catch { } });
            }
            catch (Exception ex) { App.AppLog.RecordCaught(ex, "LaunchView.VersionSettingsPanel_BackRequested"); }
        }

        private void HideVersionSettings()
        {
            if (VersionSettingsPanel != null)
                VersionSettingsPanel.Visibility = Visibility.Collapsed;
        }

        // ★ 删除版本
        private void DeleteVersion_Click(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            if (!(sender is Button btn) || !(btn.DataContext is VersionItem item))
                return;

            string confirmText = item.IsDefault
                ? $"「{item.Name}」是当前默认版本。\n" +
                  "删除后启动器会自动切换到版本列表中的其他版本；\n" +
                  "若列表变空，请重新导入版本。\n\n" +
                  "该操作会删除 .minecraft/versions 下的同名文件夹，不可撤销。\n\n确定要删除吗？"
                : $"确定要删除版本「{item.Name}」吗？\n" +
                  "该操作会删除 .minecraft/versions 下的同名文件夹，不可撤销。";

            bool result = EmbeddedDialogHost.Confirm("删除版本", confirmText);

            if (!result) return;

            string dir = Path.Combine(App.minecraftPath, "versions", item.Name);
            try
            {
                if (Directory.Exists(dir))
                    Directory.Delete(dir, true);
            }
            catch (Exception ex)
            {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(ex, "Java/Forms/LaunchView.xaml.cs:858");

                EmbeddedDialogHost.ShowMessage("删除版本",
                    "删除版本失败：\n" + ex.Message);
                return;
            }

            _scanner?.Refresh();
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Forms/LaunchView.xaml.cs:843 DeleteVersion_Click");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Forms/LaunchView.xaml.cs:843 DeleteVersion_Click");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Forms/LaunchView.xaml.cs:843 DeleteVersion_Click");
        }
    }
}


        // ★ 预留：版本选中联动
        private void VersionManageListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            // 目前不需要联动，保留占位避免编译报错
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Forms/LaunchView.xaml.cs:880 VersionManageListBox_SelectionChanged");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Forms/LaunchView.xaml.cs:880 VersionManageListBox_SelectionChanged");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Forms/LaunchView.xaml.cs:880 VersionManageListBox_SelectionChanged");
        }
    }
}

        /// <summary>
        /// 从 SettingsManager 同步上次选中的版本到 App.Config 快照。
        /// 只在 LaunchView_Loaded 里调一次。
        /// </summary>
        private void SyncCurrentVersionFromSettings()
        {
            if (string.IsNullOrEmpty(App.Config.CurrentVersion))
            {
                App.Config.CurrentVersion = SettingsManager.GetCurrentVersion();
            }
        }

        /// <summary>
        /// 统一的“设置默认版本”入口：更新运行时快照 + 落盘。
        /// </summary>
        private void SetCurrentVersion(string version)
        {
            App.Config.CurrentVersion = version;
            SettingsManager.SetCurrentVersion(version);
        }
    }

    // ============================================================
    //   ★ 版本条目视图模型
    // ============================================================
    public class VersionItem : INotifyPropertyChanged
    {
        private string _name;
        private string _loader;
        private string _typeInitial;
        private string _detail;
        private bool _isDefault;
        private ImageBrush _iconBrush;
        private Visibility _iconVisibility = Visibility.Collapsed;
        private Visibility _badgeVisibility = Visibility.Visible;

        public string Name { get => _name; set => SetField(ref _name, value); }
        public string FolderPath { get; set; }
        public string Loader { get => _loader; set => SetField(ref _loader, value); }
        public string TypeInitial { get => _typeInitial; set => SetField(ref _typeInitial, value); }
        public string Detail { get => _detail; set => SetField(ref _detail, value); }
        public bool IsDefault { get => _isDefault; set => SetField(ref _isDefault, value); }

        /// <summary>版本图标笔刷（来自版本目录里的图片文件），没有时为 null。</summary>
        public ImageBrush IconBrush { get => _iconBrush; set => SetField(ref _iconBrush, value); }

        /// <summary>有图标时显示图片。</summary>
        public Visibility IconVisibility { get => _iconVisibility; set => SetField(ref _iconVisibility, value); }

        /// <summary>没有图标时显示类型首字母色块。</summary>
        public Visibility BadgeVisibility { get => _badgeVisibility; set => SetField(ref _badgeVisibility, value); }

        public event PropertyChangedEventHandler PropertyChanged;

        private void SetField<T>(ref T field, T value, [CallerMemberName] string name = null)
        {
            if (Equals(field, value)) return;
            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }
}
