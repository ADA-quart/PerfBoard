using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using PerfBoard.Core;
using PerfBoard.Sensors;

namespace PerfBoard.Game
{
    /// <summary>
    /// 和 G-Helper 的联动：检测到游戏时按热键切到增强模式，游戏退出后恢复基线。
    ///
    /// G-Helper 没有命令行切模式的参数，但它注册了系统级热键（RegisterHotKey）：
    ///   Ctrl + Shift + Alt + F16 = 静音
    ///   Ctrl + Shift + Alt + F17 = 平衡
    ///   Ctrl + Shift + Alt + F18 = 增强
    /// 用 SendInput/keybd_event 发这组键即可触发（两边都是管理员权限，已实测可用）。
    ///
    /// 为什么要"恢复基线"而不是固定切回平衡：用户的基线是按供电状态自动的
    /// （电池=静音、接电=平衡，G-Helper 自己会记住）。如果这里固定发 F17，
    /// 拔电打完游戏就会被错误地留在平衡档。所以退出时发一个"恢复到当前供电状态"
    /// 的信号 —— G-Helper 没有这个热键，改为发 F5/F6 让它自己重算？
    /// 见下方 Restore()：用读取当前供电状态 + 发对应热键解决。
    /// </summary>
    internal sealed class GHelperLink
    {
        #region Win32

        [DllImport("user32.dll", SetLastError = true)]
        private static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);

        [DllImport("user32.dll")]
        private static extern short GetKeyState(int nVirtKey);

        private const byte VK_CONTROL = 0x11;
        private const byte VK_SHIFT = 0x10;
        private const byte VK_MENU = 0x12;      // Alt
        private const byte VK_F16 = 0x7F;
        private const byte VK_F17 = 0x80;
        private const byte VK_F18 = 0x81;
        private const uint KEYEVENTF_KEYUP = 0x0002;

        #endregion

        private readonly AppConfig _config;
        private readonly HardwareMonitorService _hardware;

        /// <summary>当前是否已经为游戏切到了增强（含待确认状态）。</summary>
        private bool _boosted;

        /// <summary>待切换的目标状态：true=该切增强，false=该恢复基线。null=无变化。</summary>
        private bool? _pending;

        /// <summary>状态第一次变化的时间，用于防抖。</summary>
        private DateTime _pendingSince = DateTime.MinValue;

        /// <summary>距离上次发热键的时间，避免反复触发。</summary>
        private DateTime _lastSent = DateTime.MinValue;

        /// <summary>上次报告"G-Helper 没运行"的时间，避免每秒刷日志。</summary>
        private DateTime _lastNoGHelperLog = DateTime.MinValue;

        public GHelperLink(AppConfig config, HardwareMonitorService hardware)
        {
            _config = config;
            _hardware = hardware;
        }

        /// <summary>
        /// 主循环每秒调用一次。game != null 表示检测到游戏，source 为"白名单"或"自动识别"。
        /// 只有状态持续稳定超过 _config.GHelperDebounceSeconds 才真正发热键。
        /// GHelperRequireWhitelist 开启时（默认），只认白名单游戏——自动识别曾把全屏看 B 站当成游戏，
        /// 那种误判不能拿去切性能模式。
        /// </summary>
        public void Update(bool gameDetected, string? source = null)
        {
            // 自动识别的游戏在严格模式下等同于"没检测到"，不切模式也不恢复（保持现状）。
            // PD / USB-C 充电默认也不切增强：供电能力有限，用户希望游戏继续待在平衡基线。
            var whitelisted = gameDetected
                              && (!_config.GHelperRequireWhitelist
                                  || string.Equals(source, "白名单", StringComparison.Ordinal));
            var effective = whitelisted
                            && (_config.GHelperBoostOnUsbc || !_hardware.IsUsbcCharging());

            if (!_config.GHelperGameBoost)
            {
                // 功能关掉时，如果之前切过增强，恢复一次基线再返回
                if (_boosted)
                {
                    RestoreBaseline();
                    _boosted = false;
                }
                _pending = null;
                return;
            }

            if (effective == _boosted)
            {
                // 状态没变，清掉待确认
                _pending = null;
                return;
            }

            // 状态变了：开始计时（或目标变了就重新计时）
            if (_pending != effective)
            {
                _pending = effective;
                _pendingSince = DateTime.Now;
                return;
            }

            // 防抖还没到
            if (DateTime.Now - _pendingSince < TimeSpan.FromSeconds(_config.GHelperDebounceSeconds))
                return;

            // 冷却期内不重复发（防止来回抖动时狂按热键）
            if (DateTime.Now - _lastSent < TimeSpan.FromSeconds(2))
                return;

            // G-Helper 没在运行时发热键等于白发（按键丢进虚空）。
            // 保持 pending 状态，下一秒再试——它启动后自然就收到。
            if (!IsGHelperRunning())
            {
                if (DateTime.Now - _lastNoGHelperLog > TimeSpan.FromSeconds(30))
                {
                    _lastNoGHelperLog = DateTime.Now;
                    Log.Warn("[G-Helper 联动] G-Helper 没在运行，暂时无法切换模式（会持续重试）");
                }
                return;
            }

            if (effective)
            {
                Send(VK_F18, "增强");
                _boosted = true;
            }
            else
            {
                RestoreBaseline();
                _boosted = false;
            }

            _lastSent = DateTime.Now;
            _pending = null;
        }

        /// <summary>
        /// 恢复基线：读当前供电状态，发对应热键。
        /// 电池 → 静音(F16)，接电 → 平衡(F17)。
        /// </summary>
        private void RestoreBaseline()
        {
            // GetKeyState(VK_MENU) 等不使用；供电状态用 Windows 公开的 SystemInformation
            var onBattery = System.Windows.Forms.SystemInformation.PowerStatus.PowerLineStatus
                            == System.Windows.Forms.PowerLineStatus.Offline;
            if (onBattery)
                Send(VK_F16, "静音（电池基线）");
            else
                Send(VK_F17, "平衡（接电基线）");
        }

        /// <summary>G-Helper 在不在跑。热键是系统级注册的，进程不在就没人收。</summary>
        private static bool IsGHelperRunning()
        {
            try
            {
                foreach (var p in Process.GetProcessesByName("GHelper"))
                {
                    // 进程刚起来时热键可能还没注册，看它至少运行了 1 秒
                    if (DateTime.Now - p.StartTime >= TimeSpan.FromSeconds(1)) return true;
                }
            }
            catch
            {
                // 拿不到进程信息（权限）时不要卡住联动，照发
                return true;
            }
            return false;
        }

        /// <summary>发 Ctrl+Shift+Alt+Fxx 组合键。</summary>
        private void Send(byte functionKey, string label)
        {
            try
            {
                // 组合键按下
                keybd_event(VK_CONTROL, 0, 0, UIntPtr.Zero);
                keybd_event(VK_SHIFT, 0, 0, UIntPtr.Zero);
                keybd_event(VK_MENU, 0, 0, UIntPtr.Zero);
                keybd_event(functionKey, 0, 0, UIntPtr.Zero);
                Thread.Sleep(60);

                // 逆序松开
                keybd_event(functionKey, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
                keybd_event(VK_MENU, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
                keybd_event(VK_SHIFT, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
                keybd_event(VK_CONTROL, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);

                Log.Info($"[G-Helper 联动] 发送 Ctrl+Shift+Alt+F{functionKey - 0x7F + 16} → {label}");
            }
            catch (Exception ex)
            {
                Log.Warn($"[G-Helper 联动] 发送热键失败：{ex.Message}");
            }
        }
    }
}
