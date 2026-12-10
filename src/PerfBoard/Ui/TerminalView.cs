using System;
using System.Collections.Generic;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using PerfBoard.Core;

namespace PerfBoard.Ui
{
    /// <summary>
    /// 终端字符风格：纯等宽字、字符画进度条和曲线，绿字深底，
    /// 只有越界时才换成琥珀和红。
    /// 字号和行距按舞台尺寸算：最宽的一行决定字号（横向不溢出），
    /// 剩下的高度平均分给每一行（纵向填满），所以竖屏横屏都能铺满。
    /// </summary>
    public sealed class TerminalView : UserControl
    {
        private const string MonoFont = "Consolas";
        private const int BarWidth = 40;
        private const string Blocks = "▁▂▃▄▅▆▇█";

        private const double PadX = 20;
        private const double PadY = 18;
        private const double MinFontSize = 9;
        private const double MaxFontSize = 26;

        /// <summary>量宽度用的参考字号。字宽和字号成正比，用大字号量再折算，比直接量 1 号字准。</summary>
        private const double RefFontSize = 100;

        /// <summary>设备图标占位：边长和它后面的空隙，都按字号算，所以整套缩放不会错位。</summary>
        private const double IconSize = 1.25;
        private const double IconGap = 0.45;

        /// <summary>读数区里名字最多占多少列，超了就截断——不能让一个超长设备名把整块面板的字号顶小。</summary>
        private const int MaxNameColumns = 26;

        /// <summary>帧率/CPU/GPU 副标题最多占多少列，理由同上。</summary>
        private const int MaxSubtitleColumns = 60;

        /// <summary>底色和应用主体色（Theme.xaml 的 BgRoot）保持一致，不用纯黑。</summary>
        private static readonly Brush Bg = Freeze("#07090D");
        private static readonly Brush Green = Freeze("#57E389");
        private static readonly Brush Dim = Freeze("#2F7D52");
        private static readonly Brush Amber = Freeze("#FFB000");
        private static readonly Brush Red = Freeze("#FF453A");

        private readonly DashboardViewModel _vm;
        private readonly AppConfig _config;
        private readonly StackPanel _lines;

        private double _lastWidth;
        private double _lastHeight;
        private double _fontSize = 18;
        private double _lineHeight = 25;

        /// <summary>分隔线长度：按可用宽度算出来的字符数，会跟着舞台尺寸变。</summary>
        private int _ruleWidth = 78;

        /// <summary>曲线宽度：同样按可用宽度算，曲线行正好铺满整行。</summary>
        private int _sparkWidth = 41;

        /// <summary>上一次排版时有多少行。行数变了（设备接入/断开）就得重排。</summary>
        private int _fittedCount = -1;

        /// <param name="stage">舞台的设计尺寸。字号和行距在构造时就按它算好，布局一次到位。</param>
        public TerminalView(DashboardViewModel vm, AppConfig config, Size stage)
        {
            _vm = vm;
            _config = config;

            // 每行一个 TextBlock：TextBlock 自带的 LineHeight 对 LineBreak 分隔的行不生效，
            // 行高只能靠固定每块的高度来控制。
            _lines = new StackPanel
            {
                Background = Bg,
                Margin = new Thickness(PadX, PadY, PadX, PadY)
            };

            Content = _lines;
            _lastWidth = stage.Width;
            _lastHeight = stage.Height;
            Layout(force: true);
        }

        /// <summary>舞台尺寸变了才重算，正常情况下构造时已经算好，不会走到这里。</summary>
        protected override Size ArrangeOverride(Size finalSize)
        {
            if (Math.Abs(finalSize.Width - _lastWidth) > 0.5 || Math.Abs(finalSize.Height - _lastHeight) > 0.5)
            {
                _lastWidth = finalSize.Width;
                _lastHeight = finalSize.Height;
                Layout(force: true);
            }

            return base.ArrangeOverride(finalSize);
        }

        /// <summary>
        /// 每秒调用。内容变宽了（比如副标题换成了一长串窗口标题）就立刻缩字号，
        /// 变窄了也不急着放大，等宽出四分之一再放，避免字号跟着数字上下跳。
        /// </summary>
        public void Refresh() => Layout(force: false);

