using System;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PerfBoard.Core;
using PerfBoard.Game;
using PerfBoard.Ui;

namespace PerfBoard.Preview
{
    /// <summary>
    /// 把副屏面板离屏渲染成 PNG。跟主程序用同一套界面代码和同一套舞台尺寸算法，
    /// 所以图里看到的就是副屏上真实的样子，只是数据是假的。
    /// </summary>
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            var style = "gauge";
            var outPath = "preview.png";
            var width = 1200;
            var height = 1920;
            var scale = 1.0;
            var debug = false;
            var white = false;
            var stress = false;

            try
            {
                for (var i = 0; i < args.Length; i++)
                {
                    switch (args[i])
                    {
                        case "--style":
                            style = args[++i];
                            break;
                        case "--out":
                            outPath = args[++i];
                            break;
                        case "--width":
                            width = int.Parse(args[++i], CultureInfo.InvariantCulture);
                            break;
                        case "--height":
                            height = int.Parse(args[++i], CultureInfo.InvariantCulture);
                            break;
                        case "--scale":
                            scale = double.Parse(args[++i], CultureInfo.InvariantCulture);
                            break;
                        case "--debug":
                            debug = true;
                            break;
                        case "--white":
                            white = true;
                            break;
                        case "--stress":
                            stress = true;
                            break;
                        case "-h":
                        case "--help":
                            Usage();
                            return 0;
                        default:
                            Console.Error.WriteLine("未知参数：" + args[i]);
                            Usage();
                            return 2;
                    }
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("参数解析失败：" + ex.Message);
                Usage();
                return 2;
            }

            if (width < 200 || height < 200)
            {
                Console.Error.WriteLine("分辨率太小。");
                return 2;
            }

            if (style is not ("gauge" or "terminal" or "icons"))
            {
                Console.Error.WriteLine("只支持 gauge、terminal 和 icons（card 风格用了 XAML 卡片，预览器没有链接）。");
                return 2;
            }

            if (style == "icons")
            {
                IconSheet.Render(outPath);
                return 0;
            }

            var config = new AppConfig { Style = style, DebugWhiteBackground = white };
            config.Normalize();

            var vm = new DashboardViewModel { PeripheralKindOverrides = config.PeripheralKindOverrides };
            var portrait = height >= width;
            var aspect = (double)width / height;

            // 和 OverlayWindow.ApplyMonitor 完全一致的舞台尺寸算法
            double stageWidth, stageHeight;
            if (portrait)
            {
                stageWidth = 960;
                stageHeight = Math.Round(960 / aspect);
            }
            else
            {
                stageHeight = 960;
                stageWidth = Math.Round(960 * aspect);
            }

            // 和主程序一样的顺序：视图先按空数据建好，之后每秒灌一次数据。
            // 顺序反过来（先灌数据再建视图）会漏掉「运行时内容变宽、字号没跟着重算」这类问题。
            UIElement view = style == "terminal"
                ? new TerminalView(vm, config, new Size(stageWidth, stageHeight))
                : new GaugeView(vm, config, portrait);

            Fill(vm, config, stress);

            if (view is TerminalView terminal)
            {
                // 终端风格每帧都会按当前内容重算字号
                terminal.Refresh();
            }
            else
            {
                // 仪表风格的行数是排版时定死的：设备列表变了，主程序会整块重排，这里照做
                view = new GaugeView(vm, config, portrait);
            }

            var root = new Grid
            {
                Width = stageWidth,
                Height = stageHeight,
                Background = white ? Brushes.White : new SolidColorBrush(Color.FromRgb(7,9,13))
            };
            root.Children.Add(view);

            // 和主程序 OverlayWindow 一样：固定设计尺寸的舞台塞进 Viewbox，等比铺满整块屏
            var host = new Grid
            {
                Width = width * scale,
                Height = height * scale,
                Background = white ? Brushes.White : new SolidColorBrush(Color.FromRgb(7,9,13))
            };
            var scaler = new Viewbox { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.Both };
            scaler.Child = root;
            host.Children.Add(scaler);

            host.Measure(new Size(host.Width, host.Height));
            host.Arrange(new Rect(0, 0, host.Width, host.Height));
            host.UpdateLayout();

            var pixelWidth = (int)Math.Round(host.Width);
            var pixelHeight = (int)Math.Round(host.Height);

            if (debug)
            {
                Dump(host, 0);
                DumpTree(host, 0, host);
            }

            var bitmap = new RenderTargetBitmap(pixelWidth, pixelHeight, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(host);

            var fullPath = Path.GetFullPath(outPath);
            var directory = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (var stream = File.Create(fullPath))
            {
                encoder.Save(stream);
            }

            // 临时诊断：扫描像素，确认内容实际铺到哪一行、哪一列
            var pixels = new byte[4 * pixelWidth * pixelHeight];
            bitmap.CopyPixels(Int32Rect.Empty, pixels, 4 * pixelWidth, 0);
            int lastRow = -1, rightCol = -1;
            for (var y = pixelHeight - 1; y >= 0 && lastRow < 0; y--)
            {
                for (var x = 0; x < pixelWidth; x++)
                {
                    var i = (y * pixelWidth + x) * 4;
                    if (Math.Abs(pixels[i + 2] - 7) > 30 || Math.Abs(pixels[i + 1] - 9) > 30 || Math.Abs(pixels[i] - 13) > 30)
                    {
                        lastRow = y;
                        break;
                    }
                }
            }

            for (var x = pixelWidth - 1; x >= 0 && rightCol < 0; x--)
            {
                for (var y = 0; y < pixelHeight; y++)
                {
                    var i = (y * pixelWidth + x) * 4;
                    if (Math.Abs(pixels[i + 2] - 7) > 30 || Math.Abs(pixels[i + 1] - 9) > 30 || Math.Abs(pixels[i] - 13) > 30)
                    {
                        rightCol = x;
                        break;
                    }
                }
            }

            Console.WriteLine($"[诊断] 内容末行 {lastRow}/{pixelHeight} ({lastRow * 100.0 / pixelHeight:F1}%)  " +
                              $"最右 {rightCol}/{pixelWidth} ({rightCol * 100.0 / pixelWidth:F1}%)");

            Console.WriteLine($"风格 {style} · 舞台 {stageWidth:F0}x{stageHeight:F0} · 输出 {pixelWidth}x{pixelHeight}");
            Console.WriteLine(fullPath);
            return 0;
        }

        /// <summary>
        /// 打印"被压扁"的元素及其祖先链：实际尺寸小于期望尺寸，说明这一层分到的空间不够，
        /// 里面的东西会被裁掉或者挤到一起。排查布局问题用。
        /// </summary>
        private static bool Dump(DependencyObject node, int depth)
        {
            var interesting = false;
            var children = VisualTreeHelper.GetChildrenCount(node);

            for (var i = 0; i < children; i++)
            {
                var child = VisualTreeHelper.GetChild(node, i);
                if (child is FrameworkElement element)
                {
                    var squeezed = element.ActualHeight < element.DesiredSize.Height - 0.5 ||
                                   element.ActualWidth < element.DesiredSize.Width - 0.5;
                    var below = Dump(child, depth + 1);

                    if (!squeezed && !below) continue;

                    interesting = true;
                    var text = element is TextBlock block ? " \"" + block.Text + "\"" : string.Empty;
                    var flag = squeezed ? "   <<< 空间不够" : string.Empty;
                    Console.WriteLine($"{new string(' ', depth * 2)}{element.GetType().Name}{text}  " +
                                      $"实际 {element.ActualWidth:F0}x{element.ActualHeight:F0}  " +
                                      $"期望 {element.DesiredSize.Width:F0}x{element.DesiredSize.Height:F0}{flag}");
                    continue;
                }

                if (Dump(child, depth + 1)) interesting = true;
            }

            return interesting;
        }

        /// <summary>打印整棵视觉树每个元素的位置和尺寸（坐标是输出图片上的像素）。</summary>
        private static void DumpTree(DependencyObject node, int depth, Visual root)
        {
            var children = VisualTreeHelper.GetChildrenCount(node);
            for (var i = 0; i < children; i++)
            {
                var child = VisualTreeHelper.GetChild(node, i);

                if (child is FrameworkElement element)
                {
                    var origin = element.TransformToAncestor(root).Transform(new Point(0, 0));
                    var text = element is TextBlock block ? " \"" + block.Text + "\"" : string.Empty;
                    Console.WriteLine($"{new string(' ', depth * 2)}{element.GetType().Name}{text} " +
                                      $"@({origin.X:F0},{origin.Y:F0}) {element.ActualWidth:F0}x{element.ActualHeight:F0}");
                }

                DumpTree(child, depth + 1, root);
            }
        }

        private static void Fill(DashboardViewModel vm, AppConfig config, bool stress)
        {
            var game = new DetectionResult
            {
                ProcessName = "ZenlessZoneZero",
                ProcessId = 41324,
                Source = "白名单",
                WindowTitle = stress
                    ? "哔哩哔哩 · 德系二战没快车？还是单纯买不起？[Sd.Kfz. 251 半履带装甲车]"
                    : string.Empty
            };

            // 先灌满两分钟历史，曲线才有内容
            for (var step = 0; step < Mock.HistoryLength; step++)
            {
                vm.Update(Mock.Hardware(step, false, stress), Mock.Fps(step), game, false, config.RefreshIntervalMs);
            }

            // 最后一次用真实采样值，保证读数和副屏上的一致
            vm.Update(Mock.Hardware(0, true, stress), Mock.Fps(0, true), game, false, config.RefreshIntervalMs);
        }

        private static void Usage()
        {
            Console.WriteLine("用法：PerfBoard.Preview [选项]");
            Console.WriteLine("  --style gauge|terminal   面板风格，默认 gauge");
            Console.WriteLine("  --width <像素>           目标显示器宽度，默认 1200");
            Console.WriteLine("  --height <像素>          目标显示器高度，默认 1920");
            Console.WriteLine("  --scale <倍数>           输出图片额外放大倍数，默认 1");
            Console.WriteLine("  --out <路径>             输出 PNG，默认 preview.png");
            Console.WriteLine("  --stress                 多接几台外设（含同名设备）+ 超长窗口标题，用来找排版问题");
            Console.WriteLine("  --debug                  打印被压扁的元素和整棵视觉树");
            Console.WriteLine("  --white                  把舞台底色刷成白色，看得清窗口边界");
        }
    }
}
