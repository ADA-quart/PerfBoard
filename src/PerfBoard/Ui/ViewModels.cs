using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using PerfBoard.Core;
using PerfBoard.Fps;
using PerfBoard.Game;
using PerfBoard.Sensors;

namespace PerfBoard.Ui
{
    public sealed class FpsCardViewModel : NotifyObject
    {
        public string Title { get; set; } = "帧率";
        public string Subtitle { get; set; } = string.Empty;
        public string FpsText { get; set; } = "--";
        public string UnitText { get; set; } = "FPS";
        public double FpsFraction { get; set; }
        public Brush FpsBrush { get; set; } = Palette.Dim;
        public string AvgText { get; set; } = "--";
        public string Low1Text { get; set; } = "--";
        public string Low01Text { get; set; } = "--";
        public string FrameTimeText { get; set; } = "--";
        public double[] FrameTimes { get; set; } = Array.Empty<double>();
        public double[] FpsHistory { get; set; } = Array.Empty<double>();
    }

    public sealed class MetricCardViewModel : NotifyObject
    {
        public string Title { get; set; } = string.Empty;
        public string Subtitle { get; set; } = string.Empty;

        public string PrimaryLabel { get; set; } = string.Empty;
        public string PrimaryValue { get; set; } = "--";
        public string PrimaryUnit { get; set; } = string.Empty;
        public double PrimaryFraction { get; set; }
        public Brush PrimaryBrush { get; set; } = Palette.Amber;

        public string SecondaryLabel { get; set; } = string.Empty;
        public string SecondaryValue { get; set; } = "--";
        public string SecondaryUnit { get; set; } = string.Empty;
        public double SecondaryFraction { get; set; }
        public Brush SecondaryBrush { get; set; } = Palette.Dim;

        public string Extra1Label { get; set; } = string.Empty;
        public string Extra1Value { get; set; } = "--";
        public string Extra2Label { get; set; } = string.Empty;
        public string Extra2Value { get; set; } = "--";
        public string Extra3Label { get; set; } = string.Empty;
        public string Extra3Value { get; set; } = "--";

        public double[] Series1 { get; set; } = Array.Empty<double>();
        public double[] Series2 { get; set; } = Array.Empty<double>();
        public string Series1Label { get; set; } = string.Empty;
        public string Series2Label { get; set; } = string.Empty;
        public Brush Series1Brush { get; set; } = Palette.Amber;
        public Brush Series2Brush { get; set; } = Palette.Red;
    }

    public sealed class SmallCardViewModel : NotifyObject
    {
        public string Title { get; set; } = string.Empty;

        public string Label1 { get; set; } = string.Empty;
        public string Value1 { get; set; } = "--";
        public string Unit1 { get; set; } = string.Empty;
        public Brush Value1Brush { get; set; } = Palette.White;

        public string Label2 { get; set; } = string.Empty;
        public string Value2 { get; set; } = "--";
        public string Unit2 { get; set; } = string.Empty;
        public Brush Value2Brush { get; set; } = Palette.White;

        /// <summary>第三格。标签为空时界面不显示这一格（磁盘用来放温度，电池不用）。</summary>
        public string Label3 { get; set; } = string.Empty;
        public string Value3 { get; set; } = "--";
        public string Unit3 { get; set; } = string.Empty;
        public Brush Value3Brush { get; set; } = Palette.White;

        public double Fraction { get; set; }
        public Brush BarBrush { get; set; } = Palette.Amber;
        public Visibility BarVisibility { get; set; } = Visibility.Visible;

        public string Note { get; set; } = string.Empty;
    }

    /// <summary>
    /// 一台无线外设的电量。实例按设备编号复用：界面上的绑定挂在实例上，
    /// 每秒只改属性值，不会因为重新建对象而丢绑定。
    /// </summary>
    public sealed class PeripheralViewModel : NotifyObject
    {
        /// <summary>唯一编号（蓝牙是 MAC）。同名设备靠它区分。</summary>
        public string Id { get; set; } = string.Empty;

        /// <summary>设备原名。</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>界面上显示的名字：两台设备同名时补一个短编号，比如「Example Mouse #EE01」。</summary>
        public string DisplayName { get; set; } = string.Empty;

