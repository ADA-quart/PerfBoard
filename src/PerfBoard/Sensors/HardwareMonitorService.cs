using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Net.NetworkInformation;
using LibreHardwareMonitor.Hardware;
using PerfBoard.Core;

namespace PerfBoard.Sensors
{
    /// <summary>
    /// LibreHardwareMonitor 的枚举名在不同版本可能变化，这里用名字解析，
    /// 解析不到就记日志并跳过，避免编译期和运行期踩坑。
    /// </summary>
    internal static class Lhm
    {
        public static readonly SensorType? Temperature = Parse<SensorType>("Temperature");
        public static readonly SensorType? Load = Parse<SensorType>("Load");
        public static readonly SensorType? Clock = Parse<SensorType>("Clock");
        public static readonly SensorType? Power = Parse<SensorType>("Power");
        public static readonly SensorType? Fan = Parse<SensorType>("Fan");
        public static readonly SensorType? Level = Parse<SensorType>("Level");
        public static readonly SensorType? SmallData = Parse<SensorType>("SmallData");
        public static readonly SensorType? Data = Parse<SensorType>("Data");
        public static readonly SensorType? Throughput = Parse<SensorType>("Throughput");

        public static readonly HardwareType? Cpu = Parse<HardwareType>("Cpu");
        public static readonly HardwareType? GpuNvidia = Parse<HardwareType>("GpuNvidia");
        public static readonly HardwareType? GpuAmd = Parse<HardwareType>("GpuAmd");
        public static readonly HardwareType? GpuIntel = Parse<HardwareType>("GpuIntel");
        public static readonly HardwareType? Storage = Parse<HardwareType>("Storage");
        public static readonly HardwareType? Battery = Parse<HardwareType>("Battery");
        public static readonly HardwareType? Memory = Parse<HardwareType>("Memory");

        public static bool IsGpu(HardwareType type) =>
            (GpuNvidia != null && type == GpuNvidia.Value) ||
            (GpuAmd != null && type == GpuAmd.Value) ||
            (GpuIntel != null && type == GpuIntel.Value);

        private static T? Parse<T>(string name) where T : struct, Enum
        {
            if (Enum.TryParse<T>(name, true, out var value)) return value;
            Log.Warn($"LibreHardwareMonitor 里没有名为 {name} 的 {typeof(T).Name}");
            return null;
        }
    }

    public sealed class HardwareMonitorService : IDisposable
    {
        private readonly Computer _computer;
        private readonly NetworkCounter _network = new();
        private readonly AsusAcpi _asus = new();
        private readonly CpuPowerMeter _cpuPower = new();
        private readonly CpuClockMeter _cpuClock = new();
        private readonly DiskCounter _disk = new();
        private readonly PeripheralBatteryService _peripherals = new();
        private readonly NvmlGpu _nvml;
        private readonly List<(string Name, double Ms)> _lastTimings = new();
        private double _lastNvmlMs;
        private DateTime _lastHeavyUpdate = DateTime.MinValue;
        private bool _opened;

        // LibreHardwareMonitor 要遍历所有硬件节点逐个 Update，是全链路里最重的一步。
        // 面板数值本来就是秒级监控，2 秒一次足够，能省掉一半的传感器开销。
        private static readonly TimeSpan HeavyUpdateInterval = TimeSpan.FromSeconds(2);

        public HardwareMonitorService()
        {
            _nvml = new NvmlGpu();

            _computer = new Computer
            {
                IsCpuEnabled = true,
                IsGpuEnabled = !_nvml.IsAvailable,
                IsMemoryEnabled = true,
                IsMotherboardEnabled = true,
                // 关闭 LHM 的 Storage 探测：0.9.6 引入的 DiskInfoToolkit 会起自己的后台线程
                // 直接对 NVMe 发 SMART/IOCTL，社区已有多起 native 破坏托管堆/内核池的崩溃报告。
                // 磁盘读写速率改走系统性能计数器（纯 PDH，不碰 DiskInfoToolkit），磁盘温度暂留空。
                IsStorageEnabled = false,
                IsNetworkEnabled = true,
                IsBatteryEnabled = true,
                IsControllerEnabled = false,
                IsPsuEnabled = false,
                IsPowerMonitorEnabled = false
            };
        }

