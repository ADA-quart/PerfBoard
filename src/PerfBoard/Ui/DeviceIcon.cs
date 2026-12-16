using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace PerfBoard.Ui
{
    /// <summary>
    /// 设备类型的小工具：类型名 → 图标 / 中文名，以及把用户在设置里指定的类型覆盖到后端猜出来的类型上。
    /// </summary>
    internal static class DeviceKinds
    {
        /// <summary>没有类型信息时用的兜底图标。</summary>
        public const string Other = "other";

        public static string Label(string kind) => kind switch
        {
            "keyboard" => "键盘",
            "mouse" => "鼠标",
            "headset" => "耳机",
            "headset-over" => "头戴耳机",
            "headset-earbud" => "入耳耳机",
            "gamepad" => "手柄",
            "phone" => "手机",
            "hid" => "外设",
            _ => "外设"
        };

        /// <summary>
        /// 后端猜的类型 + 用户的覆盖。覆盖键先精确匹配，对不上再取「最长的子串」——
        /// 这样写一部分名字也能命中，写全名则不会误伤别的设备。
        /// </summary>
        public static string Resolve(string name, string detected, IReadOnlyDictionary<string, string>? overrides) =>
            OverrideOf(name, overrides) is { } kind ? Normalize(kind) : Normalize(detected);

        /// <summary>这个名字在覆盖表里命中了哪一条（精确优先，其次最长的子串）；没有命中返回 null。</summary>
        public static string? OverrideOf(string name, IReadOnlyDictionary<string, string>? overrides)
        {
            if (overrides == null || overrides.Count == 0) return null;

            if (overrides.TryGetValue(name, out var exact)) return exact;

            var best = string.Empty;
            string? bestKind = null;
            foreach (var pair in overrides)
            {
                if (pair.Key.Length <= best.Length) continue;
                if (!name.Contains(pair.Key, StringComparison.OrdinalIgnoreCase)) continue;
                best = pair.Key;
                bestKind = pair.Value;
            }

            return bestKind;
        }

        private static string Normalize(string kind) => kind switch
        {
            "keyboard" or "mouse" or "headset" or "headset-over" or "headset-earbud"
                or "gamepad" or "phone" or "hid" or "other" => kind,
            _ => Other
        };
    }

    /// <summary>
    /// 设备小图标：24×24 设计稿里的线条画，按实际尺寸等比缩放，线宽跟着一起缩放。
    ///
    /// 不用 emoji 或字体图标：emoji 在等宽终端里会回退成彩色表情，宽度和颜色都不可控，
    /// 会把整行的字符对齐打乱；字体图标又要多带一个字体文件。线条画跟着前景色走，
    /// 三种面板风格都能直接用。
    /// </summary>
    public sealed class DeviceIcon : FrameworkElement
    {
        public static readonly DependencyProperty KindProperty =
            DependencyProperty.Register(nameof(Kind), typeof(string), typeof(DeviceIcon),
                new FrameworkPropertyMetadata(DeviceKinds.Other, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty StrokeProperty =
            DependencyProperty.Register(nameof(Stroke), typeof(Brush), typeof(DeviceIcon),
                new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));

        /// <summary>线宽，单位是 24×24 设计稿里的长度，实际像素会跟着图标大小缩放。</summary>
        public static readonly DependencyProperty ThicknessProperty =
            DependencyProperty.Register(nameof(Thickness), typeof(double), typeof(DeviceIcon),
                new FrameworkPropertyMetadata(1.9, FrameworkPropertyMetadataOptions.AffectsRender));

        public string Kind
        {
            get => (string)GetValue(KindProperty);
            set => SetValue(KindProperty, value);
        }

        public Brush Stroke
        {
            get => (Brush)GetValue(StrokeProperty);
            set => SetValue(StrokeProperty, value);
        }

        public double Thickness
        {
            get => (double)GetValue(ThicknessProperty);
            set => SetValue(ThicknessProperty, value);
        }

        private const double DesignSize = 24;

        /// <summary>
        /// 每种设备的线条，坐标都在 24×24 的框里。
        /// Fill 那一栏是实心部分（手柄按键这类点），没有就留空。
        /// </summary>
        private static readonly Dictionary<string, (string Outline, string Fill)> Shapes = new()
        {
            ["keyboard"] = (
                "M3,6 H21 A2,2 0 0 1 23,8 V16 A2,2 0 0 1 21,18 H3 A2,2 0 0 1 1,16 V8 A2,2 0 0 1 3,6 Z " +
                "M5,9.5 H7 M9.5,9.5 H11.5 M14,9.5 H16 M17.5,9.5 H19.5 " +
                "M5,12.5 H7 M9.5,12.5 H11.5 M14,12.5 H16 M17.5,12.5 H19.5 " +
                "M8,15.5 H16",
                string.Empty),

            ["mouse"] = (
                "M12,2.5 C15.2,2.5 17.5,5 17.5,8 V16 C17.5,19 15.2,21.5 12,21.5 " +
                "C8.8,21.5 6.5,19 6.5,16 V8 C6.5,5 8.8,2.5 12,2.5 Z " +
                "M12,2.5 V9.5 M6.5,9.5 H17.5",
                string.Empty),

            // 头戴：一条头梁加左右两个耳罩
            ["headset-over"] = (
                "M4,14 V11.5 A8,8 0 0 1 20,11.5 V14 " +
                "M2.5,14 A2,2 0 0 1 4.5,12 H6.5 V19.5 H4.5 A2,2 0 0 1 2.5,17.5 Z " +
                "M21.5,14 A2,2 0 0 0 19.5,12 H17.5 V19.5 H19.5 A2,2 0 0 0 21.5,17.5 Z",
                string.Empty),

            // 入耳：两只分开的耳塞，圆的塞头加一根柄
            ["headset-earbud"] = (
                "M4,10 A3.5,3.5 0 1 1 11,10 A3.5,3.5 0 1 1 4,10 M6.5,13.2 V19.5 " +
                "M13,10 A3.5,3.5 0 1 1 20,10 A3.5,3.5 0 1 1 13,10 M17.5,13.2 V19.5",
                string.Empty),

            // 认不出头戴还是入耳时的通用耳机：耳罩画成实心，表示「类型待定」，去设置里选一下就好
            ["headset"] = (
                "M4,14 V11.5 A8,8 0 0 1 20,11.5 V14",
                "M2.5,14 A2,2 0 0 1 4.5,12 H6.5 V19.5 H4.5 A2,2 0 0 1 2.5,17.5 Z " +
                "M21.5,14 A2,2 0 0 0 19.5,12 H17.5 V19.5 H19.5 A2,2 0 0 0 21.5,17.5 Z"),

            ["gamepad"] = (
                "M7,8 H17 A5,5 0 0 1 22,13 V16.5 A2.5,2.5 0 0 1 17.8,18.2 L16,16.5 H8 L6.2,18.2 " +
                "A2.5,2.5 0 0 1 2,16.5 V13 A5,5 0 0 1 7,8 Z " +
                "M6.5,12 H10.5 M8.5,10 V14",
                "M15.2,11 A1.2,1.2 0 1 1 17.6,11 A1.2,1.2 0 1 1 15.2,11 Z " +
                "M17.6,13.2 A1.2,1.2 0 1 1 20,13.2 A1.2,1.2 0 1 1 17.6,13.2 Z"),

            ["phone"] = (
                "M8,2.5 H16 A2.5,2.5 0 0 1 18.5,5 V19 A2.5,2.5 0 0 1 16,21.5 H8 A2.5,2.5 0 0 1 5.5,19 V5 " +
                "A2.5,2.5 0 0 1 8,2.5 Z M10.5,18.5 H13.5",
                string.Empty),

            // 认不出类型的设备：一个方盒子加一个指示点
            ["hid"] = (
                "M5,4 H19 A2,2 0 0 1 21,6 V18 A2,2 0 0 1 19,20 H5 A2,2 0 0 1 3,18 V6 A2,2 0 0 1 5,4 Z " +
                "M9,15 H15",
                "M10.8,9 A1.2,1.2 0 1 1 13.2,9 A1.2,1.2 0 1 1 10.8,9 Z"),

            ["other"] = (
                "M5,4 H19 A2,2 0 0 1 21,6 V18 A2,2 0 0 1 19,20 H5 A2,2 0 0 1 3,18 V6 A2,2 0 0 1 5,4 Z " +
                "M9,15 H15",
                "M10.8,9 A1.2,1.2 0 1 1 13.2,9 A1.2,1.2 0 1 1 10.8,9 Z")
        };

        private static readonly Dictionary<string, (Geometry Outline, Geometry? Fill)> Cache = new();

        protected override void OnRender(DrawingContext dc)
        {
            var w = ActualWidth;
            var h = ActualHeight;
            if (w <= 0 || h <= 0) return;

            var (outline, fill) = GetGeometry(Kind);
            if (outline == null) return;

            var scale = Math.Min(w, h) / DesignSize;
            var brush = Stroke;
            var pen = new Pen(brush, Math.Max(0.6, Thickness))
            {
                LineJoin = PenLineJoin.Round,
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round
            };
            // 必须冻结：未冻结的 Freezable 会在渲染线程注册 per-channel 的 DUCE 资源句柄。
            // 副屏重建/切分辨率时 BuildLayout 会 Children.Clear() 掉整棵可视树，
            // 渲染线程若还在用这个 Pen，ReleaseOnChannel 去 DUCE.Map 找句柄就会空引用崩溃
            // （实测打游戏时副屏刷新触发重建，栈停在 Pen.ReleaseOnChannel）。
            // Stroke 来自 Palette（均已冻结），这里可以安全冻结。
            pen.Freeze();

            var transform = new ScaleTransform(scale, scale);
            transform.Freeze();
            dc.PushTransform(transform);
            dc.DrawGeometry(null, pen, outline);
            if (fill != null) dc.DrawGeometry(brush, null, fill);
            dc.Pop();
        }

        private static (Geometry Outline, Geometry? Fill) GetGeometry(string kind)
        {
            if (Cache.TryGetValue(kind, out var cached)) return cached;

            var shape = Shapes.TryGetValue(kind, out var found) ? found : Shapes[DeviceKinds.Other];
            var outline = Geometry.Parse(shape.Outline);
            outline.Freeze();
            Geometry? fill = null;
            if (!string.IsNullOrEmpty(shape.Fill))
            {
                fill = Geometry.Parse(shape.Fill);
                fill.Freeze();
            }

            var entry = (outline, fill);
            Cache[kind] = entry;
            return entry;
        }
    }
}