        /// <summary>设备类型，已经套过设置里的类型覆盖，图标直接用它。</summary>
        public string Kind { get; set; } = "other";

        /// <summary>类型的中文名，显示在名字旁边。</summary>
        public string KindLabel { get; set; } = string.Empty;

        /// <summary>连接方式：只有不是默认的蓝牙时才写（2.4G），读数是缓存值时后面再补「缓存」。</summary>
        public string Note { get; set; } = string.Empty;

        /// <summary>类型 + 连接方式，界面上显示成「鼠标 · 2.4G」这样一列。</summary>
        public string KindNote => Note.Length > 0 ? $"{KindLabel} · {Note}" : KindLabel;

        public string PercentText { get; set; } = "--";
        public double Fraction { get; set; }
        public Brush Brush { get; set; } = Palette.Dim;

        /// <summary>有没有读到电量。读不到时（手柄插线充电、蓝牙连接）界面上显示「—」，进度条也不画。</summary>
        public bool HasPercent { get; set; }

        /// <summary>
        /// 电量那一格显示的文字。读不到时用「—」，跟其它缺失数据的写法一致 —— 中文占两列，
        /// 写「读不到电量」会把整行的宽度撑大，在终端风格里会把全局字号顶小，而且和数字字体混在一起很别扭。
        /// </summary>
        public string PercentLabel => HasPercent ? PercentText + " %" : Fmt.Missing;

        /// <summary>进度条只在读得到电量时画，读不到时留空，免得画一条空轨道误导。</summary>
        public Visibility BarVisibility => HasPercent ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>两个风扇单独成一组小表盘：CPU 风扇和显卡风扇各一个指针表。</summary>
    public sealed class FanGroupViewModel : NotifyObject
    {
        public string Title { get; set; } = "风扇";
        public string Subtitle { get; set; } = string.Empty;

        public string CpuLabel { get; set; } = "CPU";
        public string CpuValue { get; set; } = "--";
        public string CpuUnit { get; set; } = "RPM";
        public double CpuFraction { get; set; }
        public Brush CpuBrush { get; set; } = Palette.Amber;

        public string GpuLabel { get; set; } = "显卡";
        public string GpuValue { get; set; } = "--";
        public string GpuUnit { get; set; } = "RPM";
        public double GpuFraction { get; set; }
        public Brush GpuBrush { get; set; } = Palette.Amber;
    }

    public sealed class DashboardViewModel : NotifyObject
    {
        private const int HistoryLength = 120;

        /// <summary>风扇表盘的满量程（RPM）。华硕本本的风扇上限一般在 5500~6000 转。</summary>
        private const float FanMaxRpm = 6000;

        private readonly HistoryBuffer _fpsHistory = new(HistoryLength);
        private readonly HistoryBuffer _frameTimeHistory = new(HistoryLength);
        private readonly HistoryBuffer _cpuLoad = new(HistoryLength);
        private readonly HistoryBuffer _cpuTemp = new(HistoryLength);
        private readonly HistoryBuffer _gpuLoad = new(HistoryLength);
        private readonly HistoryBuffer _gpuTemp = new(HistoryLength);

        private string _lastGame = string.Empty;

        public FpsCardViewModel Fps { get; } = new();
        public MetricCardViewModel Cpu { get; } = new();
        public MetricCardViewModel Gpu { get; } = new();
        public FanGroupViewModel Fans { get; } = new();
        public SmallCardViewModel Memory { get; } = new();
        public SmallCardViewModel Disk { get; } = new();
        public SmallCardViewModel Network { get; } = new();
        public SmallCardViewModel Battery { get; } = new();

        /// <summary>无线外设电量。设备接入/断开时列表本身会变，数值每秒刷新。</summary>
        public List<PeripheralViewModel> Peripherals { get; } = new();

        /// <summary>
        /// 设备名 → 类型 的覆盖表，来自配置。设置里选了「头戴耳机 / 入耳耳机」之后，
        /// 后端猜的类型就不算了。界面层用它改类型和图标。
        /// </summary>
        public IReadOnlyDictionary<string, string> PeripheralKindOverrides { get; set; } =
            new Dictionary<string, string>();

