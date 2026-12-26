using Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages;
using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Updater
{
    public partial class UpdateWindow : Window
    {
        private readonly UpdateInfo _info;
        private CancellationTokenSource _cts;
        private bool _updating;

        public UpdateWindow(UpdateInfo info)
        {
            InitializeComponent();
            _info = info;

            VersionText.Text = LanguageManager.Get("Settings.CurrentVersion")
                + App.Version + "  →  " + info.version;

            NotesText.Text = string.IsNullOrEmpty(info.notes) ? "—" : info.notes;
        }

        private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            if (!_updating) DragMove();
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Updates/UpdateWindow.xaml.cs:27 TitleBar_MouseLeftButtonDown");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Updates/UpdateWindow.xaml.cs:27 TitleBar_MouseLeftButtonDown");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Updates/UpdateWindow.xaml.cs:27 TitleBar_MouseLeftButtonDown");
        }
    }
}

        private async void Update_Click(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            if (_updating) return;
            _updating = true;

            UpdateButton.IsEnabled = false;
            CancelButton.IsEnabled = false;
            Progress.Visibility = Visibility.Visible;

            _cts = new CancellationTokenSource();

            try
            {
                StatusText.Text = LanguageManager.Get("Update.Downloading");

                var progress = new Progress<double>(p =>
                {
                    Progress.Value = p * 100;
                    StatusText.Text = string.Format(
                        LanguageManager.Get("ModVersions.Downloading"),
                        _info.version, (int)(p * 100), "", "");
                });

                string zipPath = await UpdateService.DownloadAsync(
                    _info, progress, _cts.Token);

                StatusText.Text = LanguageManager.Get("Update.Preparing");
                Progress.Value = 100;

                string targetDir = AppDomain.CurrentDomain.BaseDirectory;
                UpdateService.ApplyUpdateAndRestart(zipPath, targetDir);

                StatusText.Text = LanguageManager.Get("Update.Restarting");

                await Task.Delay(500);
                Application.Current.Shutdown();
            }
            catch (OperationCanceledException __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Updates/UpdateWindow.xaml.cs:69");

                StatusText.Text = LanguageManager.Get("Update.Cancelled");
                ResetButtons();
            }
            catch (Exception ex)
            {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(ex, "Updates/UpdateWindow.xaml.cs:74");

                StatusText.Text = LanguageManager.Get("Update.Failed");
                EmbeddedDialogHost.ShowMessage(
                    LanguageManager.Get("Update.Failed"),
                    ex.Message);
                ResetButtons();
            }
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Updates/UpdateWindow.xaml.cs:32 Update_Click");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Updates/UpdateWindow.xaml.cs:32 Update_Click");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Updates/UpdateWindow.xaml.cs:32 Update_Click");
        }
    }
}

        private void ResetButtons()
        {
            _updating = false;
            UpdateButton.IsEnabled = true;
            CancelButton.IsEnabled = true;
            Progress.Visibility = Visibility.Collapsed;
            Progress.Value = 0;
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            if (_updating)
            {
                if (_cts != null) _cts.Cancel();
                return;
            }
            Close();
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Updates/UpdateWindow.xaml.cs:96 Cancel_Click");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Updates/UpdateWindow.xaml.cs:96 Cancel_Click");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Updates/UpdateWindow.xaml.cs:96 Cancel_Click");
        }
    }
}

        private void Close_Click(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            if (_updating) return;
            Close();
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Updates/UpdateWindow.xaml.cs:106 Close_Click");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Updates/UpdateWindow.xaml.cs:106 Close_Click");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Updates/UpdateWindow.xaml.cs:106 Close_Click");
        }
    }
}
    }
}