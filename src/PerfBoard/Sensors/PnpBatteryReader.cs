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
        // DEVPKEY_Device_IsConnected：设备当前是否真的连着（不是「配过对」）。
        // GUID {83DA6326-97A6-4088-9453-A1923F573B29} pid 15，DEVPROP_TYPE_BOOLEAN。
        // 实测：已断开但仍 present 的配对节点是 False，真连着的外设为 True。
        // 这是纯 cfgmgr32 属性，不碰 WinRT，用来替代之前会写坏托管堆的蓝牙连接查询。
        private static readonly DevPropKey ConnectedKey = ParseKey("{83DA6326-97A6-4088-9453-A1923F573B29} 15");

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
        /// 蓝牙节点实例 ID。纯 cfgmgr32 枚举，毫秒级。
        /// connectedOnly=false（默认）：所有 present 节点，用于检测插拔签名变化；
        /// connectedOnly=true：只保留 IsConnected=true 的节点，用于判断缓存里的设备是否还真的连着。
        /// 比 WinRT 的蓝牙连接查询快几个数量级，也不会写坏托管堆。
        /// </summary>
        public static List<string> OnlineIds(bool connectedOnly = false)
        {
            var result = new List<string>();
            uint flags = GetIdListFilterEnumerator | GetIdListFilterPresent;
            foreach (var enumerator in Enumerators)
                foreach (var id in DeviceIds(enumerator, flags))
                {
                    if (connectedOnly)
                    {
                        uint inst = 0;
                        if (CM_Locate_DevNodeW(ref inst, id, 0) != CrSuccess) continue;
                        // 明确读到 False 的（已断开的配对残留）不算在线；读不到则放行。
                        if (ReadProperty(inst, ConnectedKey) is bool connected && !connected) continue;
                    }
                    result.Add(id.ToUpperInvariant());
                }
            return result;
        }

        /// <summary>
        /// 读所有「当前真的连着」的蓝牙节点的电量，返回 (设备名, 电量, 节点实例 ID)。
        /// 关键：Windows 在设备断开后仍保留配对节点（present=True），电量属性还留着旧值，
        /// 只看 present 会把一堆早已断开的旧设备当成在线。这里再过一道 IsConnected，
        /// 只上报真正连接的节点。属性读不到时保守保留（不让兼容性问题把在用设备藏掉）。
        /// </summary>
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

                    // 只认真连着的设备；明确读到 False 就当断开残留跳过，读不到则放行。
                    if (ReadProperty(devInst, ConnectedKey) is bool connected && !connected) continue;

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
