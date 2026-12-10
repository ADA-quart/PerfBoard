using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Effects;
using PerfBoard.Core;

namespace PerfBoard.Ui
{
    /// <summary>
    /// 机舱仪表风格：指针式圆盘仪表、绿/琥珀/红三色色带、刻度数字、琥珀主色，只有分隔细线，没有卡片也没有圆角。
    /// </summary>
    public sealed class GaugeView : UserControl
    {
        private const string NumberFont = "Bahnschrift";

        /// <summary>面板底色和应用主体色（Theme.xaml 的 BgRoot）保持一致，不用独立的颜色。</summary>
        private static readonly Brush Bg = Freeze("#07090D");
        private static readonly Brush Hair = Freeze("#262626");
        private static readonly Brush Label = Freeze("#6E6E6E");
        private static readonly Brush Value = Palette.White;

        // 白底调试配色：深色字，才看得清
        private static readonly Brush DebugHair = Freeze("#B0B0B0");
        private static readonly Brush DebugLabel = Freeze("#444444");
        private static readonly Brush DebugValue = Freeze("#111111");

        /// <summary>表盘底面：中心微微发亮，像背光照着的仪表。</summary>
        private static readonly Brush Face = Radial(Color.FromArgb(30, 255, 255, 255), Color.FromArgb(0, 255, 255, 255));

        /// <summary>外圈：上亮下暗的渐变，做出一点金属圈的感觉。</summary>
        private static readonly Brush Bezel = BezelBrush();

        /// <summary>表蒙子上的弧形反光，很淡。</summary>
        private static readonly Brush Glass = Freeze("#16FFFFFF");

        /// <summary>分隔线：左端一小段琥珀色起头，往右迅速暗下去。</summary>
        private static readonly Brush Rule = HorizontalRule();

        public GaugeView(DashboardViewModel vm, AppConfig config, bool portrait)
        {
            var fps = config.ShowFps ? FpsSection(portrait) : null;
            var cpu = config.ShowCpu ? MetricSection("Cpu", portrait) : null;
            var gpu = config.ShowGpu ? MetricSection("Gpu", portrait) : null;
            var fans = config.ShowFanBattery ? FanSection() : null;

            var readouts = new List<UIElement>();
            if (config.ShowMemory) readouts.Add(Readout("Memory", portrait));
            if (config.ShowDisk) readouts.Add(Readout("Disk", portrait));
            if (config.ShowNetwork) readouts.Add(Readout("Network", portrait));
            if (config.ShowFanBattery) readouts.Add(Readout("Battery", portrait));

            var readoutRows = new List<UIElement>();
            for (var i = 0; i < readouts.Count; i += 2)
            {
                readoutRows.Add(i + 1 < readouts.Count
                    ? TwoColumns(readouts[i], readouts[i + 1])
                    : TwoColumns(readouts[i], null));
            }

            // 外设电量：行数跟着设备数走，所以权重也按设备数给。
            // 行高按「图标 20 / 名字 17 / 电量 19 三个里最高的那个 + 行间距」估，标题那一行另算。
            var peripherals = config.ShowPeripherals
                ? PeripheralPanel.Create(vm.Peripherals, new PeripheralSkin
                {
                    Title = Value,
                    Label = Label,
                    Value = Value,
                    Track = Hair,
                    Rule = Rule,
                    NumberFont = NumberFont,
                    PercentSize = 19,
                    NameSize = 17,
                    IconSize = 20,
                    RowGap = 4
                })
                : null;
            var peripheralWeight = 66 + 31 * vm.Peripherals.Count;

            // 外设区接进来之后竖屏的高度很紧，从帧率和风扇两块里各匀一点出来 ——
            // 这两块内部都是等比缩放的表盘，缩一点看不出差别；读数区是固定排版，挤了就会裁掉标签。
            var fpsWeight = peripherals != null ? 400 : 420;
            var fanWeight = peripherals != null ? 220 : 240;

            var root = new Grid
            {
                DataContext = vm,
                // 调试白底时根容器透明，让外层 Stage 的白色露出来，才能看清窗口边界
                Background = config.DebugWhiteBackground ? Brushes.Transparent : Bg,
                // 内容四周留边：太小右侧数字会被裁，太大看着像一圈黑边。取中间值。
                Margin = new Thickness(16, 12, 16, 12)
            };

            // 底纹要最先加进 Children，这样它画在最底层；白底调试时跳过，免得盖住白色
            if (!config.DebugWhiteBackground)
            {
                var backdrop = new HudBackdrop();
                Grid.SetRowSpan(backdrop, 99);
                Grid.SetColumnSpan(backdrop, 99);
                root.Children.Add(backdrop);
            }

            if (portrait)
            {
                root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                var row = 0;
                if (fps != null) AddRow(root, fps, fpsWeight, ref row);
                if (cpu != null) AddRow(root, cpu, 250, ref row);
                if (gpu != null) AddRow(root, gpu, 250, ref row);
                if (fans != null) AddRow(root, fans, fanWeight, ref row);

                foreach (var readoutRow in readoutRows) AddRow(root, readoutRow, 126, ref row);
                if (peripherals != null) AddRow(root, peripherals, peripheralWeight, ref row);
            }
            else
            {
                // 横屏：左边帧率和风扇表盘，右边 CPU、GPU 和读数区
                root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.15, GridUnitType.Star) });
                root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                root.RowDefinitions.Add(Star(1));

