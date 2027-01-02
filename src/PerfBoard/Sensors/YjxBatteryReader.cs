using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace PerfBoard.Sensors
{
    /// <summary>
    /// 读 YJX / EWEADN 公模平台的 2.4G 无线鼠标电量（VID_A8A5:PID_2255 等）。
    /// 公模 2.4G 鼠标接收器，设备名 "2.4G Mouse"。
    ///
    /// 协议来源（均为 MIT 许可，本实现按公开的协议规范独立编写）：
    ///   - towner-10/mchose-rs (MIT)：README 里的 How it works 表格
    ///   - hex-dump/perihub：docs/protocols/yjx-mice.md
    ///   - naevui/claws-mouse-linux (MIT)、mimuruu/EWEADN-GS02-Pro-Control (MIT)
    /// 协议属于公开事实（帧格式/命令码），不受版权保护；未使用任何 GPL 项目代码。
    ///
    /// 协议要点：
    /// - 接口：usage page 0xFF01 / usage 0x10，64 字节 in/out，报告号 00（总长 65）。
    /// - 请求：55 30 A5 0B 2E 01 01 01（补零到 64），加报告号 00 前缀。
    /// - 回应：AA 30 ...，电量在 data[8]（0~100），充电标志 data[9]==01。
    /// - 设备休眠时不回应，需要稍后重试。
    ///
    /// Windows HID 细节：interrupt OUT 必须用单独的 GENERIC_WRITE | FILE_FLAG_OVERLAPPED
    /// 句柄写，读用单独的 GENERIC_READ | FILE_FLAG_OVERLAPPED 句柄，混用会失败。
    /// </summary>
    internal sealed class YjxBatteryReader : IDisposable
    {
        private const ushort VendorId = 0xA8A5;
        private const ushort ProductId = 0x2255;
        private const int ReportId = 0x00;
        private const int ReportLength = 64;
        private const int TotalLength = ReportLength + 1;

        private const uint GenericRead = 0x80000000;
        private const uint GenericWrite = 0x40000000;
        private const uint FileShareRead = 0x1;
        private const uint FileShareWrite = 0x2;
        private const uint OpenExisting = 3;
        private const uint FileFlagOverlapped = 0x40000000;
        private const int ErrorIoPending = 997;
        private const uint WaitObject0 = 0;

        [StructLayout(LayoutKind.Sequential)]
        private struct Overlapped
        {
            public IntPtr Internal;
            public IntPtr InternalHigh;
            public uint Offset;
            public uint OffsetHigh;
            public IntPtr EventHandle;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateFileW(string fileName, uint access, uint shareMode,
            IntPtr securityAttributes, uint creationDisposition, uint flagsAndAttributes, IntPtr templateFile);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool WriteFile(IntPtr handle, IntPtr buffer, uint bytesToWrite,
            out uint bytesWritten, IntPtr overlapped);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool ReadFile(IntPtr handle, IntPtr buffer, uint bytesToRead,
            out uint bytesRead, IntPtr overlapped);

        [DllImport("kernel32.dll")]
        private static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);

        [DllImport("kernel32.dll")]
        private static extern bool GetOverlappedResult(IntPtr handle, IntPtr overlapped,
            out uint bytesTransferred, bool wait);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CancelIoEx(IntPtr handle, IntPtr overlapped);

        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr handle);

        [DllImport("kernel32.dll")]
        private static extern IntPtr CreateEvent(IntPtr eventAttributes, bool manualReset, bool initialState, string? name);

        [DllImport("hid.dll")]
        private static extern void HidD_GetHidGuid(out Guid guid);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr SetupDiGetClassDevsW(ref Guid classGuid, IntPtr enumerator,
            IntPtr hwndParent, uint flags);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SetupDiEnumDeviceInterfaces(IntPtr deviceInfoSet, IntPtr deviceInfoData,
            ref Guid interfaceClassGuid, uint memberIndex, ref DeviceInterfaceData deviceInterfaceData);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SetupDiGetDeviceInterfaceDetailW(IntPtr deviceInfoSet,
            ref DeviceInterfaceData deviceInterfaceData, IntPtr deviceInterfaceDetailData,
            uint deviceInterfaceDetailDataSize, out uint requiredSize, IntPtr deviceInfoData);

        [DllImport("setupapi.dll")]
        private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

        [DllImport("hid.dll")]
        private static extern bool HidD_GetAttributes(IntPtr handle, ref HidAttributes attributes);

        [DllImport("hid.dll")]
        private static extern bool HidD_GetPreparsedData(IntPtr handle, out IntPtr preparsedData);

        [DllImport("hid.dll")]
        private static extern bool HidP_GetCaps(IntPtr preparsedData, out HidCaps caps);

        [DllImport("hid.dll")]
        private static extern bool HidD_FreePreparsedData(IntPtr preparsedData);

        // HIDP_CAPS 的完整布局：前 5 个 ushort + Reserved[17] + 后面还有 9 个 ushort。
        // 之前只声明到 Reserved[17]，HidP_GetCaps 会写 62 字节进 44 字节的缓冲区，
        // 多出来的 18 字节直接把相邻内存写坏。必须留足全部字段。
        [StructLayout(LayoutKind.Sequential)]
        private struct HidCaps
        {
            public ushort Usage;
            public ushort UsagePage;
            public ushort InputReportByteLength;
            public ushort OutputReportByteLength;
            public ushort FeatureReportByteLength;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)]
            public ushort[] Reserved;
            public ushort NumberLinkCollectionNodes;
            public ushort NumberInputButtonCaps;
            public ushort NumberInputValueCaps;
            public ushort NumberInputDataIndices;
            public ushort NumberOutputButtonCaps;
            public ushort NumberOutputValueCaps;
            public ushort NumberOutputDataIndices;
            public ushort NumberFeatureButtonCaps;
            public ushort NumberFeatureValueCaps;
            public ushort NumberFeatureDataIndices;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DeviceInterfaceData
        {
            public uint Size;
            public Guid InterfaceClassGuid;
            public uint Flags;
            public IntPtr Reserved;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct HidAttributes
        {
            public uint Size;
            public ushort VendorId;
            public ushort ProductId;
            public ushort VersionNumber;
        }

        /// <summary>找到的候选接口路径（调试用）。</summary>
        public IReadOnlyList<string> FoundPaths => FindDevicePaths();

        /// <summary>返回 (设备名, 电量, 充电)。读不到返回空列表。</summary>
        public List<(string Name, int Percent, bool Charging)> Read()
        {
            var result = new List<(string, int, bool)>();
            foreach (var path in FindDevicePaths())
            {
                var reading = ReadOne(path);
                if (reading != null) result.Add(reading.Value);
            }
            return result;
        }

        private static (string Name, int Percent, bool Charging)? ReadOne(string path)
        {
            // interrupt OUT 和读必须分开开句柄，混用会失败
            var writeHandle = CreateFileW(path, GenericWrite, FileShareRead | FileShareWrite,
                IntPtr.Zero, OpenExisting, FileFlagOverlapped, IntPtr.Zero);
            var readHandle = CreateFileW(path, GenericRead, FileShareRead | FileShareWrite,
                IntPtr.Zero, OpenExisting, FileFlagOverlapped, IntPtr.Zero);
            if (writeHandle == IntPtr.Zero || writeHandle == new IntPtr(-1) ||
                readHandle == IntPtr.Zero || readHandle == new IntPtr(-1))
            {
                if (writeHandle != IntPtr.Zero && writeHandle != new IntPtr(-1)) CloseHandle(writeHandle);
                if (readHandle != IntPtr.Zero && readHandle != new IntPtr(-1)) CloseHandle(readHandle);
                return null;
            }

            try
            {
                // 请求帧：报告号 00 + 55 30 A5 0B 2E 01 01 00 + 补零
                // 普通 55/AA 帧（非 EWEADN 的 F0 帧）第 8 字节是 00；之前写的 01 是 F0 版格式。
                var request = new byte[TotalLength];
                request[0] = (byte)ReportId;
                var body = new byte[] { 0x55, 0x30, 0xA5, 0x0B, 0x2E, 0x01, 0x01, 0x00 };
                Array.Copy(body, 0, request, 1, body.Length);

                // 鼠标休眠时不回应，重试几次
                for (var attempt = 0; attempt < 4; attempt++)
                {
                    // 写：HID interrupt OUT
                    if (!IoTransfer(writeHandle, true, request, 500, out _)) continue;

                    // 读：HID interrupt IN
                    var buffer = new byte[TotalLength];
                    var rok = IoTransfer(readHandle, false, buffer, 300, out var read);
                    var reply = rok && read > 0 ? buffer.AsSpan(0, read).ToArray() : null;
                    if (reply == null || reply.Length < 11) continue;

                    // 回包：00 AA 30 ... —— 去掉报告号后判断 AA 30
                    var payload = reply[0] == ReportId ? reply.AsSpan(1) : reply.AsSpan();
                    if (payload.Length < 10 || payload[0] != 0xAA || payload[1] != 0x30) continue;

                    var percent = payload[8];
                    if (percent > 100) continue;
                    var charging = payload[9] == 0x01;
                    return ("2.4G Mouse", percent, charging);
                }
            }
            finally
            {
                CloseHandle(writeHandle);
                CloseHandle(readHandle);
            }
            return null;
        }

        /// <summary>
        /// 做一次 OVERLAPPED 的 HID 读写：在 I/O 真正结束（完成或取消）之前，
        /// 数据缓冲区一直钉住、OVERLAPPED 结构一直有效。
        ///
        /// 之前直接把 byte[] + 栈上的 ref Overlapped 交给 ReadFile/WriteFile：
        /// 一旦返回 ERROR_IO_PENDING，P/Invoke 结束就解除固定，超时后还会关掉事件、
        /// 甚至数组被 GC 搬走；而鼠标休眠时不回报告，内核/HID 驱动很久之后才完成 I/O，
        /// 把回包写回旧地址 —— 直接写坏托管堆（dump 里 InvalidMethodTable=1 /
        /// ExecutionEngineException 80131506，崩点每次随机）。
        /// 现在超时先 CancelIoEx，再 GetOverlappedResult(wait:true) 等内核确认结束，
        /// 才允许释放 OVERLAPPED/事件/缓冲区。
        /// </summary>
        private static bool IoTransfer(IntPtr handle, bool isWrite, byte[] data, int timeoutMs, out int transferred)
        {
            transferred = 0;
            var pin = GCHandle.Alloc(data, GCHandleType.Pinned);
            var eventHandle = CreateEvent(IntPtr.Zero, true, false, null);
            var ovSize = Marshal.SizeOf<Overlapped>();
            var ovPtr = Marshal.AllocHGlobal(ovSize);
            try
            {
                if (eventHandle == IntPtr.Zero) return false;
                for (var i = 0; i < ovSize; i++) Marshal.WriteByte(ovPtr, i, 0);
                Marshal.StructureToPtr(new Overlapped { EventHandle = eventHandle }, ovPtr, false);

                bool ok;
                uint bytes;
                var ptr = pin.AddrOfPinnedObject();
                ok = isWrite
                    ? WriteFile(handle, ptr, (uint)data.Length, out bytes, ovPtr)
                    : ReadFile(handle, ptr, (uint)data.Length, out bytes, ovPtr);

                if (!ok)
                {
                    var err = Marshal.GetLastWin32Error();
                    if (err != ErrorIoPending) return false;

                    // 等完成；超时就取消，然后无论完成还是取消都等到内核确认结束
                    if (WaitForSingleObject(eventHandle, (uint)timeoutMs) != WaitObject0)
                        CancelIoEx(handle, ovPtr);
                    if (!GetOverlappedResult(handle, ovPtr, out bytes, true)) return false;
                }

                transferred = (int)bytes;
                return true;
            }
            finally
            {
                // 走到这里时 I/O 已确认结束，释放才安全
                Marshal.FreeHGlobal(ovPtr);
                if (eventHandle != IntPtr.Zero) CloseHandle(eventHandle);
                pin.Free();
            }
        }

        /// <summary>通过 SetupAPI 找 A8A5:2255 的 HID 设备路径。</summary>
        private static List<string> FindDevicePaths()
        {
            var result = new List<string>();
            HidD_GetHidGuid(out var hidGuid);
            const uint flags = 0x10 | 0x2; // DIGCF_DEVICEINTERFACE | DIGCF_PRESENT
            var set = SetupDiGetClassDevsW(ref hidGuid, IntPtr.Zero, IntPtr.Zero, flags);
            if (set == IntPtr.Zero || set == new IntPtr(-1)) return result;

            try
            {
                for (uint index = 0; ; index++)
                {
                    var interfaceData = new DeviceInterfaceData
                    {
                        Size = (uint)Marshal.SizeOf<DeviceInterfaceData>()
                    };
                    if (!SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref hidGuid, index, ref interfaceData))
                        break;

                    uint required;
                    SetupDiGetDeviceInterfaceDetailW(set, ref interfaceData, IntPtr.Zero, 0, out required, IntPtr.Zero);
                    if (required == 0) continue;

                        var detail = Marshal.AllocHGlobal((int)required);
                    try
                    {
                        // SP_DEVICE_INTERFACE_DETAIL_DATA_W：cbSize 字段 4 字节，路径紧随其后
                        Marshal.WriteInt32(detail, IntPtr.Size == 8 ? 8 : 5);
                        if (!SetupDiGetDeviceInterfaceDetailW(set, ref interfaceData, detail, required, out _, IntPtr.Zero))
                            continue;

                        var path = Marshal.PtrToStringUni(detail + 4);
                        if (string.IsNullOrEmpty(path)) continue;

                        var handle = CreateFileW(path, 0, FileShareRead | FileShareWrite,
                            IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
                        if (handle == IntPtr.Zero || handle == new IntPtr(-1)) continue;
                        try
                        {
                            var attributes = new HidAttributes { Size = (uint)Marshal.SizeOf<HidAttributes>() };
                            if (!HidD_GetAttributes(handle, ref attributes) ||
                                attributes.VendorId != VendorId || attributes.ProductId != ProductId)
                                continue;

                            // 只挑 YJX 厂商接口：usage page 0xFF01，in/out 报告都是 65 字节（含报告号）
                            if (HidD_GetPreparsedData(handle, out var preparsed) && preparsed != IntPtr.Zero)
                            {
                                try
                                {
                                    var caps = new HidCaps { Reserved = new ushort[17] };
                                    if (HidP_GetCaps(preparsed, out caps) &&
                                        caps.UsagePage == 0xFF01 &&
                                        caps.InputReportByteLength == TotalLength &&
                                        caps.OutputReportByteLength == TotalLength)
                                        result.Add(path);
                                }
                                finally
                                {
                                    HidD_FreePreparsedData(preparsed);
                                }
                            }
                        }
                        finally
                        {
                            CloseHandle(handle);
                        }
                    }
                    finally
                    {
                        Marshal.FreeHGlobal(detail);
                    }
                }
            }
            finally
            {
                SetupDiDestroyDeviceInfoList(set);
            }
            return result;
        }

        public void Dispose()
        {
        }
    }
}
