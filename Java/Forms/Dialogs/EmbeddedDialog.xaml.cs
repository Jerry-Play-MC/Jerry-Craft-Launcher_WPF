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
            Close(true);
        }

        private void Secondary_Click(object sender, RoutedEventArgs e)
        {
            CloseChoice("secondary");
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            CloseChoice("cancel");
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