        public void Open()
        {
            if (_opened) return;
            _computer.Open();
            _opened = true;
            Log.Info("LibreHardwareMonitor 已打开");
        }

        public HardwareSnapshot Update()
        {
            var snapshot = new HardwareSnapshot();

            // 重活降频：距离上次全量刷新不到 2 秒就跳过，传感器沿用上次的值。
            if (DateTime.Now - _lastHeavyUpdate >= HeavyUpdateInterval)
            {
                UpdateAll();
                _lastHeavyUpdate = DateTime.Now;
            }

            var all = Flatten();

            var cpu = all.FirstOrDefault(h => Lhm.Cpu != null && h.HardwareType == Lhm.Cpu.Value);
            ReadCpu(cpu, snapshot);
            snapshot.CpuTemp ??= _asus.ReadCpuTemp();
            snapshot.CpuPower ??= _cpuPower.ReadWatts();
            if (snapshot.CpuClockMhz is not > 0) snapshot.CpuClockMhz = _cpuClock.ReadMhz();

            var gpus = all.Where(h => Lhm.IsGpu(h.HardwareType)).ToList();
            if (_nvml.IsAvailable)
            {
                var watch = Stopwatch.StartNew();
                _nvml.Read(snapshot);
                _lastNvmlMs = watch.Elapsed.TotalMilliseconds;
            }
            else
            {
                ReadGpu(PickPrimaryGpu(gpus), snapshot);
            }

            ReadMemory(snapshot);
            ReadStorage(all, snapshot);
            ReadFans(all, snapshot);
            if (snapshot.FanRpm == null && _asus.ReadCpuFanRpm() is { } fanRpm)
            {
                snapshot.FanRpm = fanRpm;
                snapshot.FanName = "CPU 风扇";
            }

            if (_asus.ReadGpuFanRpm() is { } gpuFanRpm) snapshot.GpuFanRpm = gpuFanRpm;

            ReadBattery(all, snapshot);
            ReadSystemWatts(snapshot);

            var (down, up) = _network.Update();
            snapshot.NetDownBytesPerSecond = down;
            snapshot.NetUpBytesPerSecond = up;

            snapshot.PeripheralBatteries = _peripherals.Read();

            return snapshot;
        }

        /// <summary>
        /// 最近一次读到的外设电量，不会触发同步读取（设置窗口用）。
        /// 外设读取本来就是后台定时的，返回的永远是缓存。
        /// </summary>
        public IReadOnlyList<PeripheralBatteryReading> LatestPeripherals => _peripherals.Read();

        /// <summary>更新外设忽略名单（设备名 / MAC 片段）。设置保存后由 App 调用。</summary>
        public void SetPeripheralIgnoreList(IReadOnlyList<string>? ignore) =>
            _peripherals.SetIgnoreList(ignore);

        /// <summary>
        /// 是否轮询 2.4G 鼠标私有电量协议（默认关闭：会干扰接收器导致鼠标跳动/误右键）。
        /// </summary>
        public void SetYjxBatteryEnabled(bool enabled) => _peripherals.Read24GMouseBattery = enabled;

        public void DumpToLog()
        {
            Log.Info("---- 枚举可用值 ----");
            Log.Info("SensorType: " + string.Join(", ", Enum.GetNames<SensorType>()));
            Log.Info("HardwareType: " + string.Join(", ", Enum.GetNames<HardwareType>()));

            UpdateAll();

            Log.Info("---- 硬件与传感器清单 ----");
            foreach (var hw in Flatten())
            {
                Log.Info($"[硬件] {hw.HardwareType} | {hw.Name}");
                foreach (var sensor in hw.Sensors)
                {
                    var value = sensor.Value.HasValue
                        ? sensor.Value.Value.ToString("F2", CultureInfo.InvariantCulture)
                        : "null";
                    Log.Info($"    [{sensor.SensorType}] {sensor.Name} = {value}");
                }
            }

            Log.Info("---- 无线外设电量 ----");
            var batteries = _peripherals.Read();
            if (batteries.Count == 0)
            {
                Log.Info("  没有发现带 GATT 电池服务的蓝牙设备");
            }
            else
            {
                foreach (var b in batteries)
                {
                    Log.Info($"  {b.Name} = {b.Percent}% （{b.Source}）");
                }
            }
        }