        private readonly Dictionary<string, PeripheralViewModel> _peripheralPool = new();

        public void ResetHistory()
        {
            _fpsHistory.Clear();
            _frameTimeHistory.Clear();
            _cpuLoad.Clear();
            _cpuTemp.Clear();
            _gpuLoad.Clear();
            _gpuTemp.Clear();
        }

        public void Update(HardwareSnapshot hw, FpsSnapshot fps, DetectionResult? game, bool manualShow, int refreshMs)
        {
            var gameName = game?.ProcessName ?? string.Empty;
            if (!string.Equals(gameName, _lastGame, StringComparison.OrdinalIgnoreCase))
            {
                ResetHistory();
                _lastGame = gameName;
            }

            UpdateFps(fps, game, manualShow);
            UpdateCpu(hw);
            UpdateGpu(hw);
            UpdateFans(hw);
            UpdateMemory(hw);
            UpdateDisk(hw);
            UpdateNetwork(hw);
            UpdateBattery(hw);
            UpdatePeripherals(hw);

            Fps.Refresh();
            Cpu.Refresh();
            Gpu.Refresh();
            Fans.Refresh();
            Memory.Refresh();
            Disk.Refresh();
            Network.Refresh();
            Battery.Refresh();
            foreach (var peripheral in Peripherals) peripheral.Refresh();
            Refresh();
        }

        private void UpdateFps(FpsSnapshot fps, DetectionResult? game, bool manualShow)
        {
            if (game != null)
            {
                var title = string.IsNullOrWhiteSpace(game.WindowTitle) ? string.Empty : " · " + Fmt.Shorten(game.WindowTitle, 24);
                Fps.Subtitle = $"{game.ProcessName}{title}";
            }
            else
            {
                Fps.Subtitle = manualShow ? "手动显示" : "未检测到游戏";
            }

            if (fps.Running && fps.CurrentFps > 0)
            {
                Fps.FpsText = Math.Round(fps.CurrentFps).ToString("F0", CultureInfo.InvariantCulture);
                Fps.FpsFraction = Math.Clamp(fps.CurrentFps / 240.0, 0, 1);
                Fps.FpsBrush = Palette.ForFps(fps.CurrentFps);
                Fps.AvgText = fps.AverageFps.ToString("F1", CultureInfo.InvariantCulture);
                Fps.Low1Text = fps.Low1Percent.ToString("F0", CultureInfo.InvariantCulture);
                Fps.Low01Text = fps.Low01Percent.ToString("F0", CultureInfo.InvariantCulture);
                Fps.FrameTimeText = fps.AverageFrameTimeMs.ToString("F1", CultureInfo.InvariantCulture);
                _fpsHistory.Push(fps.CurrentFps);
                _frameTimeHistory.Push(fps.AverageFrameTimeMs);
            }
            else
            {
                Fps.FpsText = "--";
                Fps.FpsFraction = 0;
                Fps.FpsBrush = Palette.Dim;
                Fps.AvgText = "--";
                Fps.Low1Text = "--";
                Fps.Low01Text = "--";
                Fps.FrameTimeText = "--";
            }

            // 两条曲线都按「每次刷新一个点」推进，覆盖的时长一样，滚动的速度也一样。
            // 以前帧时间曲线画的是最近 300 帧（60 帧时只有 5 秒），每秒整条曲线平移一大段，看着很诡异。
            Fps.FrameTimes = _frameTimeHistory.Snapshot();
            Fps.FpsHistory = _fpsHistory.Snapshot();
        }

