using Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages;
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    /// <summary>
    /// 内嵌 MessageBox 的宿主。
    ///
    /// MainWindow 里放了一层全屏半透明遮罩（DialogLayer），任何类都可以调用：
    ///   EmbeddedDialogHost.ShowMessage("标题", "内容");
    ///   if (EmbeddedDialogHost.Confirm("标题", "确定吗？")) { ... }
    ///   EmbeddedDialogHost.ShowContent("标题", 任意 UIElement, "确定", "取消");
    /// 以后要把系统 MessageBox 换成内嵌版，只需把这些调用替换成这里的静态方法。
    /// </summary>
    public static class EmbeddedDialogHost
    {
        private static Panel _host;

        /// <summary>由 MainWindow 在构造时注入遮罩层。</summary>
        public static void Initialize(Panel host)
        {
            _host = host;
            if (_host != null)
                _host.Visibility = Visibility.Collapsed;
        }

        /// <summary>是否已经可以弹出内嵌对话框。</summary>
        public static bool IsReady
        {
            get { return _host != null; }
        }

        /// <summary>弹出对话框并阻塞到用户关闭；返回 true=确定，false=取消。</summary>
        public static bool? Show(EmbeddedDialog dialog)
        {
            if (dialog == null) return null;
            if (_host == null) return null;

            // 只能从 UI 线程弹（嵌套消息循环依赖当前 Dispatcher）
            if (!_host.Dispatcher.CheckAccess())
            {
                App.AppLog.recordLog(App.AppLog.LogLevel.Warn,
                    "[Dialog] 非 UI 线程调用 EmbeddedDialogHost，已忽略");
                return null;
            }

            bool? result = null;
            var frame = new DispatcherFrame();

            dialog.Closed += (s, e) =>
            {
                result = dialog.Result;
                frame.Continue = false;
            };

            _host.Children.Add(dialog);
            _host.Visibility = Visibility.Visible;

            try
            {
                // 嵌套消息循环：调用方代码停在这里，直到对话框关闭
                Dispatcher.PushFrame(frame);
            }
            finally
            {
                _host.Children.Remove(dialog);
                if (_host.Children.Count == 0)
                    _host.Visibility = Visibility.Collapsed;
            }

            return result;
        }

        /// <summary>通用弹窗：内容可以是任意 UIElement（多个控件也行）。</summary>
        public static bool? ShowContent(string title, UIElement content,
            string okText = null, string cancelText = null,
            bool showCancel = true, bool okEnabled = true)
        {
            if (_host == null) return null;

            var dialog = new EmbeddedDialog
            {
                Title = title,
                Body = content,
                ShowCancel = showCancel,
                OkEnabled = okEnabled,
            };

            if (!string.IsNullOrEmpty(okText)) dialog.OkText = okText;
            if (!string.IsNullOrEmpty(cancelText)) dialog.CancelText = cancelText;

            return Show(dialog);
        }

        /// <summary>纯文字提示（只有一个确定按钮）。没初始化时退回系统 MessageBox。</summary>
        public static void ShowMessage(string title, string message)
        {
            if (_host == null)
            {
                MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            ShowContent(title, CreateMessageBody(message), showCancel: false);
        }

        /// <summary>确认框；返回 true 表示用户点了确定。</summary>
        public static bool Confirm(string title, string message)
        {
            if (_host == null)
                return MessageBox.Show(message, title, MessageBoxButton.YesNo,
                                       MessageBoxImage.Question) == MessageBoxResult.Yes;

            return ShowContent(title, CreateMessageBody(message), showCancel: true) == true;
        }

        private static TextBlock CreateMessageBody(string message)
        {
            return new TextBlock
            {
                Text = message ?? "",
                TextWrapping = TextWrapping.Wrap,
                FontSize = 12,
                LineHeight = 20,
                Foreground = new SolidColorBrush(Color.FromRgb(0x44, 0x44, 0x44)),
                MaxWidth = 380,
            };
        }
    }
}