        private List<IHardware> Flatten()
        {
            var list = new List<IHardware>();
            if (_computer.Hardware == null) return list;

            void Add(IHardware hardware)
            {
                list.Add(hardware);
                foreach (var sub in hardware.SubHardware)
                {
                    Add(sub);
                }
            }

            foreach (var hardware in _computer.Hardware)
            {
                Add(hardware);
            }

            return list;
        }

        /// <summary>
        /// 0.9.6 的 Computer.Accept 只调 VisitComputer，不会遍历硬件，
        /// 所以这里自己把每个硬件（含子硬件）逐个 Update 一遍。
        /// </summary>
        private void UpdateAll()
        {
            _lastTimings.Clear();

            foreach (var hardware in Flatten())
            {
                var watch = Stopwatch.StartNew();
                try
                {
                    hardware.Update();
                }
                catch (Exception ex)
                {
                    Log.Warn($"更新硬件 {hardware.Name} 失败：{ex.Message}");
                }
                _lastTimings.Add(($"{hardware.HardwareType} {hardware.Name}", watch.Elapsed.TotalMilliseconds));
            }
        }

        /// <summary>把上一次刷新时每个硬件花的时间写进日志，只在自检里用</summary>
        public void LogLastTimings()
        {
            foreach (var (name, ms) in _lastTimings)
            {
                Log.Info($"[耗时] {name}：{ms:F1} ms");
            }

            if (_nvml.IsAvailable)
            {
                Log.Info($"[耗时] NVML 显卡读取：{_lastNvmlMs:F1} ms");
            }
        }

        private static void ReadCpu(IHardware? cpu, HardwareSnapshot snapshot)
        {
            if (cpu == null)
            {
                Log.Warn("没有找到 CPU 传感器");
                return;
            }

            snapshot.CpuName = cpu.Name;
            snapshot.CpuLoad = Value(Find(cpu, Lhm.Load, "CPU Total", "Total"));
            snapshot.CpuTemp = Positive(Value(Find(cpu, Lhm.Temperature, "Core (Tctl/Tdie)", "Package", "Tctl", "Tdie", "CPU Package")))
                                ?? Positive(MaxValue(cpu, Lhm.Temperature, "Core"));
            snapshot.CpuPower = Positive(Value(Find(cpu, Lhm.Power, "Package", "CPU Package"))
                                ?? Value(Find(cpu, Lhm.Power, "Core")));
            snapshot.CpuClockMhz = Positive(MaxValue(cpu, Lhm.Clock, "Core"));
        }

        private static void ReadGpu(IHardware? gpu, HardwareSnapshot snapshot)
        {
            if (gpu == null)
            {
                Log.Warn("没有找到 GPU 传感器");
                return;
            }

            snapshot.GpuName = gpu.Name;
            snapshot.GpuLoad = Value(Find(gpu, Lhm.Load, "GPU Core", "Core"));
            snapshot.GpuTemp = Positive(Value(Find(gpu, Lhm.Temperature, "GPU Core", "Core")));
            snapshot.GpuHotSpot = Positive(Value(Find(gpu, Lhm.Temperature, "GPU Hot Spot", "Hot Spot")));
            snapshot.GpuPower = Value(Find(gpu, Lhm.Power, "GPU Package", "GPU Power", "Package", "Power"));
            snapshot.GpuClockMhz = Value(Find(gpu, Lhm.Clock, "GPU Core", "Core"));
            snapshot.GpuMemLoad = Value(Find(gpu, Lhm.Load, "GPU Memory", "Memory"));
            snapshot.GpuFanPercent = Value(Find(gpu, Lhm.Fan, "GPU Fan", "Fan"));
            snapshot.GpuVramUsedGb = ToGb(Value(Find(gpu, Lhm.SmallData, "GPU Memory Used", "Memory Used")))
                                     ?? Value(Find(gpu, Lhm.Data, "GPU Memory Used", "Memory Used"));
            snapshot.GpuVramTotalGb = ToGb(Value(Find(gpu, Lhm.SmallData, "GPU Memory Total", "Memory Total")))
                                      ?? Value(Find(gpu, Lhm.Data, "GPU Memory Total", "Memory Total"));
        }

