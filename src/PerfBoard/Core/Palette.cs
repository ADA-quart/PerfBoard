using System.Windows.Media;

namespace PerfBoard.Core
{
    /// <summary>
    /// 机舱仪表配色：黑底、琥珀主色、白色读数，只有越界时才用橙和红。
    /// </summary>
    internal static class Palette
    {
        public static readonly Brush Amber = Freeze("#FFB000");
        public static readonly Brush White = Freeze("#F0F0F0");
        public static readonly Brush Dim = Freeze("#6E6E6E");
        public static readonly Brush Green = Freeze("#30D158");
        public static readonly Brush Orange = Freeze("#FF9F0A");
        public static readonly Brush Red = Freeze("#FF453A");

        public static Brush ForFps(double fps) =>
            fps >= 55 ? Green : fps >= 30 ? Orange : Red;

        public static Brush ForTemp(float? temp, float warn, float crit)
        {
            if (temp == null) return Dim;
            return temp.Value >= crit ? Red : temp.Value >= warn ? Orange : Amber;
        }

        private static Brush Freeze(string hex)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            brush.Freeze();
            return brush;
        }
    }
}
