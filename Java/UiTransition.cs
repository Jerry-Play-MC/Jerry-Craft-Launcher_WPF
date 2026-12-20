using System;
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
                        try { element.BeginAnimation(UIElement.OpacityProperty, null); } catch { }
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
                        try { translate.BeginAnimation(TranslateTransform.YProperty, null); } catch { }
                    };
                    translate.BeginAnimation(TranslateTransform.YProperty, slideY);
                }

                if (offsetX != 0)
                {
                    var slideX = new DoubleAnimation(offsetX, 0, duration) { EasingFunction = ease };
                    slideX.Completed += (s, e) =>
                    {
                        try { translate.BeginAnimation(TranslateTransform.XProperty, null); } catch { }
                    };
                    translate.BeginAnimation(TranslateTransform.XProperty, slideX);
                }
            }
            catch { }
        }
    }
}