        /// <summary>独显优先：按名字和显存大小打分，分高的当作"游戏用的那块显卡"。</summary>
        private static IHardware? PickPrimaryGpu(List<IHardware> gpus)
        {
            IHardware? best = null;
            var bestScore = int.MinValue;

            foreach (var gpu in gpus)
            {
                var name = gpu.Name.ToLowerInvariant();
                var score = 0;

                if (name.Contains("nvidia") || name.Contains("geforce") || name.Contains("rtx") || name.Contains("gtx")) score += 100;
                if (name.Contains("radeon rx") || name.Contains("radeon pro")) score += 80;
                if (name.Contains("arc")) score += 60;
                if (name.Contains("radeon") || name.Contains("vega")) score += 10;

                var total = Value(Find(gpu, Lhm.SmallData, "GPU Memory Total", "Memory Total"));
                if (total.HasValue) score += (int)Math.Min(total.Value, 32);

                if (score > bestScore)
                {
                    bestScore = score;
                    best = gpu;
                }
            }

            return best;
        }

        private static void ReadMemory(HardwareSnapshot snapshot)
        {
            try
            {
                var status = new Win32.MEMORYSTATUSEX
                {
                    dwLength = (uint)System.Runtime.InteropServices.Marshal.SizeOf<Win32.MEMORYSTATUSEX>()
                };

                if (Win32.GlobalMemoryStatusEx(ref status))
                {
                    var totalGb = status.ullTotalPhys / 1024.0 / 1024.0 / 1024.0;
                    var availGb = status.ullAvailPhys / 1024.0 / 1024.0 / 1024.0;
                    snapshot.RamTotalGb = (float)totalGb;
                    snapshot.RamUsedGb = (float)(totalGb - availGb);
                    snapshot.RamLoad = status.dwMemoryLoad;
                }
            }
            catch (Exception ex)
            {
                Log.Error("读取内存信息失败", ex);
            }
        }

        private void ReadStorage(List<IHardware> all, HardwareSnapshot snapshot)
        {
            // 不再遍历 LHM 的 Storage 节点（IsStorageEnabled=false，避免 DiskInfoToolkit）。
            // 读写速率走 Windows 性能计数器；磁盘温度暂时读不到，界面显示「—」。
            var (read, write) = _disk.Read();
            snapshot.DiskReadBytesPerSecond = read;
            snapshot.DiskWriteBytesPerSecond = write;
            snapshot.DiskTemp = null;
            snapshot.DiskTempName = string.Empty;
        }

        /// <summary>
        /// 整机功耗。电池供电时，电池的放电功率就是整机真实功耗，直接用；
        /// 接电源时电池读数是充电功率，跟整机功耗没关系，只能退而求其次用 CPU + GPU 合计。
        /// </summary>
        private static void ReadSystemWatts(HardwareSnapshot snapshot)
        {
            if (!snapshot.OnAcPower && snapshot.BatteryWatts is > 0)
            {
                snapshot.SystemWatts = snapshot.BatteryWatts;
                snapshot.SystemWattsSource = "电池放电";
                return;
            }

            if (snapshot.CpuPower == null && snapshot.GpuPower == null)
            {
                snapshot.SystemWattsSource = string.Empty;
                return;
            }

            snapshot.SystemWatts = (snapshot.CpuPower ?? 0) + (snapshot.GpuPower ?? 0);
            snapshot.SystemWattsSource = "CPU + GPU 合计";
        }

