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

        private const double CornerRadiusValue = 10;

        private readonly LaunchView _launchView = new LaunchView();
        private readonly DownloadView _downloadView = new DownloadView();
        private readonly ServerView _serverView = new ServerView();
        private readonly SettingsView _settingsView = new SettingsView();
        private readonly TaskView _taskView = new TaskView();

        public MainWindow()
        {
            InitializeComponent();

            MainContent.Content = _launchView;

            // 内嵌 MessageBox 的宿主：全窗口遮罩层
            EmbeddedDialogHost.Initialize(DialogLayer);

            ContentRendered += MainWindow_ContentRendered;
        }

        private void RootGrid_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            RootGrid.Clip = new RectangleGeometry(
                new Rect(0, 0, RootGrid.ActualWidth, RootGrid.ActualHeight),
                CornerRadiusValue, CornerRadiusValue);
        }

        private void TaskButton_Click(object sender, RoutedEventArgs e)
        {
            if (TasksNavButton != null)
                TasksNavButton.IsChecked = true;   // 会触发 TopNav_Checked 切页
            else
                MainContent.Content = _taskView;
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
            var rb = sender as RadioButton;
            if (rb == null || MainContent == null) return;

            switch (rb.Tag as string)
            {
                case "Launch": MainContent.Content = _launchView; break;
                case "Download": MainContent.Content = _downloadView; break;
                case "Server": MainContent.Content = _serverView; break;
                case "Settings": MainContent.Content = _settingsView; break;
                case "Tasks": MainContent.Content = _taskView; break;
            }
        }

        private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            DragMove();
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

        private void Minimize_Click(object sender, RoutedEventArgs e)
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

        protected override void OnStateChanged(EventArgs e)
        {
            base.OnStateChanged(e);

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
            var fadeOut = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(220))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
            };
            fadeOut.Completed += (s, args) => Close();
            RootGrid.BeginAnimation(OpacityProperty, fadeOut);
        }
    }
}