using System;
using System.Collections.Generic;
using System.Diagnostics;
using PerfBoard.Core;
using PerfBoard.Sensors;

namespace PerfBoard.Game
{
    public sealed class DetectionResult
    {
        public string ProcessName = string.Empty;
        public int ProcessId;
        public string Source = string.Empty;
        public string WindowTitle = string.Empty;
    }

    /// <summary>
    /// 负责判断"游戏是不是开着"。一旦认定某个进程是游戏，就一直跟到它退出为止，
    /// 这样切到桌面或最小化时副屏不会闪。
    /// </summary>
    public sealed class GameDetector
    {
        /// <summary>
        /// 永远不会被「自动识别」当成游戏的进程，写死在这里，不受配置文件影响。
        ///
        /// 自动识别的判据是「窗口占满主屏 + 显卡占用超过阈值」，视频播放天生两个条件都满足：
        /// 全屏看 1080p/4K 视频时显卡占用轻松过 40%。所以播放器、浏览器、音乐软件必须硬性排除，
        /// 靠用户自己往黑名单里加是记不住的（实测看 B 站就被识别成了游戏）。
        /// 白名单仍然优先于这份名单：想统计网页游戏，把浏览器加进白名单即可。
        /// </summary>
        public static readonly IReadOnlyList<string> AlwaysIgnored = new[]
        {
            // 浏览器
            "chrome", "msedge", "firefox", "brave", "opera", "vivaldi", "chromium",
            "QQBrowser", "360chrome", "360se", "SogouExplorer", "Maxthon", "2345Explorer",
            // 视频播放器 / 视频网站客户端
            "哔哩哔哩", "bilibili", "potplayer", "potplayermini", "vlc", "mpv", "kmplayer",
            "QQPlayer", "baofeng", "StormPlayer", "TencentVideo", "QQLive", "iqiyi", "Youku",
            "mgtv", "sohuvideo", "Netflix", "DisneyPlus", "WindowsMediaPlayer", "MediaPlayer",
            // 音乐
            "QQMusic", "cloudmusic", "Kugou", "Kuwo", "Spotify", "iTunes", "foobar2000", "YesPlayMusic",
            // 桌面 / 系统 / 录屏 / 串流远程工具（常驻进程，披着全屏窗口会锁死检测状态）
            "explorer", "dwm", "SearchHost", "StartMenuExperienceHost", "ShellExperienceHost",
            "TextInputHost", "ApplicationFrameHost", "obs64", "obs32", "WindowsTerminal", "cmd", "powershell",
            "GameViewer", "GameViewerService", "GameViewerServer", "GameViewerHealthd"
        };

        private readonly AppConfig _config;
        private readonly int _selfPid = Environment.ProcessId;
        private DetectionResult? _current;
        private DateTime? _lostAt;

        public GameDetector(AppConfig config)
        {
            _config = config;
        }

        public DetectionResult? Current => _current;

        public void Reset()
        {
            _current = null;
            _lostAt = null;
        }

        internal DetectionResult? Detect(HardwareSnapshot hardware, DateTime now, MonitorInfo? primaryMonitor)
        {
            // 已经在跟踪白名单游戏且还活着：一直跟到它退出（切桌面/最小化不闪），
            // 也不用每帧重复枚举进程，避免同时开两个游戏时来回跳。
            if (_current != null &&
                string.Equals(_current.Source, "白名单", StringComparison.Ordinal) &&
                IsAlive(_current.ProcessId))
            {
                _lostAt = null;
                return _current;
            }

            // 白名单优先于「自动识别」的锁定状态：哪怕之前被网易 GameViewer 这类
            // 常驻全屏工具误判并锁住，白名单游戏一启动就得能接管，
            // 否则战雷开了不切、关了也不恢复。
            var byWhitelist = FindByWhitelist();
            if (byWhitelist != null)
            {
                Track(byWhitelist, "白名单");
                _lostAt = null;
                return _current;
            }

            if (_current != null)
            {
                if (IsAlive(_current.ProcessId))
                {
                    _lostAt = null;
                    return _current;
                }

                _lostAt ??= now;
                if ((now - _lostAt.Value).TotalSeconds < _config.GraceSeconds)
                {
                    return _current;
                }

                Log.Info($"游戏进程已退出：{_current.ProcessName}");
                _current = null;
                _lostAt = null;
            }

            if (_config.EnableAutoFallback && primaryMonitor != null)
            {
                var byFallback = FindByFullscreen(primaryMonitor, hardware);
                if (byFallback != null)
                {
                    Track(byFallback, "自动识别");
                    return _current;
                }
            }

            return null;
        }

