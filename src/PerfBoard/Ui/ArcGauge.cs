using System;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace PerfBoard.Ui
{
    /// <summary>
    /// 指针式圆盘仪表：外圈 + 绿/琥珀/红三色色带 + 长短刻度 + 刻度数字 + 中心指针和轴帽 + 玻璃反光。
    /// 读数文字不画在这里，由外面叠一层 TextBlock 上去，这样可以直接绑定。
    /// 几何量以 200×200 为设计基准，按 min(宽, 高) / 200 等比缩放，所以放进 Viewbox 里任意放大都不会变形。
    /// </summary>
    public sealed class ArcGauge : FrameworkElement
    {
        private static readonly Typeface NumberTypeface = new("Bahnschrift");

        private static readonly Brush BandGood = Freeze("#1E9E52");
        private static readonly Brush BandWarn = Freeze("#C89B1E");
        private static readonly Brush BandBad = Freeze("#C0392B");
        private static readonly Brush Hub = Freeze("#161616");
        private static readonly Brush HubRing = Freeze("#5A5A5A");

        public static readonly DependencyProperty FractionProperty =
            DependencyProperty.Register(nameof(Fraction), typeof(double), typeof(ArcGauge),
                new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty StrokeProperty =
            DependencyProperty.Register(nameof(Stroke), typeof(Brush), typeof(ArcGauge),
                new FrameworkPropertyMetadata(Brushes.Orange, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty TrackProperty =
            DependencyProperty.Register(nameof(Track), typeof(Brush), typeof(ArcGauge),
                new FrameworkPropertyMetadata(Brushes.DimGray, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty ThicknessProperty =
            DependencyProperty.Register(nameof(Thickness), typeof(double), typeof(ArcGauge),
                new FrameworkPropertyMetadata(9.0, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty TickCountProperty =
            DependencyProperty.Register(nameof(TickCount), typeof(int), typeof(ArcGauge),
                new FrameworkPropertyMetadata(40, FrameworkPropertyMetadataOptions.AffectsRender));

        /// <summary>每多少格画一根长刻度并标一个数字。</summary>
        public static readonly DependencyProperty MajorStepProperty =
            DependencyProperty.Register(nameof(MajorStep), typeof(int), typeof(ArcGauge),
                new FrameworkPropertyMetadata(8, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty StartAngleProperty =
            DependencyProperty.Register(nameof(StartAngle), typeof(double), typeof(ArcGauge),
                new FrameworkPropertyMetadata(135.0, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty SweepProperty =
            DependencyProperty.Register(nameof(Sweep), typeof(double), typeof(ArcGauge),
                new FrameworkPropertyMetadata(270.0, FrameworkPropertyMetadataOptions.AffectsRender));

        /// <summary>指针辉光强度，0 关掉。</summary>
        public static readonly DependencyProperty GlowProperty =
            DependencyProperty.Register(nameof(Glow), typeof(double), typeof(ArcGauge),
                new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty NeedleProperty =
            DependencyProperty.Register(nameof(Needle), typeof(bool), typeof(ArcGauge),
                new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));

        /// <summary>量程下限，刻度数字从这里算起。</summary>
        public static readonly DependencyProperty MinValueProperty =
            DependencyProperty.Register(nameof(MinValue), typeof(double), typeof(ArcGauge),
                new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty MaxValueProperty =
            DependencyProperty.Register(nameof(MaxValue), typeof(double), typeof(ArcGauge),
                new FrameworkPropertyMetadata(100.0, FrameworkPropertyMetadataOptions.AffectsRender));

        /// <summary>色带换色的两个分界点（0~1 的比例）：0~WarnAt 是安全色，WarnAt~CritAt 是警告色，之后是危险色。</summary>
        public static readonly DependencyProperty WarnAtProperty =
            DependencyProperty.Register(nameof(WarnAt), typeof(double), typeof(ArcGauge),
                new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty CritAtProperty =
            DependencyProperty.Register(nameof(CritAt), typeof(double), typeof(ArcGauge),
                new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

        /// <summary>数值越低越糟时置 true（比如帧率）：色带顺序反过来，低的一端是危险色。</summary>
        public static readonly DependencyProperty LowIsBadProperty =
            DependencyProperty.Register(nameof(LowIsBad), typeof(bool), typeof(ArcGauge),
                new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty LabelBrushProperty =
            DependencyProperty.Register(nameof(LabelBrush), typeof(Brush), typeof(ArcGauge),
                new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty FaceProperty =
            DependencyProperty.Register(nameof(Face), typeof(Brush), typeof(ArcGauge),
                new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty BezelProperty =
            DependencyProperty.Register(nameof(Bezel), typeof(Brush), typeof(ArcGauge),
                new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty GlassProperty =
            DependencyProperty.Register(nameof(Glass), typeof(Brush), typeof(ArcGauge),
                new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

        public double Fraction
        {
            get => (double)GetValue(FractionProperty);
            set => SetValue(FractionProperty, value);
        }

        public Brush Stroke
        {
            get => (Brush)GetValue(StrokeProperty);
            set => SetValue(StrokeProperty, value);
        }

        public Brush Track
        {
            get => (Brush)GetValue(TrackProperty);
            set => SetValue(TrackProperty, value);
        }

        public double Thickness
        {
            get => (double)GetValue(ThicknessProperty);
            set => SetValue(ThicknessProperty, value);
        }

        public int TickCount
        {
            get => (int)GetValue(TickCountProperty);
            set => SetValue(TickCountProperty, value);
        }

        public int MajorStep
        {
            get => (int)GetValue(MajorStepProperty);
            set => SetValue(MajorStepProperty, value);
        }

        public double StartAngle
        {
            get => (double)GetValue(StartAngleProperty);
            set => SetValue(StartAngleProperty, value);
        }

        public double Sweep
        {
            get => (double)GetValue(SweepProperty);
            set => SetValue(SweepProperty, value);
        }

        public double Glow
        {
            get => (double)GetValue(GlowProperty);
            set => SetValue(GlowProperty, value);
        }

        public bool Needle
        {
            get => (bool)GetValue(NeedleProperty);
            set => SetValue(NeedleProperty, value);
        }

        public double MinValue
        {
            get => (double)GetValue(MinValueProperty);
            set => SetValue(MinValueProperty, value);
        }

        public double MaxValue
        {
            get => (double)GetValue(MaxValueProperty);
            set => SetValue(MaxValueProperty, value);
        }

        public double WarnAt
        {
            get => (double)GetValue(WarnAtProperty);
            set => SetValue(WarnAtProperty, value);
        }

        public double CritAt
        {
            get => (double)GetValue(CritAtProperty);
            set => SetValue(CritAtProperty, value);
        }

        public bool LowIsBad
        {
            get => (bool)GetValue(LowIsBadProperty);
            set => SetValue(LowIsBadProperty, value);
        }

        public Brush? LabelBrush
        {
            get => (Brush?)GetValue(LabelBrushProperty);
            set => SetValue(LabelBrushProperty, value);
        }

        public Brush? Face
        {
            get => (Brush?)GetValue(FaceProperty);
            set => SetValue(FaceProperty, value);
        }

        public Brush? Bezel
        {
            get => (Brush?)GetValue(BezelProperty);
            set => SetValue(BezelProperty, value);
        }

        public Brush? Glass
        {
            get => (Brush?)GetValue(GlassProperty);
            set => SetValue(GlassProperty, value);
        }

        protected override void OnRender(DrawingContext dc)
        {
            var w = ActualWidth;
            var h = ActualHeight;
            if (w < 40 || h < 40) return;

            var m = Math.Min(w, h);
            var k = m / 200.0;
            var center = new Point(w / 2.0, h / 2.0);
            var start = StartAngle;
            var sweep = Sweep;
            var fraction = double.IsNaN(Fraction) ? 0 : Math.Clamp(Fraction, 0, 1);

            var thickness = Thickness * k;
            var bandRadius = m / 2.0 - 12 * k;
            var bandInner = bandRadius - thickness / 2.0;
            var tickStart = bandInner - 2 * k;
            var tickMinor = tickStart - 6 * k;
            var tickMajor = tickStart - 12 * k;
            var numberRadius = tickStart - 25 * k;

            var face = Face;
            if (face != null)
            {
                dc.DrawEllipse(face, null, center, m / 2.0 - 3 * k, m / 2.0 - 3 * k);
            }

            DrawBands(dc, center, bandRadius, thickness, start, sweep);

            var ticks = Math.Max(1, TickCount);
            var majorStep = Math.Max(1, MajorStep);
            var labelBrush = LabelBrush;
            var minorPen = Pen(Track, 1.5 * k);
            var majorPen = Pen(labelBrush ?? Track, 2.5 * k);

            for (var i = 0; i <= ticks; i++)
            {
                var major = i % majorStep == 0;
                var inner = major ? tickMajor : tickMinor;
                var angle = (start + sweep * i / ticks) * Math.PI / 180.0;
                var cos = Math.Cos(angle);
                var sin = Math.Sin(angle);

                dc.DrawLine(major ? majorPen : minorPen,
                    new Point(center.X + cos * inner, center.Y + sin * inner),
                    new Point(center.X + cos * tickStart, center.Y + sin * tickStart));

                if (!major || labelBrush == null) continue;

                // 缺口两端（0 和满量程）不标数字：那里是读数的位置，标了会和读数挤在一起
                if (i == 0 || i == ticks) continue;

                var value = MinValue + (MaxValue - MinValue) * i / ticks;
                DrawNumber(dc, FormatValue(value), labelBrush, center, numberRadius, start + sweep * i / ticks, 13 * k);
            }

            var bezel = Bezel;
            if (bezel != null)
            {
                var bezelRadius = m / 2.0 - 1.5 * k;
                dc.DrawEllipse(null, Pen(bezel, 3 * k), center, bezelRadius, bezelRadius);
            }

            var glass = Glass;
            if (glass != null)
            {
                // 左上角一道弧形高光，像表蒙子上的反光
                DrawArc(dc, Pen(glass, 5 * k), center, m / 2.0 - 9 * k, 198, 258);
            }

            if (Needle) DrawNeedle(dc, center, tickStart - 3 * k, start + sweep * fraction, k);
        }

        private void DrawBands(DrawingContext dc, Point center, double radius, double thickness, double start, double sweep)
        {
            var warn = Math.Clamp(WarnAt, 0, 1);
            var crit = Math.Clamp(CritAt, 0, 1);

            if (crit <= warn)
            {
                DrawArc(dc, Pen(Track, thickness), center, radius, start, start + sweep);
                return;
            }

            var safe = LowIsBad ? BandBad : BandGood;
            var danger = LowIsBad ? BandGood : BandBad;

            DrawArc(dc, Pen(safe, thickness), center, radius, start, start + sweep * warn);
            DrawArc(dc, Pen(BandWarn, thickness), center, radius, start + sweep * warn, start + sweep * crit);
            DrawArc(dc, Pen(danger, thickness), center, radius, start + sweep * crit, start + sweep);
        }

        private void DrawNeedle(DrawingContext dc, Point center, double length, double degrees, double k)
        {
            var angle = degrees * Math.PI / 180.0;
            var cos = Math.Cos(angle);
            var sin = Math.Sin(angle);

            var tip = new Point(center.X + cos * length, center.Y + sin * length);
            var half = 4.2 * k;
            var left = new Point(center.X - sin * half, center.Y + cos * half);
            var right = new Point(center.X + sin * half, center.Y - cos * half);

            var geometry = new StreamGeometry();
            using (var ctx = geometry.Open())
            {
                ctx.BeginFigure(left, true, true);
                ctx.LineTo(tip, true, false);
                ctx.LineTo(right, true, false);
            }

            geometry.Freeze();

            var glow = Glow;
            if (glow > 0 && Stroke is SolidColorBrush solid)
            {
                // 辉光描边必须用圆角连接：指针尖端只有几度，默认的尖角连接会甩出一条比指针还长的尖刺
                var glowPen = new Pen(Tinted(solid, 0.30 * glow), 9 * k) { LineJoin = PenLineJoin.Round };
                glowPen.Freeze();
                dc.DrawGeometry(null, glowPen, geometry);
            }

            dc.DrawGeometry(Stroke, null, geometry);

            // 轴帽：深色圆盘加一圈亮边，中间一个白点
            dc.DrawEllipse(Hub, null, center, 8 * k, 8 * k);
            dc.DrawEllipse(null, Pen(HubRing, 1.5 * k), center, 8 * k, 8 * k);
            dc.DrawEllipse(Brushes.White, null, center, 2.2 * k, 2.2 * k);
        }

        private void DrawNumber(DrawingContext dc, string text, Brush brush, Point center, double radius, double degrees, double size)
        {
            var point = OnCircle(center, radius, degrees);

            double pixelsPerDip = 1.0;
            try
            {
                pixelsPerDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            }
            catch
            {
                // 离屏渲染时拿不到 DPI，用 96 兜底
            }

            var formatted = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                NumberTypeface, size, brush, pixelsPerDip);

            dc.DrawText(formatted, new Point(point.X - formatted.Width / 2.0, point.Y - formatted.Height / 2.0));
        }

        private static string FormatValue(double value) =>
            Math.Abs(value - Math.Round(value)) < 0.05
                ? ((int)Math.Round(value)).ToString(CultureInfo.InvariantCulture)
                : value.ToString("F1", CultureInfo.InvariantCulture);

        private static Pen Pen(Brush brush, double thickness)
        {
            var pen = new Pen(brush, thickness);
            pen.Freeze();
            return pen;
        }

        private static Brush Tinted(SolidColorBrush brush, double alpha)
        {
            var a = (byte)Math.Clamp(255 * alpha, 0, 255);
            var tinted = new SolidColorBrush(Color.FromArgb(a, brush.Color.R, brush.Color.G, brush.Color.B));
            tinted.Freeze();
            return tinted;
        }

        private static Brush Freeze(string hex)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            brush.Freeze();
            return brush;
        }

        private static void DrawArc(DrawingContext dc, Pen pen, Point center, double radius, double startDeg, double endDeg)
        {
            if (endDeg - startDeg < 0.01) return;

            var geometry = new StreamGeometry();
            using (var ctx = geometry.Open())
            {
                ctx.BeginFigure(OnCircle(center, radius, startDeg), false, false);
                ctx.ArcTo(OnCircle(center, radius, endDeg), new Size(radius, radius), 0,
                    endDeg - startDeg > 180, SweepDirection.Clockwise, true, false);
            }

            geometry.Freeze();
            dc.DrawGeometry(null, pen, geometry);
        }

        private static Point OnCircle(Point center, double radius, double degrees)
        {
            var angle = degrees * Math.PI / 180.0;
            return new Point(center.X + Math.Cos(angle) * radius, center.Y + Math.Sin(angle) * radius);
        }
    }
}