        private void UpdateCpu(HardwareSnapshot hw)
        {
            Cpu.Title = "CPU";
            // 型号要写全：Shorten 默认只留 34 个字符，「AMD Ryzen 9 7940HX with Radeon Graphics」正好被砍掉一截
            Cpu.Subtitle = Fmt.Shorten(hw.CpuName, 64);

            Cpu.PrimaryLabel = "占用";
            Cpu.PrimaryValue = Fmt.Num(hw.CpuLoad);
            Cpu.PrimaryUnit = "%";
            Cpu.PrimaryFraction = Fmt.Fraction(hw.CpuLoad, 100);
            Cpu.PrimaryBrush = Palette.Amber;

            Cpu.SecondaryLabel = "温度";
            Cpu.SecondaryValue = Fmt.Num(hw.CpuTemp);
            Cpu.SecondaryUnit = "°C";
            Cpu.SecondaryFraction = Fmt.Fraction(hw.CpuTemp, 100);
            Cpu.SecondaryBrush = Palette.ForTemp(hw.CpuTemp, 75, 90);

            Cpu.Extra1Label = "功耗";
            Cpu.Extra1Value = hw.CpuPower == null ? Fmt.Missing : Fmt.Num(hw.CpuPower) + " W";
            Cpu.Extra2Label = "频率";
            Cpu.Extra2Value = hw.CpuClockMhz == null
                ? Fmt.Missing
                : (hw.CpuClockMhz.Value / 1000f).ToString("F2", CultureInfo.InvariantCulture) + " GHz";

            // 风扇已经单独成一组表盘了，这里留空，界面会跳过这一格
            Cpu.Extra3Label = string.Empty;
            Cpu.Extra3Value = string.Empty;

            if (hw.CpuLoad != null) _cpuLoad.Push(hw.CpuLoad.Value);
            if (hw.CpuTemp != null) _cpuTemp.Push(hw.CpuTemp.Value);

            Cpu.Series1 = _cpuLoad.Snapshot();
            Cpu.Series2 = _cpuTemp.Snapshot();
            Cpu.Series1Label = "占用 %";
            Cpu.Series2Label = "温度 °C";
            Cpu.Series1Brush = Palette.Amber;
            Cpu.Series2Brush = Palette.Red;
        }

        private void UpdateGpu(HardwareSnapshot hw)
        {
            Gpu.Title = "GPU";
            Gpu.Subtitle = Fmt.Shorten(hw.GpuName, 64);

            Gpu.PrimaryLabel = "占用";
            Gpu.PrimaryValue = Fmt.Num(hw.GpuLoad);
            Gpu.PrimaryUnit = "%";
            Gpu.PrimaryFraction = Fmt.Fraction(hw.GpuLoad, 100);
            Gpu.PrimaryBrush = Palette.Amber;

            Gpu.SecondaryLabel = "温度";
            Gpu.SecondaryValue = Fmt.Num(hw.GpuTemp);
            Gpu.SecondaryUnit = "°C";
            Gpu.SecondaryFraction = Fmt.Fraction(hw.GpuTemp, 100);
            Gpu.SecondaryBrush = Palette.ForTemp(hw.GpuTemp, 70, 85);

            Gpu.Extra1Label = "显存";
            Gpu.Extra1Value = hw.GpuVramUsedGb == null && hw.GpuVramTotalGb == null
                ? Fmt.Missing
                : $"{Fmt.Gigabytes(hw.GpuVramUsedGb)} / {Fmt.Gigabytes(hw.GpuVramTotalGb)} GB";
            Gpu.Extra2Label = "功耗";
            Gpu.Extra2Value = hw.GpuPower == null ? Fmt.Missing : Fmt.Num(hw.GpuPower) + " W";
            Gpu.Extra3Label = "频率";
            Gpu.Extra3Value = hw.GpuClockMhz == null
                ? Fmt.Missing
                : (hw.GpuClockMhz.Value / 1000f).ToString("F2", CultureInfo.InvariantCulture) + " GHz";

            if (hw.GpuLoad != null) _gpuLoad.Push(hw.GpuLoad.Value);
            if (hw.GpuTemp != null) _gpuTemp.Push(hw.GpuTemp.Value);

            Gpu.Series1 = _gpuLoad.Snapshot();
            Gpu.Series2 = _gpuTemp.Snapshot();
            Gpu.Series1Label = "占用 %";
            Gpu.Series2Label = "温度 °C";
            Gpu.Series1Brush = Palette.Amber;
            Gpu.Series2Brush = Palette.Red;
        }

