using System;
using System.Windows;
using System.Windows.Media;

namespace PerfBoard.Ui
{
    /// <summary>圆角进度条：轨道 + 按比例填充。</summary>
    public sealed class BarControl : FrameworkElement
    {
        public static readonly DependencyProperty FractionProperty =
            DependencyProperty.Register(nameof(Fraction), typeof(double), typeof(BarControl),
                new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty FillProperty =
            DependencyProperty.Register(nameof(Fill), typeof(Brush), typeof(BarControl),
                new FrameworkPropertyMetadata(Brushes.LimeGreen, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty TrackProperty =
            DependencyProperty.Register(nameof(Track), typeof(Brush), typeof(BarControl),
                new FrameworkPropertyMetadata(Brushes.DimGray, FrameworkPropertyMetadataOptions.AffectsRender));

        public double Fraction
        {
            get => (double)GetValue(FractionProperty);
            set => SetValue(FractionProperty, value);
        }

        public Brush Fill
        {
            get => (Brush)GetValue(FillProperty);
            set => SetValue(FillProperty, value);
        }

        public Brush Track
        {
            get => (Brush)GetValue(TrackProperty);
            set => SetValue(TrackProperty, value);
        }

        protected override void OnRender(DrawingContext dc)
        {
            var w = ActualWidth;
            var h = ActualHeight;
            if (w <= 0 || h <= 0) return;

            var radius = h / 2.0;
            dc.DrawRoundedRectangle(Track, null, new Rect(0, 0, w, h), radius, radius);

            var fraction = Fraction;
            if (double.IsNaN(fraction) || fraction <= 0.001) return;
            if (fraction > 1) fraction = 1;

            dc.DrawRoundedRectangle(Fill, null, new Rect(0, 0, Math.Max(h, w * fraction), h), radius, radius);
        }
    }
}
