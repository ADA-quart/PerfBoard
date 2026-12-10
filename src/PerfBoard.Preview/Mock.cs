using System;
using PerfBoard.Fps;
using PerfBoard.Sensors;

namespace PerfBoard.Preview
{
    /// <summary>
    /// 预览用的假数据。当前值取自这台机器的一次真实采样（帧率 60 / CPU 94°C / GPU 63°C 那组），
    /// 曲线用确定性伪随机生成，所以每次渲染出来的图完全一样，方便前后对比。
    /// </summary>
    internal static class Mock
    {
        public const int HistoryLength = 120;

        public static HardwareSnapshot Hardware(int step, bool exact = false, bool stress = false)
        {
            return new HardwareSnapshot
            {
                CpuName = "AMD Ryzen 9 7940HX with Radeon Graphics",
                CpuLoad = 12f + Wave(step, 0.7, 4f, exact),
                CpuTemp = 94f + Wave(step, 0.4, 2f, exact),
                CpuPower = 54f + Wave(step, 0.5, 6f, exact),
                CpuClockMhz = 4110f + Wave(step, 0.8, 180f, exact),

                GpuName = "NVIDIA GeForce RTX 4060 Laptop GPU",
                GpuLoad = 17f + Wave(step, 0.9, 9f, exact),
                GpuTemp = 63f + Wave(step, 0.3, 3f, exact),
                GpuPower = 15f + Wave(step, 0.6, 4f, exact),
                GpuClockMhz = 680f + Wave(step, 0.8, 120f, exact),
                GpuVramUsedGb = 6.4f,
                GpuVramTotalGb = 8.0f,
                GpuFanRpm = 3300f,

                RamUsedGb = 15.3f,
                RamTotalGb = 31f,
                RamLoad = 49f,

                DiskReadBytesPerSecond = 14.8 * 1024,
                DiskWriteBytesPerSecond = 258.5 * 1024,
                DiskTemp = 57f,
                DiskTempName = "WD PC SN560 SDDPNQE-1T00-1102",

                NetDownBytesPerSecond = 2.0 * 1024,
                NetUpBytesPerSecond = 2.2 * 1024,

                FanName = "CPU 风扇",
                FanRpm = 4100f,

                BatteryPercent = 92f,
                BatteryStatus = "已接通电源",
                OnAcPower = true,
                SystemWatts = 69f,
                SystemWattsSource = "CPU + GPU 合计",

                // 当前机器真实能读到的三台设备（含通路/类型），前端做电量显示时直接拿这组看效果
                PeripheralBatteries = stress ? StressPeripherals : Peripherals
            };
        }

        /// <summary>正常情况：键盘、2.4G 鼠标、一副入耳耳机。</summary>
        private static readonly PeripheralBatteryReading[] Peripherals =
        {
            new() { Id = "AABBCCDDEE02", Name = "Example Keyboard",     Percent = 100, Source = "实时", Kind = "keyboard",       Via = "PnP"  },
            new() { Id = "yjx:2.4G Mouse", Name = "2.4G Mouse",      Percent = 90,  Source = "实时", Kind = "mouse",          Via = "2.4G" },
            new() { Id = "AABBCCDDEE03", Name = "Example Buds", Percent = 100, Source = "实时", Kind = "headset-earbud", Via = "PnP"  }
        };

        /// <summary>
        /// 压力情况：多接几台设备，其中两只同名鼠标、一只快没电的、一只读数来自缓存，
        /// 用来检查「分不清谁是谁」和「名字太长把整块面板的字号顶小」。
        /// </summary>
        private static readonly PeripheralBatteryReading[] StressPeripherals =
        {
            new() { Id = "AABBCCDDEE02", Name = "Example Keyboard",     Percent = 100, Source = "实时", Kind = "keyboard",       Via = "PnP"  },
            new() { Id = "AABBCCDDEE01", Name = "Example Mouse",       Percent = 18,  Source = "实时", Kind = "mouse",          Via = "PnP"  },
            new() { Id = "AABBCCDDEE04", Name = "Example Mouse",       Percent = 64,  Source = "实时", Kind = "mouse",          Via = "PnP"  },
            new() { Id = "yjx:2.4G Mouse", Name = "2.4G Mouse",      Percent = 90,  Source = "实时", Kind = "mouse",          Via = "2.4G" },
            new() { Id = "AABBCCDDEE03", Name = "Example Buds", Percent = 100, Source = "实时", Kind = "headset-earbud", Via = "PnP"  },
            new() { Id = "xinput0",      Name = "手柄 1",           Percent = 45,  Source = "实时", Kind = "gamepad",        Via = "XInput" },
            new() { Id = "xinput1",      Name = "手柄 2",           Percent = null, Source = "充电中", Charging = true, Kind = "gamepad", Via = "XInput" }
        };

        public static FpsSnapshot Fps(int step, bool exact = false)
        {
            // 帧时间和帧率是同一个窗口的两个平均值，所以这里也按「每次采样一个点」生成，
            // 两条曲线推进的速度一样，不会一条慢慢滚一条猛地跳。
            var fps = 60 + Wave(step, 1.1, 3f, exact);
            return new FpsSnapshot
            {
                Running = true,
                ProcessName = "ZenlessZoneZero.exe",
                CurrentFps = fps,
                AverageFps = 59.7,
                Low1Percent = 34,
                Low01Percent = 18,
                AverageFrameTimeMs = 1000.0 / fps,
                TotalFrames = 12480,
                SessionSeconds = 208,
                ChainCount = 1
            };
        }

        /// <summary>确定性噪声：0~1 之间，同一个 step 永远得到同一个值。</summary>
        private static double Hash(int n)
        {
            var x = Math.Sin(n * 12.9898 + 78.233) * 43758.5453;
            return x - Math.Floor(x);
        }

        private static float Wave(int step, double frequency, float amplitude, bool exact)
        {
            if (exact) return 0f;
            var smooth = Math.Sin(step * frequency * 0.21);
            var jitter = (Hash(step * 13 + (int)(frequency * 100)) - 0.5) * 0.8;
            return (float)((smooth + jitter) * amplitude);
        }
    }
}