        private void UpdateMemory(HardwareSnapshot hw)
        {
            Memory.Title = "内存";
            Memory.Label1 = "已用";
            Memory.Value1 = Fmt.Gigabytes(hw.RamUsedGb);
            Memory.Unit1 = "GB";
            Memory.Value1Brush = Palette.White;

            Memory.Label2 = "占用";
            Memory.Value2 = Fmt.Num(hw.RamLoad);
            Memory.Unit2 = "%";
            Memory.Value2Brush = Palette.Amber;

            Memory.Fraction = Fmt.Fraction(hw.RamLoad, 100);
            Memory.BarBrush = Palette.Amber;
            Memory.BarVisibility = Visibility.Visible;
            Memory.Note = hw.RamTotalGb == null
                ? string.Empty
                : $"共 {Fmt.Gigabytes(hw.RamTotalGb, 0)} GB";
        }

        private void UpdateDisk(HardwareSnapshot hw)
        {
            var (readValue, readUnit) = Fmt.Rate(hw.DiskReadBytesPerSecond);
            var (writeValue, writeUnit) = Fmt.Rate(hw.DiskWriteBytesPerSecond);

            Disk.Title = "磁盘";
            Disk.Label1 = "读取";
            Disk.Value1 = readValue;
            Disk.Unit1 = readUnit;
            Disk.Value1Brush = Palette.White;

            Disk.Label2 = "写入";
            Disk.Value2 = writeValue;
            Disk.Unit2 = writeUnit;
            Disk.Value2Brush = Palette.White;

            Disk.BarVisibility = Visibility.Collapsed;

            // 读写是全部磁盘合计；温度只有最热那块盘有，标出是哪块，免得两块盘时不知道读数属于谁
            Disk.Note = string.IsNullOrEmpty(hw.DiskTempName)
                ? string.Empty
                : "温度＝" + Fmt.Shorten(hw.DiskTempName, 20);

            // 磁盘温度：多块盘取最热的那块
            Disk.Label3 = "温度";
            Disk.Value3 = Fmt.Num(hw.DiskTemp);
            Disk.Unit3 = "°C";
            Disk.Value3Brush = Palette.ForTemp(hw.DiskTemp, 60, 75);
        }

        private void UpdateNetwork(HardwareSnapshot hw)
        {
            var (downValue, downUnit) = Fmt.Rate(hw.NetDownBytesPerSecond);
            var (upValue, upUnit) = Fmt.Rate(hw.NetUpBytesPerSecond);

            Network.Title = "网络";
            Network.Label1 = "下行";
            Network.Value1 = downValue;
            Network.Unit1 = downUnit;
            Network.Value1Brush = Palette.Amber;

            Network.Label2 = "上行";
            Network.Value2 = upValue;
            Network.Unit2 = upUnit;
            Network.Value2Brush = Palette.White;

            Network.BarVisibility = Visibility.Collapsed;
            Network.Note = string.Empty;
        }

        private void UpdateFans(HardwareSnapshot hw)
        {
            Fans.Title = "风扇";
            Fans.Subtitle = string.Empty;

            Fans.CpuLabel = "CPU";
            Fans.CpuValue = Fmt.Num(hw.FanRpm);
            Fans.CpuUnit = "RPM";
            Fans.CpuFraction = Fmt.Fraction(hw.FanRpm, FanMaxRpm);
            Fans.CpuBrush = Palette.Amber;

            Fans.GpuLabel = "显卡";
            Fans.GpuValue = Fmt.Num(hw.GpuFanRpm);
            Fans.GpuUnit = "RPM";
            Fans.GpuFraction = Fmt.Fraction(hw.GpuFanRpm, FanMaxRpm);
            Fans.GpuBrush = Palette.Amber;
        }

