using System;
using System.Diagnostics;
using Microsoft.Win32;
using PerfBoard.Core;

namespace PerfBoard.Sensors
{
    /// <summary>
    /// CPU 当前频率。LibreHardwareMonitor 的频率传感器要靠内核驱动读 MSR，
    /// 驱动没加载时（这台机器就是）16 个核心的时钟传感器全是 null，只能另外想办法。
    /// 这里走 Windows 自带的 Processor Information 计数器：
    /// 基准频率 × % Processor Performance，任务管理器"速度"那一栏用的就是同一个算法。
    /// 注意别用 Processor Frequency 计数器，它返回的是恒定的标称频率，不随负载变。
    /// </summary>
    public sealed class CpuClockMeter : IDisposable
    {
        private readonly float _baseMhz;
        private PerformanceCounter? _counter;

        public CpuClockMeter()
        {
            _baseMhz = ReadBaseMhz();

            if (_baseMhz <= 0)
            {
                Log.Warn("读不到 CPU 基准频率，频率一栏会显示破折号");
                return;
            }

            try
            {
                _counter = new PerformanceCounter("Processor Information", "% Processor Performance", "_Total", true);
                _counter.NextValue(); // 百分比计数器第一次读是 0，先预热一次
                Log.Info($"CPU 频率来源：Processor Information\\% Processor Performance × 基准 {_baseMhz:F0} MHz");
            }
            catch (Exception ex)
            {
                Log.Warn("打开 CPU 频率计数器失败：" + ex.Message);
                _counter = null;
            }
        }

        public float? ReadMhz()
        {
            var counter = _counter;
            if (counter == null) return null;

            try
            {
                var percent = counter.NextValue();
                if (percent <= 0) return null;
                return _baseMhz * percent / 100f;
            }
            catch (Exception ex)
            {
                Log.Warn("读取 CPU 频率失败：" + ex.Message);
                counter.Dispose();
                _counter = null;
                return null;
            }
        }

        /// <summary>注册表里记的是 CPU 的基准频率（标称值），比如 7940HX 是 2395 MHz。</summary>
        private static float ReadBaseMhz()
        {
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
                if (key?.GetValue("~MHz") is int mhz && mhz > 0) return mhz;
            }
            catch (Exception ex)
            {
                Log.Warn("读取 CPU 基准频率失败：" + ex.Message);
            }

            return 0;
        }

        public void Dispose()
        {
            _counter?.Dispose();
            _counter = null;
        }
    }
}