        private static void ReadFans(List<IHardware> all, HardwareSnapshot snapshot)
        {
            foreach (var hw in all)
            {
                foreach (var sensor in hw.Sensors)
                {
                    if (Lhm.Fan == null || sensor.SensorType != Lhm.Fan.Value) continue;
                    if (sensor.Value == null || sensor.Value.Value <= 0) continue;
                    // 独显风扇已经在显卡卡片里单独显示，这里优先挑主板/嵌入式控制器上的
                    if (Lhm.IsGpu(hw.HardwareType)) continue;

                    snapshot.FanRpm = sensor.Value.Value;
                    snapshot.FanName = $"{hw.Name} · {sensor.Name}";
                    return;
                }
            }
        }

        private static void ReadBattery(List<IHardware> all, HardwareSnapshot snapshot)
        {
            try
            {
                var power = System.Windows.Forms.SystemInformation.PowerStatus;
                if (power.BatteryChargeStatus == System.Windows.Forms.BatteryChargeStatus.NoSystemBattery)
                {
                    snapshot.BatteryPercent = null;
                    snapshot.BatteryStatus = "无电池";
                    return;
                }

                if (power.BatteryLifePercent >= 0)
                {
                    snapshot.BatteryPercent = power.BatteryLifePercent * 100f;
                }

                snapshot.BatteryStatus = power.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Online
                    ? "已接通电源"
                    : "电池供电";
                snapshot.OnAcPower = power.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Online;
            }
            catch (Exception ex)
            {
                Log.Warn($"读取电池状态失败：{ex.Message}");
            }

            var battery = all.FirstOrDefault(h => Lhm.Battery != null && h.HardwareType == Lhm.Battery.Value);
            if (battery != null)
            {
                // 只认 "Charge Level"，电池上还有 Degradation Level 之类的百分比传感器
                snapshot.BatteryPercent ??= Value(Find(battery, Lhm.Level, "Charge Level"));
                snapshot.BatteryWatts = Value(Find(battery, Lhm.Power, "Charge", "Discharge", "Rate"));
            }
        }

        /// <summary>
        /// 当前是否在用 PD / USB-C 充电器。判定和 G-Helper 的 ReadPowerSource 一致：
        /// 先确认 Windows 认为已接电，再读华硕 charger mode；有圆口 bit 就是圆口，
        /// 否则读数为正即视为 USB-C。读不到时保守返回 false。
        /// </summary>
        public bool IsUsbcCharging()
        {
            try
            {
                if (System.Windows.Forms.SystemInformation.PowerStatus.PowerLineStatus
                    != System.Windows.Forms.PowerLineStatus.Online) return false;

                var mode = _asus.ReadChargerMode();
                return mode > 0 && (mode.Value & 0x01) == 0;
            }
            catch (Exception ex)
            {
                Log.Warn($"判断 USB-C 供电失败：{ex.Message}");
                return false;
            }
        }

