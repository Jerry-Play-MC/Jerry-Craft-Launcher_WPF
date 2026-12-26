using Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages;
using System;
using System.Windows;
using System.Windows.Controls;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    /// <summary>
    /// 内嵌 MessageBox 的"外壳"：标题 + 任意内容 + 确定/取消。
    /// 不直接使用，统一通过 <see cref="EmbeddedDialogHost"/> 弹出，
    /// 这样以后要把系统 MessageBox 换成内嵌版，只要改调用处即可。
    /// </summary>
    public partial class EmbeddedDialog : UserControl
    {
        /// <summary>对话框关闭时触发（确定和取消都会触发）。</summary>
        public event EventHandler Closed;

        /// <summary>true = 确定，false = 取消（对话框被宿主直接移除时保持 null）。</summary>
        public bool? Result { get; private set; }

        /// <summary>三按钮模式的选项："primary" / "secondary" / "cancel"。</summary>
        public string Choice { get; private set; }

        public EmbeddedDialog()
        {
            InitializeComponent();

            OkButton.Content = LanguageManager.Get("Dialog.Ok");
            CancelButton.Content = LanguageManager.Get("Dialog.Cancel");
        }

        public string Title
        {
            get { return TitleText.Text; }
            set { TitleText.Text = value; }
        }

        /// <summary>放多控件：任意 UIElement 都可以塞进来。</summary>
        public UIElement Body
        {
            get { return BodyHost.Content as UIElement; }
            set { BodyHost.Content = value; }
        }

        public bool ShowCancel
        {
            get { return CancelButton.Visibility == Visibility.Visible; }
            set { CancelButton.Visibility = value ? Visibility.Visible : Visibility.Collapsed; }
        }

        public bool OkEnabled
        {
            get { return OkButton.IsEnabled; }
            set { OkButton.IsEnabled = value; }
        }

        public string OkText
        {
            set { if (!string.IsNullOrEmpty(value)) OkButton.Content = value; }
        }

        public string CancelText
        {
            set { if (!string.IsNullOrEmpty(value)) CancelButton.Content = value; }
        }

        /// <summary>显示第二个操作按钮（三选一模式用），放在取消按钮左侧。</summary>
        public void ShowSecondaryButton(string text)
        {
            if (!string.IsNullOrEmpty(text)) SecondaryButton.Content = text;
            SecondaryButton.Visibility = Visibility.Visible;
        }

        private void Ok_Click(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            Close(true);
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Forms/Dialogs/EmbeddedDialog.xaml.cs:74 Ok_Click");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Forms/Dialogs/EmbeddedDialog.xaml.cs:74 Ok_Click");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Forms/Dialogs/EmbeddedDialog.xaml.cs:74 Ok_Click");
        }
    }
}

        private void Secondary_Click(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            CloseChoice("secondary");
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Forms/Dialogs/EmbeddedDialog.xaml.cs:79 Secondary_Click");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Forms/Dialogs/EmbeddedDialog.xaml.cs:79 Secondary_Click");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Forms/Dialogs/EmbeddedDialog.xaml.cs:79 Secondary_Click");
        }
    }
}

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            CloseChoice("cancel");
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Forms/Dialogs/EmbeddedDialog.xaml.cs:84 Cancel_Click");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Forms/Dialogs/EmbeddedDialog.xaml.cs:84 Cancel_Click");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Forms/Dialogs/EmbeddedDialog.xaml.cs:84 Cancel_Click");
        }
    }
}

        private void Close(bool result)
        {
            Result = result;
            Choice = result ? "primary" : "cancel";
            NotifyClosed();
        }

        private void CloseChoice(string choice)
        {
            Choice = choice;
            if (choice == "primary") Result = true;
            else if (choice == "cancel") Result = false;
            NotifyClosed();
        }

        private void NotifyClosed()
        {
            var handler = Closed;
            if (handler != null) handler(this, EventArgs.Empty);
        }
    }
}
