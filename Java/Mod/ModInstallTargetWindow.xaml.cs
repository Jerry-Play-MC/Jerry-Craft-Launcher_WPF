using Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    public partial class ModInstallTargetWindow : Window
    {
        public LocalVersionInfo SelectedVersion { get; private set; }

        public ModInstallTargetWindow(List<LocalVersionInfo> versions, ModVersion modVersion)
        {
            InitializeComponent();

            TargetList.ItemsSource = versions;
            if (versions != null && versions.Count > 0)
                TargetList.SelectedIndex = 0;

            string gameReq = modVersion != null && modVersion.GameVersions != null
                && modVersion.GameVersions.Count > 0
                ? string.Join(" / ", modVersion.GameVersions.ToArray())
                : LanguageManager.Get("Common.Any");

            string loaderReq = modVersion != null && modVersion.Loaders != null
                && modVersion.Loaders.Count > 0
                ? string.Join(" / ", modVersion.Loaders.ToArray())
                : LanguageManager.Get("Common.Any");

            RequirementText.Text = string.Format(
                LanguageManager.Get("ModInstallTarget.Requirements"), gameReq, loaderReq);
        }

        private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            DragMove();
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Mod/ModInstallTargetWindow.xaml.cs:35 TitleBar_MouseLeftButtonDown");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Mod/ModInstallTargetWindow.xaml.cs:35 TitleBar_MouseLeftButtonDown");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Mod/ModInstallTargetWindow.xaml.cs:35 TitleBar_MouseLeftButtonDown");
        }
    }
}

        private void TargetList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            Install_Click(sender, e);
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Mod/ModInstallTargetWindow.xaml.cs:40 TargetList_MouseDoubleClick");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Mod/ModInstallTargetWindow.xaml.cs:40 TargetList_MouseDoubleClick");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Mod/ModInstallTargetWindow.xaml.cs:40 TargetList_MouseDoubleClick");
        }
    }
}

        private void Install_Click(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            var sel = TargetList.SelectedItem as LocalVersionInfo;
            if (sel == null)
            {
                LanguageManager.ShowInfo("ModInstallTarget.SelectOne");
                return;
            }

            SelectedVersion = sel;
            DialogResult = true;
            Close();
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Mod/ModInstallTargetWindow.xaml.cs:45 Install_Click");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Mod/ModInstallTargetWindow.xaml.cs:45 Install_Click");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Mod/ModInstallTargetWindow.xaml.cs:45 Install_Click");
        }
    }
}

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            DialogResult = false;
            Close();
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Mod/ModInstallTargetWindow.xaml.cs:59 Cancel_Click");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Mod/ModInstallTargetWindow.xaml.cs:59 Cancel_Click");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Mod/ModInstallTargetWindow.xaml.cs:59 Cancel_Click");
        }
    }
}

        private void Close_Click(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            DialogResult = false;
            Close();
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Mod/ModInstallTargetWindow.xaml.cs:65 Close_Click");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Mod/ModInstallTargetWindow.xaml.cs:65 Close_Click");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Mod/ModInstallTargetWindow.xaml.cs:65 Close_Click");
        }
    }
}
    }
}