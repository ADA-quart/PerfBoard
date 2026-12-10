using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using PerfBoard.Core;
using PerfBoard.Sensors;

namespace PerfBoard.Game
{
    /// <summary>
    /// 和 G-Helper 的联动：按"供电状态 + 是否在玩游戏"算出目标模式，再按热键切过去。
    ///
    /// G-Helper 没有命令行切模式的参数，但它注册了系统级热键（RegisterHotKey）：
    ///   Ctrl + Shift + Alt + F16 = 静音
    ///   Ctrl + Shift + Alt + F17 = 平衡
    ///   Ctrl + Shift + Alt + F18 = 增强
    /// 用 SendInput/keybd_event 发这组键即可触发（两边都是管理员权限，已实测可用）。
    ///
    /// 当前约定：
    ///   电池：平时静音，游戏也静音（保续航）
    ///   PD/USB-C：平时静音（图书馆），游戏平衡
    ///   圆口电源：平时平衡，游戏增强
    /// 退出游戏后回到当前供电状态对应的基线，不能固定发同一个模式。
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

        private enum PowerKind { Battery, Usbc, Barrel }

        private enum TargetMode { Silent, Balanced, Enhanced }

        /// <summary>上一次实际下发的目标模式；null 表示还没初始化，第一次只记录不按键。</summary>
        private TargetMode? _appliedMode;

        /// <summary>待切换的目标模式；null=无变化。</summary>
        private TargetMode? _pending;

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
            var game = gameDetected
                       && (!_config.GHelperRequireWhitelist
                           || string.Equals(source, "白名单", StringComparison.Ordinal));

            var power = CurrentPower();
            var target = TargetFor(power, game);

            // 第一次运行只记下当前应有的模式，避免刚启动就乱按一次热键。
            if (_appliedMode == null)
            {
                _appliedMode = target;
                _pending = null;
                return;
            }

            if (!_config.GHelperGameBoost)
            {
                // 功能关掉时只回到基线，之后不再干预。
                target = TargetFor(power, false);
            }

            if (target == _appliedMode)
            {
                _pending = null;
                return;
            }

            if (_pending != target)
            {
                _pending = target;
                _pendingSince = DateTime.Now;
                return;
            }

            if (DateTime.Now - _pendingSince < TimeSpan.FromSeconds(_config.GHelperDebounceSeconds))
                return;

            if (DateTime.Now - _lastSent < TimeSpan.FromSeconds(2))
                return;

            // G-Helper 没在运行时发热键等于白发（按键丢进虚空），保持 pending 下一秒再试。
            if (!IsGHelperRunning())
            {
                if (DateTime.Now - _lastNoGHelperLog > TimeSpan.FromSeconds(30))
                {
                    _lastNoGHelperLog = DateTime.Now;
                    Log.Warn("[G-Helper 联动] G-Helper 没在运行，暂时无法切换模式（会持续重试）");
                }
                return;
            }

            SendMode(target);
            _appliedMode = target;
            _lastSent = DateTime.Now;
            _pending = null;
        }

        private PowerKind CurrentPower()
        {
            if (_hardware.IsUsbcCharging()) return PowerKind.Usbc;
            return System.Windows.Forms.SystemInformation.PowerStatus.PowerLineStatus
                   == System.Windows.Forms.PowerLineStatus.Offline
                ? PowerKind.Battery
                : PowerKind.Barrel;
        }

        /// <summary>按供电状态和是否在游戏，算出应该处于哪个 G-Helper 模式。</summary>
        private TargetMode TargetFor(PowerKind power, bool game)
        {
            if (!game) return power == PowerKind.Barrel ? TargetMode.Balanced : TargetMode.Silent;

            return power switch
            {
                PowerKind.Battery => TargetMode.Silent,
                PowerKind.Usbc => _config.GHelperBoostOnUsbc ? TargetMode.Enhanced : TargetMode.Balanced,
                _ => TargetMode.Enhanced
            };
        }

        private void SendMode(TargetMode mode)
        {
            switch (mode)
            {
                case TargetMode.Silent:
                    Send(VK_F16, "静音");
                    break;
                case TargetMode.Balanced:
                    Send(VK_F17, "平衡");
                    break;
                case TargetMode.Enhanced:
                    Send(VK_F18, "增强");
                    break;
            }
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