        private void UpdateBattery(HardwareSnapshot hw)
        {
            Battery.Title = "电池";
            Battery.Label1 = "电量";
            Battery.Value1 = Fmt.Num(hw.BatteryPercent);
            Battery.Unit1 = "%";
            Battery.Value1Brush = hw.BatteryPercent == null
                ? Palette.Dim
                : hw.BatteryPercent.Value <= 20
                    ? Palette.Red
                    : Palette.Amber;

            Battery.Label2 = "总功耗";
            Battery.Value2 = Fmt.Num(hw.SystemWatts);
            Battery.Unit2 = "W";
            Battery.Value2Brush = hw.SystemWatts == null ? Palette.Dim : Palette.White;

            Battery.Label3 = string.Empty;
            Battery.Value3 = string.Empty;
            Battery.Unit3 = string.Empty;
            Battery.Value3Brush = Palette.Dim;

            Battery.Fraction = Fmt.Fraction(hw.BatteryPercent, 100);
            Battery.BarBrush = Palette.Amber;
            Battery.BarVisibility = hw.BatteryPercent == null ? Visibility.Collapsed : Visibility.Visible;

            Battery.Note = hw.BatteryStatus;
        }

        private void UpdatePeripherals(HardwareSnapshot hw)
        {
            var readings = hw.PeripheralBatteries;
            Peripherals.Clear();
            if (readings == null || readings.Count == 0)
            {
                _peripheralPool.Clear();
                return;
            }

            // 同名设备要补编号，否则两只一样的鼠标在界面上完全分不清
            var nameCount = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var reading in readings)
            {
                nameCount[reading.Name] = nameCount.GetValueOrDefault(reading.Name) + 1;
            }

            var alive = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var reading in readings)
            {
                var id = string.IsNullOrEmpty(reading.Id) ? reading.Name : reading.Id;
                if (!alive.Add(id)) continue;

                // 复用同一个实例，界面上的绑定才不会断
                if (!_peripheralPool.TryGetValue(id, out var vm))
                {
                    vm = new PeripheralViewModel { Id = id };
                    _peripheralPool[id] = vm;
                }

                vm.Name = reading.Name;
                vm.DisplayName = nameCount[reading.Name] > 1 ? $"{reading.Name} #{ShortId(id)}" : reading.Name;
                vm.Kind = DeviceKinds.Resolve(reading.Name, reading.Kind, PeripheralKindOverrides);
                vm.KindLabel = DeviceKinds.Label(vm.Kind);

                // 连接方式和「缓存」标记拼成一句；手柄插着 USB-C 时标「充电中」（此时没有真实电量读数）
                var note = ViaLabel(reading.Via);
                if (reading.Source == "缓存") note = note.Length > 0 ? note + " · 缓存" : "缓存";
                if (reading.Charging) note = "充电中";
                vm.Note = note;

                vm.HasPercent = reading.Percent != null;
                if (!vm.HasPercent)
                {
                    // 读不到电量：设备照样显示，电量那一格写清楚是读不到（不是 0%），类型那一列保持干净
                    vm.PercentText = Fmt.Missing;
                }
                else
                {
                    vm.PercentText = Fmt.Num(reading.Percent);
                }

                vm.Fraction = Fmt.Fraction(reading.Percent, 100);
                vm.Brush = reading.Percent == null
                    ? Palette.Dim
                    : reading.Percent.Value <= 20
                        ? Palette.Red
                        : reading.Percent.Value <= 50
                            ? Palette.Orange
                            : Palette.Green;

                Peripherals.Add(vm);
            }

            // 已经断开的设备从池子里清掉，下次再连上时按新设备处理
            foreach (var id in _peripheralPool.Keys.ToList())
            {
                if (!alive.Contains(id)) _peripheralPool.Remove(id);
            }
        }

        /// <summary>编号的后四位：蓝牙设备的 MAC 取尾段，其余的取能看的部分。</summary>
        private static string ShortId(string id)
        {
            var trimmed = id.Trim();
            if (trimmed.Length <= 4) return trimmed.ToUpperInvariant();

            // 只取结尾的字母数字，别把「yjx:」「gatt:」这种前缀带进来
            var end = trimmed.Length;
            while (end > 0 && !char.IsLetterOrDigit(trimmed[end - 1])) end--;
            var start = Math.Max(0, end - 4);
            return trimmed[start..end].ToUpperInvariant();
        }

        private static string ViaLabel(string via) => via switch
        {
            // 绝大多数设备都是蓝牙，写「蓝牙」纯属占地方 —— 又不分列，还把终端的字号顶小
            "2.4G" => "2.4G",
            _ => string.Empty
        };
    }
}