        /// <summary>
        /// 按当前内容重算字号、行距和字符行宽，然后画出来。
        /// 字号只看文字行——分隔线和曲线行都按可用宽度自适应铺满，不参与最宽行计算，
        /// 否则它们会把字号顶小。行距把可用高度平均分给每一行。
        /// </summary>
        private void Layout(bool force)
        {
            var availW = _lastWidth - PadX * 2;
            var availH = _lastHeight - PadY * 2;
            if (availW <= 60 || availH <= 60) return;

            var lines = Build();
            var widest = WidestAtUnitFont(lines);
            if (widest <= 0) return;

            var count = lines.Count;

            // 横向：最宽的一行决定字号上限。
            // 纵向：行数多了（比如接进来一堆外设）放不下时也要收字号，不然最后几行会被挤出屏幕。
            var cap = Math.Min(MaxFontSize, availH / count / 1.15);
            var required = Math.Min(availW / widest, cap);

            // 已经在能放下的范围内就不动它。留 2% 的余量：下面那道「实测保险」可能把字号再压一点点，
            // 不留余量的话会每秒钟都判定成需要重排。
            if (!force && count == _fittedCount && required >= _fontSize * 0.98 && required <= _fontSize * 1.25)
            {
                Render(lines);
                return;
            }

            var fontSize = Math.Max(MinFontSize, required);

            // 保险：字宽和字号只是近似成正比，按最终字号再实测一次，还超就继续收
            for (var i = 0; i < 4; i++)
            {
                var actual = WidestAt(lines, fontSize);
                if (actual <= availW) break;
                var next = fontSize * availW / actual * 0.995;
                if (next < MinFontSize)
                {
                    fontSize = MinFontSize;
                    break;
                }

                fontSize = next;
            }

            _fontSize = fontSize;
            _ruleWidth = FitRule(availW, fontSize);
            _sparkWidth = FitSpark(availW, fontSize);
            _lineHeight = Math.Max(fontSize * 1.15, availH / count);
            _fittedCount = count;

            // 分隔线和曲线的长度变了，重新生成一遍内容再画
            Render(Build());
        }

        /// <summary>分隔线：按实测宽度收敛到刚好铺满又不超过可用宽度。</summary>
        private static int FitRule(double availW, double fontSize)
        {
            var columns = Math.Max(20, (int)Math.Floor(availW / Math.Max(0.1, MeasureText("═", fontSize))));
            while (columns > 20 && MeasureText(new string('═', columns), fontSize) > availW) columns--;
            return columns;
        }

        /// <summary>
        /// 曲线行：方块字符 ▁▂▃▄▅▆▇ 在 Consolas 下会回退到全角字体，每个比普通字符宽一倍左右，
        /// 所以不能按普通字符算宽度，要按整行实测收敛，否则渲染出来会溢出容器。
        /// 收敛时用最宽的那个方块字符做上界，保证混排出来的真实行一定放得下。
        /// </summary>
        private static int FitSpark(double availW, double fontSize)
        {
            const string prefix = "   use  ";
            var prefixWidth = MeasureText(prefix, fontSize);

            var widest = 0.0;
            var average = 0.0;
            foreach (var block in Blocks)
            {
                var w = MeasureText(block.ToString(), fontSize);
                widest = Math.Max(widest, w);
                average += w / Blocks.Length;
            }

            if (widest <= 0) return 40;

            var spark = Math.Max(10, (int)Math.Floor((availW - prefixWidth) / average));
            while (spark > 10 && prefixWidth + spark * widest > availW) spark--;
            return Math.Max(10, spark);
        }

        /// <summary>文字行在 1 号字下的宽度（图标行还要加上图标的占位）。</summary>
        private static double WidestAtUnitFont(List<TermLine> lines)
        {
            var widest = 0.0;
            foreach (var line in lines)
            {
                if (line.IsRule || line.IsSpark) continue;
                var width = MeasureText(line.Text, RefFontSize) / RefFontSize;
                if (line.Icon != null) width += IconSize + IconGap;
                widest = Math.Max(widest, width);
            }

            return widest;
        }

        /// <summary>文字行在指定字号下的实际宽度。</summary>
        private static double WidestAt(List<TermLine> lines, double fontSize)
        {
            var widest = 0.0;
            foreach (var line in lines)
            {
                if (line.IsRule || line.IsSpark) continue;
                var width = MeasureText(line.Text, fontSize);
                if (line.Icon != null) width += (IconSize + IconGap) * fontSize;
                widest = Math.Max(widest, width);
            }

            return widest;
        }

