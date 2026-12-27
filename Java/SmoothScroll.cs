using System;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    /// <summary>
    /// 列表/滚动区域的平滑滚轮动画：拦截 PreviewMouseWheel，用缓动定时器渐进滚动 ScrollViewer。
    /// 用法：在 ListBox / ItemsControl / ScrollViewer 上设置 local:SmoothScroll.IsEnabled="True"。
    /// </summary>
    public static class SmoothScroll
    {
        public static readonly DependencyProperty IsEnabledProperty =
            DependencyProperty.RegisterAttached("IsEnabled", typeof(bool), typeof(SmoothScroll),
                new PropertyMetadata(false, OnIsEnabledChanged));

        private static readonly ConditionalWeakTable<UIElement, WheelHook> Hooks =
            new ConditionalWeakTable<UIElement, WheelHook>();
        private static readonly ConditionalWeakTable<ScrollViewer, ScrollState> States =
            new ConditionalWeakTable<ScrollViewer, ScrollState>();

        private sealed class WheelHook
        {
            public MouseWheelEventHandler Handler;
        }

        private sealed class ScrollState
        {
            public DispatcherTimer Timer;
            public double Position;
            public double Target;
            public bool Running;
        }

        public static bool GetIsEnabled(DependencyObject obj)
        {
            return obj != null && (bool)obj.GetValue(IsEnabledProperty);
        }

        public static void SetIsEnabled(DependencyObject obj, bool value)
        {
            if (obj != null) obj.SetValue(IsEnabledProperty, value);
        }

        private static void OnIsEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            var element = d as UIElement;
            if (element == null) return;
            WheelHook hook;
            if (e.NewValue is bool && (bool)e.NewValue)
            {
                if (Hooks.TryGetValue(element, out hook)) return;
                hook = new WheelHook { Handler = OnPreviewMouseWheel };
                Hooks.Add(element, hook);
                element.PreviewMouseWheel += hook.Handler;
            }
            else if (Hooks.TryGetValue(element, out hook))
            {
                element.PreviewMouseWheel -= hook.Handler;
                Hooks.Remove(element);
            }
        }

        private static void OnPreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            try
            {
                var element = sender as DependencyObject;
                if (element == null || e.Delta == 0) return;
                var sv = FindScrollViewer(element);
                if (sv == null || sv.ScrollableHeight <= 0) return;

                var state = States.GetOrCreateValue(sv);
                if (state.Timer == null)
                {
                    state.Timer = new DispatcherTimer(DispatcherPriority.Render)
                    {
                        Interval = TimeSpan.FromMilliseconds(15),
                    };
                    state.Timer.Tick += (s, a) => OnTick(sv, state);
                }
                double baseOffset = state.Running ? state.Target : sv.VerticalOffset;
                // 一档滚轮约 48px（原先 96px 在版本列表这种较高卡片上会像一次跳好几行）。
                double step = Math.Abs(e.Delta) / 120.0 * 48.0;
                if (step < 12) step = 12;
                double target = baseOffset - Math.Sign(e.Delta) * step;
                target = Math.Max(0, Math.Min(sv.ScrollableHeight, target));
                state.Position = sv.VerticalOffset;
                state.Target = target;
                state.Running = true;
                if (!state.Timer.IsEnabled) state.Timer.Start();
                e.Handled = true;
            }
            catch (Exception ex)
            {
                App.AppLog.RecordCaught(ex, "SmoothScroll.OnPreviewMouseWheel");
            }
        }

        private static void OnTick(ScrollViewer sv, ScrollState state)
        {
            try
            {
                double diff = state.Target - state.Position;
                if (Math.Abs(diff) < 0.5)
                {
                    state.Position = state.Target;
                    sv.ScrollToVerticalOffset(state.Position);
                    state.Running = false;
                    state.Timer.Stop();
                    return;
                }
                // 缓出的指数逼近：开始快、接近目标时自然减速。
                state.Position += diff * 0.24;
                sv.ScrollToVerticalOffset(state.Position);
            }
            catch (Exception ex)
            {
                state.Timer.Stop();
                state.Running = false;
                App.AppLog.RecordCaught(ex, "SmoothScroll.OnTick");
            }
        }

        private static ScrollViewer FindVisualChildScrollViewer(DependencyObject parent)
        {
            if (parent == null) return null;
            int count = 0;
            try { count = VisualTreeHelper.GetChildrenCount(parent); } catch { return null; }
            for (int i = 0; i < count; i++)
            {
                DependencyObject child = null;
                try { child = VisualTreeHelper.GetChild(parent, i); } catch { continue; }
                var sv = child as ScrollViewer;
                if (sv != null) return sv;
                var nested = FindVisualChildScrollViewer(child);
                if (nested != null) return nested;
            }
            return null;
        }

        private static ScrollViewer FindScrollViewer(DependencyObject element)
        {
            var sv = element as ScrollViewer;
            if (sv != null) return sv;
            if (element is ItemsControl)
            {
                var inner = FindVisualChildScrollViewer(element);
                if (inner != null) return inner;
            }
            DependencyObject current = element;
            while (current != null)
            {
                try { current = VisualTreeHelper.GetParent(current); } catch { break; }
                sv = current as ScrollViewer;
                if (sv != null) return sv;
            }
            return null;
        }
    }
}
