using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace PerfBoard.Sensors
{
    /// <summary>
    /// 从 Windows 的 PnP 设备节点读蓝牙外设电量 —— 就是「设置 → 蓝牙和设备」里显示的那个数值。
    /// 用 cfgmgr32.dll 直接读 DevNode 属性，不开 PowerShell 进程。
    ///
    /// 为什么必须走这条路：经典蓝牙耳机（HFP）只在 PnP 属性里报电量，没有 GATT 电池服务，
    /// 纯 GATT 读不到（实测 Example Buds 就是这样）。
    ///
    /// 参考开源实现：HeyOkay/HaloBattery (MIT)，providers/bluetooth_native.py。
    /// </summary>
    internal static class PnpBatteryReader
    {
        // DEVPKEY_Bluetooth_Battery：Windows 记录的蓝牙设备电量，0~100 整数
        private static readonly DevPropKey BatteryKey = ParseKey("{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2");
        // DEVPKEY_Device_FriendlyName：设备显示名
        private static readonly DevPropKey NameKey = ParseKey("{B725F130-47EF-101A-A5F1-02608C9EEBAC} 10");

        private const uint CrSuccess = 0x00;
        private const uint CrBufferSmall = 0x1A;
        private const uint GetIdListFilterEnumerator = 0x001;
        private const uint GetIdListFilterPresent = 0x100;
        private const uint DevpropTypeByte = 0x03;
        private const uint DevpropTypeUint32 = 0x07;
        private const uint DevpropTypeBoolean = 0x11;
        private const uint DevpropTypeString = 0x12;

        private static readonly string[] Enumerators = { "BTHENUM", "BTHLE", "BTHLEDEVICE" };

        // System.Guid 的内存布局与 winapi GUID 完全一致，可以直接当结构字段用
        [StructLayout(LayoutKind.Sequential)]
        private struct DevPropKey
        {
            public Guid FmtId;
            public uint Pid;
        }

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern uint CM_Get_Device_ID_List_SizeW(ref uint size, string enumerator, uint flags);

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern uint CM_Get_Device_ID_ListW(string enumerator, IntPtr buffer, uint bufferLen, uint flags);

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern uint CM_Locate_DevNodeW(ref uint devInst, string deviceId, uint flags);

        [DllImport("cfgmgr32.dll")]
        private static extern uint CM_Get_DevNode_PropertyW(uint devInst, ref DevPropKey key,
            ref uint propertyType, IntPtr propertyBuffer, ref uint bufferSize, uint flags);

        private static DevPropKey ParseKey(string text)
        {
            var close = text.IndexOf('}');
            return new DevPropKey
            {
                FmtId = new Guid(text.Substring(0, close + 1)),
                Pid = uint.Parse(text.Substring(close + 1).Trim())
            };
        }

        /// <summary>
        /// 所有当前在线（present）的蓝牙节点实例 ID。不读任何属性，纯 cfgmgr32 枚举，毫秒级。
        /// 用来判断设备是否还连着 —— 比 WinRT 的蓝牙连接查询快几个数量级，也不会卡住。
        /// </summary>
        public static List<string> OnlineIds()
        {
            var result = new List<string>();
            uint flags = GetIdListFilterEnumerator | GetIdListFilterPresent;
            foreach (var enumerator in Enumerators)
                foreach (var id in DeviceIds(enumerator, flags))
                    result.Add(id.ToUpperInvariant());
            return result;
        }

        /// <summary>读所有当前在线蓝牙节点的电量，返回 (设备名, 电量, 节点实例 ID)。</summary>
        public static List<(string Name, int Percent, string InstanceId)> Read()
        {
            var result = new List<(string, int, string)>();
            uint flags = GetIdListFilterEnumerator | GetIdListFilterPresent;

            foreach (var enumerator in Enumerators)
            {
                foreach (var id in DeviceIds(enumerator, flags))
                {
                    uint devInst = 0;
                    if (CM_Locate_DevNodeW(ref devInst, id, 0) != CrSuccess) continue;

                    var percent = ReadProperty(devInst, BatteryKey);
                    if (percent is not int level || level < 0 || level > 100) continue;

                    var nameObj = ReadProperty(devInst, NameKey);
                    var name = nameObj as string ?? id;
                    result.Add((name, level, id.ToUpperInvariant()));
                }
            }
            return result;
        }

        private static IEnumerable<string> DeviceIds(string enumerator, uint flags)
        {
            for (var attempt = 0; attempt < 4; attempt++)
            {
                uint size = 0;
                if (CM_Get_Device_ID_List_SizeW(ref size, enumerator, flags) != CrSuccess) yield break;

                var buffer = Marshal.AllocHGlobal((int)(size * 2) + 2);
                try
                {
                    var cr = CM_Get_Device_ID_ListW(enumerator, buffer, size + 1, flags);
                    if (cr == CrBufferSmall) continue;
                    if (cr != CrSuccess) yield break;

                    var raw = Marshal.PtrToStringUni(buffer, (int)size + 1) ?? string.Empty;
                    foreach (var id in raw.Split('\0'))
                        if (!string.IsNullOrWhiteSpace(id)) yield return id;
                    yield break;
                }
                finally
                {
                    Marshal.FreeHGlobal(buffer);
                }
            }
        }

        /// <summary>读一个 DevNode 属性，返回带类型的值；没有该属性返回 null。</summary>
        private static object? ReadProperty(uint devInst, DevPropKey key)
        {
            uint type = 0, size = 0;
            var cr = CM_Get_DevNode_PropertyW(devInst, ref key, ref type, IntPtr.Zero, ref size, 0);
            if (cr != CrBufferSmall || size == 0) return null;

            var buffer = Marshal.AllocHGlobal((int)size);
            try
            {
                cr = CM_Get_DevNode_PropertyW(devInst, ref key, ref type, buffer, ref size, 0);
                if (cr != CrSuccess) return null;

                return type switch
                {
                    DevpropTypeByte => (int)Marshal.ReadByte(buffer),
                    DevpropTypeBoolean => Marshal.ReadByte(buffer) != 0,
                    DevpropTypeUint32 => (int)(uint)Marshal.ReadInt32(buffer),
                    DevpropTypeString => Marshal.PtrToStringUni(buffer)?.TrimEnd('\0'),
                    _ => null
                };
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
    }
}