        private void Render(List<TermLine> lines)
        {
            _lines.Children.Clear();

            foreach (var line in lines)
            {
                var block = new TextBlock
                {
                    FontFamily = new FontFamily(MonoFont),
                    FontSize = _fontSize,
                    LineHeight = _lineHeight,
                    LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                    Foreground = Green,
                    Height = _lineHeight,
                    TextWrapping = TextWrapping.NoWrap,
                    VerticalAlignment = VerticalAlignment.Center
                };

                foreach (var run in line.Runs) block.Inlines.Add(run);

                if (line.Icon == null)
                {
                    _lines.Children.Add(block);
                    continue;
                }

                // 带图标的行：图标和文字并排，图标按字号缩放，和文字同一套比例
                var size = _fontSize * IconSize;
                var row = new StackPanel { Orientation = Orientation.Horizontal, Height = _lineHeight };
                row.Children.Add(new DeviceIcon
                {
                    Kind = line.Icon,
                    Stroke = line.IconBrush,
                    Width = size,
                    Height = size,
                    Margin = new Thickness(0, 0, _fontSize * IconGap, 0),
                    VerticalAlignment = VerticalAlignment.Center
                });
                row.Children.Add(block);
                _lines.Children.Add(row);
            }
        }

        /// <summary>
        /// 量一段文字在指定字号下的宽度。必须用 TextBlock 本身来量——
        /// FormattedText 对回退字体的解析和 TextBlock 不一样，量出来的宽度对不上，
        /// 结果就是算好的排版渲染时溢出容器。探针只建一次，反复改 Text 复用，省掉每秒几十次分配。
        /// </summary>
        private static TextBlock? _probe;

        private static double MeasureText(string text, double fontSize)
        {
            _probe ??= new TextBlock
            {
                FontFamily = new FontFamily(MonoFont),
                TextWrapping = TextWrapping.NoWrap
            };

            _probe.FontSize = fontSize;
            _probe.Text = text;
            _probe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return _probe.DesiredSize.Width;
        }

        private List<TermLine> Build()
        {
            var lines = new List<TermLine>();

            lines.Add(Line((" PerfBoard", Dim)));
            lines.Add(Rule());

            if (_config.ShowFps) AddFps(lines);
            if (_config.ShowCpu) AddMetric(lines, "CPU", _vm.Cpu);
            if (_config.ShowGpu) AddMetric(lines, "GPU", _vm.Gpu);
            if (_config.ShowFanBattery) AddFans(lines);

            var readouts = new List<SmallCardViewModel>();
            if (_config.ShowMemory) readouts.Add(_vm.Memory);
            if (_config.ShowDisk) readouts.Add(_vm.Disk);
            if (_config.ShowNetwork) readouts.Add(_vm.Network);
            if (_config.ShowFanBattery) readouts.Add(_vm.Battery);

            if (readouts.Count > 0)
            {
                lines.Add(Rule());
                foreach (var readout in readouts)
                {
                    lines.Add(ReadoutTitle(readout));
                    lines.Add(ReadoutValues(readout));
                }
            }

            if (_config.ShowPeripherals && _vm.Peripherals.Count > 0)
            {
                lines.Add(Rule());
                AddPeripherals(lines);
            }

            lines.Add(Rule());

            return lines;
        }

        private void AddFps(List<TermLine> lines)
        {
            var fps = _vm.Fps;

            lines.Add(Line((" 帧率  ", Dim), (ClipText(fps.Subtitle, MaxSubtitleColumns), Dim)));
            lines.Add(Line(
                ("   fps  ", Dim), (Pad(fps.FpsText, 5), Tone(fps.FpsBrush)),
                ("  ", Dim), (Bar(fps.FpsFraction, BarWidth), Tone(fps.FpsBrush)),
                ("  avg ", Dim), (fps.AvgText, Green)));
            lines.Add(Line(
                ("   1%low ", Dim), (Pad(fps.Low1Text, 5), Green),
                ("  0.1%low ", Dim), (Pad(fps.Low01Text, 5), Green),
                ("  ft ", Dim), (fps.FrameTimeText, Green), (" ms", Dim)));
            lines.Add(Line(("   ft   ", Dim), (Spark(fps.FrameTimes), Green)));
            lines.Add(Line(("   fps  ", Dim), (Spark(fps.FpsHistory), Green)));
            lines.Add(Rule());
        }

        private void AddMetric(List<TermLine> lines, string title, MetricCardViewModel metric)
        {
            lines.Add(Line((" " + title + "  ", Dim), (ClipText(metric.Subtitle, MaxSubtitleColumns), Dim)));
            lines.Add(Line(
                ("   use  ", Dim), (Pad(metric.PrimaryValue + metric.PrimaryUnit, 6), Tone(metric.PrimaryBrush)),
                ("  ", Dim), (Bar(metric.PrimaryFraction, BarWidth), Tone(metric.PrimaryBrush)),
                ("  " + metric.SecondaryLabel + " ", Dim), (metric.SecondaryValue + metric.SecondaryUnit, Tone(metric.SecondaryBrush))));
            lines.Add(Line(
                ("   " + metric.Extra1Label + " ", Dim), (Pad(metric.Extra1Value, 14), Green),
                ("  " + metric.Extra2Label + " ", Dim), (Pad(metric.Extra2Value, 12), Green),
                ("  " + metric.Extra3Label + " ", Dim), (metric.Extra3Value, Green)));
            lines.Add(Line(("   use  ", Dim), (Spark(metric.Series1), Tone(metric.Series1Brush))));
            lines.Add(Line(("   temp ", Dim), (Spark(metric.Series2), Tone(metric.Series2Brush))));
            lines.Add(Rule());
        }

