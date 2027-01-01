using Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages;
using Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Updater;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using JerryCraft.Bedrock.Gdk;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    public partial class SettingsView : UserControl
    {
        private bool _suppressEvents;
        private List<JavaItem> _javaItems = new List<JavaItem>();
        private string _feedbackKind = "bug";
        private bool _feedbackTokenLoaded;

        public SettingsView()
        {
            InitializeComponent();
            Loaded += SettingsView_Loaded;
            LanguageManager.LanguageChanged += OnLanguageChanged;
        }

        private void SettingsView_Loaded(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            RefreshIsolationCheck();
            RefreshGameSettings();
            RefreshVersionText();
            RefreshDarkModeCheck();
            RefreshLanguageBox();
            RefreshVersionSourceBox();
            RefreshTempCleanBox();
            RefreshCompressGameCheck();
            RefreshJavaRuntimeList();
            // Java 列表延迟到切换到 Java 面板时再扫描，避免启动时无谓的注册表 IO
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Forms/SettingsView.xaml.cs:30 SettingsView_Loaded");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Forms/SettingsView.xaml.cs:30 SettingsView_Loaded");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Forms/SettingsView.xaml.cs:30 SettingsView_Loaded");
        }
    }
}

        private void OnLanguageChanged()
        {
            Dispatcher.Invoke(() =>
            {
                RefreshVersionText();
                RefreshVersionSourceBox();
                SetUpdateStatus("", "#4F46E5");
                if (GamePanel != null && GamePanel.Visibility == Visibility.Visible)
                    RefreshGameSettings();
                if (JavaPanel != null && JavaPanel.Visibility == Visibility.Visible)
                {
                    RefreshJavaList();
                    RefreshJavaRuntimeList();
                }
                if (BedrockPanel != null && BedrockPanel.Visibility == Visibility.Visible)
                    RefreshBedrockSettings();
            });
        }

        private void RefreshBedrockSettings()
        {
            if (BedrockInstancePathText == null) return;

            BedrockInstancePathText.Text = BedrockService.VersionsRoot;
            if (BedrockServerPathText != null) BedrockServerPathText.Text = BedrockService.ServerRoot;
            BedrockCachePathText.Text = GdkInstaller.DefaultCacheDirectory;

            bool envRelease = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(
                                  CikProvider.ReleaseEnvironmentVariable)) ||
                              !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(
                                  CikProvider.OverrideEnvironmentVariable));
            bool envPreview = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(
                                  CikProvider.PreviewEnvironmentVariable)) ||
                              !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(
                                  CikProvider.OverrideEnvironmentVariable));
            bool storedRelease = BedrockKeyStore.HasStoredKey(false);
            bool storedPreview = BedrockKeyStore.HasStoredKey(true);

            var sources = new List<string>();
            if (envRelease) sources.Add("环境变量：正式版");
            if (envPreview) sources.Add("环境变量：预览版");
            if (storedRelease) sources.Add("DPAPI 本地存储：正式版");
            if (storedPreview) sources.Add("DPAPI 本地存储：预览版");

            string baseKey = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, CikProvider.FileName);
            if (File.Exists(baseKey)) sources.Add("程序目录 keys.local.txt");

            BedrockKeyStateText.Text = sources.Count == 0
                ? "未配置基岩版密钥。下载安装前，请导入你有权使用的 keys.local.txt，或配置环境变量。"
                : "当前可用的密钥来源：" + string.Join("；", sources.ToArray()) + "。";
            if (ClearBedrockKeyButton != null)
                ClearBedrockKeyButton.IsEnabled = storedRelease || storedPreview;

            _suppressEvents = true;
            try
            {
                string saved = SettingsManager.GetBedrockIsolationPolicy();
                BedrockIsolationBox.SelectedItem = null;
                foreach (ComboBoxItem item in BedrockIsolationBox.Items)
                {
                    if (string.Equals(item.Tag as string, saved, StringComparison.OrdinalIgnoreCase))
                    {
                        BedrockIsolationBox.SelectedItem = item;
                        break;
                    }
                }
                if (BedrockIsolationBox.SelectedItem == null)
                    BedrockIsolationBox.SelectedIndex = 0;
            }
            finally
            {
                _suppressEvents = false;
            }
        }

        private void BedrockIsolationBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            try
            {
                if (_suppressEvents) return;
                var item = BedrockIsolationBox.SelectedItem as ComboBoxItem;
                if (item == null) return;
                SettingsManager.SetBedrockIsolationPolicy(item.Tag as string);
            }
            catch (Exception ex)
            {
                App.AppLog.RecordCaught(ex, "SettingsView: 保存基岩版隔离策略失败");
            }
        }

        private void OpenBedrockInstanceFolder_Click(object sender, RoutedEventArgs e)
        {
            OpenFolder(BedrockService.VersionsRoot);
        }

        private void OpenBedrockServerFolder_Click(object sender, RoutedEventArgs e)
        {
            OpenFolder(BedrockService.ServerRoot);
        }

        private void OpenBedrockCacheFolder_Click(object sender, RoutedEventArgs e)
        {
            OpenFolder(GdkInstaller.DefaultCacheDirectory);
        }

        private void ImportBedrockKey_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var dialog = new Microsoft.Win32.OpenFileDialog
                {
                    Title = "选择基岩版密钥文件",
                    Filter = "密钥文件 (*.txt)|*.txt|所有文件 (*.*)|*.*",
                    CheckFileExists = true,
                    Multiselect = false
                };
                if (dialog.ShowDialog() != true) return;

                string message;
                bool ok = BedrockKeyStore.ImportFile(dialog.FileName, null, out message);
                EmbeddedDialogHost.ShowMessage(ok ? "密钥导入成功" : "密钥导入失败", message);
                RefreshBedrockSettings();
            }
            catch (Exception ex)
            {
                App.AppLog.RecordCaught(ex, "SettingsView: 导入基岩版密钥失败");
                EmbeddedDialogHost.ShowMessage("密钥导入失败", ex.Message);
            }
        }

        private void ClearBedrockKey_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (!EmbeddedDialogHost.Confirm("清除已保存密钥",
                        "将删除由启动器 DPAPI 保护保存的基岩版密钥。\n\n" +
                        "环境变量和程序目录下的 keys.local.txt 不会被删除。是否继续？"))
                    return;
                BedrockKeyStore.ClearStoredKeys();
                RefreshBedrockSettings();
            }
            catch (Exception ex)
            {
                App.AppLog.RecordCaught(ex, "SettingsView: 清除基岩版密钥失败");
                EmbeddedDialogHost.ShowMessage("清除失败", ex.Message);
            }
        }

        private void OpenFolder(string path)
        {
            try
            {
                Directory.CreateDirectory(path);
                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = "\"" + path + "\"",
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                App.AppLog.RecordCaught(ex, "SettingsView: 打开基岩版目录失败，" + path);
                EmbeddedDialogHost.ShowMessage("打开目录失败", ex.Message);
            }
        }

        private void SubNav_Checked(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            var rb = sender as RadioButton;
            if (rb == null) return;
            if (LauncherPanel == null || JavaPanel == null
                || GamePanel == null) return;

            string tag = rb.Tag as string;

            LauncherPanel.Visibility = Visibility.Collapsed;
            JavaPanel.Visibility = Visibility.Collapsed;
            if (BedrockPanel != null) BedrockPanel.Visibility = Visibility.Collapsed;
            GamePanel.Visibility = Visibility.Collapsed;
if (StoragePanel != null) StoragePanel.Visibility = Visibility.Collapsed;
if (AboutPanel != null) AboutPanel.Visibility = Visibility.Collapsed;
if (FeedbackPanel != null) FeedbackPanel.Visibility = Visibility.Collapsed;

            // 切页时回到顶部，避免停在上一页的滚动位置
            if (SettingsScroll != null) SettingsScroll.ScrollToTop();

            switch (tag)
            {
                case "Launcher":
                    LauncherPanel.Visibility = Visibility.Visible;
                    RefreshVersionText();
                    RefreshLanguageBox();
                    RefreshVersionSourceBox();
                    break;
                case "Java":
                    JavaPanel.Visibility = Visibility.Visible;
                    RefreshJavaList();
                    RefreshJavaRuntimeList();
                    break;
                case "Bedrock":
                    if (BedrockPanel != null) BedrockPanel.Visibility = Visibility.Visible;
                    RefreshBedrockSettings();
                    break;
                case "Game":
                    GamePanel.Visibility = Visibility.Visible;
                    RefreshIsolationCheck();
                    RefreshGameSettings();
                    break;
case "Storage":
if (StoragePanel != null) StoragePanel.Visibility = Visibility.Visible;
RefreshCompressGameCheck();
_ = RefreshStorageAsync();
break;
case "About":
if (AboutPanel != null) AboutPanel.Visibility = Visibility.Visible;
RefreshAbout();
break;
case "Feedback":
if (FeedbackPanel != null) FeedbackPanel.Visibility = Visibility.Visible;
RefreshFeedbackPanel();
break;
            }

            FrameworkElement visible = null;
            if (LauncherPanel.Visibility == Visibility.Visible) visible = LauncherPanel;
            else if (JavaPanel.Visibility == Visibility.Visible) visible = JavaPanel;
            else if (BedrockPanel != null && BedrockPanel.Visibility == Visibility.Visible) visible = BedrockPanel;
            else if (GamePanel.Visibility == Visibility.Visible) visible = GamePanel;
else if (StoragePanel != null && StoragePanel.Visibility == Visibility.Visible) visible = StoragePanel;
else if (AboutPanel != null && AboutPanel.Visibility == Visibility.Visible) visible = AboutPanel;
else if (FeedbackPanel != null && FeedbackPanel.Visibility == Visibility.Visible) visible = FeedbackPanel;

            if (visible != null) UiTransition.Play(visible, 8, 170);
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Forms/SettingsView.xaml.cs:60 SubNav_Checked");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Forms/SettingsView.xaml.cs:60 SubNav_Checked");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Forms/SettingsView.xaml.cs:60 SubNav_Checked");
        }
    }
}

        // ============================================================
        //  游戏启动设置：附加 JVM 参数 / 进程优先级 / 自动语言 / 窗口大小
        // ============================================================

        private class PriorityOption
        {
            public string Value { get; set; }
            public string Display { get; set; }
            public override string ToString() { return Display; }
        }

        private void RefreshGameSettings()
        {
            if (ExtraJvmArgsBox == null) return;

            _suppressEvents = true;
            try
            {
                ExtraJvmArgsBox.Text = SettingsManager.GetExtraJvmArgs() ?? "";
                AutoLanguageCheck.IsChecked = SettingsManager.GetAutoSetLanguage();
                SkipFileIntegrityCheck.IsChecked = SettingsManager.GetSkipFileIntegrityCheck();
                SkipFileSha1Check.IsChecked = SettingsManager.GetSkipFileSha1Check();
                SkipFileSha1Check.IsEnabled = SkipFileIntegrityCheck.IsChecked != true;
                WindowWidthBox.Text = SettingsManager.GetWindowWidth().ToString();
                WindowHeightBox.Text = SettingsManager.GetWindowHeight().ToString();

                var options = new List<PriorityOption>
                {
                    new PriorityOption { Value = "idle", Display = LanguageManager.Get("Settings.Game.Priority.Low") },
                    new PriorityOption { Value = "belownormal", Display = LanguageManager.Get("Settings.Game.Priority.BelowNormal") },
                    new PriorityOption { Value = "normal", Display = LanguageManager.Get("Settings.Game.Priority.Normal") },
                    new PriorityOption { Value = "abovenormal", Display = LanguageManager.Get("Settings.Game.Priority.AboveNormal") },
                    new PriorityOption { Value = "high", Display = LanguageManager.Get("Settings.Game.Priority.High") },
                };

                string current = SettingsManager.GetProcessPriority();
                PriorityOption match = null;
                foreach (var o in options)
                {
                    if (string.Equals(o.Value, current, StringComparison.OrdinalIgnoreCase))
                    {
                        match = o;
                        break;
                    }
                }

                ProcessPriorityBox.ItemsSource = options;
                ProcessPriorityBox.SelectedItem = match ?? options[2];
            }
            finally { _suppressEvents = false; }
        }

        private void ProcessPriorityBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            if (_suppressEvents) return;
            var opt = ProcessPriorityBox != null ? ProcessPriorityBox.SelectedItem as PriorityOption : null;
            if (opt == null) return;

            if (!string.Equals(opt.Value, SettingsManager.GetProcessPriority(), StringComparison.OrdinalIgnoreCase))
                SettingsManager.SetProcessPriority(opt.Value);
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Forms/SettingsView.xaml.cs:160 ProcessPriorityBox_SelectionChanged");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Forms/SettingsView.xaml.cs:160 ProcessPriorityBox_SelectionChanged");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Forms/SettingsView.xaml.cs:160 ProcessPriorityBox_SelectionChanged");
        }
    }
}

        private void AutoLanguageCheck_Changed(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            if (_suppressEvents) return;
            if (AutoLanguageCheck == null) return;
            SettingsManager.SetAutoSetLanguage(AutoLanguageCheck.IsChecked == true);
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Forms/SettingsView.xaml.cs:170 AutoLanguageCheck_Changed");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Forms/SettingsView.xaml.cs:170 AutoLanguageCheck_Changed");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Forms/SettingsView.xaml.cs:170 AutoLanguageCheck_Changed");
        }
    }
}

        private void FileCheckSetting_Changed(object sender, RoutedEventArgs e)
        {
            try
            {
                if (_suppressEvents || SkipFileIntegrityCheck == null || SkipFileSha1Check == null) return;

                bool skipAll = SkipFileIntegrityCheck.IsChecked == true;
                SkipFileSha1Check.IsEnabled = !skipAll;
                SettingsManager.SetSkipFileIntegrityCheck(skipAll);
                SettingsManager.SetSkipFileSha1Check(SkipFileSha1Check.IsChecked == true);
            }
            catch (Exception ex)
            {
                App.AppLog.RecordCaught(ex, "SettingsView.FileCheckSetting_Changed");
                try
                {
                    EmbeddedDialogHost.ShowMessage(LanguageManager.Get("Dialog.Error"), ex.Message);
                }
                catch (Exception showEx)
                {
                    App.AppLog.RecordCaught(showEx, "SettingsView.FileCheckSetting_Changed: 显示错误提示失败");
                }
            }
        }

        private void RefreshDarkModeCheck()
        {
            if (DarkModeCheck == null) return;
            bool old = _suppressEvents;
            _suppressEvents = true;
            try { DarkModeCheck.IsChecked = SettingsManager.GetDarkMode(); }
            finally { _suppressEvents = old; }
        }

        private void DarkModeCheck_Changed(object sender, RoutedEventArgs e)
        {
            try
            {
                if (_suppressEvents || DarkModeCheck == null) return;
                bool dark = DarkModeCheck.IsChecked == true;
                SettingsManager.SetDarkMode(dark);
                ThemeManager.SetDarkMode(dark);
            }
            catch (Exception ex)
            {
                App.AppLog.RecordCaught(ex, "SettingsView.DarkModeCheck_Changed");
            }
        }

        private void GameSetting_LostFocus(object sender, RoutedEventArgs e)
        {
            ApplyGameSettings();
        }

        private void GameSetting_KeyDown(object sender, KeyEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            if (e.Key != Key.Enter) return;
            var tb = sender as TextBox;
            if (tb != null && tb.AcceptsReturn) return; // JVM 参数框回车是换行

            ApplyGameSettings();
            e.Handled = true;
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Forms/SettingsView.xaml.cs:182 GameSetting_KeyDown");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Forms/SettingsView.xaml.cs:182 GameSetting_KeyDown");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Forms/SettingsView.xaml.cs:182 GameSetting_KeyDown");
        }
    }
}

        private void ApplyGameSettings()
        {
            if (_suppressEvents) return;

            if (ExtraJvmArgsBox != null)
            {
                string args = (ExtraJvmArgsBox.Text ?? "").Trim();
                if (!string.Equals(args, SettingsManager.GetExtraJvmArgs(), StringComparison.Ordinal))
                    SettingsManager.SetExtraJvmArgs(args);
            }

            int w, h;
            bool wOk = int.TryParse((WindowWidthBox.Text ?? "").Trim(), out w) && w > 0 && w <= 10000;
            bool hOk = int.TryParse((WindowHeightBox.Text ?? "").Trim(), out h) && h > 0 && h <= 10000;

            if (wOk)
            {
                if (w != SettingsManager.GetWindowWidth()) SettingsManager.SetWindowWidth(w);
            }
            else if (WindowWidthBox != null)
            {
                WindowWidthBox.Text = SettingsManager.GetWindowWidth().ToString();
            }

            if (hOk)
            {
                if (h != SettingsManager.GetWindowHeight()) SettingsManager.SetWindowHeight(h);
            }
            else if (WindowHeightBox != null)
            {
                WindowHeightBox.Text = SettingsManager.GetWindowHeight().ToString();
            }
        }

        private void RefreshIsolationCheck()
        {
            if (IsolationCheck == null) return;
            _suppressEvents = true;
            try { IsolationCheck.IsChecked = SettingsManager.GetIsolationGameData(); }
            finally { _suppressEvents = false; }
        }

        private void IsolationCheck_Changed(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            if (_suppressEvents) return;
            if (IsolationCheck == null) return;
            bool value = IsolationCheck.IsChecked == true;
            SettingsManager.SetIsolationGameData(value);
            App.Config.Isolated = value;
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Forms/SettingsView.xaml.cs:234 IsolationCheck_Changed");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Forms/SettingsView.xaml.cs:234 IsolationCheck_Changed");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Forms/SettingsView.xaml.cs:234 IsolationCheck_Changed");
        }
    }
}

        private void RefreshVersionText()
        {
            if (CurrentVersionText == null) return;
            CurrentVersionText.Text = LanguageManager.Get("Settings.CurrentVersion") + App.Version;
        }

        private async void CheckUpdate_Click(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            if (CheckUpdateButton == null) return;

            CheckUpdateButton.IsEnabled = false;
            CheckUpdateButton.Content = LanguageManager.Get("Settings.Checking");
            SetUpdateStatus(LanguageManager.Get("Settings.Checking"), "#4F46E5");

            try
            {
                var result = await UpdateService.CheckAsync();
                if (!result.Success)
                {
                    SetUpdateStatus(result.Message, "#E53935");
                    LanguageManager.ShowWarning("Settings.CheckFailed", result.Message);
                    return;
                }
                if (!result.HasUpdate)
                {
                    SetUpdateStatus(LanguageManager.Get("Settings.UpToDate") + " "
                        + result.CurrentVersion, "#10B981");
                    LanguageManager.ShowInfo("Settings.UpToDateWithVersion", result.CurrentVersion);
                    return;
                }

                SetUpdateStatus(LanguageManager.Get("Settings.NewVersionFound") + " "
                    + result.LatestVersion, "#4F46E5");

                if (UpdateFlow.AskForUpdate(result.Info))
                    _ = UpdateFlow.RunAsync(result.Info);

                SetUpdateStatus("", "#4F46E5");
            }
            catch (Exception ex)
            {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(ex, "Java/Forms/SettingsView.xaml.cs:282");

                SetUpdateStatus(LanguageManager.Get("Settings.CheckFailedShort")
                    + "：" + ex.Message, "#E53935");
                LanguageManager.ShowError("Settings.CheckError", ex.Message);
            }
            finally
            {
                CheckUpdateButton.IsEnabled = true;
                CheckUpdateButton.Content = LanguageManager.Get("Settings.CheckUpdate");
            }
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Forms/SettingsView.xaml.cs:249 CheckUpdate_Click");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Forms/SettingsView.xaml.cs:249 CheckUpdate_Click");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Forms/SettingsView.xaml.cs:249 CheckUpdate_Click");
        }
    }
}

        private void SetUpdateStatus(string text, string colorHex)
        {
            if (UpdateStatusText == null) return;
            UpdateStatusText.Text = text;
            try
            {
                UpdateStatusText.Foreground =
                    (Brush)new BrushConverter().ConvertFromString(colorHex);
            }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Forms/SettingsView.xaml.cs:304");
 }
        }

        // ---------- 语言切换 ----------

        private void RefreshLanguageBox()
        {
            if (LanguageBox == null) return;
            _suppressEvents = true;
            try
            {
                LanguageBox.Items.Clear();
                foreach (var kv in LanguageManager.Supported)
                {
                    LanguageBox.Items.Add(new ComboBoxItem
                    {
                        Content = kv.Value,
                        Tag = kv.Key
                    });
                }
                foreach (ComboBoxItem item in LanguageBox.Items)
                {
                    if (string.Equals(item.Tag as string, LanguageManager.Current,
                        StringComparison.OrdinalIgnoreCase))
                    {
                        LanguageBox.SelectedItem = item;
                        break;
                    }
                }
            }
            finally { _suppressEvents = false; }
        }

        private void LanguageBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            if (_suppressEvents) return;
            if (LanguageBox == null) return;
            var item = LanguageBox.SelectedItem as ComboBoxItem;
            if (item == null) return;
            string code = item.Tag as string;
            if (string.IsNullOrEmpty(code)) return;
            LanguageManager.Switch(code);
            RefreshVersionText();
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Forms/SettingsView.xaml.cs:341 LanguageBox_SelectionChanged");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Forms/SettingsView.xaml.cs:341 LanguageBox_SelectionChanged");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Forms/SettingsView.xaml.cs:341 LanguageBox_SelectionChanged");
        }
    }
}

        // ---------- 版本列表数据源 ----------

        // 供 ComboBox 绑定的选项项（Display 给界面看，Value 落盘）
        public class SourceOption
        {
            public string Value { get; set; }
            public string Display { get; set; }
            public override string ToString() { return Display; }
        }

        private void RefreshVersionSourceBox()
        {
            if (AssetSourceBox == null) return;

            _suppressEvents = true;
            try
            {
                var options = new List<SourceOption>
                {
                    new SourceOption { Value = VersionSourceHelper.Auto, Display = LanguageManager.Get("Settings.Network.Auto") },
                    new SourceOption { Value = VersionSourceHelper.Mirror, Display = LanguageManager.Get("Settings.Network.Mirror") },
                    new SourceOption { Value = VersionSourceHelper.Official, Display = LanguageManager.Get("Settings.Network.Official") },
                };
                var boxes = new[] { AssetSourceBox, LibrarySourceBox, McVersionSourceBox,
                    LoaderVersionSourceBox, LoaderInstallerSourceBox, LoaderLibrarySourceBox };
                var currents = new[] { SettingsManager.GetAssetSource(), SettingsManager.GetLibrarySource(),
                    SettingsManager.GetMinecraftVersionListSource(), SettingsManager.GetLoaderVersionListSource(),
                    SettingsManager.GetLoaderInstallerSource(), SettingsManager.GetLoaderLibrarySource() };
                for (int i = 0; i < boxes.Length; i++)
                {
                    boxes[i].ItemsSource = options;
                    SourceOption match = null;
                    foreach (var o in options)
                        if (string.Equals(o.Value, currents[i], StringComparison.OrdinalIgnoreCase)) { match = o; break; }
                    boxes[i].SelectedItem = match ?? options[0];
                }
                PopulateNumberBox(DownloadThreadsBox,
                    new[] { 8, 16, 24, 32, 48, 64, 96, 128 }, SettingsManager.GetDownloadThreadCount());
                PopulateNumberBox(DownloadSegmentSizeBox,
                    new[] { 64, 128, 256, 512, 1024, 2048, 4096 }, SettingsManager.GetDownloadSegmentSizeKB());
            }
            finally { _suppressEvents = false; }
        }

        private static void PopulateNumberBox(ComboBox box, int[] defaults, int current)
        {
            if (box == null) return;
            var list = new List<int>(defaults);
            if (!list.Contains(current)) list.Add(current);
            list.Sort();
            box.ItemsSource = list;
            box.SelectedItem = current;
        }

        private void DownloadNumberBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            try
            {
                if (_suppressEvents) return;
                var box = sender as ComboBox;
                if (box == null || box.SelectedItem == null) return;
                int value = Convert.ToInt32(box.SelectedItem);
                if ((box.Tag as string) == "threads") SettingsManager.SetDownloadThreadCount(value);
                else if ((box.Tag as string) == "segment") SettingsManager.SetDownloadSegmentSizeKB(value);
            }
            catch (Exception ex) { App.AppLog.RecordCaught(ex, "SettingsView.DownloadNumberBox_SelectionChanged"); }
        }

        private void DownloadSourceBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            try
            {
                if (_suppressEvents) return;
                var box = sender as ComboBox;
                var opt = box != null ? box.SelectedItem as SourceOption : null;
                if (box == null || opt == null) return;
                switch (box.Tag as string)
                {
                    case "asset": SettingsManager.SetAssetSource(opt.Value); break;
                    case "library": SettingsManager.SetLibrarySource(opt.Value); break;
                    case "mcversion": SettingsManager.SetMinecraftVersionListSource(opt.Value); break;
                    case "loaderversion": SettingsManager.SetLoaderVersionListSource(opt.Value); break;
                    case "loaderinstaller": SettingsManager.SetLoaderInstallerSource(opt.Value); break;
                    case "loaderlibrary": SettingsManager.SetLoaderLibrarySource(opt.Value); break;
                }
            }
            catch (Exception ex) { App.AppLog.RecordCaught(ex, "SettingsView.DownloadSourceBox_SelectionChanged"); }
        }

        private void SettingsSidebar_PreviewMouseWheel(object sender, System.Windows.Input.MouseWheelEventArgs e)
        {
            try
            {
                var sv = sender as ScrollViewer;
                if (sv == null || e.Delta == 0) return;
                if (sv.ScrollableHeight <= 0) return;
                double target = sv.VerticalOffset - Math.Sign(e.Delta) * 48.0;
                sv.ScrollToVerticalOffset(Math.Max(0, Math.Min(sv.ScrollableHeight, target)));
                e.Handled = true;
            }
            catch { }
        }

        // ============================================================
        //  临时目录清理间隔
        // ============================================================

        private void RefreshTempCleanBox()
        {
            if (TempCleanIntervalBox == null) return;
            TempCleanIntervalBox.Text = SettingsManager.GetTempCleanInterval().ToString();
        }

        private void TempCleanIntervalBox_KeyDown(object sender, KeyEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            if (e.Key == Key.Enter)
            {
                ApplyTempCleanInterval();
                e.Handled = true;
            }
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Forms/SettingsView.xaml.cs:428 TempCleanIntervalBox_KeyDown");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Forms/SettingsView.xaml.cs:428 TempCleanIntervalBox_KeyDown");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Forms/SettingsView.xaml.cs:428 TempCleanIntervalBox_KeyDown");
        }
    }
}

        private void TempCleanIntervalBox_LostFocus(object sender, RoutedEventArgs e)
        {
            ApplyTempCleanInterval();
        }

        private void ApplyTempCleanInterval()
        {
            if (TempCleanIntervalBox == null) return;

            string text = (TempCleanIntervalBox.Text ?? "").Trim();
            int minutes;
            if (!int.TryParse(text, out minutes) || (minutes != -1 && minutes <= 0))
            {
                // 输入不合法（0、负数、非数字）→ 恢复当前设置值
                TempCleanIntervalBox.Text = SettingsManager.GetTempCleanInterval().ToString();
                return;
            }

            SettingsManager.SetTempCleanInterval(minutes);
            TempCleanIntervalBox.Text = SettingsManager.GetTempCleanInterval().ToString();
        }

        // ============================================================
        //  存储管理
        // ============================================================

        private class StorageItem
        {
            public string Label { get; set; }
            public long Bytes { get; set; }
            public string ColorHex { get; set; }
        }

        private class StorageSnapshot
        {
            public long DiskFree = -1;
            public long DiskTotal = -1;
            public List<StorageItem> Items = new List<StorageItem>();
        }

        private async Task RefreshStorageAsync()
        {
            if (StorageLegend == null || StorageBarGrid == null) return;

            string[] names =
            {
                LanguageManager.Get("Settings.Storage.Minecraft"),
                LanguageManager.Get("Settings.Storage.Natives"),
                LanguageManager.Get("Settings.Storage.Logs"),
                LanguageManager.Get("Settings.Storage.Java"),
                LanguageManager.Get("Settings.Storage.Cache"),
                LanguageManager.Get("Settings.Storage.Roles"),
                LanguageManager.Get("Settings.Storage.Temp"),
            };
            string[] colors = { "#4F46E5", "#06B6D4", "#F59E0B", "#10B981", "#8B5CF6", "#EF4444", "#94A3B8" };

            StorageUsedText.Text = LanguageManager.Get("Settings.Storage.Calculating");

            var paths = new[]
            {
                App.minecraftPath, App.nativePath, App.logPath, App.javaPath,
                App.cachePath, App.rolePath, App.tempPath,
            };

            StorageSnapshot data = await Task.Run(() =>
            {
                var snap = new StorageSnapshot();

                try
                {
                    string root = Path.GetPathRoot(App.exePath);
                    var di = new DriveInfo(root);
                    snap.DiskFree = di.AvailableFreeSpace;
                    snap.DiskTotal = di.TotalSize;
                }
                catch (Exception __jclEx) {
                    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Forms/SettingsView.xaml.cs:508");
 snap.DiskFree = -1; snap.DiskTotal = -1; }

                foreach (var p in paths)
                    snap.Items.Add(new StorageItem { Bytes = GetDirectorySize(p) });

                return snap;
            });

            BuildStorageUi(data, names, colors);
        }

        private void BuildStorageUi(StorageSnapshot data, string[] names, string[] colors)
        {
            DiskFreeText.Text = data.DiskFree >= 0
                ? FormatBytes(data.DiskFree) + " / " + FormatBytes(data.DiskTotal)
                : "-";

            StorageBarGrid.ColumnDefinitions.Clear();
            StorageBarGrid.Children.Clear();
            StorageLegend.Children.Clear();

            long total = 0;

            for (int i = 0; i < data.Items.Count; i++)
            {
                var it = data.Items[i];
                it.Label = i < names.Length ? names[i] : "";
                it.ColorHex = i < colors.Length ? colors[i] : "#999999";
                total += it.Bytes;

                Brush brush;
                try { brush = (Brush)new BrushConverter().ConvertFromString(it.ColorHex); }
                catch (Exception __jclEx) {
                    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Forms/SettingsView.xaml.cs:540");
 brush = Brushes.Gray; }

                var row = new Grid { Margin = new Thickness(0, 3, 0, 3) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var dot = new Border
                {
                    Width = 10,
                    Height = 10,
                    CornerRadius = new CornerRadius(5),
                    Background = brush,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                row.Children.Add(dot);

                var nameText = new TextBlock
                {
                    Text = it.Label,
                    FontSize = 12,
                    Foreground = new SolidColorBrush(Color.FromRgb(0x55, 0x55, 0x55)),
                    Margin = new Thickness(8, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                };
                Grid.SetColumn(nameText, 1);
                row.Children.Add(nameText);

                var sizeText = new TextBlock
                {
                    Text = FormatBytes(it.Bytes),
                    FontSize = 12,
                    Foreground = new SolidColorBrush(Color.FromRgb(0x66, 0x66, 0x66)),
                    Margin = new Thickness(8, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                };
                Grid.SetColumn(sizeText, 2);
                row.Children.Add(sizeText);

                StorageLegend.Children.Add(row);

                if (it.Bytes > 0)
                {
                    StorageBarGrid.ColumnDefinitions.Add(new ColumnDefinition
                    {
                        Width = new GridLength((double)it.Bytes, GridUnitType.Star),
                    });
                    var seg = new Border { Background = brush };
                    Grid.SetColumn(seg, StorageBarGrid.ColumnDefinitions.Count - 1);
                    StorageBarGrid.Children.Add(seg);
                }
            }

            StorageUsedText.Text = string.Format(
                LanguageManager.Get("Settings.Storage.Used"), FormatBytes(total));
        }

        private static long GetDirectorySize(string dir)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return 0;

            long total = 0;

            try
            {
                foreach (var file in Directory.GetFiles(dir))
                {
                    try { total += new FileInfo(file).Length; } catch (Exception __jclEx) {
    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Forms/SettingsView.xaml.cs:607");
 }
                }
            }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Forms/SettingsView.xaml.cs:610");
 }

            try
            {
                foreach (var sub in Directory.GetDirectories(dir))
                    total += GetDirectorySize(sub);
            }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Forms/SettingsView.xaml.cs:617");
 }

            return total;
        }

        private static string FormatBytes(long bytes)
        {
            if (bytes < 0) return "-";

            string[] units = { "B", "KB", "MB", "GB", "TB" };
            double v = bytes;
            int i = 0;

            while (v >= 1024 && i < units.Length - 1)
            {
                v /= 1024;
                i++;
            }

            return i == 0 ? ((long)v) + " " + units[i] : v.ToString("0.##") + " " + units[i];
        }

        // ============================================================
        //  压缩游戏
        // ============================================================

        private bool _gameCompressBusy;

        private void RefreshCompressGameCheck()
        {
            if (CompressGameCheck == null) return;

            _suppressEvents = true;
            try { CompressGameCheck.IsChecked = SettingsManager.GetCompressGameAssets(); }
            finally { _suppressEvents = false; }
        }

        private async void CompressGameCheck_Changed(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            if (_suppressEvents || _gameCompressBusy) return;
            if (CompressGameCheck == null) return;

            if (CompressGameCheck.IsChecked == true)
            {
                SettingsManager.SetCompressGameAssets(true);
                await RunCompressGameAsync();
            }
            else
            {
                if (!EmbeddedDialogHost.Confirm(
                    LanguageManager.Get("Settings.Storage.RestoreConfirmTitle"),
                    LanguageManager.Get("Settings.Storage.RestoreConfirm")))
                {
                    _suppressEvents = true;
                    try { CompressGameCheck.IsChecked = true; }
                    finally { _suppressEvents = false; }
                    return;
                }

                SettingsManager.SetCompressGameAssets(false);
                await RunRestoreGameAsync();
            }
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Forms/SettingsView.xaml.cs:668 CompressGameCheck_Changed");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Forms/SettingsView.xaml.cs:668 CompressGameCheck_Changed");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Forms/SettingsView.xaml.cs:668 CompressGameCheck_Changed");
        }
    }
}

        private async Task RunCompressGameAsync()
        {
            if (_gameCompressBusy) return;
            _gameCompressBusy = true;
            if (CompressGameCheck != null) CompressGameCheck.IsEnabled = false;
            if (StorageUsedText != null)
                StorageUsedText.Text = LanguageManager.Get("Settings.Storage.CompressRunning");

            try
            {
                var r = await Task.Run(() => GameAssetCompressor.OptimizeExisting(App.minecraftPath));
                await RefreshStorageAsync();

                string msg = string.Format(LanguageManager.Get("Settings.Storage.CompressDone"),
                    r.RemappedObjects, r.UpdatedIndexes, r.UpdatedVersionFiles);
                if (r.Errors.Count > 0)
                    msg += "\n" + string.Join("\n", r.Errors.Take(3).ToArray());

                EmbeddedDialogHost.ShowMessage(
                    LanguageManager.Get("Settings.Storage.CompressTitle"), msg);
            }
            catch (Exception ex)
            {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(ex, "Java/Forms/SettingsView.xaml.cs:702");

                await RefreshStorageAsync();
                EmbeddedDialogHost.ShowMessage(LanguageManager.Get("Dialog.Error"),
                    LanguageManager.Get("Settings.Storage.CompressFailed") + "\n" + ex.Message);
            }
            finally
            {
                _gameCompressBusy = false;
                if (CompressGameCheck != null) CompressGameCheck.IsEnabled = true;
            }
        }

        private async Task RunRestoreGameAsync()
        {
            if (_gameCompressBusy) return;
            _gameCompressBusy = true;
            if (CompressGameCheck != null) CompressGameCheck.IsEnabled = false;
            if (StorageUsedText != null)
                StorageUsedText.Text = LanguageManager.Get("Settings.Storage.RestoreRunning");

            try
            {
                var r = await Task.Run(() =>
                    GameAssetCompressor.RestoreOriginalFromNetwork(App.minecraftPath));
                await RefreshStorageAsync();

                string msg = string.Format(LanguageManager.Get("Settings.Storage.RestoreDone"),
                    r.ScannedVersions, r.DownloadedFiles, r.FailedDownloads);
                if (r.Errors.Count > 0)
                    msg += "\n" + string.Join("\n", r.Errors.Take(3).ToArray());

                EmbeddedDialogHost.ShowMessage(
                    LanguageManager.Get("Settings.Storage.RestoreDoneTitle"), msg);
            }
            catch (Exception ex)
            {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(ex, "Java/Forms/SettingsView.xaml.cs:737");

                await RefreshStorageAsync();
                EmbeddedDialogHost.ShowMessage(LanguageManager.Get("Dialog.Error"),
                    LanguageManager.Get("Settings.Storage.RestoreFailed") + "\n" + ex.Message);
            }
            finally
            {
                _gameCompressBusy = false;
                if (CompressGameCheck != null) CompressGameCheck.IsEnabled = true;
            }
        }

        private async void ClearLogs_Click(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            await ClearStorageFolderAsync(App.logPath);
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Forms/SettingsView.xaml.cs:768 ClearLogs_Click");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Forms/SettingsView.xaml.cs:768 ClearLogs_Click");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Forms/SettingsView.xaml.cs:768 ClearLogs_Click");
        }
    }
}

        private async void ClearCache_Click(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            await ClearStorageFolderAsync(App.cachePath);
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Forms/SettingsView.xaml.cs:773 ClearCache_Click");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Forms/SettingsView.xaml.cs:773 ClearCache_Click");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Forms/SettingsView.xaml.cs:773 ClearCache_Click");
        }
    }
}

        private async void ClearTemp_Click(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            await ClearStorageFolderAsync(App.tempPath);
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Forms/SettingsView.xaml.cs:778 ClearTemp_Click");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Forms/SettingsView.xaml.cs:778 ClearTemp_Click");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Forms/SettingsView.xaml.cs:778 ClearTemp_Click");
        }
    }
}

        private async Task ClearStorageFolderAsync(string dir)
        {
            long deleted = await Task.Run(() => App.ClearFolderContents(dir));

            await RefreshStorageAsync();

            EmbeddedDialogHost.ShowMessage(
                LanguageManager.Get("Settings.Storage.ClearedTitle"),
                string.Format(LanguageManager.Get("Settings.Storage.Cleared"), FormatBytes(deleted)));
        }

        private async void ClearGameFiles_Click(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            EmbeddedDialogHost.ShowMessage(
                LanguageManager.Get("Settings.Storage.ClearGameFilesTitle"),
                "全局清理未引用文件已停用：FCL 风格的深度清理只会在明确删除某个版本时，清理仅被该版本引用且不被其他版本引用的文件。");
            return;
            if (!EmbeddedDialogHost.Confirm(
                LanguageManager.Get("Settings.Storage.ClearGameFilesTitle"),
                LanguageManager.Get("Settings.Storage.ClearGameConfirm")))
                return;

            try
            {
                var result = await Task.Run(() => GameFileCleaner.Clean(App.minecraftPath));
                await RefreshStorageAsync();

                EmbeddedDialogHost.ShowMessage(
                    LanguageManager.Get("Settings.Storage.ClearedTitle"),
                    string.Format(LanguageManager.Get("Settings.Storage.GameFilesCleared"),
                        result.DeletedFiles, FormatBytes(result.DeletedBytes)));
            }
            catch (Exception ex)
            {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(ex, "Java/Forms/SettingsView.xaml.cs:793");

                EmbeddedDialogHost.ShowMessage(
                    LanguageManager.Get("Dialog.Error"),
                    LanguageManager.Get("Settings.Storage.ClearGameFailed") + "\n" + ex.Message);
            }
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Forms/SettingsView.xaml.cs:794 ClearGameFiles_Click");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Forms/SettingsView.xaml.cs:794 ClearGameFiles_Click");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Forms/SettingsView.xaml.cs:794 ClearGameFiles_Click");
        }
    }
}

        // ============================================================
        //   Java 管理
        // ============================================================

        public class JavaItem
        {
            public string Title { get; set; }      // "Java 17.0.2" / "自动选择"
            public string Path { get; set; }       // Java 根目录
            public string MetaLine { get; set; }   // "64 位 · 来源：导入"
            public string Tag { get; set; }        // "JDK" / "JRE" / "AUTO"
            public int Major { get; set; }
            public bool IsImported { get; set; }   // true = 来自 Settings.json
            public bool IsAuto { get; set; }       // true = "自动选择" 占位项
        }

        // ============================================================
        //   内置 Java 运行时（提前下载到 Launcher Setting\Java\{major}）
        // ============================================================

        public class JavaRuntimeItem : ObservableObject
        {
            private string _statusText;
            private string _buttonText;
            private double _progress;
            private bool _canDownload = true;
            private bool _isBusy;
            private bool _isInstalled;
            private Visibility _progressVisibility = Visibility.Collapsed;
            private Visibility _verifyVisibility = Visibility.Collapsed;
            private Visibility _uninstallVisibility = Visibility.Collapsed;

            public int Major { get; set; }
            public string Title { get; set; }

            public string StatusText
            {
                get { return _statusText; }
                set { Set(ref _statusText, value); }
            }

            public string ButtonText
            {
                get { return _buttonText; }
                set { Set(ref _buttonText, value); }
            }

            public double Progress
            {
                get { return _progress; }
                set { Set(ref _progress, value); }
            }

            public Visibility ProgressVisibility
            {
                get { return _progressVisibility; }
                set { Set(ref _progressVisibility, value); }
            }

            public Visibility VerifyVisibility
            {
                get { return _verifyVisibility; }
                set { Set(ref _verifyVisibility, value); }
            }

            public Visibility UninstallVisibility
            {
                get { return _uninstallVisibility; }
                set { Set(ref _uninstallVisibility, value); }
            }

            public bool CanDownload
            {
                get { return _canDownload; }
                set { Set(ref _canDownload, value); }
            }

            public bool IsBusy
            {
                get { return _isBusy; }
                set { Set(ref _isBusy, value); }
            }

            public bool IsInstalled
            {
                get { return _isInstalled; }
                set { Set(ref _isInstalled, value); }
            }
        }

        private List<JavaRuntimeItem> _javaRuntimes = new List<JavaRuntimeItem>();

        private void RefreshJavaRuntimeList()
        {
            if (JavaRuntimeList == null) return;

            // 列表只建一次：下载过程中刷新时，未在下载的项更新文案，正在下载的项保持进度
            if (_javaRuntimes.Count == 0)
            {
                foreach (int major in JavaDownloader.SupportedMajors)
                {
                    string component = JavaDownloader.GetComponentName(major);
                    _javaRuntimes.Add(new JavaRuntimeItem
                    {
                        Major = major,
                        Title = "Java " + major + (string.IsNullOrEmpty(component)
                            ? "" : "  (" + component + ")"),
                    });
                }
            }

            foreach (var item in _javaRuntimes)
            {
                if (item.IsBusy) continue;

                bool installed = JavaRuntimeHelper.HasBuiltInJava(item.Major);
                item.IsInstalled = installed;
                item.CanDownload = true;
                item.ProgressVisibility = Visibility.Collapsed;
                item.VerifyVisibility = installed ? Visibility.Visible : Visibility.Collapsed;
                item.UninstallVisibility = installed ? Visibility.Visible : Visibility.Collapsed;
                item.ButtonText = installed
                    ? LanguageManager.Get("Settings.Java.RuntimeRedownload")
                    : LanguageManager.Get("Settings.Java.RuntimeDownload");

                if (installed)
                {
                    string root = Path.Combine(JavaRuntimeHelper.GetBuiltInJavaRoot(),
                                               item.Major.ToString());
                    string version = ReadJavaVersionString(root);
                    item.StatusText = LanguageManager.Get("Settings.Java.RuntimeInstalled")
                        + (string.IsNullOrEmpty(version) ? "" : " · " + version);
                }
                else
                {
                    item.StatusText = LanguageManager.Get("Settings.Java.RuntimeMissing");
                }
            }

            JavaRuntimeList.ItemsSource = null;
            JavaRuntimeList.ItemsSource = _javaRuntimes;
        }

        private void DownloadJavaRuntime_Click(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            StartJavaRuntimeTask(sender, verifyMode: false);
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Forms/SettingsView.xaml.cs:963 DownloadJavaRuntime_Click");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Forms/SettingsView.xaml.cs:963 DownloadJavaRuntime_Click");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Forms/SettingsView.xaml.cs:963 DownloadJavaRuntime_Click");
        }
    }
}

        /// <summary>
        /// 卸载下载到启动器 Java 目录里的运行时。只允许删除 App.javaPath 下的该版本子目录，
        /// 不会动用户自己导入的外部 Java。
        /// </summary>
        private async void UninstallJavaRuntime_Click(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            var btn = sender as Button;
            var item = btn != null ? btn.Tag as JavaRuntimeItem : null;
            if (item == null || item.IsBusy) return;

            string rootFull = Path.GetFullPath(App.javaPath)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            string target = Path.GetFullPath(Path.Combine(App.javaPath, item.Major.ToString()));

            // 严格限制：目标必须是 javaPath 里面的子目录
            if (!target.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase)
                || !Directory.Exists(target))
            {
                RefreshJavaRuntimeList();
                return;
            }

            if (!EmbeddedDialogHost.Confirm(
                LanguageManager.Get("Settings.Java.UninstallTitle"),
                string.Format(LanguageManager.Get("Settings.Java.UninstallConfirm"), item.Title)))
                return;

            item.IsBusy = true;
            item.CanDownload = false;

            try
            {
                await Task.Run(() =>
                {
                    try { Directory.Delete(target, true); } catch (Exception __jclEx) {
    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Forms/SettingsView.xaml.cs:983");
 }
                });

                RefreshJavaRuntimeList();
                RefreshJavaList();
            }
            finally
            {
                item.IsBusy = false;
                item.CanDownload = true;
                RefreshJavaRuntimeList();
            }
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Forms/SettingsView.xaml.cs:972 UninstallJavaRuntime_Click");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Forms/SettingsView.xaml.cs:972 UninstallJavaRuntime_Click");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Forms/SettingsView.xaml.cs:972 UninstallJavaRuntime_Click");
        }
    }
}

        private void VerifyJavaRuntime_Click(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            StartJavaRuntimeTask(sender, verifyMode: true);
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Forms/SettingsView.xaml.cs:1019 VerifyJavaRuntime_Click");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Forms/SettingsView.xaml.cs:1019 VerifyJavaRuntime_Click");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Forms/SettingsView.xaml.cs:1019 VerifyJavaRuntime_Click");
        }
    }
}

        /// <summary>
        /// 下载 / 校验补全走同一套流程：建任务组、报进度、收尾刷新。
        /// verifyMode = true 时用本地清单缓存逐个文件比对 sha1 / size，只补缺失或损坏的文件。
        /// </summary>
        private async void StartJavaRuntimeTask(object sender, bool verifyMode)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            var btn = sender as Button;
            var item = btn != null ? btn.Tag as JavaRuntimeItem : null;
            if (item == null || item.IsBusy) return;

            item.IsBusy = true;
            item.CanDownload = false;
            item.Progress = 0;
            item.ProgressVisibility = Visibility.Visible;
            item.StatusText = verifyMode
                ? string.Format(LanguageManager.Get("Settings.Java.RuntimeVerifying"), item.Major)
                : string.Format(LanguageManager.Get("Settings.Java.RuntimePreparing"), item.Major);

            var group = TaskCenter.Instance.CreateGroup(string.Format(
                TaskText.Get(verifyMode ? "Task.Java.Verify" : "Task.Java.Download",
                             verifyMode ? "Verify Java {0}" : "Install Java {0}"),
                item.Major));
            group.State = TaskState.Running;
            group.IsIndeterminate = true;
            group.SummaryText = TaskText.Summary(TaskState.Running);
            group.AppendLogs(new[]
            {
                (verifyMode ? "[Java] 校验 Java " : "[Java] 下载 Java ")
                    + item.Major + " -> " + JavaRuntimeHelper.GetBuiltInJavaRoot()
            });
            TaskCenter.Instance.NotifyStateChanged();

            // 回调来自下载线程，切回 UI 线程再动界面
            Action<int, int> onProgress = (done, total) =>
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (total <= 0) return;

                    double p = (double)done / total;
                    item.Progress = p;
                    item.StatusText = verifyMode
                        ? string.Format(LanguageManager.Get("Settings.Java.RuntimeVerifyProgress"),
                                        done, total)
                        : string.Format(LanguageManager.Get("Settings.Java.RuntimeProgress"),
                                        done, total);

                    group.IsIndeterminate = false;
                    group.OverallProgress = p;
                    group.SummaryText = done + "/" + total;
                    TaskCenter.Instance.NotifyStateChanged();
                }));
            };

            JavaInstallResult result;
            try
            {
                if (verifyMode)
                {
                    result = await JavaRuntimeHelper.RepairJavaAsync(item.Major, onProgress);
                }
                else
                {
                    bool ok = await JavaRuntimeHelper.DownloadJavaAsync(item.Major, onProgress);
                    result = new JavaInstallResult
                    {
                        Success = ok,
                        Error = ok ? null : JavaDownloader.LastError,
                    };
                }
            }
            catch (Exception ex)
            {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(ex, "Java/Forms/SettingsView.xaml.cs:1073");

                result = new JavaInstallResult { Success = false, Error = ex.Message };
            }

            item.IsBusy = false;
            item.Progress = 0;
            item.ProgressVisibility = Visibility.Collapsed;
            group.IsIndeterminate = false;

            if (result.Success)
            {
                group.OverallProgress = 1;
                group.State = TaskState.Success;
                group.SummaryText = TaskText.Summary(TaskState.Success);
                TaskCenter.Instance.NotifyStateChanged();

                RefreshJavaRuntimeList();
                RefreshJavaList();      // 刚下载/修好的内置 Java 也要出现在下面的列表里

                // 刷新会把状态写回「已安装」，校验结果放在它后面覆盖，用户才看得到
                if (verifyMode)
                {
                    item.StatusText = result.DownloadedFiles > 0
                        ? string.Format(LanguageManager.Get("Settings.Java.RuntimeRepaired"),
                                        result.DownloadedFiles)
                        : LanguageManager.Get("Settings.Java.RuntimeVerified");
                }
            }
            else
            {
                group.State = TaskState.Failed;
                group.SummaryText = TaskText.Summary(TaskState.Failed);
                TaskCenter.Instance.NotifyStateChanged();

                string error = result.Error;
                if (string.IsNullOrEmpty(error))
                    error = LanguageManager.Get("Settings.Java.RuntimeUnknownError");

                RefreshJavaRuntimeList();

                item.StatusText = string.Format(
                    verifyMode
                        ? LanguageManager.Get("Settings.Java.RuntimeVerifyFailedShort")
                        : LanguageManager.Get("Settings.Java.RuntimeFailedShort"),
                    item.Major);

                LanguageManager.ShowError(
                    verifyMode
                        ? "Settings.Java.RuntimeVerifyFailed"
                        : "Settings.Java.RuntimeFailed",
                    item.Major, error);
            }
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Forms/SettingsView.xaml.cs:1028 StartJavaRuntimeTask");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Forms/SettingsView.xaml.cs:1028 StartJavaRuntimeTask");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Forms/SettingsView.xaml.cs:1028 StartJavaRuntimeTask");
        }
    }
}

        private void RefreshJavaList()
        {
            if (JavaList == null) return;

            var items = new List<JavaItem>();
            var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // 1) 导入的（Settings.json）
            foreach (var root in LoadImportedJavaPaths())
            {
                var item = TryCreateJavaItem(root, true);
                if (item != null && seenPaths.Add(item.Path))
                    items.Add(item);
            }

            // 2) 扫描的（内置 + 注册表 + 用户目录）
            List<JavaLocator.JavaCandidate> scanned;
            try { scanned = JavaLocator.GetAllCandidates(); }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Forms/SettingsView.xaml.cs:1146");
 scanned = new List<JavaLocator.JavaCandidate>(); }

            foreach (var c in scanned)
            {
                string root;
                try
                {
                    root = System.IO.Path.GetDirectoryName(
                        System.IO.Path.GetDirectoryName(c.Path));
                }
                catch (Exception __jclEx) {
                    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Forms/SettingsView.xaml.cs:1156");
 continue; }
                if (string.IsNullOrEmpty(root)) continue;

                var item = TryCreateJavaItem(root, false);
                if (item != null && seenPaths.Add(item.Path))
                    items.Add(item);
            }

            _javaItems = items;

            // 版本降序
            items.Sort((a, b) => b.Major.CompareTo(a.Major));

            JavaList.ItemsSource = null;
            JavaList.ItemsSource = items;

            if (JavaEmptyText != null)
                JavaEmptyText.Visibility = items.Count == 0
                    ? Visibility.Visible : Visibility.Collapsed;

            if (JavaCountText != null)
                JavaCountText.Text = string.Format(
                    LanguageManager.Get("Settings.Java.CountFormat"), items.Count);

            RefreshStartJavaBox(items);
        }

        private void RefreshStartJavaBox(List<JavaItem> items)
        {
            if (StartJavaBox == null) return;

            var autoItem = new JavaItem
            {
                IsAuto = true,
                Tag = "AUTO",
                Title = LanguageManager.Get("Settings.Java.Auto"),
                Path = "",
                MetaLine = "",
            };

            var comboItems = new List<JavaItem> { autoItem };
            comboItems.AddRange(items);

            string currentUse = "auto";
            try { currentUse = SettingsManager.GetJavaUse(); }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Forms/SettingsView.xaml.cs:1201");
 }

            _suppressEvents = true;
            try
            {
                StartJavaBox.ItemsSource = null;
                StartJavaBox.ItemsSource = comboItems;
                StartJavaBox.SelectedItem = autoItem;

                if (!string.IsNullOrEmpty(currentUse) &&
                    !string.Equals(currentUse, "auto", StringComparison.OrdinalIgnoreCase))
                {
                    foreach (var it in comboItems)
                    {
                        if (!it.IsAuto && string.Equals(it.Path, currentUse.TrimEnd('\\'),
                            StringComparison.OrdinalIgnoreCase))
                        {
                            StartJavaBox.SelectedItem = it;
                            break;
                        }
                    }
                }
            }
            finally { _suppressEvents = false; }
        }

        private void StartJavaBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            if (_suppressEvents) return;
            if (StartJavaBox == null) return;

            var item = StartJavaBox.SelectedItem as JavaItem;
            if (item == null) return;

            try
            {
                if (item.IsAuto)
                    SettingsManager.SetJavaUse("auto");
                else
                    SettingsManager.SetJavaUse(item.Path);
            }
            catch (Exception ex)
            {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(ex, "Java/Forms/SettingsView.xaml.cs:1242");

                LanguageManager.ShowError("Settings.Java.SaveUseFailed", ex.Message);
            }
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Forms/SettingsView.xaml.cs:1257 StartJavaBox_SelectionChanged");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Forms/SettingsView.xaml.cs:1257 StartJavaBox_SelectionChanged");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Forms/SettingsView.xaml.cs:1257 StartJavaBox_SelectionChanged");
        }
    }
}

        private JavaItem TryCreateJavaItem(string root, bool isImported)
        {
            if (string.IsNullOrEmpty(root)) return null;
            root = root.TrimEnd('\\');

            string javaExe = System.IO.Path.Combine(root, "bin", "java.exe");
            if (!System.IO.File.Exists(javaExe)) return null;

            bool isJdk = System.IO.File.Exists(
                System.IO.Path.Combine(root, "bin", "javac.exe"));

            string versionStr = ReadJavaVersionString(root);
            int major = GetMajorFromVersionString(versionStr);
            if (major <= 0) return null;

            bool is64 = ReadJavaIs64Bit(root);

            string title = "Java " + (string.IsNullOrEmpty(versionStr)
                ? major.ToString() : versionStr);

            string source = isImported
                ? LanguageManager.Get("Settings.Java.Source.Imported")
                : LanguageManager.Get("Settings.Java.Source.Scanned");

            string arch = is64
                ? LanguageManager.Get("Settings.Java.Arch.x64")
                : LanguageManager.Get("Settings.Java.Arch.x86");

            return new JavaItem
            {
                Title = title,
                Path = root,
                Tag = isJdk ? "JDK" : "JRE",
                MetaLine = arch + " · " + source,
                Major = major,
                IsImported = isImported,
            };
        }

        private static string ReadJavaVersionString(string root)
        {
            string releaseFile = System.IO.Path.Combine(root, "release");
            if (!System.IO.File.Exists(releaseFile)) return null;
            try
            {
                foreach (var line in System.IO.File.ReadAllLines(releaseFile))
                {
                    if (line.StartsWith("JAVA_VERSION=", StringComparison.OrdinalIgnoreCase))
                        return line.Substring("JAVA_VERSION=".Length).Trim('"', ' ');
                }
            }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Forms/SettingsView.xaml.cs:1299");
 }
            return null;
        }

        private static bool ReadJavaIs64Bit(string root)
        {
            string releaseFile = System.IO.Path.Combine(root, "release");
            if (System.IO.File.Exists(releaseFile))
            {
                try
                {
                    foreach (var line in System.IO.File.ReadAllLines(releaseFile))
                    {
                        if (line.StartsWith("OS_ARCH=", StringComparison.OrdinalIgnoreCase))
                        {
                            string arch = line.Substring("OS_ARCH=".Length).Trim('"', ' ');
                            if (arch.Equals("amd64", StringComparison.OrdinalIgnoreCase) ||
                                arch.Equals("x86_64", StringComparison.OrdinalIgnoreCase) ||
                                arch.Equals("aarch64", StringComparison.OrdinalIgnoreCase))
                                return true;
                            if (arch.Equals("x86", StringComparison.OrdinalIgnoreCase) ||
                                arch.Equals("i386", StringComparison.OrdinalIgnoreCase) ||
                                arch.Equals("arm", StringComparison.OrdinalIgnoreCase))
                                return false;
                        }
                    }
                }
                catch (Exception __jclEx) {
                    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Forms/SettingsView.xaml.cs:1326");
 }
            }
            return Environment.Is64BitOperatingSystem;
        }

        private static int GetMajorFromVersionString(string version)
        {
            if (string.IsNullOrEmpty(version)) return 0;
            var m = System.Text.RegularExpressions.Regex.Match(version, @"^(\d+)");
            if (!m.Success) return 0;
            int major = int.Parse(m.Groups[1].Value);
            if (major == 1 && version.StartsWith("1."))
            {
                var m2 = System.Text.RegularExpressions.Regex.Match(version, @"^1\.(\d+)");
                if (m2.Success) return int.Parse(m2.Groups[1].Value);
            }
            return major;
        }

        // ============================================================
        //   Settings.json 读写（只碰根键 Java 数组，其余键原样保留）
        // ============================================================
        private static List<string> LoadImportedJavaPaths()
        {
            try { return SettingsManager.GetJavaPaths(); }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Forms/SettingsView.xaml.cs:1351");
 return new List<string>(); }
        }

        private static void SaveImportedJavaPaths(List<string> paths)
        {
            SettingsManager.SetJavaPaths(paths);
        }

        // ============================================================
        //   导入 / 移除
        // ============================================================

        private void ImportJava_Click(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            string root;
            using (var dlg = new System.Windows.Forms.FolderBrowserDialog())
            {
                dlg.Description = "选择 Java 安装目录（包含 bin\\java.exe 和 bin\\javaw.exe）";
                dlg.ShowNewFolderButton = false;
                if (dlg.ShowDialog() != System.Windows.Forms.DialogResult.OK)
                    return;
                root = dlg.SelectedPath.TrimEnd('\\');
            }

            string javaExe = System.IO.Path.Combine(root, "bin", "java.exe");
            string javawExe = System.IO.Path.Combine(root, "bin", "javaw.exe");
            if (!System.IO.File.Exists(javaExe) || !System.IO.File.Exists(javawExe))
            {
                EmbeddedDialogHost.ShowMessage("导入失败",
                    "所选目录不是有效的 Java 根目录\n（缺少 bin\\java.exe 或 bin\\javaw.exe）。");
                return;
            }

            var paths = LoadImportedJavaPaths();
            if (paths.Any(p => string.Equals(p.TrimEnd('\\'), root,
                StringComparison.OrdinalIgnoreCase)))
            {
                EmbeddedDialogHost.ShowMessage("提示", "该 Java 已导入。");
                return;
            }

            paths.Add(root);
            SaveImportedJavaPaths(paths);

            RefreshJavaList();
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Forms/SettingsView.xaml.cs:1401 ImportJava_Click");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Forms/SettingsView.xaml.cs:1401 ImportJava_Click");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Forms/SettingsView.xaml.cs:1401 ImportJava_Click");
        }
    }
}

        private void RemoveJava_Click(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            var btn = sender as Button;
            var item = btn != null ? btn.Tag as JavaItem : null;
            if (item == null || item.IsAuto) return;

            if (!item.IsImported)
            {
                EmbeddedDialogHost.ShowMessage("提示",
                    "这是自动扫描到的 Java，无法从导入列表中移除。\n" +
                    "如需排除，请卸载对应 Java 或清理其注册表项。");
                return;
            }

            var paths = LoadImportedJavaPaths();
            paths.RemoveAll(p => string.Equals(p.TrimEnd('\\'), item.Path,
                StringComparison.OrdinalIgnoreCase));
            SaveImportedJavaPaths(paths);
            RefreshJavaList();
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Forms/SettingsView.xaml.cs:1436 RemoveJava_Click");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Forms/SettingsView.xaml.cs:1436 RemoveJava_Click");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Forms/SettingsView.xaml.cs:1436 RemoveJava_Click");
        }
    }
}

        // ============================================================
        //   写入注册表（三按钮决策 + 提权副本）
        // ============================================================

        private async void RegisterJava_Click(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            var btn = sender as Button;
            var item = btn != null ? btn.Tag as JavaItem : null;
            if (item == null || item.IsAuto) return;

            string javaHome = item.Path;

            // 已经是管理员 → 直接写 HKLM
            if (IsRunAsAdmin())
            {
                await WriteRegistryAsync(javaHome, forCurrentUser: false, btn: btn);
                return;
            }

            // 非管理员 → 三按钮询问
            string choice = EmbeddedDialogHost.ShowThreeWay(
                LanguageManager.Get("Settings.Java.RegisterTitle"),
                LanguageManager.Get("Settings.Java.RegisterNeedAdmin"),
                LanguageManager.Get("Settings.Java.RegisterElevatedButton"),
                LanguageManager.Get("Settings.Java.RegisterUserButton"),
                LanguageManager.Get("Dialog.Cancel"));

            switch (choice)
            {
                case "primary":
                    TryLaunchElevatedRegistration(javaHome);
                    break;

                case "secondary":
                    await WriteRegistryAsync(javaHome, forCurrentUser: true, btn: btn);
                    break;

                default:
                    return;
            }
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Forms/SettingsView.xaml.cs:1461 RegisterJava_Click");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Forms/SettingsView.xaml.cs:1461 RegisterJava_Click");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Forms/SettingsView.xaml.cs:1461 RegisterJava_Click");
        }
    }
}

        private async System.Threading.Tasks.Task WriteRegistryAsync(
            string javaHome, bool forCurrentUser, Button btn)
        {
            string title = LanguageManager.Get("Settings.Java.RegisterTitle");
            if (btn != null) btn.IsEnabled = false;

            string regPath = null;
            Exception error = null;

            try
            {
                await System.Threading.Tasks.Task.Run(() =>
                {
                    try
                    {
                        regPath = Java.Install_Java.JavaRegistryRegistrar.Register(
                            javaHome, forCurrentUser);
                    }
                    catch (Exception ex) {
                        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(ex, "Java/Forms/SettingsView.xaml.cs:1479");
 error = ex; }
                });

                if (error is UnauthorizedAccessException)
                {
                    EmbeddedDialogHost.ShowMessage(title,
                        LanguageManager.Get("Settings.Java.RegisterNeedAdmin"));
                }
                else if (error != null)
                {
                    EmbeddedDialogHost.ShowMessage(title,
                        string.Format(LanguageManager.Get("Settings.Java.RegisterFailed"),
                            error.Message));
                }
                else
                {
                    string key = forCurrentUser
                        ? "Settings.Java.RegisterSuccessUser"
                        : "Settings.Java.RegisterSuccess";
                    EmbeddedDialogHost.ShowMessage(title,
                        string.Format(LanguageManager.Get(key), regPath));
                }
            }
            finally
            {
                if (btn != null) btn.IsEnabled = true;
            }
        }

        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr hObject);

        private void RefreshAbout()
        {
            try
            {
                AboutAuthorText.Text = "Jerry-Play-MC";
                if (AboutAvatarBrush.ImageSource != null) return;
                string exe = System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName;
                using (var icon = System.Drawing.Icon.ExtractAssociatedIcon(exe))
                {
                    if (icon == null) return;
                    using (var bitmap = icon.ToBitmap())
                    {
                        IntPtr hBitmap = bitmap.GetHbitmap();
                        try
                        {
                            var source = System.Windows.Interop.Imaging.CreateBitmapSourceFromHBitmap(
                                hBitmap, IntPtr.Zero, Int32Rect.Empty,
                                System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
                            source.Freeze();
                            AboutAvatarBrush.ImageSource = source;
                        }
                        finally { DeleteObject(hBitmap); }
                    }
                }
            }
            catch (Exception ex)
            {
                App.AppLog.RecordCaught(ex, "SettingsView.RefreshAbout");
            }
        }

        private void OpenSourceCode_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "https://github.com/Jerry-Play-MC/Jerry-Craft-Launcher_WPF",
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                App.AppLog.RecordCaught(ex, "SettingsView.OpenSourceCode");
                EmbeddedDialogHost.ShowMessage("项目源代码", "无法打开默认浏览器：" + ex.Message);
            }
        }

        private void RefreshFeedbackPanel()
        {
            if (FeedbackTokenBox == null || FeedbackTitleBox == null || FeedbackBodyBox == null) return;
            if (!_feedbackTokenLoaded)
            {
                _feedbackTokenLoaded = true;
                FeedbackTokenBox.Password = FeedbackService.LoadToken();
            }
            if (string.IsNullOrWhiteSpace(FeedbackTitleBox.Text) && string.IsNullOrWhiteSpace(FeedbackBodyBox.Text))
                SelectFeedbackKind(_feedbackKind);
        }

        private void SelectFeedbackKind(string kind)
        {
            _feedbackKind = kind == "feature" ? "feature" : "bug";
            bool feature = _feedbackKind == "feature";
            if (FeedbackKindText != null)
                FeedbackKindText.Text = feature ? "当前类型：新功能建议（标签 enhancement）" : "当前类型：Bug 反馈（标签 bug）";
            if (FeedbackTitleBox != null) FeedbackTitleBox.Text = feature ? "[Feature] " : "[Bug] ";
            if (FeedbackBodyBox != null)
                FeedbackBodyBox.Text = feature ? FeedbackService.GetFeatureBodyTemplate() : FeedbackService.GetBugBodyTemplate();
            if (FeedbackStatusText != null) FeedbackStatusText.Text = "";
        }

        private void BugFeedback_Click(object sender, RoutedEventArgs e) { SelectFeedbackKind("bug"); }
        private void FeatureFeedback_Click(object sender, RoutedEventArgs e) { SelectFeedbackKind("feature"); }

        private async void SubmitFeedback_Click(object sender, RoutedEventArgs e)
        {
            string title = (FeedbackTitleBox.Text ?? "").Trim();
            string body = (FeedbackBodyBox.Text ?? "").Trim();
            string token = (FeedbackTokenBox.Password ?? "").Trim();
            if (string.IsNullOrEmpty(title)) { FeedbackStatusText.Text = "请填写标题"; return; }
            if (string.IsNullOrEmpty(body)) { FeedbackStatusText.Text = "请填写详细描述"; return; }
            if (string.IsNullOrEmpty(token)) { FeedbackStatusText.Text = "请先填写 GitHub Token（需要 public_repo 或 Issues 写权限）"; return; }
            SubmitFeedbackButton.IsEnabled = false;
            FeedbackStatusText.Foreground = System.Windows.Media.Brushes.Gray;
            FeedbackStatusText.Text = "正在调用 GitHub Issues API 提交...";
            try
            {
                FeedbackService.SaveToken(token);
                string url = await FeedbackService.SubmitIssueAsync(_feedbackKind, title, body, token);
                FeedbackStatusText.Foreground = System.Windows.Media.Brushes.ForestGreen;
                FeedbackStatusText.Text = "提交成功：" + url;
            }
            catch (Exception ex)
            {
                App.AppLog.recordLog(App.AppLog.LogLevel.Warn, "[Feedback] 提交失败: " + ex.Message);
                FeedbackStatusText.Foreground = System.Windows.Media.Brushes.IndianRed;
                FeedbackStatusText.Text = "提交失败：" + ex.Message;
            }
            finally { SubmitFeedbackButton.IsEnabled = true; }
        }

        private void ClearFeedbackToken_Click(object sender, RoutedEventArgs e)
        {
            FeedbackService.ClearToken();
            FeedbackTokenBox.Clear();
            _feedbackTokenLoaded = true;
            FeedbackStatusText.Foreground = System.Windows.Media.Brushes.Gray;
            FeedbackStatusText.Text = "已清除保存的 GitHub Token";
        }

        private static bool IsRunAsAdmin()
        {
            try
            {
                using (var identity = System.Security.Principal.WindowsIdentity.GetCurrent())
                {
                    var principal = new System.Security.Principal.WindowsPrincipal(identity);
                    return principal.IsInRole(
                        System.Security.Principal.WindowsBuiltInRole.Administrator);
                }
            }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Forms/SettingsView.xaml.cs:1519");
 return false; }
        }

        private static void TryLaunchElevatedRegistration(string javaHome)
        {
            try
            {
                string exe = System.Diagnostics.Process.GetCurrentProcess()
                    .MainModule.FileName;

                var psi = new System.Diagnostics.ProcessStartInfo
                {
                    FileName = exe,
                    Arguments = "--register-java \"" + javaHome + "\"",
                    UseShellExecute = true,
                    Verb = "runas",   // 触发 UAC
                };

                System.Diagnostics.Process.Start(psi);
            }
            catch (System.ComponentModel.Win32Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Forms/SettingsView.xaml.cs:1539");

                // 玩家在 UAC 对话框点了"否"——等同于取消
            }
            catch (Exception ex)
            {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(ex, "Java/Forms/SettingsView.xaml.cs:1543");

                EmbeddedDialogHost.ShowMessage(
                    LanguageManager.Get("Settings.Java.RegisterTitle"),
                    string.Format(
                        LanguageManager.Get("Settings.Java.RegisterFailed"), ex.Message));
            }
        }
    }
}
