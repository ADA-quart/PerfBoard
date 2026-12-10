using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using PerfBoard.Core;

namespace PerfBoard.Ui
{
    /// <summary>外设电量区块的配色、字号和字体。仪表风格和卡片风格各传自己那一套。</summary>
    internal sealed class PeripheralSkin
    {
        public Brush Title { get; set; } = Palette.White;
        public Brush Label { get; set; } = Palette.Dim;
        public Brush Value { get; set; } = Palette.White;
        public Brush Track { get; set; } = Palette.Dim;
        public Brush Rule { get; set; } = Palette.Dim;

        /// <summary>数字用的字体。卡片风格用等宽字体，仪表风格用 Bahnschrift；null 表示默认字体。</summary>
        public string? NumberFont { get; set; }

        public double TitleSize { get; set; } = 26;
        public double NameSize { get; set; } = 18;
        public double LabelSize { get; set; } = 15;
        public double PercentSize { get; set; } = 22;
        public double IconSize { get; set; } = 24;
        public double BarWidth { get; set; } = 150;
        public double BarHeight { get; set; } = 4;
        public double RowGap { get; set; } = 8;

        /// <summary>标题下的分隔线要不要画。卡片风格自己已经有边框了，就不画。</summary>
        public bool ShowRule { get; set; } = true;
    }

    /// <summary>
    /// 外设电量区块：标题 + 每台设备一行（图标 / 名字 / 类型 / 电量 / 进度条）。
    /// 设备列表是运行时才知道的，所以整块在排版时一次建好；之后每秒只走绑定刷新，
    /// 设备接入或断开时由 OverlayWindow 重新排版。
    /// </summary>
    internal static class PeripheralPanel
    {
        public static UIElement? Create(IReadOnlyList<PeripheralViewModel> devices, PeripheralSkin skin)
        {
            if (devices.Count == 0) return null;

            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            // 标题：和仪表风格其它区块同一套写法（标题 + 下面一条细线）
            var header = new StackPanel();
            var titleRow = new StackPanel { Orientation = Orientation.Horizontal };
            titleRow.Children.Add(Text("外设", skin.TitleSize, skin.Title, skin.NumberFont, FontWeights.SemiBold));
            header.Children.Add(titleRow);

            if (skin.ShowRule)
            {
                header.Children.Add(new Border
                {
                    Height = 1,
                    Background = skin.Rule,
                    Margin = new Thickness(0, 8, 0, 8)
                });
            }

            Grid.SetRow(header, 0);
            grid.Children.Add(header);

            var list = new StackPanel { VerticalAlignment = VerticalAlignment.Top };
            foreach (var device in devices) list.Children.Add(Row(device, skin));
            Grid.SetRow(list, 1);
            grid.Children.Add(list);

            return grid;
        }

        private static UIElement Row(PeripheralViewModel device, PeripheralSkin skin)
        {
            var grid = new Grid { DataContext = device, Margin = new Thickness(0, 0, 0, skin.RowGap) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });                        // 图标
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });   // 名字
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });                        // 类型
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });                        // 电量
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(skin.BarWidth) });          // 进度条

            // 图标跟着电量变色：快没电了整行都会变成红色
            var icon = new DeviceIcon
            {
                Kind = device.Kind,
                Width = skin.IconSize,
                Height = skin.IconSize,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 12, 0)
            };
            icon.SetBinding(DeviceIcon.StrokeProperty, new Binding(nameof(PeripheralViewModel.Brush)));
            Set(grid, icon, 0);

            // 名字太长就省略，别把右侧的电量和进度条挤出去
            var name = Bound(nameof(PeripheralViewModel.DisplayName), skin.NameSize, skin.Value);
            name.Margin = new Thickness(0, 0, 12, 0);
            name.VerticalAlignment = VerticalAlignment.Center;
            Set(grid, name, 1);

            var kind = Bound(nameof(PeripheralViewModel.KindNote), skin.LabelSize, skin.Label);
            kind.Margin = new Thickness(0, 0, 16, 0);
            kind.VerticalAlignment = VerticalAlignment.Center;
            Set(grid, kind, 2);

            // 电量：数值右对齐；读不到电量时显示「无电量」，不显示 0%
            var percentRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(0, 0, 14, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            var percent = Bound(nameof(PeripheralViewModel.PercentLabel), skin.PercentSize, skin.Value,
                skin.NumberFont, FontWeights.SemiBold);
            percent.SetBinding(TextBlock.ForegroundProperty, new Binding(nameof(PeripheralViewModel.Brush)));
            percentRow.Children.Add(percent);
            Set(grid, percentRow, 3);

            var bar = new BarControl
            {
                Height = skin.BarHeight,
                Track = skin.Track,
                VerticalAlignment = VerticalAlignment.Center
            };
            bar.SetBinding(BarControl.FractionProperty, new Binding(nameof(PeripheralViewModel.Fraction)));
            bar.SetBinding(BarControl.FillProperty, new Binding(nameof(PeripheralViewModel.Brush)));
            bar.SetBinding(UIElement.VisibilityProperty, new Binding(nameof(PeripheralViewModel.BarVisibility)));
            Set(grid, bar, 4);

            return grid;
        }

        private static void Set(Grid grid, UIElement element, int column)
        {
            Grid.SetColumn(element, column);
            grid.Children.Add(element);
        }

        private static TextBlock Bound(string path, double size, Brush brush, string? font = null,
            FontWeight? weight = null)
        {
            var block = Text(string.Empty, size, brush, font, weight);
            block.SetBinding(TextBlock.TextProperty, new Binding(path));
            return block;
        }

        private static TextBlock Text(string text, double size, Brush brush, string? font = null,
            FontWeight? weight = null)
        {
            var block = new TextBlock
            {
                Text = text,
                FontSize = size,
                Foreground = brush,
                TextTrimming = TextTrimming.CharacterEllipsis
            };

            if (font != null) block.FontFamily = new FontFamily(font);
            if (weight.HasValue) block.FontWeight = weight.Value;
            return block;
        }
    }
}
