using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    public partial class MainWindow : Window
    {
        private bool _wasMinimized = false;
        private bool _firstShown = false;
        private bool _navLocked;
        private bool _workAreaMaximized;
        private double _restoreLeft, _restoreTop, _restoreWidth, _restoreHeight;

        /// <summary>当前主窗口（更新任务需要锁导航时用）。</summary>
        public static MainWindow Current { get; private set; }

        private const double CornerRadiusValue = 10;

        private readonly LaunchView _launchView = new LaunchView();
        private readonly DownloadView _downloadView = new DownloadView();
        private readonly ServerView _serverView = new ServerView();
        private readonly SettingsView _settingsView = new SettingsView();
        private readonly ToolboxView _toolboxView = new ToolboxView();
        private readonly OnlineView _onlineView = new OnlineView();
        private readonly TaskView _taskView = new TaskView();

        public MainWindow()
        {
            InitializeComponent();

            Current = this;
            MainContent.Content = _launchView;

            // 内嵌 MessageBox 的宿主：全窗口遮罩层
            EmbeddedDialogHost.Initialize(DialogLayer);

            ContentRendered += MainWindow_ContentRendered;
        }

        /// <summary>
        /// 锁定到任务页：只能看任务页，顶部导航全部禁用。
        /// 用于“下载更新包并应用更新”这类不允许中途切走的流程。
        /// </summary>
        public void LockToTasks()
        {
            _navLocked = true;

            if (TasksNavButton != null)
                TasksNavButton.IsChecked = true;

            if (TopNavPanel != null)
            {
                foreach (var child in TopNavPanel.Children)
                {
                    var rb = child as RadioButton;
                    if (rb != null && !ReferenceEquals(rb, TasksNavButton))
                        rb.IsEnabled = false;
                }
            }
        }

        /// <summary>解除任务页锁定（更新失败/取消时调用）。</summary>
        public void UnlockNavigation()
        {
            _navLocked = false;

            if (TopNavPanel != null)
            {
                foreach (var child in TopNavPanel.Children)
                {
                    var rb = child as RadioButton;
                    if (rb != null)
                        rb.IsEnabled = true;
                }
            }
        }

        private void RootGrid_SizeChanged(object sender, SizeChangedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            RootGrid.Clip = new RectangleGeometry(
                new Rect(0, 0, RootGrid.ActualWidth, RootGrid.ActualHeight),
                CornerRadiusValue, CornerRadiusValue);
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: MainWindow.xaml.cs:81 RootGrid_SizeChanged");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: MainWindow.xaml.cs:81 RootGrid_SizeChanged");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: MainWindow.xaml.cs:81 RootGrid_SizeChanged");
        }
    }
}

        private void CloseTaskOverlay(object sender, MouseButtonEventArgs e)
        {
            TaskCenter.Instance.IsPanelOpen = false;
        }

        private void CloseTaskOverlayClick(object sender, RoutedEventArgs e)
        {
            TaskCenter.Instance.IsPanelOpen = false;
        }

        private void MainWindow_ContentRendered(object sender, EventArgs e)
        {
            if (_firstShown) return;
            _firstShown = true;

            var timer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(60)
            };
            timer.Tick += (s, args) =>
            {
                timer.Stop();
                PlayFadeIn();
            };
            timer.Start();
        }

        private void PlayFadeIn()
        {
            var fadeIn = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(400))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            RootGrid.BeginAnimation(OpacityProperty, fadeIn);
        }

        private void TopNav_Checked(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            var rb = sender as RadioButton;
            if (rb == null || MainContent == null) return;

            // 导航被锁定时，只允许停在任务页
            if (_navLocked && TasksNavButton != null &&
                !ReferenceEquals(rb, TasksNavButton))
            {
                TasksNavButton.IsChecked = true;
                return;
            }

            FrameworkElement target = null;
            switch (rb.Tag as string)
            {
                case "Launch": target = _launchView; break;
                case "Download": target = _downloadView; break;
                case "Server": target = _serverView; break;
                case "Settings": target = _settingsView; break;
                case "Toolbox": target = _toolboxView; break;
                case "Online": target = _onlineView; break;
                case "Tasks": target = _taskView; break;
            }

            if (target == null || ReferenceEquals(MainContent.Content, target)) return;

            int newIndex = NavIndex(rb.Tag as string);
            bool movingRight = _lastNavIndex >= 0 && newIndex >= _lastNavIndex;
            _lastNavIndex = newIndex;

            MainContent.Content = target;

            // 主内容区包含整棵树，只做位移动画避免整页重绘造成掉帧
            if (movingRight)
                UiTransition.PlayHorizontal(MainContent, 18, 190);
            else
                UiTransition.PlayHorizontal(MainContent, -18, 190);
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: MainWindow.xaml.cs:124 TopNav_Checked");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: MainWindow.xaml.cs:124 TopNav_Checked");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: MainWindow.xaml.cs:124 TopNav_Checked");
        }
    }
}

        private static int NavIndex(string tag)
        {
            switch (tag)
            {
                case "Launch": return 0;
                case "Download": return 1;
                case "Server": return 2;
                case "Settings": return 3;
                case "Toolbox": return 4;
                case "Online": return 5;
                case "Tasks": return 6;
                default: return 0;
            }
        }

        private int _lastNavIndex = 0;

        private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            DragMove();
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: MainWindow.xaml.cs:179 TitleBar_MouseLeftButtonDown");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: MainWindow.xaml.cs:179 TitleBar_MouseLeftButtonDown");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: MainWindow.xaml.cs:179 TitleBar_MouseLeftButtonDown");
        }
    }
}

        // ===================== 无边框窗口：拖动边缘缩放 =====================

        [StructLayout(LayoutKind.Sequential)]
        private struct NativePoint
        {
            public int X;
            public int Y;
        }

        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(out NativePoint point);

        private void ResizeBorder_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            var border = sender as FrameworkElement;
            string dir = border != null ? border.Tag as string : null;
            if (string.IsNullOrEmpty(dir)) return;

            e.Handled = true;

            NativePoint startCursor;
            if (!GetCursorPos(out startCursor)) return;

            double startLeft = Left;
            double startTop = Top;
            double startWidth = ActualWidth;
            double startHeight = ActualHeight;
            double minWidth = Math.Max(MinWidth, 320);
            double minHeight = Math.Max(MinHeight, 240);

            bool left = dir.IndexOf('L') >= 0;
            bool right = dir.IndexOf('R') >= 0;
            bool top = dir.IndexOf('T') >= 0;
            bool bottom = dir.IndexOf('B') >= 0;

            // GetCursorPos 给的是物理像素，窗口的 Left/Top/Width/Height 是 DIP，需要按 DPI 换算
            double scaleX = 1.0, scaleY = 1.0;
            var source = PresentationSource.FromVisual(this);
            if (source != null && source.CompositionTarget != null)
            {
                var m = source.CompositionTarget.TransformFromDevice;
                scaleX = m.M11 > 0 ? m.M11 : 1.0;
                scaleY = m.M22 > 0 ? m.M22 : 1.0;
            }

            MouseEventHandler onMove = null;
            MouseButtonEventHandler onUp = null;

            onMove = (s, args) =>
            {
                if (Mouse.LeftButton != MouseButtonState.Pressed) return;

                NativePoint cur;
                if (!GetCursorPos(out cur)) return;

                double dx = (cur.X - startCursor.X) * scaleX;
                double dy = (cur.Y - startCursor.Y) * scaleY;

                double newLeft = startLeft;
                double newTop = startTop;
                double newWidth = startWidth;
                double newHeight = startHeight;

                if (right) newWidth = startWidth + dx;
                if (left) { newWidth = startWidth - dx; newLeft = startLeft + dx; }
                if (bottom) newHeight = startHeight + dy;
                if (top) { newHeight = startHeight - dy; newTop = startTop + dy; }

                newWidth = Math.Max(minWidth, newWidth);
                newHeight = Math.Max(minHeight, newHeight);

                // 贴左/上边缩放时，达到最小尺寸后要保持另一边不动
                if (left) newLeft = startLeft + (startWidth - newWidth);
                if (top) newTop = startTop + (startHeight - newHeight);

                Left = newLeft;
                Top = newTop;
                Width = newWidth;
                Height = newHeight;
            };

            onUp = (s, args) =>
            {
                MouseMove -= onMove;
                MouseLeftButtonUp -= onUp;
                ReleaseMouseCapture();
            };

            CaptureMouse();
            MouseMove += onMove;
            MouseLeftButtonUp += onUp;
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: MainWindow.xaml.cs:196 ResizeBorder_MouseLeftButtonDown");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: MainWindow.xaml.cs:196 ResizeBorder_MouseLeftButtonDown");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: MainWindow.xaml.cs:196 ResizeBorder_MouseLeftButtonDown");
        }
    }
}

        private void Maximize_Click(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            ToggleMaximize();
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: MainWindow.xaml.cs:277 Maximize_Click");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: MainWindow.xaml.cs:277 Maximize_Click");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: MainWindow.xaml.cs:277 Maximize_Click");
        }
    }
}

        private void ToggleMaximize()
        {
            try
            {
                if (_workAreaMaximized)
                {
                    _workAreaMaximized = false;
                    WindowState = WindowState.Normal;
                    Left = _restoreLeft; Top = _restoreTop;
                    Width = _restoreWidth; Height = _restoreHeight;
                }
                else if (WindowState == WindowState.Maximized)
                {
                    WindowState = WindowState.Normal;
                }
                else
                {
                    _restoreLeft = Left; _restoreTop = Top;
                    _restoreWidth = Width > 0 ? Width : ActualWidth;
                    _restoreHeight = Height > 0 ? Height : ActualHeight;
                    Rect workArea = GetCurrentMonitorWorkArea();
                    WindowState = WindowState.Normal;
                    Left = workArea.Left; Top = workArea.Top;
                    Width = workArea.Width; Height = workArea.Height;
                    _workAreaMaximized = true;
                }
                if (MaximizeButton != null)
                    MaximizeButton.Content = (_workAreaMaximized || WindowState == WindowState.Maximized) ? "❐" : "□";
            }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "MainWindow.xaml.cs:290");
 }
        }

        private Rect GetCurrentMonitorWorkArea()
        {
            try
            {
                var handle = new System.Windows.Interop.WindowInteropHelper(this).Handle;
                var screen = System.Windows.Forms.Screen.FromHandle(handle);
                var source = PresentationSource.FromVisual(this);
                if (screen != null && source != null && source.CompositionTarget != null)
                {
                    var tl = source.CompositionTarget.TransformFromDevice.Transform(
                        new Point(screen.WorkingArea.Left, screen.WorkingArea.Top));
                    var br = source.CompositionTarget.TransformFromDevice.Transform(
                        new Point(screen.WorkingArea.Right, screen.WorkingArea.Bottom));
                    return new Rect(tl, br);
                }
            }
            catch { }
            return SystemParameters.WorkArea;
        }

        private void Minimize_Click(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            RootGrid.RenderTransformOrigin = new Point(0.5, 1);
            var scale = new ScaleTransform(1, 1);
            RootGrid.RenderTransform = scale;

            var duration = TimeSpan.FromMilliseconds(260);
            var ease = new CubicEase { EasingMode = EasingMode.EaseIn };

            var scaleX = new DoubleAnimation(1, 0.05, duration) { EasingFunction = ease };
            var scaleY = new DoubleAnimation(1, 0.05, duration) { EasingFunction = ease };
            var fade = new DoubleAnimation(1, 0, duration) { EasingFunction = ease };

            scaleY.Completed += (s, args) =>
            {
                RootGrid.RenderTransform = null;
                RootGrid.Opacity = 1;
                WindowState = WindowState.Minimized;
            };

            scale.BeginAnimation(ScaleTransform.ScaleXProperty, scaleX);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, scaleY);
            RootGrid.BeginAnimation(OpacityProperty, fade);
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: MainWindow.xaml.cs:295 Minimize_Click");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: MainWindow.xaml.cs:295 Minimize_Click");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: MainWindow.xaml.cs:295 Minimize_Click");
        }
    }
}

        protected override void OnStateChanged(EventArgs e)
        {
            base.OnStateChanged(e);

            if (MaximizeButton != null)
                MaximizeButton.Content = (_workAreaMaximized || WindowState == WindowState.Maximized) ? "❐" : "□";

            if (WindowState == WindowState.Minimized)
            {
                _wasMinimized = true;
            }
            else if (WindowState == WindowState.Normal && _wasMinimized)
            {
                _wasMinimized = false;

                RootGrid.RenderTransformOrigin = new Point(0.5, 1);
                var scale = new ScaleTransform(0.05, 0.05);
                RootGrid.RenderTransform = scale;
                RootGrid.Opacity = 0;

                var duration = TimeSpan.FromMilliseconds(320);
                var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

                var scaleX = new DoubleAnimation(0.05, 1, duration) { EasingFunction = ease };
                var scaleY = new DoubleAnimation(0.05, 1, duration) { EasingFunction = ease };
                var fade = new DoubleAnimation(0, 1, duration) { EasingFunction = ease };

                scale.BeginAnimation(ScaleTransform.ScaleXProperty, scaleX);
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, scaleY);
                RootGrid.BeginAnimation(OpacityProperty, fade);
            }
        }

        private void Close_Click(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            var fadeOut = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(220))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
            };
            fadeOut.Completed += (s, args) => Close();
            RootGrid.BeginAnimation(OpacityProperty, fadeOut);
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: MainWindow.xaml.cs:353 Close_Click");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: MainWindow.xaml.cs:353 Close_Click");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: MainWindow.xaml.cs:353 Close_Click");
        }
    }
}
    }
}
