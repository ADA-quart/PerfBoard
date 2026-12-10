using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace PerfBoard.Sensors
{
    /// <summary>
    /// 用 XInput 读无线手柄（Xbox / 兼容手柄）的电量。手柄不走蓝牙 GATT，也不在 PnP 电量属性里，
    /// 只有 XInput 这一条路。参考开源实现：HeyOkay/HaloBattery (MIT)，providers/xinput.py。
    ///
    /// 注意：XInputGetBatteryInformation 报 BatteryType=0（无电池）有两种情况 ——
    ///   1) 手柄插着线在充电；
    ///   2) 手柄是**蓝牙**连的（Xbox 手柄走蓝牙时 Windows 压根不给电量，XInput、PnP、GATT 三条路都没有，
    ///      实测这台机器上蓝牙连接的 Xbox Wireless Controller 就是这样）。
    /// 两种都读不到电量，但设备确实连着，所以照样返回，电量留空，界面上显示「读不到电量」，
    /// 而不是把整台设备藏起来 —— 藏起来的话用户只会以为没识别到。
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
        private const byte BatteryTypeNone = 0;

        /// <summary>
        /// 返回已连接的手柄 (玩家序号, 电量)。电量读不到时是 null —— 设备照样在列表里。
        /// </summary>
        public static List<(int Index, int? Percent)> Read()
        {
            var result = new List<(int, int?)>();
            for (var i = 0; i < 4; i++)
            {
                if (XInputGetState(i, out _) != ErrorSuccess) continue;

                // 读不到电量信息：设备是连着的，只是没有电量数据
                if (XInputGetBatteryInformation(i, BatteryDeviceTypeGamepad, out var battery) != ErrorSuccess)
                {
                    result.Add((i, null));
                    continue;
                }

                if (battery.BatteryType == BatteryTypeNone)
                {
                    result.Add((i, null)); // 插线充电，或者蓝牙连接
                    continue;
                }

                var percent = battery.BatteryLevel switch
                {
                    0 => 0, 1 => 10, 2 => 20, 3 => 40, 4 => 60, 5 => 80, 6 => 100,
                    _ => -1
                };
                result.Add((i, percent >= 0 ? percent : null));
            }

            return result;
        }
    }
}
