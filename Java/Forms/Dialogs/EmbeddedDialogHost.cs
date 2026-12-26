using Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages;
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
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

        private static readonly Color BackdropColor = Color.FromArgb(0x66, 0, 0, 0);

        /// <summary>由 MainWindow 在构造时注入遮罩层。</summary>
        public static void Initialize(Panel host)
        {
            _host = host;
            if (_host != null)
            {
                _host.Background = new SolidColorBrush(BackdropColor);
                _host.Visibility = Visibility.Collapsed;
            }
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
            bool firstDialog = _host.Children.Count == 0;

            // 入场准备：从略小 + 透明开始，关闭时再做淡出 + 缩小
            dialog.RenderTransformOrigin = new Point(0.5, 0.5);
            var scale = new ScaleTransform(0.94, 0.94);
            dialog.RenderTransform = scale;
            dialog.Opacity = 0;

            bool exitStarted = false;

            dialog.Closed += (s, e) =>
            {
                result = dialog.Result;
                if (exitStarted) return;
                exitStarted = true;

                PlayExitAnimation(dialog, _host.Children.Count <= 1,
                    () => frame.Continue = false);
            };

            _host.Children.Add(dialog);
            _host.Visibility = Visibility.Visible;

            PlayEnterAnimation(dialog, firstDialog);

            try
            {
                // 嵌套消息循环：调用方代码停在这里，直到退出动画播放完
                Dispatcher.PushFrame(frame);
            }
            finally
            {
                _host.Children.Remove(dialog);
                if (_host.Children.Count == 0)
                {
                    _host.Visibility = Visibility.Collapsed;
                    ResetHostBackground();
                }
            }

            return result;
        }

        private static void PlayEnterAnimation(EmbeddedDialog dialog, bool fadeBackdrop)
        {
            try
            {
                var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
                var duration = TimeSpan.FromMilliseconds(160);

                dialog.BeginAnimation(UIElement.OpacityProperty,
                    new DoubleAnimation(0, 1, duration) { EasingFunction = ease });

                var scale = dialog.RenderTransform as ScaleTransform;
                if (scale != null)
                {
                    scale.BeginAnimation(ScaleTransform.ScaleXProperty,
                        new DoubleAnimation(0.94, 1, duration) { EasingFunction = ease });
                    scale.BeginAnimation(ScaleTransform.ScaleYProperty,
                        new DoubleAnimation(0.94, 1, duration) { EasingFunction = ease });
                }

                if (fadeBackdrop)
                {
                    var brush = _host.Background as SolidColorBrush;
                    if (brush != null)
                    {
                        brush.BeginAnimation(SolidColorBrush.ColorProperty,
                            new ColorAnimation(Color.FromArgb(0, 0, 0, 0), BackdropColor, duration)
                            { EasingFunction = ease });
                    }
                }
            }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Forms/Dialogs/EmbeddedDialogHost.cs:132");
 }
        }

        private static void PlayExitAnimation(EmbeddedDialog dialog, bool fadeBackdrop, Action completed)
        {
            bool done = false;
            Action finish = () =>
            {
                if (done) return;
                done = true;
                try { completed(); } catch (Exception __jclEx) {
    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Forms/Dialogs/EmbeddedDialogHost.cs:142");
 }
            };

            try
            {
                var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
                var duration = TimeSpan.FromMilliseconds(120);

                var fade = new DoubleAnimation(dialog.Opacity, 0, duration) { EasingFunction = ease };
                fade.Completed += (s, e) => finish();
                dialog.BeginAnimation(UIElement.OpacityProperty, fade);

                var scale = dialog.RenderTransform as ScaleTransform;
                if (scale != null)
                {
                    scale.BeginAnimation(ScaleTransform.ScaleXProperty,
                        new DoubleAnimation(scale.ScaleX, 0.96, duration) { EasingFunction = ease });
                    scale.BeginAnimation(ScaleTransform.ScaleYProperty,
                        new DoubleAnimation(scale.ScaleY, 0.96, duration) { EasingFunction = ease });
                }

                if (fadeBackdrop)
                {
                    var brush = _host.Background as SolidColorBrush;
                    if (brush != null)
                    {
                        brush.BeginAnimation(SolidColorBrush.ColorProperty,
                            new ColorAnimation(brush.Color, Color.FromArgb(0, 0, 0, 0), duration)
                            { EasingFunction = ease });
                    }
                }

                // 安全兜底：万一动画 Completed 未触发，也不能把调用方卡死
                var timer = new DispatcherTimer(DispatcherPriority.Background)
                {
                    Interval = TimeSpan.FromMilliseconds(350),
                };
                timer.Tick += (s, e) =>
                {
                    timer.Stop();
                    finish();
                };
                timer.Start();
            }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Forms/Dialogs/EmbeddedDialogHost.cs:186");

                finish();
            }
        }

        private static void ResetHostBackground()
        {
            try
            {
                var brush = _host.Background as SolidColorBrush;
                if (brush != null)
                {
                    brush.BeginAnimation(SolidColorBrush.ColorProperty, null);
                    brush.Color = BackdropColor;
                }
            }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Forms/Dialogs/EmbeddedDialogHost.cs:203");
 }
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

        /// <summary>确认框，可自定义「确定 / 取消」按钮上的文字。</summary>
        public static bool Confirm(string title, string message, string okText, string cancelText)
        {
            if (_host == null)
                return MessageBox.Show(message, title, MessageBoxButton.YesNo,
                                       MessageBoxImage.Question) == MessageBoxResult.Yes;

            return ShowContent(title, CreateMessageBody(message),
                string.IsNullOrEmpty(okText) ? null : okText,
                string.IsNullOrEmpty(cancelText) ? null : cancelText,
                showCancel: true) == true;
        }

        /// <summary>
        /// 三选一对话框：返回 "primary"（主按钮）/ "secondary"（次按钮）/ "cancel"（取消或无法显示）。
        /// 按钮顺序：次按钮、取消、主按钮。
        /// </summary>
        public static string ShowThreeWay(string title, string message,
            string primaryText, string secondaryText, string cancelText)
        {
            if (_host == null) return "cancel";

            var dialog = new EmbeddedDialog
            {
                Title = title,
                Body = CreateMessageBody(message),
                ShowCancel = true,
                OkText = primaryText,
                CancelText = cancelText,
            };
            dialog.ShowSecondaryButton(secondaryText);

            Show(dialog);
            return string.IsNullOrEmpty(dialog.Choice) ? "cancel" : dialog.Choice;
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
