using System;
using System.Runtime.InteropServices;
using PerfBoard.Core;

namespace PerfBoard.Sensors
{
    /// <summary>
    /// 华硕笔记本私有的 ACPI 通道，Armoury Crate 和 G-Helper 用的就是它。
    /// 由 ASUS System Control Interface 驱动暴露成 \\.\ATKACPI 设备，
    /// 这里只读温度和风扇转速，不写任何硬件设置。
    /// </summary>
    public sealed class AsusAcpi : IDisposable
    {
        private const string DevicePath = @"\\.\ATKACPI";
        private const uint ControlCode = 0x0022240C;
        private const uint Dsts = 0x53545344;

        private const uint TempCpu = 0x00120094;
        private const uint FanCpu = 0x00110013;
        private const uint FanGpu = 0x00110014;

        // G-Helper 的 AsusACPI.ChargerMode：bit0=圆口电源，bit1=USB-C 供电。
        // 读数 >0 且没有 bit0 时，就是 PD / USB-C 充电。
        private const uint ChargerMode = 0x0012006C;
        private const int ChargerBarrel = 0x01;

        private readonly IntPtr _handle;
        private bool _gpuFanProbed;

        public bool IsConnected => _handle != IntPtr.Zero && _handle != new IntPtr(-1);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr CreateFile(string lpFileName, uint dwDesiredAccess, uint dwShareMode,
            IntPtr lpSecurityAttributes, uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool DeviceIoControl(IntPtr hDevice, uint dwIoControlCode, byte[] lpInBuffer,
            uint nInBufferSize, byte[] lpOutBuffer, uint nOutBufferSize, ref uint lpBytesReturned, IntPtr lpOverlapped);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr hObject);

        public AsusAcpi()
        {
            _handle = CreateFile(DevicePath, 0x80000000 | 0x40000000, 0x01 | 0x02, IntPtr.Zero, 3, 0x80, IntPtr.Zero);
            if (IsConnected) Log.Info("已连接华硕 ACPI 通道");
            else Log.Warn("打不开 \\\\.\\ATKACPI，CPU 温度和风扇转速读不到（需要 ASUS System Control Interface 驱动）");
        }

        public int? ReadCpuTemp()
        {
            var value = DeviceGet(TempCpu);
            return value is > 0 and < 125 ? value : null;
        }

        public int? ReadCpuFanRpm() => ToRpm(DeviceGet(FanCpu));

        /// <summary>
        /// 显卡风扇转速。笔记本独显的风扇由主板 EC 控制，NVML 一律返回 N/A，
        /// 只有这个寄存器能读到。首次调用会把原始读数记进日志，方便确认寄存器对不对。
        /// </summary>
        public int? ReadGpuFanRpm()
        {
            var raw = DeviceGet(FanGpu);

            if (!_gpuFanProbed)
            {
                _gpuFanProbed = true;
                Log.Info($"显卡风扇（ACPI 0x{FanGpu:X8}）原始读数：{(raw == null ? "读不到" : raw.Value.ToString())}");
            }

            return ToRpm(raw);
        }

        /// <summary>
        /// 读取当前充电器类型寄存器。G-Helper 用同一个寄存器区分圆口电源和 USB-C/PD。
        /// 返回 null 表示 ACPI 不可用或机器不支持，调用方应按"不是 USB-C"保守处理。
        /// </summary>
        public int? ReadChargerMode() => DeviceGet(ChargerMode);

        /// <summary>
        /// 华硕这两个风扇寄存器单位都是 100 RPM。判定规则和 G-Helper 的 GetFan 保持一致：
        /// fan 超过 120 视为无效读数；fan 为 0 时，只有 raw 也是负数（设备根本不支持）才算无效，
        /// 风扇真的停了要照实显示 0 RPM，不能当成"读不到"。
        /// </summary>
        private static int? ToRpm(int? raw)
        {
            if (raw == null) return null;

            var fan = raw.Value & 0xFFFF;
            if (fan > 120 || (fan == 0 && raw.Value < 0)) return null;
            return fan * 100;
        }

        private int? DeviceGet(uint deviceId)
        {
            if (!IsConnected) return null;

            var args = new byte[8];
            BitConverter.GetBytes(deviceId).CopyTo(args, 0);

            var input = new byte[8 + args.Length];
            BitConverter.GetBytes(Dsts).CopyTo(input, 0);
            BitConverter.GetBytes(args.Length).CopyTo(input, 4);
            Array.Copy(args, 0, input, 8, args.Length);

            var output = new byte[16];
            var returned = 0u;
            if (!DeviceIoControl(_handle, ControlCode, input, (uint)input.Length,
                    output, (uint)output.Length, ref returned, IntPtr.Zero))
            {
                return null;
            }

            return BitConverter.ToInt32(output, 0) - 65536;
        }

        public void Dispose()
        {
            if (IsConnected) CloseHandle(_handle);
        }
    }
}
