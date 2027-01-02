using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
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
    /// 退出游戏后回到"进游戏之前"用户正在用的那一档；如果那档没记录过，才退回供电基线。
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
        private const byte VK_F19 = 0x82;
        private const uint KEYEVENTF_KEYUP = 0x0002;

        #endregion

        private readonly AppConfig _config;
        private readonly HardwareMonitorService _hardware;

        private enum PowerKind { Battery, Usbc, Barrel }

        /// <summary>G-Helper 四档：0=平衡、1=增强、2=静音、3=自定义（用户命名为「冷静模式」）。</summary>
        private enum TargetMode { Silent, Balanced, Enhanced, Custom3 }

        /// <summary>
        /// 游戏刚结束时需要恢复的档位。不能只靠 gameJustEnded 那一帧：防抖要 3 秒，
        /// 下一帧 gameJustEnded 就变 false 了，pending 会被 else 分支清掉，恢复永远发不出去。
        /// 这里把恢复目标锁住，直到真正发送成功才清空。
        /// </summary>
        private TargetMode? _restoreMode;

        /// <summary>上一次实际下发的目标模式；null 表示还没初始化，第一次只记录不按键。</summary>
        private TargetMode? _appliedMode;

        /// <summary>进游戏前用户正在用的模式；游戏退出后原样恢复。</summary>
        private TargetMode? _preGameMode;

        /// <summary>上一帧是否在游戏里，用来抓"刚开始/刚结束"的边沿。</summary>
        private bool _gameActive;

        /// <summary>待切换的目标模式；null=无变化。</summary>
        private TargetMode? _pending;

        /// <summary>连续向同一个目标转发热键的次数，用来在热键丢失（发送了但 G-Helper 没切）时限次重试。</summary>
        private TargetMode? _attemptTarget;
        private int _attemptCount;
        private const int MaxSendAttempts = 5;

        /// <summary>上一次从 config.json 读到的模式，用来识别「用户手动切档」这个外部变化。</summary>
        private TargetMode? _lastConfigMode;

        /// <summary>
        /// 本局游戏中用户手动切到的档位。非 null 时不再按「供电+游戏」强行抢档：
        /// 用户 02:13:07 手动切增强 → 02:13:13 被我们发 F16 拉回静音，来回打架。
        /// 游戏结束 / 重新进游戏 / 插拔电时清空。
        /// </summary>
        private TargetMode? _manualMode;

        /// <summary>状态第一次变化的时间，用于防抖。</summary>
        private DateTime _pendingSince = DateTime.MinValue;

        /// <summary>距离上次发热键的时间，避免反复触发。</summary>
        private DateTime _lastSent = DateTime.MinValue;

        /// <summary>上次报告"G-Helper 没运行"的时间，避免每秒刷日志。</summary>
        private DateTime _lastNoGHelperLog = DateTime.MinValue;

        /// <summary>上次探测到的 G-Helper 可执行文件全路径，自愈时用它拉起。</summary>
        private string? _ghelperExePath;

        /// <summary>上一次的供电状态，用来识别"供电变化"这个边沿。</summary>
        private PowerKind? _lastPower;

        /// <summary>上次尝试拉起 G-Helper 的时间，30 秒内不重复，避免反复重启。</summary>
        private DateTime _lastRelaunch = DateTime.MinValue;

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

            // 用户可能在 G-Helper 里手动改过模式，读配置文件同步一下，别拿旧状态判断。
            var current = ReadCurrentMode();
            if (current != null)
            {
                // 我们自己发的热键生效也会让 config 变化，但那时 current == _appliedMode；
                // 配置变成既不是上次读到的、也不是我们刚发的档位 = 用户手动切的。
                var manualChange = _lastConfigMode != null
                                   && current != _lastConfigMode
                                   && current != _appliedMode;
                if (manualChange)
                {
                    _pending = null;
                    _attemptTarget = null;
                    _attemptCount = 0;
                    if (game) _manualMode = current;
                }
                _lastConfigMode = current;
                _appliedMode = current;
            }

            // 供电变化是一个"边沿事件"：只有刚插拔电源时才按基线切一次。
            // 之前每帧都把 target 算成供电基线，导致用户在 G-Helper 里手动切的任何档位，
            // 下一帧就被拉回基线（圆口=平衡）——用户反馈的正是这个问题。
            var powerChanged = _lastPower.HasValue && _lastPower.Value != power;
            var firstRun = !_lastPower.HasValue;
            _lastPower = power;

            // 游戏刚开始：记下用户当时正在用的档位，并清掉上一次没发完的恢复。
            if (game && !_gameActive)
            {
                _preGameMode = _appliedMode;
                _restoreMode = null;
                _manualMode = null;
            }
            var gameJustEnded = !game && _gameActive;
            _gameActive = game;

            // 插拔电后重新按供电规则来；游戏结束也清掉游戏内手动档
            if (powerChanged || gameJustEnded) _manualMode = null;

            // 游戏刚结束：把恢复目标锁住，跨过防抖窗口直到真正发出去。
            // 之前只用 gameJustEnded 那一帧设 target，下一帧就被 else 分支清掉 pending，
            // 结果进了游戏只会切增强、退出游戏从来不恢复（实测所有天日志里只有 F18）。
            if (gameJustEnded && _preGameMode != null)
                _restoreMode = _preGameMode;

            TargetMode? target;
            if (game)
            {
                // 游戏中：默认按供电算游戏档；但用户手动切过档就尊重用户，不再抢回自动档
                target = _manualMode ?? TargetFor(power, true);
            }
            else if (_restoreMode != null)
            {
                // 游戏结束后恢复进游戏前那一档（持续到发送成功）
                target = _restoreMode;
            }
            else if (firstRun || powerChanged)
            {
                // 首次运行或供电刚变化：切到该供电的基线
                target = TargetFor(power, false);
            }
            else
            {
                // 平时：尊重用户当前档位，什么都不做。
                // target 设成 current，走到下面 target == _appliedMode 直接返回。
                target = current ?? _appliedMode;
            }

            if (!_config.GHelperGameBoost)
            {
                // 联动关掉时同样不干预；只有游戏刚结束才恢复一次进游戏前的档位
                target = _restoreMode ?? (current ?? _appliedMode);
            }

            if (target == null) return;
            var finalTarget = target.Value;

            // 第一次运行只记下当前应有的模式，避免刚启动就乱按一次热键。
            if (_appliedMode == null)
            {
                _appliedMode = target;
                _pending = null;
                return;
            }

            if (target == _appliedMode)
            {
                _pending = null;
                // 已经和 G-Helper 实际档位一致才算恢复完成（必须是从 config.json 回读到的，
                // 不能只看「刚发过键」就认为成功——热键偶尔会丢，见下面发送处的注释）。
                if (_restoreMode != null && finalTarget == _restoreMode.Value && current == finalTarget)
                {
                    _restoreMode = null;
                    _attemptTarget = null;
                    _attemptCount = 0;
                }
                if (!game && _restoreMode == null) _preGameMode = null;
                return;
            }

            if (current == finalTarget)
            {
                _attemptTarget = null;
                _attemptCount = 0;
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
            // 如果开着自愈，顺手把它拉起来——G-Helper 掉了以后联动等于失效。
            if (!IsGHelperRunning())
            {
                if (DateTime.Now - _lastNoGHelperLog > TimeSpan.FromSeconds(30))
                {
                    _lastNoGHelperLog = DateTime.Now;
                    Log.Warn("[G-Helper 联动] G-Helper 没在运行，暂时无法切换模式（会持续重试）");
                }
                if (_config.GHelperAutoRestart)
                    TryRelaunchGHelper();
                return;
            }

            // 同一个目标连续重发上限：热键若被系统/游戏退出瞬间吞掉，靠 config.json 回读
            // 发现没切后隔 3 秒重发；超过 5 次就记一次警告并放弃本轮，避免刷屏。
            if (_attemptTarget != finalTarget)
            {
                _attemptTarget = finalTarget;
                _attemptCount = 0;
            }
            if (_attemptCount >= MaxSendAttempts)
            {
                if (_attemptCount == MaxSendAttempts)
                {
                    _attemptCount++;
                    Log.Warn($"[G-Helper 联动] 连续发送 {MaxSendAttempts} 次仍未生效（目标：{ModeName(finalTarget)}），放弃本轮重试");
                }
                _pending = null;
                _restoreMode = null;
                if (!game) _preGameMode = null;
                return;
            }

            var label = game ? "游戏"
                : _restoreMode != null ? "恢复进游戏前的档位"
                : "供电基线";
            _attemptCount++;
            SendMode(finalTarget, label);
            _appliedMode = finalTarget;
            _lastSent = DateTime.Now;
            _pending = null;
            // 这里故意不清 _restoreMode：必须等下一轮从 G-Helper 的 config.json 读到
            // performance_mode 真的变成目标档位（上面 current == finalTarget 分支）才清。
            // 之前发完就清，21:22 那次 F17 被吞后恢复请求被忘掉，档位一直停在增强。
        }

        private static string ModeName(TargetMode mode) => mode switch
        {
            TargetMode.Silent => "静音",
            TargetMode.Balanced => "平衡",
            TargetMode.Enhanced => "增强",
            TargetMode.Custom3 => "冷静模式",
            _ => mode.ToString()
        };

        private PowerKind CurrentPower()
        {
            if (_hardware.IsUsbcCharging()) return PowerKind.Usbc;
            return System.Windows.Forms.SystemInformation.PowerStatus.PowerLineStatus
                   == System.Windows.Forms.PowerLineStatus.Offline
                ? PowerKind.Battery
                : PowerKind.Barrel;
        }

        /// <summary>从 G-Helper 的 config.json 读当前模式（0=平衡，1=增强，2=静音，3=自定义/冷静模式）。</summary>
        private static TargetMode? ReadCurrentMode()
        {
            try
            {
                var path = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "GHelper", "config.json");
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                if (!doc.RootElement.TryGetProperty("performance_mode", out var value)
                    || !value.TryGetInt32(out var mode)) return null;

                return mode switch
                {
                    0 => TargetMode.Balanced,
                    1 => TargetMode.Enhanced,
                    2 => TargetMode.Silent,
                    3 => TargetMode.Custom3,
                    _ => null
                };
            }
            catch
            {
                return null;
            }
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

        private void SendMode(TargetMode mode, string reason)
        {
            switch (mode)
            {
                case TargetMode.Silent:
                    Send(VK_F16, $"静音（{reason}）");
                    break;
                case TargetMode.Balanced:
                    Send(VK_F17, $"平衡（{reason}）");
                    break;
                case TargetMode.Enhanced:
                    Send(VK_F18, $"增强（{reason}）");
                    break;
                case TargetMode.Custom3:
                    Send(VK_F19, $"冷静模式（{reason}）");
                    break;
            }
        }

        /// <summary>G-Helper 在不在跑。热键是系统级注册的，进程不在就没人收。</summary>
        private bool IsGHelperRunning()
        {
            try
            {
                var processes = Process.GetProcessesByName("GHelper");
                if (processes.Length == 0) return false;

                // 进程活着时记住 exe 全路径，掉了以后靠它拉起。只在还没记到时取一次。
                if (_ghelperExePath == null)
                {
                    try
                    {
                        var path = processes[0].MainModule?.FileName;
                        if (!string.IsNullOrEmpty(path) && File.Exists(path))
                            _ghelperExePath = path;
                    }
                    catch
                    {
                        // 权限不足或进程正在退出，下次再取
                    }
                }

                // 进程刚起来时热键可能还没注册，看它至少运行了 1 秒
                return DateTime.Now - processes[0].StartTime >= TimeSpan.FromSeconds(1);
            }
            catch
            {
                // 拿不到进程信息（权限）时不要卡住联动，照发
                return true;
            }
        }

        /// <summary>
        /// G-Helper 掉了以后自动拉起。带 30 秒冷却，避免启动失败时每秒重启一遍。
        /// 没记到路径时试几个常见安装位置。
        /// </summary>
        private void TryRelaunchGHelper()
        {
            if (DateTime.Now - _lastRelaunch < TimeSpan.FromSeconds(30)) return;
            _lastRelaunch = DateTime.Now;

            var exe = _ghelperExePath;
            if (exe == null || !File.Exists(exe))
            {
                var candidates = new[]
                {
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "GHelper", "GHelper.exe"),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "GHelper", "GHelper.exe"),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GHelper", "GHelper.exe"),
                };
                exe = Array.Find(candidates, File.Exists);
            }

            if (exe == null)
            {
                Log.Warn("[G-Helper 联动] 想自愈但找不到 G-Helper.exe，请确认它的安装位置");
                return;
            }

            try
            {
                Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true });
                Log.Warn($"[G-Helper 联动] G-Helper 未运行，已自动拉起：{exe}");
            }
            catch (Exception ex)
            {
                Log.Warn($"[G-Helper 联动] 自动拉起 G-Helper 失败：{ex.Message}");
            }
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
                Thread.Sleep(15);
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
