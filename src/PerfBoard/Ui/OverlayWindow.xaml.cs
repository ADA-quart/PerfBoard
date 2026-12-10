using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PerfBoard.Core;
using PerfBoard.Fps;
using PerfBoard.Game;
using PerfBoard.Sensors;

namespace PerfBoard.Ui
{
    /// <summary>
    /// 副屏全屏窗口。整个仪表盘放在一个固定设计尺寸的舞台里，
    /// 外面套一层 Viewbox，这样换任何分辨率或横竖屏都能等比铺满。
    /// </summary>
    public partial class OverlayWindow : Window
    {
        private readonly AppConfig _config;
        private readonly DashboardViewModel _vm = new();

        private readonly FpsCard _fpsCard = new();
        private readonly MetricCard _cpuCard = new();
        private readonly MetricCard _gpuCard = new();
        private readonly SmallCard _memoryCard = new();
        private readonly SmallCard _diskCard = new();
        private readonly SmallCard _networkCard = new();
        private readonly SmallCard _fanBatteryCard = new();

        private readonly DispatcherTimer _keepAlive;

        /// <summary>
        /// 窗口是否被系统关闭过。拔掉副屏（USB 供电）时 Windows 会强制关闭跨屏窗口，
        /// 之后任何 Show/ApplyBounds 都会抛 "after a Window has closed"，
        /// 那条异常曾连带干掉整个进程。这里自己记状态，closed 之后一律跳过操作。
        /// </summary>
        public bool HasBeenClosed { get; private set; }

        private TerminalView? _terminal;
        private MonitorInfo? _monitor;
        private string _appliedSignature = string.Empty;
        private string _lastBoundsWarning = string.Empty;
        private string _lastMoveDetail = string.Empty;
        private string _peripheralSignature = string.Empty;

        public OverlayWindow(AppConfig config)
        {
            _config = config;
            InitializeComponent();

            _fpsCard.DataContext = _vm.Fps;
            _cpuCard.DataContext = _vm.Cpu;
            _gpuCard.DataContext = _vm.Gpu;
            _memoryCard.DataContext = _vm.Memory;
            _diskCard.DataContext = _vm.Disk;
            _networkCard.DataContext = _vm.Network;
            _fanBatteryCard.DataContext = _vm.Battery;

            // 有些程序会把窗口挤走，隔一会儿重新贴回目标显示器
            _keepAlive = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            _keepAlive.Tick += OnKeepAlive;
            _keepAlive.Start();

            Closed += (_, _) =>
            {
                HasBeenClosed = true;
                _keepAlive.Stop();
                Log.Warn("[副屏面板] 窗口被关闭（多半是副屏断开/拔电），主循环会重建");
            };
        }

        /// <summary>定时器回调加保护：任何异常都不能冒泡到 Dispatcher，否则会杀掉整个应用。</summary>
        private void OnKeepAlive(object? sender, EventArgs e)
        {
            if (HasBeenClosed) return;
            try { ApplyBounds(); }
            catch (Exception ex) { Log.Warn($"[副屏面板] 保位失败：{ex.Message}"); }
        }

        public void Update(HardwareSnapshot hardware, FpsSnapshot fps, DetectionResult? game, bool manualShow, int refreshMs)
        {
            if (HasBeenClosed) return;

            // 设置里改了外设类型之后，下一次刷新就要生效，不用重新排版
            _vm.PeripheralKindOverrides = _config.PeripheralKindOverrides;
            _vm.Update(hardware, fps, game, manualShow, refreshMs);
            _terminal?.Refresh();

            // 设备接入或断开：仪表和卡片风格的行数是排版时定死的，得整块重排；
            // 终端风格每帧都会按当前内容重算，自己能跟上。
            var signature = PeripheralSignature();
            if (signature != _peripheralSignature)
            {
                _peripheralSignature = signature;
                if (_config.Style != "terminal" && _monitor != null)
                {
                    InvalidateLayout();
                    ApplyMonitor(_monitor);
                }
            }
        }

        /// <summary>外设的编号和类型拼起来，用来判断「设备列表变了没有」。</summary>
        private string PeripheralSignature()
        {
            if (_vm.Peripherals.Count == 0) return string.Empty;

            var builder = new System.Text.StringBuilder();
            foreach (var device in _vm.Peripherals)
            {
                builder.Append(device.Id).Append(':').Append(device.Kind).Append('|');
            }

            return builder.ToString();
        }