        private static ISensor? Find(IHardware hardware, SensorType? type, params string[] nameContains)
        {
            if (type == null) return null;

            // 先按完整名字找，找不到再退化成包含匹配，
            // 否则 "GPU Memory" 会先撞上 "GPU Memory Controller"
            foreach (var key in nameContains)
            {
                ISensor? partial = null;
                foreach (var sensor in hardware.Sensors)
                {
                    if (sensor.SensorType != type.Value) continue;
                    if (string.Equals(sensor.Name, key, StringComparison.OrdinalIgnoreCase)) return sensor;
                    if (partial == null && sensor.Name.IndexOf(key, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        partial = sensor;
                    }
                }

                if (partial != null) return partial;
            }

            foreach (var sub in hardware.SubHardware)
            {
                var found = Find(sub, type, nameContains);
                if (found != null) return found;
            }

            return null;
        }

        private static float? MaxValue(IHardware hardware, SensorType? type, params string[] nameContains)
        {
            if (type == null) return null;

            float? max = null;
            foreach (var sensor in hardware.Sensors)
            {
                if (sensor.SensorType != type.Value) continue;
                if (sensor.Value == null) continue;
                if (nameContains.Length > 0 &&
                    !nameContains.Any(k => sensor.Name.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    continue;
                }

                if (max == null || sensor.Value.Value > max.Value) max = sensor.Value.Value;
            }

            return max;
        }

        private static float? Value(ISensor? sensor)
        {
            var v = sensor?.Value;
            if (v == null || float.IsNaN(v.Value) || float.IsInfinity(v.Value)) return null;
            return v.Value;
        }

        /// <summary>温度、频率、功耗读到 0 说明驱动没给数据，当作没有读数。</summary>
        private static float? Positive(float? value) =>
            value.HasValue && value.Value > 0 ? value : null;

        /// <summary>SmallData 型的显存传感器单位是 MB，Data 型的已经是 GB。</summary>
        private static float? ToGb(float? megabytes) => megabytes / 1024f;

        public void Dispose()
        {
            try
            {
                _computer.Close();
            }
            catch
            {
                // 关闭失败无所谓，进程要退出了
            }

            _asus.Dispose();
            _cpuPower.Dispose();
            _disk.Dispose();
            _peripherals.Dispose();
            _cpuClock.Dispose();
            _nvml.Dispose();
        }
    }

    /// <summary>
    /// 用 Windows 性能计数器读磁盘读写速率。纯 PDH 用户态调用，不加载 DiskInfoToolkit、
    /// 不对 NVMe 发 IOCTL，避开 0.9.6 里那个会写坏托管堆的后台探测线程。
    /// </summary>
    internal sealed class DiskCounter : IDisposable
    {
        private PerformanceCounter? _read;
        private PerformanceCounter? _write;
        private bool _initialized;

        public (double? Read, double? Write) Read()
        {
            if (!_initialized) Initialize();
            try
            {
                return (_read?.NextValue(), _write?.NextValue());
            }
            catch
            {
                // 性能计数器偶发读不到（如服务重启），下一次调用重建
                Dispose();
                _initialized = false;
                return (null, null);
            }
        }

        private void Initialize()
        {
            _initialized = true;
            try
            {
                _read = new PerformanceCounter("PhysicalDisk", "Disk Read Bytes/sec", "_Total", true);
                _write = new PerformanceCounter("PhysicalDisk", "Disk Write Bytes/sec", "_Total", true);
            }
            catch (Exception ex)
            {
                Log.Warn($"磁盘性能计数器不可用：{ex.Message}");
                _read = null;
                _write = null;
            }
        }

        public void Dispose()
        {
            _read?.Dispose();
            _write?.Dispose();
            _read = null;
            _write = null;
        }
    }

    /// <summary>用网卡累计字节数做差分得到上下行速率，不依赖任何驱动。</summary>
    internal sealed class NetworkCounter
    {
        private readonly Dictionary<string, (long Rx, long Tx, DateTime At)> _previous = new();

        public (double Down, double Up) Update()
        {
            var now = DateTime.UtcNow;
            var current = new Dictionary<string, (long Rx, long Tx, DateTime At)>();
            double down = 0;
            double up = 0;

            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;

                try
                {
                    var stats = nic.GetIPStatistics();
                    current[nic.Id] = (stats.BytesReceived, stats.BytesSent, now);

                    if (_previous.TryGetValue(nic.Id, out var prev))
                    {
                        var seconds = (now - prev.At).TotalSeconds;
                        if (seconds > 0.1)
                        {
                            down += Math.Max(0, stats.BytesReceived - prev.Rx) / seconds;
                            up += Math.Max(0, stats.BytesSent - prev.Tx) / seconds;
                        }
                    }
                }
                catch
                {
                    // 个别虚拟网卡读不到统计，跳过
                }
            }

            _previous.Clear();
            foreach (var kv in current)
            {
                _previous[kv.Key] = kv.Value;
            }

            return (down, up);
        }
    }
}
