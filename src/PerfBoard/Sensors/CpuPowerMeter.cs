using System;
using System.Diagnostics;
using PerfBoard.Core;

namespace PerfBoard.Sensors
{
    /// <summary>
    /// Windows 自带的 Energy Meter 计数器直接给出 CPU 封装功耗，
    /// 走的是内核的 RAPL 接口，不需要任何第三方驱动。
    /// </summary>
    public sealed class CpuPowerMeter : IDisposable
    {
        private static readonly string[] CandidateInstances =
        {
            "RAPL_Package0_PKG", "Apu Power", "CPU Power", "Socket Power", "Current Socket Power"
        };

        private PerformanceCounter? _counter;

        public CpuPowerMeter()
        {
            try
            {
                var instances = new PerformanceCounterCategory("Energy Meter").GetInstanceNames();
                foreach (var candidate in CandidateInstances)
                {
                    var name = Array.Find(instances, i => string.Equals(i, candidate, StringComparison.OrdinalIgnoreCase));
                    if (name == null) continue;

                    _counter = new PerformanceCounter("Energy Meter", "Power", name, true);
                    _counter.NextValue();
                    Log.Info($"CPU 功耗来源：Energy Meter\\{name}");
                    return;
                }

                Log.Warn("Energy Meter 里没有可用的 CPU 功耗实例");
            }
            catch (Exception ex)
            {
                Log.Warn("打开 Energy Meter 失败：" + ex.Message);
            }
        }

        public float? ReadWatts()
        {
            var counter = _counter;
            if (counter == null) return null;

            try
            {
                var milliwatts = counter.NextValue();
                return milliwatts > 0 ? milliwatts / 1000f : null;
            }
            catch (Exception ex)
            {
                Log.Warn("读取 CPU 功耗失败：" + ex.Message);
                counter.Dispose();
                _counter = null;
                return null;
            }
        }

        public void Dispose()
        {
            _counter?.Dispose();
            _counter = null;
        }
    }
}
