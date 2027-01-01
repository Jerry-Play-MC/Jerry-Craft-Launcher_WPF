using Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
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
        private bool _isBedrockMode;
        private bool _launchInProgress;
        private volatile bool _bedrockLaunchErrorLogged;
        private List<VersionInfo> _javaVersions = new List<VersionInfo>();
        private BedrockInstanceInfo _currentBedrockInstance;
        private BedrockAccount _bedrockAccount;
        private CancellationTokenSource _bedrockLoginCts;
        private BedrockDeviceCodeInfo _pendingBedrockCode;
        private bool _bedrockLoginBusy;
        private BedrockLinkedSession _linkedBedrockSession;
        private string _linkedBedrockRoleUuid;
        private Task<BedrockLinkedSession> _bedrockLinkTask;
        private string _bedrockLinkTaskRoleUuid;
        private string _bedrockLinkError;
        private bool _wasBedrockAccountUiLinked;

        // ★ 新增：版本管理面板的数据源
        public ObservableCollection<VersionItem> VersionItems { get; } =
            new ObservableCollection<VersionItem>();

        public ObservableCollection<BedrockInstanceInfo> BedrockInstances { get; } =
            new ObservableCollection<BedrockInstanceInfo>();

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
            if (BedrockVersionList != null)
                BedrockVersionList.ItemsSource = BedrockInstances;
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
            LoadBedrockAccount();
            InitializeBedrockMode();
            UpdateVersionLabel();
            UpdateAvatarForEdition();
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
                UpdateAvatarForEdition();
            });
        }

        // ★ 修改：版本扫描完成后同步刷新“版本管理”面板
        private void OnVersionsChanged(List<VersionInfo> versions)
        {
            _javaVersions = versions ?? new List<VersionInfo>();
            UpdateVersionPickerSource();

            string current = App.Config.CurrentVersion;
            bool exists = !string.IsNullOrEmpty(current)
                          && _javaVersions.Any(v => v.Name == current);

            if (!exists)
            {
                SetCurrentVersion(_javaVersions.Count > 0 ? _javaVersions[0].Name : null);   // ★
            }

            UpdateVersionLabel();
            RebuildVersionManageItems(_javaVersions);   // ★ 新增
            if (VersionManager != null) VersionManager.UpdateVersions(_javaVersions);
        }

        private void UpdateVersionLabel()
        {
            if (_isBedrockMode)
            {
                CurrentVersionText.Text = _currentBedrockInstance == null
                    ? "未选择基岩版实例"
                    : _currentBedrockInstance.Name;
                return;
            }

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
                    HideRoleSkinSettings();
                    break;
                case "Roles":
                    HomePanel.Visibility = Visibility.Collapsed;
                    RolesPanel.Visibility = Visibility.Visible;
                    VersionManagePanel.Visibility = Visibility.Collapsed;
                    HideVersionSettings();
                    HideRoleSkinSettings();
                    RefreshRoleList();
                    break;
                case "VersionManage":
                    HomePanel.Visibility = Visibility.Collapsed;
                    RolesPanel.Visibility = Visibility.Collapsed;
                    VersionManagePanel.Visibility = Visibility.Visible;
                    HideVersionSettings();
                    HideRoleSkinSettings();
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
            Dispatcher.Invoke(new Action(() =>
            {
                if (_isBedrockMode)
                {
                    Role current = GetCurrentMicrosoftRole();
                    if (_linkedBedrockSession != null &&
                        (current == null ||
                         !string.Equals(_linkedBedrockRoleUuid, current.Uuid, StringComparison.OrdinalIgnoreCase)))
                    {
                        _linkedBedrockSession = null;
                        _linkedBedrockRoleUuid = null;
                        _bedrockLinkError = null;
                    }
                    UpdateBedrockAccountUi();
                    KickBedrockLinkedResolution();
                }
                else
                {
                    UpdateAvatarForEdition();
                }
            }));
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

        private void UpdateAvatarForEdition()
        {
            if (!_isBedrockMode)
            {
                UpdateAvatar();
                return;
            }

            // 让仍在加载的 Java 头像请求失效。
            _avatarLoadVersion++;
            AvatarImage.Visibility = Visibility.Collapsed;
            AvatarImage.Source = null;
            AvatarText.Visibility = Visibility.Visible;
            AvatarBorder.CornerRadius = new CornerRadius(36);
            AvatarBorder.Background = new SolidColorBrush(Color.FromRgb(0x2E, 0x7D, 0x32));

            Role microsoftRole = GetCurrentMicrosoftRole();
            string gamertag = GetActiveBedrockDisplayName();
            if (string.IsNullOrEmpty(gamertag))
            {
                AvatarText.Text = "B";
                RoleNameText.Text = microsoftRole != null ? "Xbox 账号" : "基岩版未登录";
            }
            else
            {
                AvatarText.Text = char.ToUpperInvariant(gamertag[0]).ToString();
                RoleNameText.Text = gamertag;
            }
            RoleTypeText.Text = microsoftRole != null ? "Xbox 账号 · 自动关联" : "Xbox 账号";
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

        private void RoleSettings_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var button = sender as Button;
                var role = button != null ? button.DataContext as Role : null;
                if (role == null || RoleSkinSettingsPanel == null) return;

                RoleSkinSettingsPanel.ShowRole(role);
                RoleSkinSettingsPanel.Visibility = Visibility.Visible;
                UiTransition.PlaySlideIn(RoleSkinSettingsPanel, 26, 0, 220);
            }
            catch (Exception ex)
            {
                App.AppLog.RecordCaught(ex, "LaunchView.RoleSettings_Click");
                EmbeddedDialogHost.ShowMessage(LanguageManager.Get("Dialog.Error"), ex.Message);
            }
        }

        private void RoleSkinSettingsPanel_BackRequested(object sender, EventArgs e)
        {
            try
            {
                UiTransition.CollapseAnimated(RoleSkinSettingsPanel, 26, 0, 180);
            }
            catch (Exception ex)
            {
                App.AppLog.RecordCaught(ex, "LaunchView.RoleSkinSettingsPanel_BackRequested");
            }
        }

        private void HideRoleSkinSettings()
        {
            if (RoleSkinSettingsPanel != null)
                RoleSkinSettingsPanel.Visibility = Visibility.Collapsed;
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

            if (_isBedrockMode)
            {
                var bedrockItem = (sender as ListBoxItem)?.DataContext as BedrockInstanceInfo;
                if (bedrockItem == null) return;

                _currentBedrockInstance = bedrockItem;
                SettingsManager.SetCurrentBedrockInstancePath(bedrockItem.Path);
                UpdateVersionLabel();
                VersionPopup.IsOpen = false;
                e.Handled = true;
                return;
            }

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

            if (_isBedrockMode)
            {
                await LaunchBedrockAsync();
                return;
            }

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

            _launchInProgress = true;
            LaunchButton.IsEnabled = false;
            VersionPickerButton.IsEnabled = false;

            ShowLaunchLogPanel();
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
                else
                {
                    HideLaunchLogPanel();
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
                _launchInProgress = false;
                LaunchButton.IsEnabled = true;
                VersionPickerButton.IsEnabled = true;
                UpdateEditionSwitchVisibility();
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

        // ============================================================
        //   Java / 基岩版切换与基岩版实例
        // ============================================================

        private void InitializeBedrockMode()
        {
            _isBedrockMode = string.Equals(SettingsManager.GetCurrentEdition(), "Bedrock",
                StringComparison.OrdinalIgnoreCase);
            RefreshBedrockInstances(SettingsManager.GetCurrentBedrockInstancePath());
            ApplyEditionMode();
        }

        private void RefreshBedrockInstances(string preferredPath = null)
        {
            string wanted = preferredPath ?? (_currentBedrockInstance == null ? null : _currentBedrockInstance.Path);
            if (string.IsNullOrEmpty(wanted))
                wanted = SettingsManager.GetCurrentBedrockInstancePath();

            List<BedrockInstanceInfo> instances;
            try
            {
                instances = BedrockService.ScanInstances();
            }
            catch (Exception ex)
            {
                App.AppLog.RecordCaught(ex, "LaunchView: 扫描基岩版实例失败");
                instances = new List<BedrockInstanceInfo>();
            }

            BedrockInstances.Clear();
            foreach (BedrockInstanceInfo item in instances)
                BedrockInstances.Add(item);

            BedrockInstanceInfo match = null;
            if (!string.IsNullOrEmpty(wanted))
            {
                match = BedrockInstances.FirstOrDefault(i =>
                    string.Equals(i.Path, wanted, StringComparison.OrdinalIgnoreCase));
            }
            _currentBedrockInstance = match ?? (BedrockInstances.Count > 0 ? BedrockInstances[0] : null);

            if (_currentBedrockInstance != null &&
                !string.Equals(_currentBedrockInstance.Path, SettingsManager.GetCurrentBedrockInstancePath(),
                    StringComparison.OrdinalIgnoreCase))
            {
                SettingsManager.SetCurrentBedrockInstancePath(_currentBedrockInstance.Path);
            }

            if (BedrockInstanceCountText != null)
                BedrockInstanceCountText.Text = BedrockInstances.Count.ToString();
            if (BedrockEmptyText != null)
                BedrockEmptyText.Visibility = BedrockInstances.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            UpdateVersionLabel();
            UpdateVersionPickerSource();
        }

        private void UpdateVersionPickerSource()
        {
            if (VersionList == null) return;
            if (_isBedrockMode)
                VersionList.ItemsSource = BedrockInstances;
            else
                VersionList.ItemsSource = _javaVersions;
        }

        // ============================================================
        //  基岩版 Xbox 账号
        // ============================================================

        private void LoadBedrockAccount()
        {
            _bedrockAccount = BedrockAccountStore.Load(null);
            UpdateBedrockAccountUi();
        }

        private Role GetCurrentMicrosoftRole()
        {
            Role role = RoleManager.Current;
            return role != null && role.IsMicrosoft && !string.IsNullOrEmpty(role.RefreshToken)
                ? role
                : null;
        }

        private BedrockLinkedSession GetMatchingLinkedSession(Role role)
        {
            if (role == null || _linkedBedrockSession == null) return null;
            return string.Equals(_linkedBedrockRoleUuid, role.Uuid, StringComparison.OrdinalIgnoreCase)
                ? _linkedBedrockSession
                : null;
        }

        private string GetActiveBedrockDisplayName()
        {
            Role role = GetCurrentMicrosoftRole();
            if (role != null)
            {
                BedrockLinkedSession linked = GetMatchingLinkedSession(role);
                if (linked != null) return linked.Gamertag;
                if (role.Bedrock != null && !string.IsNullOrEmpty(role.Bedrock.Gamertag))
                    return role.Bedrock.Gamertag;
                return role.Username;
            }
            return _bedrockAccount == null ? null : _bedrockAccount.Gamertag;
        }

        private bool IsCurrentMicrosoftRole(Role role)
        {
            Role current = RoleManager.Current;
            return role != null && current != null && current.IsMicrosoft &&
                   string.Equals(current.Uuid, role.Uuid, StringComparison.OrdinalIgnoreCase);
        }

        private void KickBedrockLinkedResolution()
        {
            if (!_isBedrockMode) return;
            Role role = GetCurrentMicrosoftRole();
            if (role == null) return;
            BedrockLinkedSession existing = GetMatchingLinkedSession(role);
            if (existing != null && existing.ExpiresUtc > DateTime.UtcNow.AddMinutes(2)) return;
            _ = EnsureLinkedBedrockSessionAsync(false, CancellationToken.None);
        }

        private async Task<BedrockLinkedSession> EnsureLinkedBedrockSessionAsync(bool force,
            CancellationToken cancellationToken)
        {
            if (!_isBedrockMode) return null;
            Role role = GetCurrentMicrosoftRole();
            if (role == null) return null;

            BedrockLinkedSession existing = GetMatchingLinkedSession(role);
            if (!force && existing != null && existing.ExpiresUtc > DateTime.UtcNow.AddMinutes(2))
                return existing;
            if (_bedrockLinkTask != null &&
                string.Equals(_bedrockLinkTaskRoleUuid, role.Uuid, StringComparison.OrdinalIgnoreCase) &&
                !_bedrockLinkTask.IsCompleted)
            {
                try { return await _bedrockLinkTask; }
                catch (Exception) { return null; }
            }

            _bedrockLinkError = null;
            _bedrockLinkTaskRoleUuid = role.Uuid;
            Task<BedrockLinkedSession> task =
                BedrockAuthService.CreateLinkedSessionFromMicrosoftRoleAsync(role, cancellationToken);
            _bedrockLinkTask = task;
            if (_isBedrockMode) UpdateBedrockAccountUi();

            try
            {
                BedrockLinkedSession session = await task;
                if (IsCurrentMicrosoftRole(role))
                {
                    _linkedBedrockSession = session;
                    _linkedBedrockRoleUuid = role.Uuid;
                    _bedrockLinkError = null;
                    return session;
                }
                return null;
            }
            catch (Exception ex)
            {
                if (IsCurrentMicrosoftRole(role))
                {
                    _linkedBedrockSession = null;
                    _linkedBedrockRoleUuid = null;
                    _bedrockLinkError = ex.Message;
                }
                App.AppLog.RecordCaught(ex, "LaunchView: 当前 Microsoft 账号自动关联 Xbox 失败");
                return null;
            }
            finally
            {
                if (object.ReferenceEquals(_bedrockLinkTask, task)) _bedrockLinkTask = null;
                if (_isBedrockMode) UpdateBedrockAccountUi();
            }
        }

        private void UpdateBedrockAccountUi()
        {
            Role linkedRole = GetCurrentMicrosoftRole();
            bool linkedMode = linkedRole != null;
            BedrockLinkedSession linked = GetMatchingLinkedSession(linkedRole);

            if (linkedMode)
            {
                BedrockAccount cached = linkedRole.Bedrock;
                string displayName = linked != null ? linked.Gamertag :
                    (cached != null && !string.IsNullOrEmpty(cached.Gamertag) ? cached.Gamertag : linkedRole.Username);
                string xuid = linked != null ? linked.Xuid :
                    (cached != null && !string.IsNullOrEmpty(cached.Xuid) ? cached.Xuid : linkedRole.Xuid);
                string entitlementStatus = linked != null ? linked.BedrockEntitlement :
                    (cached == null ? null : cached.BedrockEntitlement);

                if (BedrockAccountNameText != null)
                    BedrockAccountNameText.Text = string.IsNullOrEmpty(displayName) ? "Xbox 账号" : displayName;
                if (BedrockAccountXuidText != null)
                {
                    if (string.IsNullOrEmpty(xuid))
                    {
                        BedrockAccountXuidText.Text = "";
                    }
                    else
                    {
                        string entitlement;
                        if (string.Equals(entitlementStatus, "Owned", StringComparison.OrdinalIgnoreCase))
                            entitlement = "已拥有 Bedrock";
                        else if (string.Equals(entitlementStatus, "NotOwned", StringComparison.OrdinalIgnoreCase))
                            entitlement = "未检测到 Bedrock 授权，不会注入登录会话";
                        else
                            entitlement = "Bedrock 授权状态未确认";
                        BedrockAccountXuidText.Text = "XUID " + xuid + " · " + entitlement;
                    }
                }
                if (BedrockLoginStatusText != null)
                {
                    if (linked != null)
                        BedrockLoginStatusText.Text = "已从当前 Java 版 Microsoft 账号自动关联 Xbox 账号，无需再次登录。";
                    else if (!string.IsNullOrEmpty(_bedrockLinkError))
                        BedrockLoginStatusText.Text = "自动关联失败：" + _bedrockLinkError;
                    else
                        BedrockLoginStatusText.Text = "";
                }

                if (BedrockLoginButton != null)
                {
                    BedrockLoginButton.Visibility = Visibility.Collapsed;
                    BedrockLoginButton.IsEnabled = false;
                }
                if (BedrockCancelLoginButton != null)
                    BedrockCancelLoginButton.Visibility = Visibility.Collapsed;
                if (BedrockLogoutButton != null)
                    BedrockLogoutButton.Visibility = Visibility.Collapsed;
                if (BedrockDeviceCodePanel != null)
                    BedrockDeviceCodePanel.Visibility = Visibility.Collapsed;

                _wasBedrockAccountUiLinked = true;
                UpdateAvatarForEdition();
                return;
            }

            if (_wasBedrockAccountUiLinked && !_bedrockLoginBusy && BedrockLoginStatusText != null)
                BedrockLoginStatusText.Text = "";
            _wasBedrockAccountUiLinked = false;

            if (BedrockAccountNameText != null)
            {
                BedrockAccountNameText.Text = _bedrockAccount == null
                    ? "未登录"
                    : _bedrockAccount.Gamertag;
            }
            if (BedrockAccountXuidText != null)
            {
                if (_bedrockAccount == null)
                {
                    BedrockAccountXuidText.Text = "请先登录你的 Microsoft / Xbox 账号";
                }
                else
                {
                    string entitlement;
                    if (string.Equals(_bedrockAccount.BedrockEntitlement, "Owned",
                            StringComparison.OrdinalIgnoreCase))
                        entitlement = "已拥有 Bedrock";
                    else if (string.Equals(_bedrockAccount.BedrockEntitlement, "NotOwned",
                                 StringComparison.OrdinalIgnoreCase))
                        entitlement = "未检测到 Bedrock 授权，不会注入登录会话";
                    else
                        entitlement = "Bedrock 授权状态未确认";
                    BedrockAccountXuidText.Text =
                        "XUID " + (_bedrockAccount.Xuid ?? "未知") + " · " + entitlement;
                }
            }
            if (BedrockLoginButton != null)
            {
                BedrockLoginButton.Visibility = Visibility.Visible;
                BedrockLoginButton.IsEnabled = !_bedrockLoginBusy;
                BedrockLoginButton.Content = _bedrockLoginBusy
                    ? "正在登录..."
                    : (_bedrockAccount == null ? "登录 Microsoft 账号" : "重新登录");
            }
            if (BedrockCancelLoginButton != null)
                BedrockCancelLoginButton.Visibility = _bedrockLoginBusy
                    ? Visibility.Visible
                    : Visibility.Collapsed;
            if (BedrockLogoutButton != null)
            {
                BedrockLogoutButton.Visibility = (!_bedrockLoginBusy && _bedrockAccount != null)
                    ? Visibility.Visible
                    : Visibility.Collapsed;
                BedrockLogoutButton.IsEnabled = !_bedrockLoginBusy;
            }

            UpdateAvatarForEdition();
        }

        private async void BedrockLoginButton_Click(object sender, RoutedEventArgs e)
        {
            if (_bedrockLoginBusy) return;
            _bedrockLoginBusy = true;
            _pendingBedrockCode = null;
            _bedrockLoginCts = new CancellationTokenSource();
            BedrockDeviceCodePanel.Visibility = Visibility.Collapsed;
            BedrockLoginStatusText.Text = "正在向 Microsoft 申请设备登录代码...";
            UpdateBedrockAccountUi();

            try
            {
                BedrockDeviceCodeInfo code = await BedrockAuthService.RequestDeviceCodeAsync(
                    _bedrockLoginCts.Token).ConfigureAwait(false);
                _pendingBedrockCode = code;
                Dispatcher.Invoke(new Action(() =>
                {
                    BedrockVerificationUriText.Text = code.VerificationUri;
                    BedrockUserCodeText.Text = code.UserCode;
                    BedrockDeviceCodePanel.Visibility = Visibility.Visible;
                    BedrockLoginStatusText.Text =
                        "请在浏览器打开上面的页面并输入设备代码。授权完成后，这里会自动继续登录。";
                }));

                BedrockAccount account = await BedrockAuthService.PollForAccountAsync(code,
                    _bedrockLoginCts.Token).ConfigureAwait(false);
                BedrockAccountStore.Save(account, null);
                Dispatcher.Invoke(new Action(() =>
                {
                    _bedrockAccount = account;
                    if (string.Equals(account.BedrockEntitlement, "NotOwned",
                            StringComparison.OrdinalIgnoreCase))
                    {
                        BedrockLoginStatusText.Text = "登录成功：" + account.Gamertag +
                                                      "。微软账号已自动关联到 Xbox，但这个账号没有检测到 Bedrock 游戏授权，" +
                                                      "启动时不会注入登录会话。";
                    }
                    else if (string.Equals(account.BedrockEntitlement, "Unknown",
                                 StringComparison.OrdinalIgnoreCase))
                    {
                        BedrockLoginStatusText.Text = "登录成功：" + account.Gamertag +
                                                      "。已自动获取 Xbox 关联账号；Bedrock 授权状态暂时无法确认，" +
                                                      "启动时仍会尝试使用这个账号。";
                    }
                    else
                    {
                        BedrockLoginStatusText.Text = "登录成功：" + account.Gamertag +
                                                      "。已自动获取 Xbox 关联账号并确认拥有 Bedrock，" +
                                                      "下次启动时会注入这个 Xbox 会话。";
                    }
                }));
            }
            catch (OperationCanceledException)
            {
                Dispatcher.Invoke(new Action(() =>
                {
                    BedrockLoginStatusText.Text = "已取消登录。";
                }));
            }
            catch (Exception ex)
            {
                App.AppLog.RecordCaught(ex, "LaunchView: 基岩版 Xbox 登录失败");
                Dispatcher.Invoke(new Action(() =>
                {
                    BedrockLoginStatusText.Text = "登录失败：" + ex.Message;
                }));
            }
            finally
            {
                _bedrockLoginBusy = false;
                _pendingBedrockCode = null;
                if (_bedrockLoginCts != null)
                {
                    _bedrockLoginCts.Dispose();
                    _bedrockLoginCts = null;
                }
                Dispatcher.Invoke(new Action(() =>
                {
                    BedrockDeviceCodePanel.Visibility = Visibility.Collapsed;
                    UpdateBedrockAccountUi();
                }));
            }
        }

        private void BedrockCancelLogin_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (_bedrockLoginCts != null)
                {
                    _bedrockLoginCts.Cancel();
                    BedrockLoginStatusText.Text = "正在取消登录...";
                }
            }
            catch (Exception ex)
            {
                App.AppLog.RecordCaught(ex, "LaunchView: 取消基岩版登录失败");
            }
        }

        private void BedrockLogoutButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (_bedrockLoginBusy) return;
                if (!EmbeddedDialogHost.Confirm("注销基岩版账号",
                        "将删除本机保存的 Microsoft 登录令牌。\n\n已安装的基岩版实例不受影响，但下次启动不会再自动注入这个 Xbox 账号。是否注销？"))
                    return;
                BedrockAccountStore.Clear();
                _bedrockAccount = null;
                _pendingBedrockCode = null;
                BedrockDeviceCodePanel.Visibility = Visibility.Collapsed;
                BedrockLoginStatusText.Text = "已注销。";
                UpdateBedrockAccountUi();
            }
            catch (Exception ex)
            {
                App.AppLog.RecordCaught(ex, "LaunchView: 注销基岩版账号失败");
                EmbeddedDialogHost.ShowMessage("注销失败", ex.Message);
            }
        }

        private void BedrockCopyUserCode_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (_pendingBedrockCode == null) return;
                Clipboard.SetText(_pendingBedrockCode.UserCode);
                BedrockLoginStatusText.Text = "设备代码已复制。";
            }
            catch (Exception ex)
            {
                App.AppLog.RecordCaught(ex, "LaunchView: 复制基岩版设备代码失败");
            }
        }

        private void BedrockOpenVerification_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (_pendingBedrockCode == null ||
                    string.IsNullOrEmpty(_pendingBedrockCode.VerificationUri)) return;
                Process.Start(new ProcessStartInfo
                {
                    FileName = _pendingBedrockCode.VerificationUri,
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                App.AppLog.RecordCaught(ex, "LaunchView: 打开基岩版登录页面失败");
                EmbeddedDialogHost.ShowMessage("打开页面失败", ex.Message);
            }
        }

        private void ApplyEditionMode()
        {
            if (VersionPopup != null) VersionPopup.IsOpen = false;
            if (VersionManager != null)
                VersionManager.Visibility = _isBedrockMode ? Visibility.Collapsed : Visibility.Visible;
            if (BedrockVersionPanel != null)
                BedrockVersionPanel.Visibility = _isBedrockMode ? Visibility.Visible : Visibility.Collapsed;
            if (BedrockAccountPanel != null)
                BedrockAccountPanel.Visibility = _isBedrockMode ? Visibility.Visible : Visibility.Collapsed;
            if (_isBedrockMode && VersionSettingsPanel != null)
                VersionSettingsPanel.Visibility = Visibility.Collapsed;
            HideRoleSkinSettings();

            UpdateVersionPickerSource();
            UpdateVersionLabel();
            UpdateBedrockAccountUi();
            KickBedrockLinkedResolution();
            UpdateEditionSwitchVisibility();
        }

        private void UpdateEditionSwitchVisibility()
        {
            if (EditionSwitchButton == null) return;
            EditionSwitchButton.Visibility = (!_launchInProgress &&
                                               LaunchLogPanel.Visibility != Visibility.Visible)
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        private void ShowLaunchLogPanel()
        {
            LaunchLogPanel.Visibility = Visibility.Visible;
            UpdateEditionSwitchVisibility();
        }

        private void HideLaunchLogPanel()
        {
            LaunchLogPanel.Visibility = Visibility.Collapsed;
            UpdateEditionSwitchVisibility();
        }

        private void EditionSwitchButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (_launchInProgress) return;
                _isBedrockMode = !_isBedrockMode;
                SettingsManager.SetCurrentEdition(_isBedrockMode ? "Bedrock" : "Java");
                if (_isBedrockMode)
                    RefreshBedrockInstances(SettingsManager.GetCurrentBedrockInstancePath());
                ApplyEditionMode();
            }
            catch (Exception ex)
            {
                App.AppLog.RecordCaught(ex, "LaunchView: 切换 Java/基岩版失败");
                EmbeddedDialogHost.ShowMessage("切换失败", ex.Message);
            }
        }

        private async Task LaunchBedrockAsync()
        {
            if (_currentBedrockInstance == null || !Directory.Exists(_currentBedrockInstance.Path))
            {
                EmbeddedDialogHost.ShowMessage("尚未安装基岩版",
                    "还没有可启动的基岩版实例。\n请先到「下载 → 基岩版」安装一个版本。");
                return;
            }

            BedrockInstanceInfo instance = _currentBedrockInstance;
            _launchInProgress = true;
            _bedrockLaunchErrorLogged = false;
            LaunchButton.IsEnabled = false;
            VersionPickerButton.IsEnabled = false;
            ShowLaunchLogPanel();
            LaunchLogBox.Clear();
            _launchRawLog.Clear();
            _launchHadFailure = false;
            _lastLaunchAnalysis = null;
            _launchStartedUtc = DateTime.UtcNow;
            _launchGameDir = instance.Path;
            if (AnalyzeErrorButton != null)
                AnalyzeErrorButton.Visibility = Visibility.Collapsed;

            bool succeeded = false;
            Process process = null;
            byte[] sessionPayload = null;
            try
            {
                AppendBedrockLaunchLog("[Launcher] 启动基岩版实例：" + instance.Path);
                var log = new BedrockLog(AppendBedrockLaunchLog);
                Role microsoftRole = GetCurrentMicrosoftRole();
                BedrockLinkedSession linkedSession = null;
                bool canUseManualAccount = true;
                if (microsoftRole != null)
                {
                    AppendBedrockLaunchLog("[Launcher] 使用当前 Microsoft 账号自动关联 Xbox 登录会话。");
                    linkedSession = await EnsureLinkedBedrockSessionAsync(false, CancellationToken.None);
                    if (linkedSession != null)
                    {
                        canUseManualAccount = false;
                        if (string.Equals(linkedSession.BedrockEntitlement, "NotOwned",
                                StringComparison.OrdinalIgnoreCase))
                        {
                            AppendBedrockLaunchLog("[Launcher] Xbox 账号 " + linkedSession.Gamertag +
                                                   " 未检测到 Bedrock 游戏授权，已跳过 Xbox 会话注入。");
                        }
                        else if (linkedSession.SessionPayload != null)
                        {
                            // 会话会被缓存到过期；本次启动使用副本，退出后只清理副本。
                            sessionPayload = (byte[])linkedSession.SessionPayload.Clone();
                            AppendBedrockLaunchLog("[Launcher] 已自动关联 Xbox 账号：" +
                                                   linkedSession.Gamertag + " (XUID " + linkedSession.Xuid +
                                                   ")，Xbox 登录会话已就绪。");
                        }
                        else
                        {
                            AppendBedrockLaunchLog("[Launcher] 当前 Microsoft 账号没有可用的 Xbox 登录会话。");
                        }
                    }
                    else
                    {
                        AppendBedrockLaunchLog("[Launcher] 当前 Microsoft 账号自动关联失败：" +
                                               (_bedrockLinkError ?? "未知错误") + "，改查独立基岩版账号。");
                    }
                }

                if (canUseManualAccount && _bedrockAccount != null &&
                    string.Equals(_bedrockAccount.BedrockEntitlement, "NotOwned",
                        StringComparison.OrdinalIgnoreCase))
                {
                    AppendBedrockLaunchLog("[Launcher] Microsoft 账号 " + _bedrockAccount.Gamertag +
                                           " 未检测到 Bedrock 游戏授权，已跳过 Xbox 会话注入。");
                }
                else if (canUseManualAccount && _bedrockAccount != null)
                {
                    AppendBedrockLaunchLog("[Launcher] 正在准备 Xbox 登录会话：" +
                                           (_bedrockAccount.Gamertag ?? "未知玩家"));
                    sessionPayload = await BedrockAuthService.CreateSessionPayloadAsync(_bedrockAccount,
                        CancellationToken.None);
                    AppendBedrockLaunchLog("[Launcher] Xbox 登录会话已就绪，将注入游戏进程。");
                }
                else if (sessionPayload == null)
                {
                    AppendBedrockLaunchLog("[Launcher] 本次没有可注入的 Xbox 账号会话，按游戏默认账号启动。");
                }

                process = await Task.Run(() => BedrockService.Launch(instance, sessionPayload, log));

                await Task.Run(() => process.WaitForExit());
                int exitCode = 0;
                bool hasExitCode = true;
                try
                {
                    exitCode = process.ExitCode;
                }
                catch (InvalidOperationException)
                {
                    hasExitCode = false;
                }

                // 让运行日志回调先回到 UI 线程，再判断本次启动有没有记录错误。
                await Dispatcher.InvokeAsync(new Action(() => { }), DispatcherPriority.Background);

                bool processOk = !hasExitCode || exitCode == 0;
                succeeded = processOk && !_bedrockLaunchErrorLogged && !_launchHadFailure;
                if (!succeeded)
                {
                    string exitText = hasExitCode ? "退出码 " + exitCode : "退出码未知";
                    AppendBedrockLaunchLog("[Launcher] 基岩版已退出（" + exitText + "），运行日志已保留。");
                    EmbeddedDialogHost.ShowMessage("基岩版已退出",
                        "游戏进程已结束（" + exitText + "）。\n\n" +
                        (_bedrockLaunchErrorLogged || _launchHadFailure
                            ? "运行期间记录了错误，完整内容见运行日志。"
                            : "进程返回了非零退出码，完整内容见运行日志。"));
                }
            }
            catch (Exception ex)
            {
                _launchHadFailure = true;
                App.AppLog.RecordCaught(ex, "LaunchView: 启动基岩版失败，实例=" + instance.Path);
                AppendBedrockLaunchLog("[Launcher] 启动失败：" + ex.GetType().Name + ": " + ex.Message);
                EmbeddedDialogHost.ShowMessage("基岩版启动失败", ex.GetType().Name + ": " + ex.Message);
            }
            finally
            {
                if (sessionPayload != null) Array.Clear(sessionPayload, 0, sessionPayload.Length);
                if (process != null) process.Dispose();
                _launchInProgress = false;
                LaunchButton.IsEnabled = true;
                VersionPickerButton.IsEnabled = true;
                UpdateVersionLabel();
                if (succeeded)
                {
                    HideLaunchLogPanel();
                }
                else
                {
                    UpdateEditionSwitchVisibility();
                }
            }
        }

        private void AppendBedrockLaunchLog(string line)
        {
            if (string.IsNullOrEmpty(line)) return;
            if (line.StartsWith("[Bedrock] 错误:", StringComparison.Ordinal))
                _bedrockLaunchErrorLogged = true;

            Action append = () =>
            {
                AppendRawLaunchLog(line);
                if (LaunchLogPanel.Visibility == Visibility.Visible)
                {
                    LaunchLogBox.AppendText(line + Environment.NewLine);
                    LaunchLogBox.ScrollToEnd();
                }
            };

            if (Dispatcher.CheckAccess())
            {
                append();
            }
            else
            {
                try
                {
                    Dispatcher.BeginInvoke(append);
                }
                catch (TaskCanceledException)
                {
                    // 窗口关闭时忽略迟到的运行日志。
                }
            }
        }

        private void RefreshBedrockVersions_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                RefreshBedrockInstances();
            }
            catch (Exception ex)
            {
                App.AppLog.RecordCaught(ex, "LaunchView: 刷新基岩版实例失败");
                EmbeddedDialogHost.ShowMessage("刷新失败", ex.Message);
            }
        }

        private void SetBedrockDefault_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var info = (sender as FrameworkElement)?.DataContext as BedrockInstanceInfo;
                if (info == null) return;
                _currentBedrockInstance = info;
                SettingsManager.SetCurrentBedrockInstancePath(info.Path);
                UpdateVersionLabel();
            }
            catch (Exception ex)
            {
                App.AppLog.RecordCaught(ex, "LaunchView: 设置基岩版默认实例失败");
            }
        }

        private void OpenBedrockFolder_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var info = (sender as FrameworkElement)?.DataContext as BedrockInstanceInfo;
                if (info == null || !Directory.Exists(info.Path)) return;
                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = "\"" + info.Path + "\"",
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                App.AppLog.RecordCaught(ex, "LaunchView: 打开基岩版实例目录失败");
                EmbeddedDialogHost.ShowMessage("打开目录失败", ex.Message);
            }
        }

        private async void DeleteBedrockInstance_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var info = (sender as FrameworkElement)?.DataContext as BedrockInstanceInfo;
                if (info == null) return;

                string root = Path.GetFullPath(BedrockService.VersionsRoot)
                    .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                    + Path.DirectorySeparatorChar;
                string full = Path.GetFullPath(info.Path)
                    .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                    + Path.DirectorySeparatorChar;
                if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase) || full == root)
                {
                    EmbeddedDialogHost.ShowMessage("无法删除", "该目录不在基岩版实例根目录下，已拒绝删除。");
                    return;
                }

                if (!EmbeddedDialogHost.Confirm("删除基岩版实例",
                        "确定删除「" + info.Name + "」吗？\n\n" + info.Path +
                        "\n\n实例目录里的存档和隔离数据会一并删除，且无法恢复。"))
                    return;

                bool removedCurrent = _currentBedrockInstance != null &&
                                      string.Equals(_currentBedrockInstance.Path, info.Path,
                                          StringComparison.OrdinalIgnoreCase);
                try
                {
                    await Task.Run(() => Directory.Delete(info.Path.TrimEnd(
                        Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), true));
                }
                catch (Exception ex)
                {
                    EmbeddedDialogHost.ShowMessage("删除失败", ex.Message);
                    return;
                }

                if (removedCurrent)
                    SettingsManager.SetCurrentBedrockInstancePath(null);
                RefreshBedrockInstances(removedCurrent ? null : _currentBedrockInstance?.Path);
            }
            catch (Exception ex)
            {
                App.AppLog.RecordCaught(ex, "LaunchView: 删除基岩版实例失败");
                EmbeddedDialogHost.ShowMessage("删除失败", ex.Message);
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

            HideLaunchLogPanel();
        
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

            string versionsDirectory = Path.Combine(LauncherLayout.Current.JavaClient, "versions");
            string confirmText = item.IsDefault
                ? $"「{item.Name}」是当前默认版本。\n" +
                  "删除后启动器会自动切换到版本列表中的其他版本；\n" +
                  "若列表变空，请重新导入版本。\n\n" +
                  "该操作会删除 " + versionsDirectory + " 下的同名文件夹，不可撤销。\n\n确定要删除吗？"
                : $"确定要删除版本「{item.Name}」吗？\n" +
                  "该操作会删除 " + versionsDirectory + " 下的同名文件夹，不可撤销。";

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
