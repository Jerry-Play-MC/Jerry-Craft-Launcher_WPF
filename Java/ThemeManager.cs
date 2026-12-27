using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    /// <summary>
    /// 轻量深色主题：不改动大量既有 XAML，只对已加载控件中符合浅色调色板的
    /// Background / Foreground / BorderBrush 做运行时映射，并可完整还原原值。
    /// </summary>
    internal static class ThemeManager
    {
        private static bool _initialized;
        private static bool _isDark;

        private static readonly ConditionalWeakTable<DependencyObject, Dictionary<DependencyProperty, object>> Originals =
            new ConditionalWeakTable<DependencyObject, Dictionary<DependencyProperty, object>>();

        private static readonly Dictionary<string, string> BackgroundMap =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { "#FFFFFF", "#171A21" },
                { "#FAFAFA", "#1E222B" },
                { "#FAFAFB", "#1E222B" },
                { "#F9F9F9", "#1E222B" },
                { "#F8F8F8", "#1E222B" },
                { "#F7F7F7", "#20252F" },
                { "#F5F5F5", "#222731" },
                { "#F4F4F5", "#222731" },
                { "#F3F4F6", "#242A35" },
                { "#F2F2F2", "#242A35" },
                { "#F0F0F0", "#252B36" },
                { "#EFEFEF", "#252B36" },
                { "#EEEEEE", "#262C38" },
                { "#EDEDED", "#262C38" },
                { "#E0E0E0", "#303746" },
                { "#E6E6E6", "#303746" },
                { "#DDDDDD", "#3A4252" },
                { "#EEF0FF", "#29324A" },
                { "#F5FBF6", "#1E3327" },
                { "#FFF5F5", "#3A2225" },
                { "#F5FBFF", "#1E2D3E" },
                { "#EEF6FF", "#223347" },
                { "#F8F5FF", "#2B2440" },
                { "#F3F6FF", "#222D42" }
            };

        private static readonly Dictionary<string, string> BorderMap =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { "#E0E0E0", "#343B48" },
                { "#E5E7EB", "#353D4C" },
                { "#E6E6E6", "#343B48" },
                { "#DDDDDD", "#3A4252" },
                { "#D1D5DB", "#3D4554" },
                { "#D9D9D9", "#3A4252" },
                { "#EEEEEE", "#353D4C" },
                { "#EFEFEF", "#353D4C" },
                { "#F0F0F0", "#353D4C" },
                { "#B8CDF8", "#3F5D8A" },
                { "#86C98C", "#3A6B45" },
                { "#A7D7B0", "#356241" }
            };

        private static readonly Dictionary<string, string> ForegroundMap =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { "#333333", "#E7EAF0" },
                { "#222222", "#E7EAF0" },
                { "#1F2937", "#E7EAF0" },
                { "#111827", "#E7EAF0" },
                { "#1E1E1E", "#E7EAF0" },
                { "#1E293B", "#E7EAF0" },
                { "#0F172A", "#E7EAF0" },
                { "#2B2B2B", "#E7EAF0" },
                { "#000000", "#E7EAF0" },
                { "#666666", "#A9B3C4" },
                { "#777777", "#A9B3C4" },
                { "#888888", "#A9B3C4" },
                { "#999999", "#A9B3C4" },
                { "#6B7280", "#A9B3C4" },
                { "#9CA3AF", "#8E99AB" },
                { "#8A8A8A", "#A9B3C4" },
                { "#7A7A7A", "#A9B3C4" },
                { "#AAAAAA", "#A9B3C4" },
                { "#BBBBBB", "#8E99AB" },
                { "#4F46E5", "#A5B0FF" },
                { "#4338CA", "#A5B0FF" },
                { "#2196F3", "#7AB8FF" },
                { "#15803D", "#7DDC9B" },
                { "#B91C1C", "#FF9A9A" },
                { "#DC2626", "#FF9A9A" },
                { "#166534", "#7DDC9B" }
            };

        public static void Initialize()
        {
            if (_initialized) return;
            _initialized = true;
            EventManager.RegisterClassHandler(typeof(FrameworkElement), FrameworkElement.LoadedEvent,
                new RoutedEventHandler(OnElementLoaded), true);
            EventManager.RegisterClassHandler(typeof(FrameworkElement), FrameworkElement.UnloadedEvent,
                new RoutedEventHandler(OnElementUnloaded), true);
        }

        public static bool IsDark { get { return _isDark; } }

        public static void SetDarkMode(bool dark)
        {
            if (!_initialized) Initialize();
            _isDark = dark;
            var app = Application.Current;
            if (app == null) return;
            foreach (Window window in app.Windows)
            {
                if (window == null) continue;
                if (dark) ApplyTree(window); else RestoreTree(window);
            }
        }

        private static void OnElementLoaded(object sender, RoutedEventArgs e)
        {
            var element = sender as DependencyObject;
            if (element == null) return;
            if (_isDark) ApplyTree(element); else RestoreElement(element);
        }

        private static void OnElementUnloaded(object sender, RoutedEventArgs e)
        {
            if (!_isDark)
            {
                var element = sender as DependencyObject;
                if (element != null) RestoreTree(element);
            }
        }

        private static void ApplyTree(DependencyObject root)
        {
            if (root == null) return;
            ApplyElement(root);
            int count;
            try { count = VisualTreeHelper.GetChildrenCount(root); } catch { return; }
            for (int i = 0; i < count; i++)
            {
                DependencyObject child = null;
                try { child = VisualTreeHelper.GetChild(root, i); } catch { continue; }
                ApplyTree(child);
            }
        }

        private static void RestoreTree(DependencyObject root)
        {
            if (root == null) return;
            RestoreElement(root);
            int count;
            try { count = VisualTreeHelper.GetChildrenCount(root); } catch { return; }
            for (int i = 0; i < count; i++)
            {
                DependencyObject child = null;
                try { child = VisualTreeHelper.GetChild(root, i); } catch { continue; }
                RestoreTree(child);
            }
        }

        private static void ApplyElement(DependencyObject obj)
        {
            try
            {
                var border = obj as Border;
                if (border != null)
                {
                    ApplyBrush(border, Border.BackgroundProperty, BackgroundMap);
                    ApplyBrush(border, Border.BorderBrushProperty, BorderMap);
                }
                var panel = obj as Panel;
                if (panel != null) ApplyBrush(panel, Panel.BackgroundProperty, BackgroundMap);
                var control = obj as Control;
                if (control != null)
                {
                    ApplyBrush(control, Control.BackgroundProperty, BackgroundMap);
                    ApplyBrush(control, Control.BorderBrushProperty, BorderMap);
                    ApplyBrush(control, Control.ForegroundProperty, ForegroundMap);
                }
                var text = obj as TextBlock;
                if (text != null)
                {
                    ApplyBrush(text, TextBlock.BackgroundProperty, BackgroundMap);
                    ApplyBrush(text, TextBlock.ForegroundProperty, ForegroundMap);
                }
                var shape = obj as Shape;
                if (shape != null)
                {
                    ApplyBrush(shape, Shape.FillProperty, BackgroundMap);
                    ApplyBrush(shape, Shape.StrokeProperty, BorderMap);
                }
            }
            catch { }
        }

        private static void RestoreElement(DependencyObject obj)
        {
            Dictionary<DependencyProperty, object> saved;
            if (!Originals.TryGetValue(obj, out saved) || saved.Count == 0) return;
            try
            {
                foreach (var kv in saved)
                {
                    if (kv.Value == DependencyProperty.UnsetValue) obj.ClearValue(kv.Key);
                    else obj.SetValue(kv.Key, kv.Value);
                }
                saved.Clear();
            }
            catch { }
        }

        private static void ApplyBrush(DependencyObject obj, DependencyProperty property,
            Dictionary<string, string> map)
        {
            var brush = obj.GetValue(property) as SolidColorBrush;
            if (brush == null || brush.Color.A != 255) return;
            var c = brush.Color;
            string key = string.Format("#{0:X2}{1:X2}{2:X2}", c.R, c.G, c.B);
            string replacement;
            Color autoColor = c;
            bool isForeground = property == Control.ForegroundProperty ||
                                property == TextBlock.ForegroundProperty;
            bool isBorder = property == Control.BorderBrushProperty ||
                            property == Border.BorderBrushProperty ||
                            property == Shape.StrokeProperty;
            if (!map.TryGetValue(key, out replacement))
            {
                if (!TryAutoThemeColor(c, isForeground, isBorder, out autoColor)) return;
            }

            var saved = Originals.GetOrCreateValue(obj);
            if (!saved.ContainsKey(property)) saved[property] = obj.ReadLocalValue(property);
            try
            {
                var color = string.IsNullOrEmpty(replacement) ? autoColor :
                    (Color)ColorConverter.ConvertFromString(replacement);
                var newBrush = new SolidColorBrush(color);
                newBrush.Freeze();
                obj.SetValue(property, newBrush);
            }
            catch { }
        }

        private static bool TryAutoThemeColor(Color c, bool foreground, bool border, out Color result)
        {
            result = c;
            double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
            double lum = 0.2126 * r + 0.7152 * g + 0.0722 * b;
            double h, s, l;
            RgbToHsl(r, g, b, out h, out s, out l);
            if (foreground)
            {
                if (lum >= 0.62) return false;
                s = Math.Min(s, 0.45);
                l = Math.Min(0.94, 0.78 + (0.62 - lum) * 0.30);
                result = HslToColor(h, s, l);
                return true;
            }
            if (border)
            {
                if (lum <= 0.62) return false;
                s = Math.Min(s, 0.28);
                l = 0.22 + (1.0 - lum) * 0.25;
                result = HslToColor(h, s, l);
                return true;
            }
            if (lum <= 0.68) return false;
            s = Math.Min(s, 0.40);
            l = 0.10 + (1.0 - lum) * 0.35;
            result = HslToColor(h, s, l);
            return true;
        }

        private static void RgbToHsl(double r, double g, double b, out double h, out double s, out double l)
        {
            double max = Math.Max(r, Math.Max(g, b));
            double min = Math.Min(r, Math.Min(g, b));
            l = (max + min) / 2;
            if (Math.Abs(max - min) < 0.00001) { h = 0; s = 0; return; }
            double d = max - min;
            s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
            if (max == r) h = (g - b) / d + (g < b ? 6 : 0);
            else if (max == g) h = (b - r) / d + 2;
            else h = (r - g) / d + 4;
            h /= 6;
        }

        private static Color HslToColor(double h, double s, double l)
        {
            if (s == 0)
            {
                byte v = (byte)Math.Round(Math.Max(0, Math.Min(1, l)) * 255);
                return Color.FromRgb(v, v, v);
            }
            double q = l < 0.5 ? l * (1 + s) : l + s - l * s;
            double p = 2 * l - q;
            Func<double, double> hue = t =>
            {
                if (t < 0) t += 1;
                if (t > 1) t -= 1;
                if (t < 1.0 / 6) return p + (q - p) * 6 * t;
                if (t < 1.0 / 2) return q;
                if (t < 2.0 / 3) return p + (q - p) * (2.0 / 3 - t) * 6;
                return p;
            };
            return Color.FromRgb(
                (byte)Math.Round(Math.Max(0, Math.Min(1, hue(h + 1.0 / 3))) * 255),
                (byte)Math.Round(Math.Max(0, Math.Min(1, hue(h))) * 255),
                (byte)Math.Round(Math.Max(0, Math.Min(1, hue(h - 1.0 / 3))) * 255));
        }
    }
}
