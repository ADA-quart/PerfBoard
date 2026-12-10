using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace PerfBoard.Ui
{
    /// <summary>
    /// 字符串为空就隐藏。读数卡片的第三格用：标签有内容才占位，没内容就整个收掉，
    /// 前两格自动撑满，不会留一块空白。
    /// </summary>
    public sealed class StringEmptyToVisibilityConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
            string.IsNullOrWhiteSpace(value as string) ? Visibility.Collapsed : Visibility.Visible;

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            Binding.DoNothing;
    }
}
