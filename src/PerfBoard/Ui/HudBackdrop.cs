using System.Windows;
using System.Windows.Media;

namespace PerfBoard.Ui
{
    /// <summary>
    /// 面板底纹：极淡的纵向渐变加一层点阵，让纯黑的面板有一点纵深和"仪表板"的质感。
    /// 画得很淡，不会干扰读数。
    /// </summary>
    public sealed class HudBackdrop : FrameworkElement
    {
        private const double Step = 40;

        private static readonly Brush Wash = CreateWash();
        private static readonly Brush Dot = CreateDot();

        protected override void OnRender(DrawingContext dc)
        {
            var w = ActualWidth;
            var h = ActualHeight;
            if (w <= 0 || h <= 0) return;

            dc.DrawRectangle(Wash, null, new Rect(0, 0, w, h));

            for (var y = Step / 2; y < h; y += Step)
            {
                for (var x = Step / 2; x < w; x += Step)
                {
                    dc.DrawEllipse(Dot, null, new Point(x, y), 1, 1);
                }
            }
        }

        private static Brush CreateWash()
        {
            var brush = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(0, 1)
            };
            brush.GradientStops.Add(new GradientStop(Color.FromRgb(11, 13, 17), 0));
            brush.GradientStops.Add(new GradientStop(Color.FromRgb(3, 3, 4), 1));
            brush.Freeze();
            return brush;
        }

        private static Brush CreateDot()
        {
            var brush = new SolidColorBrush(Color.FromArgb(20, 255, 255, 255));
            brush.Freeze();
            return brush;
        }
    }
}
