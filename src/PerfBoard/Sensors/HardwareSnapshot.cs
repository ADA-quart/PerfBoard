using System;
using System.Collections.Generic;

namespace PerfBoard.Sensors
{
    /// <summary>一次采样得到的全部硬件数据。没读到的是 null，界面上显示"—"。</summary>
    public sealed class HardwareSnapshot
    {
        public DateTime Time = DateTime.Now;

        public string CpuName = string.Empty;
        public float? CpuLoad;
        public float? CpuTemp;
        public float? CpuPower;
        public float? CpuClockMhz;

        public string GpuName = string.Empty;
        public float? GpuLoad;
        public float? GpuTemp;
        public float? GpuHotSpot;
        public float? GpuPower;
        public float? GpuClockMhz;
        public float? GpuMemLoad;
        public float? GpuFanPercent;
        /// <summary>显卡风扇转速（RPM）。笔记本独显 NVML 读不到，只能走华硕 ACPI 通道。</summary>
        public float? GpuFanRpm;
        public float? GpuVramUsedGb;
        public float? GpuVramTotalGb;

        public float? RamUsedGb;
        public float? RamTotalGb;
        public float? RamLoad;

        public double? DiskReadBytesPerSecond;
        public double? DiskWriteBytesPerSecond;
        /// <summary>最热那块盘的温度（多盘取最高）。</summary>
        public float? DiskTemp;
        public string DiskTempName = string.Empty;

        public double? NetDownBytesPerSecond;
        public double? NetUpBytesPerSecond;

        public string FanName = string.Empty;
        public float? FanRpm;

        public float? BatteryPercent;
        public string BatteryStatus = string.Empty;
        public float? BatteryWatts;
        /// <summary>是否接着电源。电池充放电功率只有在电池供电时才是整机功耗。</summary>
        public bool OnAcPower = true;

        /// <summary>整机功耗。读不到时是 null，界面上显示"—"。</summary>
        public float? SystemWatts;
        /// <summary>整机功耗的来源，写在界面上让人知道这个数是怎么来的。</summary>
        public string SystemWattsSource = string.Empty;

        /// <summary>
        /// 无线外设（蓝牙鼠标/键盘/耳机）的电量。通过 GATT 电池服务读取；
        /// 没有这类设备或读不到时是空列表，不是 null。
        /// </summary>
        public IReadOnlyList<PeripheralBatteryReading> PeripheralBatteries = Array.Empty<PeripheralBatteryReading>();
    }
}