        /// <summary>两个风扇单独一行，和表盘风格里的风扇表盘组对应。</summary>
        private void AddFans(List<TermLine> lines)
        {
            var fans = _vm.Fans;

            lines.Add(Line((" " + fans.Title + "  ", Dim)));
            lines.Add(Line(
                ("   " + fans.CpuLabel + " ", Dim), (Pad(fans.CpuValue + " " + fans.CpuUnit, 12), Tone(fans.CpuBrush)),
                ("   " + fans.GpuLabel + " ", Dim), (Pad(fans.GpuValue + " " + fans.GpuUnit, 12), Tone(fans.GpuBrush))));
            lines.Add(Rule());
        }

        /// <summary>
        /// 外设电量：每台一行，前面的图标表示类型，颜色跟着电量走。
        /// 名字列和类型列按实际内容对齐，几台设备接进来时一眼能分清谁是谁。
        /// </summary>
        private void AddPeripherals(List<TermLine> lines)
        {
            var devices = _vm.Peripherals;

            var nameColumns = 0;
            var kindColumns = 0;
            var percentColumns = 0;
            foreach (var device in devices)
            {
                nameColumns = Math.Max(nameColumns, DisplayWidth(ClipText(device.DisplayName, MaxNameColumns)));
                kindColumns = Math.Max(kindColumns, DisplayWidth(device.KindNote));
                percentColumns = Math.Max(percentColumns, DisplayWidth(device.PercentLabel));
            }

            lines.Add(Line((" 外设", Dim)));

            foreach (var device in devices)
            {
                var tone = Tone(device.Brush);
                var line = Line(
                    (" ", Dim),
                    (PadTo(ClipText(device.DisplayName, MaxNameColumns), nameColumns) + "  ", Green),
                    (PadTo(device.KindNote, kindColumns) + "  ", Dim),
                    (PadLeftTo(device.PercentLabel, percentColumns) + "  ", tone),
                    (device.HasPercent ? Bar(device.Fraction, 16) : string.Empty, tone));
                line.Icon = device.Kind;
                line.IconBrush = tone;
                lines.Add(line);
            }
        }

        /// <summary>
        /// 读数区每项两行：标题行带备注，值行只放数值。
        /// 挤在一行里备注会把整行顶得很宽，字号就撑不大了。
        /// </summary>
        private static TermLine ReadoutTitle(SmallCardViewModel readout)
        {
            var line = Line((" " + readout.Title + "  ", Dim));
            if (readout.Note.Length > 0) line.Add(new Run(readout.Note) { Foreground = Dim });
            return line;
        }

        private static TermLine ReadoutValues(SmallCardViewModel readout)
        {
            var line = Line(
                ("   " + readout.Label1 + " ", Dim), (readout.Value1 + " " + readout.Unit1, Tone(readout.Value1Brush)),
                ("   ", Dim),
                (readout.Label2 + " ", Dim), (readout.Value2 + " " + readout.Unit2, Tone(readout.Value2Brush)));

            // 第三格有标签才显示（磁盘的温度）
            if (readout.Label3.Length > 0)
            {
                line.Add(new Run("   " + readout.Label3 + " ") { Foreground = Dim });
                line.Add(new Run(readout.Value3 + " " + readout.Unit3) { Foreground = Tone(readout.Value3Brush) });
            }

            if (readout.BarVisibility == Visibility.Visible)
            {
                line.Add(new Run("  " + Bar(readout.Fraction, 20)) { Foreground = Tone(readout.BarBrush) });
            }

            return line;
        }

        private static TermLine Line(params (string Text, Brush Brush)[] parts)
        {
            var line = new TermLine();
            foreach (var (text, brush) in parts)
            {
                line.Add(new Run(text) { Foreground = brush });
            }

            return line;
        }

        private TermLine Rule() => Line((new string('═', _ruleWidth), Dim));

        private static string Pad(string text, int width) =>
            text.Length >= width ? text : text + new string(' ', width - text.Length);

