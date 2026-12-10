using System;
using System.Collections.Generic;
using System.Globalization;

namespace PerfBoard.Core
{
    internal sealed class MonitorInfo
    {
        public IntPtr Handle;
        public Win32.RECT Bounds;
        public Win32.RECT WorkArea;
        public bool IsPrimary;
        public string DeviceName = string.Empty;

        public string Signature =>
            $"{DeviceName}|{Bounds.Left},{Bounds.Top},{Bounds.Width},{Bounds.Height}";

        public override string ToString() =>
            $"{DeviceName} {Bounds.Width}x{Bounds.Height} @({Bounds.Left},{Bounds.Top}){(IsPrimary ? " [主屏]" : "")}";
    }

    internal static class Monitors
    {
        public static List<MonitorInfo> Enumerate()
        {
            var result = new List<MonitorInfo>();

            Win32.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr hMonitor, IntPtr hdc, ref Win32.RECT rect, IntPtr lParam) =>
            {
                var info = new Win32.MONITORINFOEX
                {
                    cbSize = System.Runtime.InteropServices.Marshal.SizeOf<Win32.MONITORINFOEX>(),
                    szDevice = string.Empty
                };

                if (Win32.GetMonitorInfo(hMonitor, ref info))
                {
                    result.Add(new MonitorInfo
                    {
                        Handle = hMonitor,
                        Bounds = info.rcMonitor,
                        WorkArea = info.rcWork,
                        IsPrimary = (info.dwFlags & Win32.MONITORINFOF_PRIMARY) != 0,
                        DeviceName = info.szDevice
                    });
                }

                return true;
            }, IntPtr.Zero);

            return result;
        }

        /// <summary>
        /// 按配置挑目标显示器。找不到时返回 null，由调用方决定退到哪一块。
        /// </summary>
        public static MonitorInfo? Resolve(string target, IReadOnlyList<MonitorInfo> all)
        {
            if (all.Count == 0) return null;

            var t = target.Trim();

            if (t.Equals("secondary", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var m in all)
                {
                    if (!m.IsPrimary) return m;
                }
                // 没有副屏（拔掉/断开）时绝不能退回主屏：面板是 TOPMOST 全屏置顶的，
                // 一旦被铺到主屏就会盖住整个桌面，只剩任务栏能点，用户只能强制重启。
                // 宁可不显示，等副屏插回来再恢复。
                return null;
            }

            if (t.Equals("primary", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var m in all)
                {
                    if (m.IsPrimary) return m;
                }
                return all[0];
            }

            if (int.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out var index))
            {
                return index >= 0 && index < all.Count ? all[index] : null;
            }

            foreach (var m in all)
            {
                if (m.DeviceName.Equals(t, StringComparison.OrdinalIgnoreCase)) return m;
            }

            return null;
        }

        public static MonitorInfo? Primary(IReadOnlyList<MonitorInfo> all)
        {
            foreach (var m in all)
            {
                if (m.IsPrimary) return m;
            }
            return all.Count > 0 ? all[0] : null;
        }
    }
}
