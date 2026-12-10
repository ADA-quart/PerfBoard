using System;
using System.Runtime.InteropServices;
using System.Text;
using PerfBoard.Core;

namespace PerfBoard.Sensors
{
    /// <summary>
    /// 用 NVIDIA 官方的 NVML 读显卡。nvml.dll 随显卡驱动一起安装，
    /// 只取面板要用的几个值，比 LibreHardwareMonitor 的 NVAPI 全量轮询快得多。
    /// </summary>
    public sealed class NvmlGpu : IDisposable
    {
        private const int Success = 0;
        private const int TemperatureGpu = 0;
        private const int ClockGraphics = 0;

        [StructLayout(LayoutKind.Sequential)]
        private struct Utilization
        {
            public uint Gpu;
            public uint Memory;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MemoryInfo
        {
            public ulong Total;
            public ulong Free;
            public ulong Used;
        }

        [DllImport("nvml.dll", EntryPoint = "nvmlInit_v2")]
        private static extern int Init();

        [DllImport("nvml.dll", EntryPoint = "nvmlShutdown")]
        private static extern int Shutdown();

        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetCount_v2")]
        private static extern int GetDeviceCount(out uint count);

        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetHandleByIndex_v2")]
        private static extern int GetDeviceHandle(uint index, out IntPtr device);

        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetName")]
        private static extern int GetDeviceName(IntPtr device, byte[] name, uint length);

        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetTemperature")]
        private static extern int GetTemperature(IntPtr device, int sensor, out uint temperature);

        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetUtilizationRates")]
        private static extern int GetUtilization(IntPtr device, out Utilization utilization);

        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetPowerUsage")]
        private static extern int GetPowerUsage(IntPtr device, out uint milliwatts);

        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetClockInfo")]
        private static extern int GetClockInfo(IntPtr device, int clock, out uint megahertz);

        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetMemoryInfo")]
        private static extern int GetMemoryInfo(IntPtr device, out MemoryInfo memory);

        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetFanSpeed")]
        private static extern int GetFanSpeed(IntPtr device, out uint percent);

        private IntPtr _device;
        private bool _initialized;

        public bool IsAvailable => _initialized && _device != IntPtr.Zero;

        public string Name { get; private set; } = string.Empty;

        public NvmlGpu()
        {
            try
            {
                if (Init() != Success)
                {
                    Log.Warn("NVML 初始化失败，显卡数据改用 LibreHardwareMonitor");
                    return;
                }

                _initialized = true;

                if (GetDeviceCount(out var count) != Success || count == 0)
                {
                    Log.Warn("NVML 没找到显卡，改用 LibreHardwareMonitor");
                    return;
                }

                if (GetDeviceHandle(0, out _device) != Success)
                {
                    Log.Warn("NVML 取不到显卡句柄，改用 LibreHardwareMonitor");
                    return;
                }

                var buffer = new byte[96];
                if (GetDeviceName(_device, buffer, (uint)buffer.Length) == Success)
                {
                    Name = Encoding.ASCII.GetString(buffer).TrimEnd('\0');
                }

                Log.Info($"显卡数据来源：NVML（{Name}）");
            }
            catch (DllNotFoundException)
            {
                Log.Warn("系统里没有 nvml.dll，显卡数据改用 LibreHardwareMonitor");
            }
            catch (Exception ex)
            {
                Log.Warn("NVML 初始化出错：" + ex.Message);
            }
        }

        public void Read(HardwareSnapshot snapshot)
        {
            if (!IsAvailable) return;

            if (Name.Length > 0) snapshot.GpuName = Name;

            if (GetUtilization(_device, out var utilization) == Success)
            {
                snapshot.GpuLoad = utilization.Gpu;
                snapshot.GpuMemLoad = utilization.Memory;
            }

            if (GetTemperature(_device, TemperatureGpu, out var temperature) == Success && temperature > 0)
            {
                snapshot.GpuTemp = temperature;
            }

            if (GetPowerUsage(_device, out var milliwatts) == Success && milliwatts > 0)
            {
                snapshot.GpuPower = milliwatts / 1000f;
            }

            if (GetClockInfo(_device, ClockGraphics, out var megahertz) == Success && megahertz > 0)
            {
                snapshot.GpuClockMhz = megahertz;
            }

            if (GetMemoryInfo(_device, out var memory) == Success && memory.Total > 0)
            {
                snapshot.GpuVramUsedGb = memory.Used / 1024f / 1024f / 1024f;
                snapshot.GpuVramTotalGb = memory.Total / 1024f / 1024f / 1024f;
            }

            if (GetFanSpeed(_device, out var fan) == Success && fan > 0)
            {
                snapshot.GpuFanPercent = fan;
            }
        }

        public void Dispose()
        {
            if (!_initialized) return;

            Shutdown();
            _initialized = false;
        }
    }
}