        /// <summary>按显示宽度补空格：中文和全角符号占两列，不然列对不齐。</summary>
        private static string PadTo(string text, int columns)
        {
            var width = DisplayWidth(text);
            return width >= columns ? text : text + new string(' ', columns - width);
        }

        /// <summary>同 PadTo，但是右对齐（电量那一列数字右对齐看着整齐）。</summary>
        private static string PadLeftTo(string text, int columns)
        {
            var width = DisplayWidth(text);
            return width >= columns ? text : new string(' ', columns - width) + text;
        }

        /// <summary>按显示宽度截断，超了用「…」收尾。</summary>
        private static string ClipText(string text, int columns)
        {
            if (DisplayWidth(text) <= columns) return text;

            var builder = new StringBuilder(text.Length);
            var width = 0;
            foreach (var ch in text)
            {
                var w = IsWide(ch) ? 2 : 1;
                if (width + w > columns - 1) break;
                builder.Append(ch);
                width += w;
            }

            return builder.Append('…').ToString();
        }

        private static int DisplayWidth(string text)
        {
            var width = 0;
            foreach (var ch in text) width += IsWide(ch) ? 2 : 1;
            return width;
        }

        /// <summary>东亚宽字符：中文、全角标点、假名、谚文这些在等宽字体里占两列。</summary>
        private static bool IsWide(char ch) =>
            ch >= 0x1100 &&
            (ch <= 0x115F || ch == 0x2329 || ch == 0x232A ||
             (ch >= 0x2E80 && ch <= 0xA4CF && ch != 0x303F) ||
             (ch >= 0xAC00 && ch <= 0xD7A3) ||
             (ch >= 0xF900 && ch <= 0xFAFF) ||
             (ch >= 0xFE30 && ch <= 0xFE6F) ||
             (ch >= 0xFF00 && ch <= 0xFF60) ||
             (ch >= 0xFFE0 && ch <= 0xFFE6));

        private static string Bar(double fraction, int width)
        {
            if (double.IsNaN(fraction)) fraction = 0;
            var filled = (int)Math.Round(Math.Clamp(fraction, 0, 1) * width);
            return "[" + new string('█', filled) + new string('░', width - filled) + "]";
        }

        private string Spark(double[] values) => Spark(values, _sparkWidth);

        private static string Spark(double[] values, int width)
        {
            if (values.Length == 0) return new string(' ', width);

            double max = 0;
            foreach (var value in values)
            {
                if (value > max) max = value;
            }

            if (max <= 0) max = 1;

            var builder = new StringBuilder(width);
            for (var i = 0; i < width; i++)
            {
                var index = (int)((i + 0.5) / width * values.Length);
                if (index >= values.Length) index = values.Length - 1;
                var level = (int)Math.Clamp(values[index] / max, 0, 1) * (Blocks.Length - 1);
                builder.Append(Blocks[level]);
            }

            return builder.ToString();
        }

        /// <summary>终端里只保留绿、琥珀、红三种字色，其余一律当正常值。</summary>
        private static Brush Tone(Brush brush)
        {
            if (ReferenceEquals(brush, Palette.Red)) return Red;
            if (ReferenceEquals(brush, Palette.Orange)) return Amber;
            if (ReferenceEquals(brush, Palette.Dim)) return Dim;
            return Green;
        }

        private static Brush Freeze(string hex)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            brush.Freeze();
            return brush;
        }

        /// <summary>
        /// 一行内容：若干个带颜色的 Run，可选带一个设备图标。
        /// Run 每次都要新建——一个 Run 只能挂在一个 TextBlock 上，复用会抛异常。
        /// </summary>
        private sealed class TermLine
        {
            public readonly List<Run> Runs = new();
            public string? Icon;
            public Brush IconBrush = Green;

            public void Add(Run run) => Runs.Add(run);

            /// <summary>整行的文字，量宽度用。</summary>
            public string Text
            {
                get
                {
                    if (Runs.Count == 1) return Runs[0].Text;
                    var builder = new StringBuilder();
                    foreach (var run in Runs) builder.Append(run.Text);
                    return builder.ToString();
                }
            }

            public bool IsRule => Runs.Count == 1 && Runs[0].Text.Length > 0 && Runs[0].Text[0] == '═';

            /// <summary>曲线行：含 block 字符（不含 █，那是进度条用的）。</summary>
            public bool IsSpark
            {
                get
                {
                    foreach (var run in Runs)
                    {
                        foreach (var ch in run.Text)
                        {
                            if (ch != '█' && Blocks.Contains(ch)) return true;
                        }
                    }

                    return false;
                }
            }
        }
    }
}