                var left = new Grid();
                var right = new Grid();
                var leftRow = 0;
                var rightRow = 0;

                if (fps != null) AddRow(left, fps, 400, ref leftRow);
                if (fans != null) AddRow(left, fans, 230, ref leftRow);
                if (cpu != null) AddRow(right, cpu, 250, ref rightRow);
                if (gpu != null) AddRow(right, gpu, 250, ref rightRow);

                foreach (var readoutRow in readoutRows) AddRow(right, readoutRow, 126, ref rightRow);
                if (peripherals != null) AddRow(right, peripherals, peripheralWeight, ref rightRow);

                Place(root, left, 0, 0, new Thickness(0, 0, 18, 0));
                Place(root, right, 0, 1, new Thickness(0));
            }

            Content = root;
        }

        private static void AddRow(Grid grid, UIElement element, double weight, ref int row)
        {
            grid.RowDefinitions.Add(Star(weight));
            Place(grid, element, row++, 0, new Thickness(0, 0, 0, 10));
        }

        private static UIElement FpsSection(bool portrait)
        {
            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            // 表盘和曲线各占多少：曲线太扁看不出走势，所以给曲线多分一些，表盘仍然够大
            grid.RowDefinitions.Add(Star(280));
            grid.RowDefinitions.Add(Star(140));

            Place(grid, Header("Fps.Title", "Fps.Subtitle"), 0, 0, new Thickness(0));

            var body = new Grid();
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.15, GridUnitType.Star) });

            // 帧率越低越糟，所以色带反过来：低的一端红，高的一端绿
            Place(body, Dial("Fps.FpsFraction", "Fps.FpsText", null, "Fps.UnitText", "Fps.FpsBrush",
                0, 240, 48, 8, 30 / 240.0, 55 / 240.0, true, 44, 12, 12, true), 0, 0, new Thickness(0, 0, 16, 0));

            // 统计改成「标签在上、数值在下」的一排四格：原来标签贴左、值右对齐到屏幕边，
            // 视线要横跨半个屏幕才能把一行读完；排成一排后宽度正好填满表盘右侧，
            // 排法也和 CPU/GPU 的参数格是同一套语言。
            // 数值给得比参数格更大：这是副屏，离得远看，而且帧率本来就是这块的主角。
            var statSize = portrait ? 46 : 40;
            var stats = new Grid { VerticalAlignment = VerticalAlignment.Center };
            for (var i = 0; i < 4; i++) stats.ColumnDefinitions.Add(StarColumn(1));
            Place(stats, StatCell("平均", "Fps.AvgText", statSize), 0, 0, new Thickness(0, 0, 12, 0));
            Place(stats, StatCell("1% Low", "Fps.Low1Text", statSize), 0, 1, new Thickness(12, 0, 12, 0));
            Place(stats, StatCell("0.1% Low", "Fps.Low01Text", statSize), 0, 2, new Thickness(12, 0, 12, 0));
            Place(stats, StatCell("帧时间 ms", "Fps.FrameTimeText", statSize), 0, 3, new Thickness(12, 0, 0, 0));
            Place(body, stats, 0, 1, new Thickness(8, 0, 0, 0));

            Place(grid, body, 1, 0, new Thickness(0, 4, 0, 12));

            var charts = new Grid();
            charts.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            charts.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Place(charts, Chart(null, null, "Fps.FrameTimes", "Fps.FpsBrush", null, null, "帧时间 ms", null), 0, 0, new Thickness(0, 0, 12, 0));
            Place(charts, Chart(null, null, "Fps.FpsHistory", "Fps.FpsBrush", null, null, "帧率", null), 0, 1, new Thickness(12, 0, 0, 0));
            Place(grid, charts, 2, 0, new Thickness(0));

            return grid;
        }

        private static UIElement MetricSection(string prefix, bool portrait)
        {
            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(Star(1));

            Place(grid, Header($"{prefix}.Title", $"{prefix}.Subtitle"), 0, 0, new Thickness(0));

            // 表盘在左、参数和曲线在右：表盘要长到够大才像仪表，竖着排三行会把刻度挤成一团
            var content = new Grid();
            content.ColumnDefinitions.Add(StarColumn(1));
            content.ColumnDefinitions.Add(StarColumn(1.05));

            var gauges = new Grid();
            gauges.ColumnDefinitions.Add(StarColumn(1));
            gauges.ColumnDefinitions.Add(StarColumn(1));

            // 温度色带对齐 ViewModels 里的告警阈值：CPU 75/90°C，GPU 70/85°C
            var tempWarn = prefix == "Gpu" ? 0.70 : 0.75;
            var tempCrit = prefix == "Gpu" ? 0.85 : 0.90;

            Place(gauges, Dial($"{prefix}.PrimaryFraction", $"{prefix}.PrimaryValue", $"{prefix}.PrimaryUnit",
                $"{prefix}.PrimaryLabel", $"{prefix}.PrimaryBrush", 0, 100, 40, 8, 0.75, 0.90, false, 34, 12, 11, false),
                0, 0, new Thickness(0, 0, 8, 0));
            Place(gauges, Dial($"{prefix}.SecondaryFraction", $"{prefix}.SecondaryValue", $"{prefix}.SecondaryUnit",
                $"{prefix}.SecondaryLabel", $"{prefix}.SecondaryBrush", 0, 100, 40, 8, tempWarn, tempCrit, false, 34, 12, 11, false),
                0, 1, new Thickness(8, 0, 0, 0));
            Place(content, gauges, 0, 0, new Thickness(0, 0, 24, 0));

            var side = new Grid();
            side.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            side.RowDefinitions.Add(Star(1));
            Place(side, ExtrasRow(prefix, portrait), 0, 0, new Thickness(0, 0, 0, 14));
            Place(side, Chart($"{prefix}.Series1Label", $"{prefix}.Series2Label",
                $"{prefix}.Series1", $"{prefix}.Series1Brush",
                $"{prefix}.Series2", $"{prefix}.Series2Brush"), 1, 0, new Thickness(0));

            Place(content, side, 0, 1, new Thickness(0));
            Place(grid, content, 1, 0, new Thickness(0, 4, 0, 0));

            return grid;
        }

        /// <summary>两个风扇单独一组小表盘，各一个指针表。</summary>
        private static UIElement FanSection()
        {
            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(Star(1));

            Place(grid, Header("Fans.Title", "Fans.Subtitle"), 0, 0, new Thickness(0));

            var dials = new Grid();
            dials.ColumnDefinitions.Add(StarColumn(1));
            dials.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1) });
            dials.ColumnDefinitions.Add(StarColumn(1));

            Place(dials, Dial("Fans.CpuFraction", "Fans.CpuValue", "Fans.CpuUnit", "Fans.CpuLabel", "Fans.CpuBrush",
                0, 6000, 30, 5, 0.70, 0.90, false, 30, 10, 11, false), 0, 0, new Thickness(0, 0, 8, 0));
            // 两个表盘各自居中在半幅里，中间空得发慌；加一条竖线把空白变成"左右两格"，和读数区同一套分隔语言
            Place(dials, Divider(), 0, 1, new Thickness(0, 10, 0, 10));
            Place(dials, Dial("Fans.GpuFraction", "Fans.GpuValue", "Fans.GpuUnit", "Fans.GpuLabel", "Fans.GpuBrush",
                0, 6000, 30, 5, 0.70, 0.90, false, 30, 10, 11, false), 0, 2, new Thickness(8, 0, 0, 0));

            Place(grid, dials, 1, 0, new Thickness(0, 4, 0, 0));
            return grid;
        }

        /// <summary>
        /// 一个完整的指针表：200×200 的设计方块里放表盘和读数，外面套 Viewbox 等比缩放。
        /// 这样读数和刻度的相对位置永远对得上，表盘变大变小都不用重新排。
        /// </summary>
        private static UIElement Dial(string fractionPath, string valuePath, string? unitPath, string labelPath, string brushPath,
            double min, double max, int ticks, int majorStep, double warnAt, double critAt, bool lowIsBad,
            double valueSize, double unitSize, double captionSize, bool halo)
        {
            var square = new Grid { Width = 200, Height = 200 };

            var arc = new ArcGauge
            {
                Width = 200,
                Height = 200,
                Thickness = 9,
                TickCount = ticks,
                MajorStep = majorStep,
                MinValue = min,
                MaxValue = max,
                WarnAt = warnAt,
                CritAt = critAt,
                LowIsBad = lowIsBad,
                Track = Hair,
                LabelBrush = Label,
                Face = Face,
                Bezel = Bezel,
                Glass = Glass
            };
            arc.SetBinding(ArcGauge.FractionProperty, new Binding(fractionPath));
            arc.SetBinding(ArcGauge.StrokeProperty, new Binding(brushPath));
            square.Children.Add(arc);

            // 读数放在表盘下半的缺口里，指针和轴帽占正中
            var readout = new StackPanel
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 126, 0, 0)
            };

            var valueRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            var value = Bound(valuePath, valueSize, Value, NumberFont, FontWeights.Bold);
            value.SetBinding(TextBlock.ForegroundProperty, new Binding(brushPath));
            valueRow.Children.Add(value);

            if (unitPath != null)
            {
                var unit = Bound(unitPath, unitSize, Label);
                unit.Margin = new Thickness(3, 0, 0, valueSize * 0.36);
                unit.VerticalAlignment = VerticalAlignment.Bottom;
                valueRow.Children.Add(unit);
            }

            if (halo)
            {
                // 数字后面垫一层模糊的同色文字当辉光，颜色跟着读数好坏变
                var glow = Bound(valuePath, valueSize, Value, NumberFont, FontWeights.Bold, HorizontalAlignment.Center);
                glow.SetBinding(TextBlock.ForegroundProperty, new Binding(brushPath));
                glow.Opacity = 0.5;
                glow.Effect = new BlurEffect { Radius = 10, KernelType = KernelType.Gaussian };

                var layer = new Grid { HorizontalAlignment = HorizontalAlignment.Center };
                layer.Children.Add(glow);
                layer.Children.Add(valueRow);
                readout.Children.Add(layer);
            }
            else
            {
                readout.Children.Add(valueRow);
            }

            readout.Children.Add(Bound(labelPath, captionSize, Label, null, null, HorizontalAlignment.Center));
            square.Children.Add(readout);

            var scaler = new Viewbox { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.Both };
            scaler.Child = square;
            return scaler;
        }

        private static UIElement ExtrasRow(string prefix, bool portrait)
        {
            // CPU 区块只有功耗和频率两格（风扇已经单独成组），GPU 有三格。
            // CPU 两格按 2:1 分，GPU 三格按 1:1:1 分 —— 两种情况下「频率」都从总宽的 2/3 处开始，
            // 上下两块参差不起来。（两格各给相同权重只是对半分，频率还是停在 1/2 处。）
            var count = prefix == "Cpu" ? 2 : 3;

            var extras = new Grid();
            for (var i = 0; i < count; i++)
            {
                var weight = count == 2 && i == 0 ? 2.0 : 1.0;
                extras.ColumnDefinitions.Add(StarColumn(weight));
            }

            for (var i = 0; i < count; i++)
            {
                Place(extras, ExtraCell($"{prefix}.Extra{i + 1}Label", $"{prefix}.Extra{i + 1}Value", portrait),
                    0, i, new Thickness(0, 0, i < count - 1 ? 12 : 0, 0));
            }

            return extras;
        }

        private static UIElement Readout(string prefix, bool portrait)
        {
            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(Star(1));
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // 读数区是「小卡片」：标题字号和上下留白都比上面的大区块收一档，
            // 竖屏上外设区接进来之后整块面板的高度很紧，这几像素就是标签会不会被挤掉的分界。
            Place(grid, Header($"{prefix}.Title", $"{prefix}.Note", 22, 6), 0, 0, new Thickness(0));

            var pairs = new Grid();
            pairs.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            pairs.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // 横屏每张读数卡片只有半边宽，读数字号收小一档，三格才排得下
            var valueSize = portrait ? 32 : 26;

            Place(pairs, PairCell($"{prefix}.Label1", $"{prefix}.Value1", $"{prefix}.Unit1", $"{prefix}.Value1Brush", valueSize),
                0, 0, new Thickness(0, 0, 10, 0));
            Place(pairs, PairCell($"{prefix}.Label2", $"{prefix}.Value2", $"{prefix}.Unit2", $"{prefix}.Value2Brush", valueSize),
                0, 1, new Thickness(10, 0, 0, 0));

            // 第三格：标签为空就整个收掉，前两格自动撑满。
            // 用固定宽度而不是 Auto：Auto 会被前两格（Star）挤到没有位置，单位就贴到右边缘被裁掉。
            var third = PairCell($"{prefix}.Label3", $"{prefix}.Value3", $"{prefix}.Unit3", $"{prefix}.Value3Brush", valueSize);
            third.SetBinding(VisibilityProperty, new Binding($"{prefix}.Label3")
            {
                Converter = new StringEmptyToVisibilityConverter()
            });
            third.MinWidth = portrait ? 96 : 84;
            pairs.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Place(pairs, third, 0, 2, new Thickness(portrait ? 16 : 10, 0, 0, 0));

            Place(grid, pairs, 1, 0, new Thickness(0, 2, 0, 6));

            var bar = new BarControl { Height = 3, Track = Hair };
            bar.SetBinding(BarControl.FractionProperty, new Binding($"{prefix}.Fraction"));
            bar.SetBinding(BarControl.FillProperty, new Binding($"{prefix}.BarBrush"));
            bar.SetBinding(VisibilityProperty, new Binding($"{prefix}.BarVisibility"));
            Place(grid, bar, 2, 0, new Thickness(0));

            return grid;
        }

        private static UIElement Header(string titlePath, string? subtitlePath, double titleSize = 26, double ruleMargin = 8)
        {
            var panel = new StackPanel();

            // 标题一行：标题固定宽，副标题吃掉剩下的宽度。副标题（硬件型号）要能写全，
            // 所以不用固定 MaxWidth —— 固定 360 会把「AMD Ryzen 9 7940HX with Radeon Graphics」砍掉一截；
            // 只有真的长到放不下时才用省略号收尾。
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.Children.Add(Bound(titlePath, titleSize, Value, NumberFont, FontWeights.SemiBold));

            if (subtitlePath != null)
            {
                var subtitle = Bound(subtitlePath, titleSize >= 26 ? 16 : 14, Label);
                subtitle.Margin = new Thickness(12, 6, 0, 0);
                subtitle.TextTrimming = TextTrimming.CharacterEllipsis;
                Grid.SetColumn(subtitle, 1);
                row.Children.Add(subtitle);
            }

            panel.Children.Add(row);
            panel.Children.Add(new Border
            {
                Height = 1,
                Background = Rule,
                Margin = new Thickness(0, ruleMargin, 0, ruleMargin)
            });

            return panel;
        }

        private static UIElement ExtraCell(string labelPath, string valuePath, bool portrait)
        {
            var panel = new StackPanel();
            panel.Children.Add(Bound(labelPath, portrait ? 15 : 13, Label));
            panel.Children.Add(Bound(valuePath, portrait ? 24 : 19, Value, NumberFont));
            return panel;
        }

        private static FrameworkElement PairCell(string labelPath, string valuePath, string unitPath, string brushPath, double valueSize = 34)
        {
            var panel = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            panel.Children.Add(Bound(labelPath, 14, Label));

            var row = new StackPanel { Orientation = Orientation.Horizontal };
            var value = Bound(valuePath, valueSize, Value, NumberFont, FontWeights.SemiBold);
            value.SetBinding(TextBlock.ForegroundProperty, new Binding(brushPath));
            row.Children.Add(value);

            var unit = Bound(unitPath, 16, Label);
            unit.Margin = new Thickness(6, 0, 0, valueSize * 0.18);
            unit.VerticalAlignment = VerticalAlignment.Bottom;
            row.Children.Add(unit);

            panel.Children.Add(row);
            return panel;
        }

        /// <summary>图例项：一小段和曲线同色的短横线 + 文字。文字可以绑 ViewModel，也可以是字面量。</summary>
        private static UIElement Legend(string? labelPath, string? literal, string brushPath, double leftMargin)
        {
            var panel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(leftMargin, 0, 0, 0)
            };

            var swatch = new Border
            {
                Width = 16,
                Height = 3,
                CornerRadius = new CornerRadius(1.5),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 7, 0)
            };
            swatch.SetBinding(BackgroundProperty, new Binding(brushPath));
            panel.Children.Add(swatch);

            panel.Children.Add(labelPath != null ? Bound(labelPath, 14, Label) : Literal(literal ?? string.Empty, 14, Label));
            return panel;
        }

        /// <summary>统计格：标签在上、数值在下，和 CPU/GPU 的参数格同一套排法。</summary>
        private static UIElement StatCell(string label, string valuePath, double valueSize)
        {
            var panel = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            panel.Children.Add(Literal(label, 16, Label));
            panel.Children.Add(Bound(valuePath, valueSize, Value, NumberFont, FontWeights.SemiBold));
            return panel;
        }

        /// <summary>
        /// 曲线区块：顶部一行图例，下面是曲线。
        /// 图例每项带一小段和曲线同色的短横线，没有色块的话「占用 %」「温度 °C」和下面两条线的对应关系只能靠猜。
        /// </summary>
        private static UIElement Chart(string? label1Path, string? label2Path, string valuesPath, string strokePath,
            string? secondValuesPath, string? secondStrokePath, string? literal1 = null, string? literal2 = null)
        {
            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(Star(1));

            // 图例项：前面有图例时用「·」隔开，没有就不加
            var caption = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
            if (label1Path != null || literal1 != null)
            {
                caption.Children.Add(Legend(label1Path, literal1, strokePath, 0));
            }
            if (label2Path != null || literal2 != null)
            {
                caption.Children.Add(Legend(label2Path, literal2, secondStrokePath ?? strokePath, 18));
            }

            Place(grid, caption, 0, 0, new Thickness(0));

            var spark = new Sparkline { MinValue = 0 };
            spark.SetBinding(Sparkline.ValuesProperty, new Binding(valuesPath));
            spark.SetBinding(Sparkline.StrokeProperty, new Binding(strokePath));
            if (secondValuesPath != null && secondStrokePath != null)
            {
                spark.SetBinding(Sparkline.SecondValuesProperty, new Binding(secondValuesPath));
                spark.SetBinding(Sparkline.SecondStrokeProperty, new Binding(secondStrokePath));
            }

            Place(grid, spark, 1, 0, new Thickness(0));
            return grid;
        }

        private static Grid TwoColumns(UIElement first, UIElement? second)
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = StarLength(1) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = StarLength(1) });
            Place(grid, first, 0, 0, new Thickness(0, 0, 16, 0));
            if (second != null)
            {
                Place(grid, Divider(), 0, 1, new Thickness(0, 6, 0, 6));
                Place(grid, second, 0, 2, new Thickness(16, 0, 0, 0));
            }
            return grid;
        }

        /// <summary>竖向分隔细线：上下两端渐隐，和标题下那条横线是同一套语言。</summary>
        private static UIElement Divider()
        {
            var edge = Color.FromRgb(0x6E, 0x6E, 0x6E);
            var brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(0, edge.R, edge.G, edge.B), 0));
            brush.GradientStops.Add(new GradientStop(edge, 0.3));
            brush.GradientStops.Add(new GradientStop(edge, 0.7));
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(0, edge.R, edge.G, edge.B), 1));
            brush.Freeze();

            return new Border { Width = 1, Background = brush };
        }

        private static TextBlock Bound(string path, double size, Brush brush, string? font = null,
            FontWeight? weight = null, HorizontalAlignment align = HorizontalAlignment.Left)
        {
            var block = new TextBlock
            {
                FontSize = size,
                Foreground = brush,
                HorizontalAlignment = align,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };

            if (font != null) block.FontFamily = new FontFamily(font);
            if (weight.HasValue) block.FontWeight = weight.Value;

            block.SetBinding(TextBlock.TextProperty, new Binding(path));
            return block;
        }

        private static TextBlock Literal(string text, double size, Brush brush, string? font = null,
            FontWeight? weight = null, HorizontalAlignment align = HorizontalAlignment.Left)
        {
            var block = new TextBlock
            {
                Text = text,
                FontSize = size,
                Foreground = brush,
                HorizontalAlignment = align,
                VerticalAlignment = VerticalAlignment.Center
            };

            if (font != null) block.FontFamily = new FontFamily(font);
            if (weight.HasValue) block.FontWeight = weight.Value;

            return block;
        }

        private static RowDefinition Star(double weight) => new() { Height = new GridLength(weight, GridUnitType.Star) };

        private static ColumnDefinition StarColumn(double weight) => new() { Width = new GridLength(weight, GridUnitType.Star) };

        private static GridLength StarLength(double weight) => new(weight, GridUnitType.Star);

        private static void Place(Grid grid, UIElement child, int row, int column, Thickness margin)
        {
            Grid.SetRow(child, row);
            Grid.SetColumn(child, column);
            if (child is FrameworkElement element) element.Margin = margin;
            grid.Children.Add(child);
        }

        private static Brush Freeze(string hex)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            brush.Freeze();
            return brush;
        }

        private static Brush Radial(Color center, Color edge)
        {
            var brush = new RadialGradientBrush();
            brush.GradientStops.Add(new GradientStop(center, 0));
            brush.GradientStops.Add(new GradientStop(edge, 1));
            brush.Freeze();
            return brush;
        }

        private static Brush BezelBrush()
        {
            var brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            brush.GradientStops.Add(new GradientStop(Color.FromRgb(0x62, 0x62, 0x62), 0));
            brush.GradientStops.Add(new GradientStop(Color.FromRgb(0x24, 0x24, 0x24), 0.55));
            brush.GradientStops.Add(new GradientStop(Color.FromRgb(0x44, 0x44, 0x44), 1));
            brush.Freeze();
            return brush;
        }

        private static Brush HorizontalRule()
        {
            var amber = ((SolidColorBrush)Palette.Amber).Color;

            var brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
            brush.GradientStops.Add(new GradientStop(amber, 0));
            brush.GradientStops.Add(new GradientStop(amber, 0.05));
            brush.GradientStops.Add(new GradientStop(Color.FromRgb(0x6E, 0x6E, 0x6E), 0.16));
            brush.GradientStops.Add(new GradientStop(Color.FromRgb(0x16, 0x16, 0x16), 1));
            brush.Freeze();
            return brush;
        }
    }
}
