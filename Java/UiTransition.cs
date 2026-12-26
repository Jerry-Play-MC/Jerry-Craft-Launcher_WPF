using System;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    /// <summary>
    /// 页面切换用的轻量动画：只动 RenderTransform（以及小范围淡入），避免对大树做
    /// 不透明度动画导致整页重绘。动画结束后会清掉动画，让元素回到正常的静态渲染。
    /// </summary>
    public static class UiTransition
    {
        /// <summary>淡入 + 轻微上移（适合小面板、子页面、详情页）。</summary>
        public static void Play(FrameworkElement element, double offsetY = 8, double durationMs = 180)
        {
            PlayCore(element, 0, offsetY, durationMs, fade: true);
        }

        /// <summary>
        /// 只做水平位移动画（适合主内容区这种包含大量控件的页面），不会触发整页重绘。
        /// </summary>
        public static void PlayHorizontal(FrameworkElement element, double offsetX, double durationMs = 190)
        {
            PlayCore(element, offsetX, 0, durationMs, fade: false);
        }

        private sealed class TransitionToken { public int Version; }
        private static readonly ConditionalWeakTable<FrameworkElement, TransitionToken> Tokens =
            new ConditionalWeakTable<FrameworkElement, TransitionToken>();

        private static TransitionToken GetToken(FrameworkElement element)
        {
            return Tokens.GetValue(element, e => new TransitionToken());
        }

        /// <summary>面板/子页面进入：淡入 + 轻微位移，适合版本中心、版本设置、存档 NBT 编辑等覆盖页。</summary>
        public static void PlaySlideIn(FrameworkElement element, double fromX = 24, double fromY = 6,
            double durationMs = 220)
        {
            if (element == null) return;
            var token = GetToken(element);
            int version = ++token.Version;
            try
            {
                element.Visibility = Visibility.Visible;
                element.BeginAnimation(UIElement.OpacityProperty, null);
                var translate = new TranslateTransform(fromX, fromY);
                element.RenderTransform = translate;
                var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
                var duration = TimeSpan.FromMilliseconds(durationMs);
                element.Opacity = 1;
                var fade = new DoubleAnimation(0, 1, duration) { EasingFunction = ease };
                fade.Completed += (s, e) =>
                {
                    if (token.Version != version) return;
                    try { element.BeginAnimation(UIElement.OpacityProperty, null); } catch { }
                };
                element.BeginAnimation(UIElement.OpacityProperty, fade);
                if (fromX != 0)
                    translate.BeginAnimation(TranslateTransform.XProperty,
                        new DoubleAnimation(fromX, 0, duration) { EasingFunction = ease });
                if (fromY != 0)
                    translate.BeginAnimation(TranslateTransform.YProperty,
                        new DoubleAnimation(fromY, 0, duration) { EasingFunction = ease });
            }
            catch (Exception ex) { App.AppLog.RecordCaught(ex, "UiTransition.PlaySlideIn"); }
        }

        /// <summary>覆盖页退出：淡出 + 位移，动画结束后折叠；快速重复点击时只让最后一次回调生效。</summary>
        public static void CollapseAnimated(FrameworkElement element, double toX = 24, double toY = 0,
            double durationMs = 180, Action completed = null)
        {
            if (element == null) return;
            var token = GetToken(element);
            int version = ++token.Version;
            if (element.Visibility != Visibility.Visible)
            {
                try { completed?.Invoke(); } catch { }
                return;
            }
            try
            {
                var translate = element.RenderTransform as TranslateTransform;
                if (translate == null)
                {
                    translate = new TranslateTransform(0, 0);
                    element.RenderTransform = translate;
                }
                double fromX = translate.X;
                double fromY = translate.Y;
                double fromOpacity = element.Opacity;
                var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
                var duration = TimeSpan.FromMilliseconds(durationMs);
                var fade = new DoubleAnimation(fromOpacity, 0, duration) { EasingFunction = ease };
                fade.Completed += (s, e) =>
                {
                    if (token.Version != version) return;
                    try
                    {
                        element.BeginAnimation(UIElement.OpacityProperty, null);
                        translate.BeginAnimation(TranslateTransform.XProperty, null);
                        translate.BeginAnimation(TranslateTransform.YProperty, null);
                        element.Opacity = 1;
                        element.RenderTransform = Transform.Identity;
                        element.Visibility = Visibility.Collapsed;
                    }
                    catch (Exception ex) { App.AppLog.RecordCaught(ex, "UiTransition.CollapseAnimated 完成"); }
                    try { completed?.Invoke(); } catch (Exception ex) { App.AppLog.RecordCaught(ex, "UiTransition.CollapseAnimated 回调"); }
                };
                element.BeginAnimation(UIElement.OpacityProperty, fade);
                if (toX != fromX)
                    translate.BeginAnimation(TranslateTransform.XProperty,
                        new DoubleAnimation(fromX, toX, duration) { EasingFunction = ease });
                if (toY != fromY)
                    translate.BeginAnimation(TranslateTransform.YProperty,
                        new DoubleAnimation(fromY, toY, duration) { EasingFunction = ease });
            }
            catch (Exception ex)
            {
                App.AppLog.RecordCaught(ex, "UiTransition.CollapseAnimated");
                try { element.Visibility = Visibility.Collapsed; element.Opacity = 1; } catch { }
                try { completed?.Invoke(); } catch { }
            }
        }

        private static void PlayCore(FrameworkElement element, double offsetX, double offsetY,
            double durationMs, bool fade)
        {
            if (element == null) return;

            try
            {
                // 先清掉上一次动画，快速连点时直接从当前位置重新开始
                element.BeginAnimation(UIElement.OpacityProperty, null);

                var translate = new TranslateTransform(0, 0);
                element.RenderTransform = translate;

                var ease = new QuinticEase { EasingMode = EasingMode.EaseOut };
                var duration = TimeSpan.FromMilliseconds(durationMs);

                if (fade)
                {
                    element.Opacity = 1;
                    var fadeAnim = new DoubleAnimation(0, 1, duration) { EasingFunction = ease };
                    fadeAnim.Completed += (s, e) =>
                    {
                        try { element.BeginAnimation(UIElement.OpacityProperty, null); } catch (Exception __jclEx) {
    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/UiTransition.cs:50");
 }
                    };
                    element.BeginAnimation(UIElement.OpacityProperty, fadeAnim);
                }
                else
                {
                    element.Opacity = 1;
                }

                if (offsetY != 0)
                {
                    var slideY = new DoubleAnimation(offsetY, 0, duration) { EasingFunction = ease };
                    slideY.Completed += (s, e) =>
                    {
                        try { translate.BeginAnimation(TranslateTransform.YProperty, null); } catch (Exception __jclEx) {
    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/UiTransition.cs:64");
 }
                    };
                    translate.BeginAnimation(TranslateTransform.YProperty, slideY);
                }

                if (offsetX != 0)
                {
                    var slideX = new DoubleAnimation(offsetX, 0, duration) { EasingFunction = ease };
                    slideX.Completed += (s, e) =>
                    {
                        try { translate.BeginAnimation(TranslateTransform.XProperty, null); } catch (Exception __jclEx) {
    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/UiTransition.cs:74");
 }
                    };
                    translate.BeginAnimation(TranslateTransform.XProperty, slideX);
                }
            }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/UiTransition.cs:79");
 }
        }
    }
}
