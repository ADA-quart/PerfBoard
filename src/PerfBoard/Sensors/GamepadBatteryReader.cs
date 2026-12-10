using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace PerfBoard.Sensors
{
    /// <summary>
    /// 用 XInput 读手柄电量。参考开源实现：HeyOkay/HaloBattery (MIT)，providers/xinput.py。
    ///
    /// XInput 的语义（微软 XINPUT_BATTERY_INFORMATION 文档）和直觉不一样，踩过坑：
    ///   BatteryType=0 未连接 / 1 有线(设备没有电池数据) / 2 碱性 / 3 镍氢 / 255 未知；
    ///   BatteryLevel 只有 4 档：0 空(0~10%)、1 低(10~40%)、2 中(40~70%)、3 满(70~100%)，
    ///   而且微软明确说「只对已知电池类型的无线设备有效」。
    /// 插着 USB-C 时手柄报 type=1 + level=3 —— 意思是「有线供电，无电池数据」+ 那个字段无效，
    /// 以前的代码把 type 1 当成有电池、把 level 3 用七档表算成 40%，于是插着线反而显示假的 40%。
    /// 现在：有线一律标成「充电中」，电量留空；无线按四档取区间中值。
    /// 蓝牙连接时 Windows 三条路（XInput / PnP / GATT）都不给电量，也照样返回，电量留空。
    /// </summary>
    internal static class GamepadBatteryReader
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct XInputState
        {
            public uint PacketNumber;
            public XInputGamepad Gamepad;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct XInputGamepad
        {
            public ushort Buttons;
            public ushort LeftTrigger;
            public ushort RightTrigger;
            public short ThumbLX, ThumbLY, ThumbRX, ThumbRY;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct XInputBatteryInformation
        {
            public byte BatteryType;
            public byte BatteryLevel;
        }

        [DllImport("xinput1_4.dll")]
        private static extern int XInputGetState(int userIndex, out XInputState state);

        [DllImport("xinput1_4.dll")]
        private static extern int XInputGetBatteryInformation(int userIndex, byte deviceType,
            out XInputBatteryInformation battery);

        private const int ErrorSuccess = 0;
        private const byte BatteryDeviceTypeGamepad = 0;

        /// <summary>轻量查询手柄是否连着（不读电量），用于检测插拔。微秒级，可每 tick 调用。</summary>
        public static bool IsConnected(int index) => XInputGetState(index, out _) == ErrorSuccess;

        private const byte BatteryTypeWired = 1;
        private const byte BatteryTypeAlkaline = 2;
        private const byte BatteryTypeNimh = 3;

        /// <summary>
        /// 返回已连接的手柄 (玩家序号, 电量, 是否充电中)。电量是 null 时看 Charging：
        /// 充电中＝插着 USB-C，读数无意义；否则是蓝牙连接或 Windows 压根不给电量。
        /// </summary>
        public static List<(int Index, int? Percent, bool Charging)> Read()
        {
            var result = new List<(int, int?, bool)>();
            for (var i = 0; i < 4; i++)
            {
                if (XInputGetState(i, out _) != ErrorSuccess) continue;

                if (XInputGetBatteryInformation(i, BatteryDeviceTypeGamepad, out var battery) != ErrorSuccess)
                {
                    result.Add((i, null, false));
                    continue;
                }

                // 有线供电：Windows 说这种设备没有电池数据，level 字段无效。
                // 插着 USB-C 的手柄就属于这一类，显示「充电中」，绝不拿 level 算百分比。
                if (battery.BatteryType == BatteryTypeWired)
                {
                    result.Add((i, null, true));
                    continue;
                }

                // 只有碱性 / 镍氢电池的无线手柄，level 才有意义。
                // 蓝牙连接 / 未连接 / 未知类型都留空，不要瞎猜。
                if (battery.BatteryType != BatteryTypeAlkaline && battery.BatteryType != BatteryTypeNimh)
                {
                    result.Add((i, null, false));
                    continue;
                }

                // 四档区间取中值：空≈5%、低≈25%、中≈55%、满≈85%。
                // 微软只给区间不给精确值，报 100% 或 40% 都是假的。
                var percent = battery.BatteryLevel switch
                {
                    0 => 5,
                    1 => 25,
                    2 => 55,
                    3 => 85,
                    _ => (int?)null
                };
                result.Add((i, percent, false));
            }

            return result;
        }
    }
}