        /// <summary>配置里改了显示项之后调用，强制重新排版。</summary>
        public void InvalidateLayout() => _appliedSignature = string.Empty;

        internal void ApplyMonitor(MonitorInfo monitor)
        {
            if (HasBeenClosed) return;
            _monitor = monitor;

            if (monitor.Signature == _appliedSignature)
            {
                ApplyBounds();
                return;
            }

            _appliedSignature = monitor.Signature;

            var portrait = monitor.Bounds.Height >= monitor.Bounds.Width;
            var aspect = (double)monitor.Bounds.Width / monitor.Bounds.Height;

            // Stage 用固定的设计尺寸，外面套 Viewbox 等比铺满窗口。
            // 这里只决定宽高比，真实像素交给 Viewbox 缩放。
            if (portrait)
            {
                Stage.Width = 960;
                Stage.Height = Math.Round(960 / aspect);
            }
            else
            {
                Stage.Height = 960;
                Stage.Width = Math.Round(960 * aspect);
            }

            BuildLayout(portrait);
            ApplyBounds();
        }

        public void ShowOverlay()
        {
            if (HasBeenClosed) return;
            if (!IsVisible) Show();
            ApplyBounds();
        }

        public void HideOverlay()
        {
            if (HasBeenClosed) return;
            if (IsVisible) Hide();
        }

        /// <summary>
        /// 把当前面板离屏渲染成 PNG。窗口设了 WS_EX_TRANSPARENT（点击穿透），
        /// 截图工具收不到鼠标拖拽，所以靠截图工具截不了；这里直接用代码渲染，
        /// 数据就是副屏上正在显示的真实数据。
        /// </summary>
        public void SaveScreenshot(string path)
        {
            var stage = Stage;
            if (stage == null || stage.ActualWidth <= 0 || stage.ActualHeight <= 0)
            {
                throw new InvalidOperationException("面板还没有显示，先让它显示出来再截图。");
            }

            var pixelWidth = (int)Math.Round(stage.ActualWidth);
            var pixelHeight = (int)Math.Round(stage.ActualHeight);

            var host = new Grid
            {
                Width = pixelWidth,
                Height = pixelHeight,
                Background = Brushes.Black
            };

            // Stage 已经在 Viewbox 里，不能直接换父级。复制一份可视树不行（绑定会丢），
            // 所以用 VisualBrush 把当前 Stage 画到离屏画布上，绑定和实时数据都保留。
            // VisualBrush 引用的是活着的可视树，Freeze() 会抛 "This Freezable cannot be frozen"，
            // 这里不能冻结。
            var brush = new VisualBrush(stage)
            {
                Stretch = Stretch.Uniform,
                AlignmentX = AlignmentX.Center,
                AlignmentY = AlignmentY.Center
            };

            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.DrawRectangle(brush, null, new Rect(0, 0, pixelWidth, pixelHeight));
            }

            var bitmap = new RenderTargetBitmap(pixelWidth, pixelHeight, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);

