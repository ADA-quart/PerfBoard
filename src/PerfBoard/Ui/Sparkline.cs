using System;
using System.Windows;
using System.Windows.Media;

namespace PerfBoard.Ui
{
    /// <summary>
    /// 折线曲线图。支持两条序列，各自按自己的最大值归一化，
    /// 这样"占用 %"和"温度 °C"可以画在同一张图里。
    /// </summary>
    public sealed class Sparkline : FrameworkElement
    {
        public static readonly DependencyProperty ValuesProperty =
            DependencyProperty.Register(nameof(Values), typeof(double[]), typeof(Sparkline),
                new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty SecondValuesProperty =
            DependencyProperty.Register(nameof(SecondValues), typeof(double[]), typeof(Sparkline),
                new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty StrokeProperty =
            DependencyProperty.Register(nameof(Stroke), typeof(Brush), typeof(Sparkline),
                new FrameworkPropertyMetadata(Brushes.LimeGreen, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty SecondStrokeProperty =
            DependencyProperty.Register(nameof(SecondStroke), typeof(Brush), typeof(Sparkline),
                new FrameworkPropertyMetadata(Brushes.SkyBlue, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty MinValueProperty =
            DependencyProperty.Register(nameof(MinValue), typeof(double), typeof(Sparkline),
                new FrameworkPropertyMetadata(double.NaN, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty MaxValueProperty =
            DependencyProperty.Register(nameof(MaxValue), typeof(double), typeof(Sparkline),
                new FrameworkPropertyMetadata(double.NaN, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty BackgroundBrushProperty =
            DependencyProperty.Register(nameof(BackgroundBrush), typeof(Brush), typeof(Sparkline),
                new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

        public double[]? Values
        {
            get => (double[]?)GetValue(ValuesProperty);
            set => SetValue(ValuesProperty, value);
        }

        public double[]? SecondValues
        {
            get => (double[]?)GetValue(SecondValuesProperty);
            set => SetValue(SecondValuesProperty, value);
        }

        public Brush Stroke
        {
            get => (Brush)GetValue(StrokeProperty);
            set => SetValue(StrokeProperty, value);
        }

        public Brush SecondStroke
        {
            get => (Brush)GetValue(SecondStrokeProperty);
            set => SetValue(SecondStrokeProperty, value);
        }

        /// <summary>NaN 表示自动取数据里的最小值</summary>
        public double MinValue
        {
            get => (double)GetValue(MinValueProperty);
            set => SetValue(MinValueProperty, value);
        }

        /// <summary>NaN 表示自动取数据里的最大值</summary>
        public double MaxValue
        {
            get => (double)GetValue(MaxValueProperty);
            set => SetValue(MaxValueProperty, value);
        }

        public Brush? BackgroundBrush
        {
            get => (Brush?)GetValue(BackgroundBrushProperty);
            set => SetValue(BackgroundBrushProperty, value);
        }

        public Sparkline()
        {
            // 折线本身会夹到 1..h-1，但辉光描边有 7px、末端光晕半径 8px，
            // 不裁剪的话尖峰会画到曲线框外面，压到上方的标题文字上。
            ClipToBounds = true;
        }

        protected override void OnRender(DrawingContext dc)
        {
            var w = ActualWidth;
            var h = ActualHeight;
            if (w <= 2 || h <= 2) return;

            if (BackgroundBrush != null)
            {
                dc.DrawRoundedRectangle(BackgroundBrush, null, new Rect(0, 0, w, h), 6, 6);
            }

            var gridPen = new Pen(new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)), 1);
            gridPen.Freeze();
            dc.DrawLine(gridPen, new Point(0, h * 0.5), new Point(w, h * 0.5));

            DrawSeries(dc, SecondValues, SecondStroke, w, h, false);
            DrawSeries(dc, Values, Stroke, w, h, true);
        }

        /// <summary>
        /// 曲线在框内的安全边距。辉光 7px 宽（半宽 3.5）、末端光晕半径 8，
        /// 所以四周都要留够，否则线画得再准，辉光也会溢出边界。
        /// </summary>
        private const double PadX = 9;
        private const double PadY = 9;

        private void DrawSeries(DrawingContext dc, double[]? values, Brush stroke, double w, double h, bool fillArea)
        {
            if (values == null || values.Length < 2) return;

            var min = MinValue;
            var max = MaxValue;

            if (double.IsNaN(min) || double.IsNaN(max))
            {
                double dataMin = double.MaxValue;
                double dataMax = double.MinValue;
                foreach (var v in values)
                {
                    if (v < dataMin) dataMin = v;
                    if (v > dataMax) dataMax = v;
                }

                if (double.IsNaN(min)) min = dataMin;
                if (double.IsNaN(max)) max = dataMax;
            }

            if (max - min < 1e-6) max = min + 1;

            var left = PadX;
            var right = w - PadX;
            var top = PadY;
            var bottom = h - PadY;
            if (right <= left || bottom <= top) return;

            var line = new StreamGeometry();
            using (var ctx = line.Open())
            {
                for (var i = 0; i < values.Length; i++)
                {
                    var x = left + i * (right - left) / (values.Length - 1);
                    var y = bottom - (values[i] - min) / (max - min) * (bottom - top);
                    if (y < top) y = top;
                    if (y > bottom) y = bottom;

                    if (i == 0) ctx.BeginFigure(new Point(x, y), false, false);
                    else ctx.LineTo(new Point(x, y), true, false);
                }
            }

            line.Freeze();

            var solid = stroke as SolidColorBrush;

            if (fillArea && solid != null)
            {
                var area = new StreamGeometry();
                using (var ctx = area.Open())
                {
                    ctx.BeginFigure(new Point(left, bottom), true, true);
                    for (var i = 0; i < values.Length; i++)
                    {
                        var x = left + i * (right - left) / (values.Length - 1);
                        var y = bottom - (values[i] - min) / (max - min) * (bottom - top);
                        if (y < top) y = top;
                        if (y > bottom) y = bottom;
                        ctx.LineTo(new Point(x, y), true, false);
                    }

                    ctx.LineTo(new Point(right, bottom), true, false);
                }

                area.Freeze();

                // 渐变填充：贴近折线处亮，往下淡出，比一整块死色有层次
                var areaBrush = new LinearGradientBrush
                {
                    StartPoint = new Point(0, 0),
                    EndPoint = new Point(0, 1)
                };
                areaBrush.GradientStops.Add(new GradientStop(Color.FromArgb(96, solid.Color.R, solid.Color.G, solid.Color.B), 0));
                areaBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0, solid.Color.R, solid.Color.G, solid.Color.B), 1));
                areaBrush.Freeze();

                dc.DrawGeometry(areaBrush, null, area);
            }

            if (solid != null)
            {
                var glowPen = new Pen(Tinted(solid, 0.22), 7);
                glowPen.Freeze();
                dc.DrawGeometry(null, glowPen, line);
            }

            var pen = new Pen(stroke, 2.0);
            pen.Freeze();
            dc.DrawGeometry(null, pen, line);

            // 末端亮点：外圈光晕 + 实心点 + 白芯，一眼看出当前值在哪
            var lastX = right;
            var lastY = bottom - (values[^1] - min) / (max - min) * (bottom - top);
            if (lastY < top) lastY = top;
            if (lastY > bottom) lastY = bottom;

            if (solid != null)
            {
                dc.DrawEllipse(Tinted(solid, 0.25), null, new Point(lastX, lastY), 8, 8);
            }

            dc.DrawEllipse(stroke, null, new Point(lastX, lastY), 3.5, 3.5);
            dc.DrawEllipse(Brushes.White, null, new Point(lastX, lastY), 1.6, 1.6);
        }

        private static Brush Tinted(SolidColorBrush brush, double alpha)
        {
            var a = (byte)Math.Clamp(255 * alpha, 0, 255);
            var tinted = new SolidColorBrush(Color.FromArgb(a, brush.Color.R, brush.Color.G, brush.Color.B));
            tinted.Freeze();
            return tinted;
        }
    }
}
