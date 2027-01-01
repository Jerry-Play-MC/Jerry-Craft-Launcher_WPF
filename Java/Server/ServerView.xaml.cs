using Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    public partial class ServerView : UserControl
    {
        private static ServerScanner _scanner;

        public ServerView()
        {
            InitializeComponent();
            Loaded += ServerView_Loaded;
            Unloaded += ServerView_Unloaded;
        }

        private void ServerView_Loaded(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            if (_scanner == null)
            {
                _scanner = new ServerScanner();
                _scanner.Start();
            }

            _scanner.ServersChanged -= OnServersChanged;
            _scanner.ServersChanged += OnServersChanged;

            OnServersChanged(_scanner.Current);
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Server/ServerView.xaml.cs:24 ServerView_Loaded");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Server/ServerView.xaml.cs:24 ServerView_Loaded");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Server/ServerView.xaml.cs:24 ServerView_Loaded");
        }
    }
}

        private void ServerView_Unloaded(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            if (_scanner != null)
                _scanner.ServersChanged -= OnServersChanged;
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Server/ServerView.xaml.cs:38 ServerView_Unloaded");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Server/ServerView.xaml.cs:38 ServerView_Unloaded");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Server/ServerView.xaml.cs:38 ServerView_Unloaded");
        }
    }
}

        private void OnServersChanged(List<ServerInfo> servers)
        {
            Dispatcher.Invoke(() =>
            {
                ServerListBox.ItemsSource = null;
                ServerListBox.ItemsSource = servers;

                EmptyHint.Visibility = servers.Count == 0
                    ? Visibility.Visible
                    : Visibility.Collapsed;
            });
        }

        private void Refresh_Click(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            _scanner?.Stop();
            _scanner?.Start();
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Server/ServerView.xaml.cs:57 Refresh_Click");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Server/ServerView.xaml.cs:57 Refresh_Click");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Server/ServerView.xaml.cs:57 Refresh_Click");
        }
    }
}

        private void OpenFolder_Click(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Server");
            if (!Directory.Exists(path)) Directory.CreateDirectory(path);

            Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Server/ServerView.xaml.cs:63 OpenFolder_Click");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Server/ServerView.xaml.cs:63 OpenFolder_Click");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Server/ServerView.xaml.cs:63 OpenFolder_Click");
        }
    }
}

        private void InstallServer_Click(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            if (ServerInstallPanel == null) return;
            ServerInstallPanel.Visibility = Visibility.Visible;
            UiTransition.Play(ServerInstallPanel);
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Server/ServerView.xaml.cs:71 InstallServer_Click");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Server/ServerView.xaml.cs:71 InstallServer_Click");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Server/ServerView.xaml.cs:71 InstallServer_Click");
        }
    }
}

        private void CoreInstall_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (ServerCorePanel == null) return;
                var servers = _scanner != null ? _scanner.Current : null;
                var selected = ServerListBox.SelectedItem as ServerInfo;
                ServerCorePanel.Open(servers, selected);
            }
            catch (Exception ex)
            {
                App.AppLog.RecordCaught(ex, "ServerView.CoreInstall_Click");
                EmbeddedDialogHost.ShowMessage(
                    LanguageManager.Get("ServerCore.Title"),
                    ex.Message);
            }
        }

        private void ServerCorePanel_BackRequested(object sender, EventArgs e)
        {
            if (ServerCorePanel != null)
                ServerCorePanel.Visibility = Visibility.Collapsed;
        }

        private void ServerCorePanel_CorePlaced(object sender, EventArgs e)
        {
            _scanner?.Stop();
            _scanner?.Start();
        }

        private void ServerInstallPanel_BackRequested(object sender, EventArgs e)
        {
            if (ServerInstallPanel != null)
                ServerInstallPanel.Visibility = Visibility.Collapsed;
        }

        private void ServerInstallPanel_InstallFinished(object sender, EventArgs e)
        {
            // 安装任务跑完后刷新服务端列表
            _scanner?.Stop();
            _scanner?.Start();
        }

        private ServerInfo GetServerFromButton(object sender)
        {
            var btn = sender as Button;
            if (btn == null) return null;
            return btn.DataContext as ServerInfo;
        }

        private void ServerStart_Click(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            var info = GetServerFromButton(sender);
            if (info == null) return;
            _ = StartServerAsync(info);
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Server/ServerView.xaml.cs:98 ServerStart_Click");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Server/ServerView.xaml.cs:98 ServerStart_Click");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Server/ServerView.xaml.cs:98 ServerStart_Click");
        }
    }
}

        private async Task StartServerAsync(ServerInfo info)
        {
            if (info.IsRunning)
            {
                LanguageManager.ShowInfo("Server.Running", info.Name);
                return;
            }

            try
            {
                var status = ServerLauncher.CheckEula(info.FolderPath);
                if (status == ServerEulaStatus.NeedAccept)
                {
                    if (!AskAcceptEula(info.Name)) return;
                    ServerLauncher.WriteEulaTrue(info.FolderPath);
                }

                var result = await Task.Run(() =>
                    ServerLauncher.StartServer(
                        info.FolderPath, App.Config.JavaBaseDir,
                        progress => ReportProgress(info, progress)));

                if (result == ServerStartResult.NeedEula)
                {
                    if (!AskAcceptEula(info.Name)) return;
                    ServerLauncher.WriteEulaTrue(info.FolderPath);

                    await Task.Run(() =>
                        ServerLauncher.StartServer(
                            info.FolderPath, App.Config.JavaBaseDir,
                            progress => ReportProgress(info, progress)));
                }
            }
            catch (Exception ex)
            {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(ex, "Java/Server/ServerView.xaml.cs:138");

                LanguageManager.ShowError("Server.StartFailed", ex.Message);
            }
        }

        private void ReportProgress(ServerInfo info, ServerStartProgress progress)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                info.Status = progress.Message;

                switch (progress.Phase)
                {
                    case ServerStartPhase.Detecting:
                    case ServerStartPhase.Starting:
                    case ServerStartPhase.Running:
                        info.IsRunning = true;
                        break;

                    case ServerStartPhase.Stopped:
                    case ServerStartPhase.Failed:
                        info.IsRunning = false;

                        var timer = new DispatcherTimer
                        {
                            Interval = TimeSpan.FromSeconds(3)
                        };
                        timer.Tick += (s, e) =>
                        {
                            timer.Stop();
                            if (!info.IsRunning) info.Status = "";
                        };
                        timer.Start();
                        break;
                }
            }));
        }

        private void ServerSettings_Click(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            var info = GetServerFromButton(sender);
            if (info == null) return;

            var win = new ServerSettingsWindow(info)
            {
                Owner = Window.GetWindow(this)
            };
            win.ShowDialog();

            _scanner?.Stop();
            _scanner?.Start();
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Server/ServerView.xaml.cs:179 ServerSettings_Click");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Server/ServerView.xaml.cs:179 ServerSettings_Click");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Server/ServerView.xaml.cs:179 ServerSettings_Click");
        }
    }
}

        private void ServerDelete_Click(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            var info = GetServerFromButton(sender);
            if (info == null) return;

            if (info.IsRunning)
            {
                LanguageManager.ShowWarning("Server.DeleteRunning", info.Name);
                return;
            }

            if (!LanguageManager.ConfirmWarning("Server.DeleteConfirm",
                    info.Name, info.FolderPath))
                return;

            try
            {
                Directory.Delete(info.FolderPath, true);
                _scanner?.Stop();
                _scanner?.Start();
            }
            catch (Exception ex)
            {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(ex, "Java/Server/ServerView.xaml.cs:213");

                LanguageManager.ShowError("Server.DeleteFailed", ex.Message);
            }
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Server/ServerView.xaml.cs:194 ServerDelete_Click");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Server/ServerView.xaml.cs:194 ServerDelete_Click");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Server/ServerView.xaml.cs:194 ServerDelete_Click");
        }
    }
}

        private bool AskAcceptEula(string serverName)
        {
            return LanguageManager.ConfirmWarningWithButtons("Server.EulaPrompt",
                LanguageManager.Get("Server.EulaAcceptButton"),
                LanguageManager.Get("Dialog.Cancel"),
                serverName);
        }
    }
}