        private void Track(DetectionResult result, string source)
        {
            result.Source = source;
            _current = result;
            _lostAt = null;
            Log.Info($"检测到游戏：{result.ProcessName} (PID {result.ProcessId})，来源：{source}");
        }

        private static bool IsAlive(int pid)
        {
            try
            {
                using var process = Process.GetProcessById(pid);
                return !process.HasExited;
            }
            catch
            {
                return false;
            }
        }

        private DetectionResult? FindByWhitelist()
        {
            var whitelist = new HashSet<string>(_config.Whitelist, StringComparer.OrdinalIgnoreCase);

            Process[] processes;
            try
            {
                processes = Process.GetProcesses();
            }
            catch (Exception ex)
            {
                Log.Error("枚举进程失败", ex);
                return null;
            }

            foreach (var process in processes)
            {
                using (process)
                {
                    string name;
                    try
                    {
                        name = process.ProcessName;
                    }
                    catch
                    {
                        continue;
                    }

                    if (name.Length == 0) continue;
                    if (!whitelist.Contains(AppConfig.NormalizeProcessName(name))) continue;

                    return new DetectionResult
                    {
                        ProcessName = name,
                        ProcessId = process.Id,
                        WindowTitle = SafeTitle(process)
                    };
                }
            }

            return null;
        }

        private DetectionResult? FindByFullscreen(MonitorInfo primary, HardwareSnapshot hardware)
        {
            if (hardware.GpuLoad == null || hardware.GpuLoad.Value < _config.FallbackGpuLoadThreshold)
            {
                return null;
            }

            var blocklist = new HashSet<string>(_config.Blocklist, StringComparer.OrdinalIgnoreCase);
            // 写死的名单也要走一遍 NormalizeProcessName，口径才和配置里的黑名单一致
            foreach (var name in AlwaysIgnored) blocklist.Add(AppConfig.NormalizeProcessName(name));
            var bounds = primary.Bounds;
            var candidates = new List<int>();

            Win32.EnumWindows((hwnd, _) =>
            {
                if (!Win32.IsWindowVisible(hwnd) || Win32.IsIconic(hwnd)) return true;

                var exStyle = (long)Win32.GetWindowLongPtr(hwnd, Win32.GWL_EXSTYLE);
                if ((exStyle & Win32.WS_EX_TOOLWINDOW) != 0) return true;
                if (IsCloaked(hwnd)) return true;

                if (!Win32.GetWindowRect(hwnd, out var rect)) return true;

                // 必须把主屏整个盖住（留 2 像素容差，兼容无边框窗口的取整误差）
                if (rect.Left > bounds.Left + 2 || rect.Top > bounds.Top + 2) return true;
                if (rect.Right < bounds.Right - 2 || rect.Bottom < bounds.Bottom - 2) return true;

                Win32.GetWindowThreadProcessId(hwnd, out var pid);
                if (pid != 0 && (int)pid != _selfPid) candidates.Add((int)pid);
                return true;
            }, IntPtr.Zero);

            foreach (var pid in candidates)
            {
                try
                {
                    using var process = Process.GetProcessById(pid);
                    if (process.HasExited) continue;

                    var name = process.ProcessName;
                    if (name.Length == 0) continue;
                    if (blocklist.Contains(AppConfig.NormalizeProcessName(name))) continue;

                    // 刚启动的程序可能是启动器一闪而过的窗口
                    if ((DateTime.Now - process.StartTime).TotalSeconds < 3) continue;

                    return new DetectionResult
                    {
                        ProcessName = name,
                        ProcessId = pid,
                        WindowTitle = SafeTitle(process)
                    };
                }
                catch
                {
                    // 进程可能已经退出，或者没有权限读
                }
            }

            return null;
        }

        private static string SafeTitle(Process process)
        {
            try
            {
                return process.MainWindowTitle;
            }
            catch
            {
                return string.Empty;
            }
        }

        private static bool IsCloaked(IntPtr hwnd)
        {
            try
            {
                return Win32.DwmGetWindowAttribute(hwnd, Win32.DWMWA_CLOAKED, out var cloaked, sizeof(int)) == 0 &&
                       cloaked != 0;
            }
            catch
            {
                return false;
            }
        }
    }
}