            var directory = System.IO.Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory)) System.IO.Directory.CreateDirectory(directory);

            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (var stream = System.IO.File.Create(path))
            {
                encoder.Save(stream);
            }
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);

            var hwnd = new WindowInteropHelper(this).Handle;

            // 不抢焦点、不进 Alt+Tab、鼠标点穿
            var exStyle = (long)Win32.GetWindowLongPtr(hwnd, Win32.GWL_EXSTYLE);
            exStyle |= Win32.WS_EX_NOACTIVATE | Win32.WS_EX_TOOLWINDOW | Win32.WS_EX_TOPMOST | Win32.WS_EX_TRANSPARENT;
            Win32.SetWindowLongPtr(hwnd, Win32.GWL_EXSTYLE, new IntPtr(exStyle));

            HwndSource.FromHwnd(hwnd)?.AddHook(WndProc);

            ApplyBounds();
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == Win32.WM_MOUSEACTIVATE)
            {
                handled = true;
                return new IntPtr(Win32.MA_NOACTIVATE);
            }

            return IntPtr.Zero;
        }

        private void ApplyBounds()
        {
            if (_monitor == null || !IsVisible) return;

            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero) return;

            var b = _monitor.Bounds;

            // 实测（[定位] 日志）：MoveWindow 本身有效，但窗口刚 Show 时 WPF 布局还没稳定，
            // 第一次设会被拉回（1200x1920 -> 1000x1600），紧接着再设一次就对了，之后稳定。
            // 所以这里连续设 3 次，覆盖布局稳定的过程，不用等 keepAlive 的 2 秒。
            for (var attempt = 0; attempt < 3; attempt++)
            {
                Win32.MoveWindow(hwnd, b.Left, b.Top, b.Width, b.Height, true);
            }

            Win32.SetWindowPos(
                hwnd,
                Win32.HWND_TOPMOST,
                0, 0, 0, 0,
                Win32.SWP_NOACTIVATE | Win32.SWP_SHOWWINDOW | Win32.SWP_NOMOVE | Win32.SWP_NOSIZE);

            var message = string.Empty;
            if (Win32.GetWindowRect(hwnd, out var actual))
            {
                var w = actual.Right - actual.Left;
                var h = actual.Bottom - actual.Top;
                if (w != b.Width || h != b.Height)
                {
                    message = $"窗口实际 {w}x{h} @({actual.Left},{actual.Top})，" +
                              $"目标显示器 {b.Width}x{b.Height} @({b.Left},{b.Top})，DPI={Win32.GetDpiForWindow(hwnd)}";
                }
            }

            if (message != _lastBoundsWarning)
            {
                _lastBoundsWarning = message;
                if (message.Length > 0) Log.Warn(message);
            }
        }

        /// <summary>这些卡片是字段，重排时移出再移入、DataContext 只在构造时设一次，不能断开。</summary>
        private bool IsReusableCard(System.Windows.UIElement child) =>
            ReferenceEquals(child, _fpsCard) || ReferenceEquals(child, _cpuCard) ||
            ReferenceEquals(child, _gpuCard) || ReferenceEquals(child, _memoryCard) ||
            ReferenceEquals(child, _diskCard) || ReferenceEquals(child, _networkCard) ||
            ReferenceEquals(child, _fanBatteryCard);

        private void BuildLayout(bool portrait)
        {
            // 必须先断开旧视图的 DataContext 再 Clear：GaugeView/TerminalView 每次重排都是 new 的，
            // 它们的 SetBinding 会挂在 _vm 的属性变更上。若只 Clear 不断开，旧视图仍监听 _vm，
            // 每秒 Refresh() 广播时 WPF 会往已卸载的视觉树 TransferValue，偶发 AccessViolation
            // （实测退出游戏时崩溃，栈停在 BindingExpression.TransferValue）。
            foreach (var item in Stage.Children)
            {
                if (item is not System.Windows.FrameworkElement child) continue;
                // 卡片的 DataContext 在构造时绑定一次、这里复用（只是移出再移入），
                // 断开就再也回不来了。只断开每次 new 的 gauge/terminal 视图。
                if (IsReusableCard(child)) continue;
                child.DataContext = null;
            }

            Stage.Children.Clear();
            Stage.RowDefinitions.Clear();
            Stage.ColumnDefinitions.Clear();
            _terminal = null;

            // 调试时把舞台底色刷白：面板自身是深色，黑边和面板分不清；白底能一眼看出窗口边界
            var debugBg = _config.DebugWhiteBackground ? Brushes.White : FreezeBrush("#07090D");

            switch (_config.Style)
            {
                case "terminal":
                    Stage.Background = debugBg;
                    _terminal = new TerminalView(_vm, _config, new Size(Stage.Width, Stage.Height));
                    Stage.Children.Add(_terminal);
                    return;

                case "gauge":
                    Stage.Background = debugBg;
                    Stage.Children.Add(new GaugeView(_vm, _config, portrait));
                    return;

                default:
                    Stage.Background = _config.DebugWhiteBackground
                        ? Brushes.White
                        : FreezeBrush("#07090D");
                    BuildCardLayout(portrait);
                    return;
            }
        }

        private void BuildCardLayout(bool portrait)
        {
            Stage.Children.Clear();
            Stage.RowDefinitions.Clear();
            Stage.ColumnDefinitions.Clear();

            var big = new List<(UIElement Card, double Weight)>();
            if (_config.ShowFps) big.Add((_fpsCard, 480));
            if (_config.ShowCpu) big.Add((_cpuCard, 330));
            if (_config.ShowGpu) big.Add((_gpuCard, 330));

            var small = new List<UIElement>();
            if (_config.ShowMemory) small.Add(_memoryCard);
            if (_config.ShowDisk) small.Add(_diskCard);
            if (_config.ShowNetwork) small.Add(_networkCard);
            if (_config.ShowFanBattery) small.Add(_fanBatteryCard);

            var smallRows = new List<UIElement>();
            for (var i = 0; i < small.Count; i += 2)
            {
                smallRows.Add(i + 1 < small.Count ? TwoColumns(small[i], small[i + 1]) : Single(small[i]));
            }

            // 外设电量：卡片风格自己有一套配色和边框，这里套一个和 SmallCard 一样的外框
            var peripherals = _config.ShowPeripherals
                ? PeripheralPanel.Create(_vm.Peripherals, new PeripheralSkin
                {
                    Title = (Brush)FindResource("TextPrimary"),
                    Label = (Brush)FindResource("TextMuted"),
                    Value = (Brush)FindResource("TextPrimary"),
                    Track = (Brush)FindResource("TrackBg"),
                    NumberFont = "Consolas",
                    TitleSize = 22,
                    NameSize = 17,
                    PercentSize = 19,
                    IconSize = 22,
                    RowGap = 6,
                    BarHeight = 6,
                    ShowRule = false
                })
                : null;

            if (peripherals != null)
            {
                peripherals = new Border
                {
                    Background = (Brush)FindResource("CardBg"),
                    BorderBrush = (Brush)FindResource("CardBorder"),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(14),
                    Padding = new Thickness(18, 10, 18, 10),
                    Child = (UIElement)peripherals
                };
            }

            var peripheralWeight = 84 + 36 * _vm.Peripherals.Count;

            var gap = new Thickness(0, 6, 0, 6);

            if (portrait)
            {
                Stage.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                var row = 0;
                foreach (var (card, weight) in big)
                {
                    Stage.RowDefinitions.Add(Star(weight));
                    Place(card, row++, 0, gap, Stage);
                }

                foreach (var smallRow in smallRows)
                {
                    Stage.RowDefinitions.Add(Star(175));
                    Place(smallRow, row++, 0, gap, Stage);
                }

                if (peripherals != null)
                {
                    Stage.RowDefinitions.Add(Star(peripheralWeight));
                    Place(peripherals, row++, 0, gap, Stage);
                }

            }
            else
            {
                Stage.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.1, GridUnitType.Star) });
                Stage.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                Stage.RowDefinitions.Add(Star(1));

                var left = new Grid();
                var right = new Grid();
                var leftRow = 0;
                var rightRow = 0;

                if (big.Count > 0)
                {
                    left.RowDefinitions.Add(Star(1));
                    Place(big[0].Card, leftRow++, 0, gap, left);

                    for (var i = 1; i < big.Count; i++)
                    {
                        right.RowDefinitions.Add(Star(big[i].Weight));
                        Place(big[i].Card, rightRow++, 0, gap, right);
                    }
                }
                else
                {
                    left.RowDefinitions.Add(Star(1));
                }

                foreach (var smallRow in smallRows)
                {
                    right.RowDefinitions.Add(Star(175));
                    Place(smallRow, rightRow++, 0, gap, right);
                }

                if (peripherals != null)
                {
                    right.RowDefinitions.Add(Star(peripheralWeight));
                    Place(peripherals, rightRow++, 0, gap, right);
                }


                Place(left, 0, 0, gap, Stage);
                Place(right, 0, 1, gap, Stage);
            }
        }

        private static Brush FreezeBrush(string hex)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            brush.Freeze();
            return brush;
        }

        private static RowDefinition Star(double weight) =>
            new() { Height = new GridLength(weight, GridUnitType.Star) };

        private static Grid TwoColumns(UIElement first, UIElement second)
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Place(first, 0, 0, new Thickness(0, 0, 6, 0), grid);
            Place(second, 0, 1, new Thickness(6, 0, 0, 0), grid);
            return grid;
        }

        private static Grid Single(UIElement only)
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Place(only, 0, 0, new Thickness(0), grid);
            return grid;
        }

        private static void Place(UIElement child, int row, int column, Thickness margin, Grid target)
        {
            if (VisualTreeHelper.GetParent(child) is Panel oldParent)
            {
                oldParent.Children.Remove(child);
            }

            Grid.SetRow(child, row);
            Grid.SetColumn(child, column);

            if (child is FrameworkElement element) element.Margin = margin;

            target.Children.Add(child);
        }
    }
}
