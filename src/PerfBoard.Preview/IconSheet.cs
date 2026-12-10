using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PerfBoard.Ui;

namespace PerfBoard.Preview
{
    /// <summary>
    /// 把所有设备图标放大排成一张表。图标在面板上只有二十来个像素，
    /// 画错了很难看出来；放大之后线条对不对、认不认得出是哪种设备，一眼就能看清。
    /// </summary>
    internal static class IconSheet
    {
        private static readonly string[] Kinds =
        {
            "keyboard", "mouse", "headset-over", "headset-earbud", "headset", "gamepad", "phone", "hid", "other"
        };

        public static void Render(string outPath)
        {
            const double size = 96;
            const double margin = 24;

            var root = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Background = new SolidColorBrush(Color.FromRgb(7, 9, 13))
            };

            foreach (var kind in Kinds)
            {
                var cellPanel = new StackPanel { Margin = new Thickness(margin) };

                cellPanel.Children.Add(new DeviceIcon
                {
                    Kind = kind,
                    Stroke = new SolidColorBrush(Color.FromRgb(0x57, 0xE3, 0x89)),
                    Width = size,
                    Height = size
                });

                var label = new TextBlock
                {
                    Text = kind,
                    Foreground = new SolidColorBrush(Color.FromRgb(0x57, 0xE3, 0x89)),
                    FontFamily = new FontFamily("Consolas"),
                    FontSize = 14,
                    Margin = new Thickness(0, 8, 0, 0),
                    HorizontalAlignment = HorizontalAlignment.Center
                };
                cellPanel.Children.Add(label);

                var chinese = new TextBlock
                {
                    Text = DeviceKinds.Label(kind),
                    Foreground = new SolidColorBrush(Color.FromRgb(0x2F, 0x7D, 0x52)),
                    FontSize = 14,
                    HorizontalAlignment = HorizontalAlignment.Center
                };
                cellPanel.Children.Add(chinese);

                root.Children.Add(cellPanel);
            }

            var width = (int)(Kinds.Length * (size + margin * 2));
            var height = (int)(size + margin * 2 + 60);

            var host = new Grid { Width = width, Height = height, Background = new SolidColorBrush(Color.FromRgb(7, 9, 13)) };
            host.Children.Add(root);

            host.Measure(new Size(host.Width, host.Height));
            host.Arrange(new Rect(0, 0, host.Width, host.Height));
            host.UpdateLayout();

            var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(host);

            var fullPath = Path.GetFullPath(outPath);
            var directory = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (var stream = File.Create(fullPath)) encoder.Save(stream);

            Console.WriteLine($"图标表 {width}x{height} → {fullPath}");
        }
    }
}
