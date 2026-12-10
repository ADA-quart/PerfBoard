using System;
using System.IO;
using System.Management;
using PerfBoard.Core;

namespace PerfBoard.Game
{
    /// <summary>
    /// 常驻监控 G-Helper 进程的启动/退出，记录退出码，用来排查"为什么会挂"。
    ///
    /// 两条路径：
    /// 1. Win32_ProcessStartTrace / StopTrace（需管理员）：退出事件带 ExitStatus，
    ///    0=正常退出、非 0=异常/被杀，能直接判定崩溃。
    /// 2. 权限不够时降级到 __InstanceCreationEvent / __InstanceDeletionEvent（普通权限即可）：
    ///    能抓到退出时刻和存活时长，但拿不到退出码。
    ///
    /// 只记录指定进程（默认 GHelper.exe），别的不碰。退出时附带上 G-Helper 日志的最后几行，
    /// 方便对照它当时在做什么。
    /// </summary>
    internal sealed class GHelperWatch : IDisposable
    {
        private readonly string _processName;
        private ManagementEventWatcher? _startWatcher;
        private ManagementEventWatcher? _stopWatcher;

        /// <summary>上次看到的进程启动时间，用来算它活了多久。</summary>
        private DateTime _lastStart = DateTime.MinValue;

        /// <summary>启动后多久算"稳定"，太短就挂说明是启动阶段出问题。</summary>
        private static readonly TimeSpan StableThreshold = TimeSpan.FromSeconds(10);

        public GHelperWatch(string processName = "GHelper.exe") => _processName = processName;

        public void Start()
        {
            // 先试精确路径（带退出码，需管理员）
            try
            {
                var start = new ManagementEventWatcher(
                    new WqlEventQuery($"SELECT * FROM Win32_ProcessStartTrace WHERE ProcessName = '{_processName}'"));
                start.EventArrived += OnStartTrace;
                start.Start();

                var stop = new ManagementEventWatcher(
                    new WqlEventQuery($"SELECT * FROM Win32_ProcessStopTrace WHERE ProcessName = '{_processName}'"));
                stop.EventArrived += OnStopTrace;
                stop.Start();

                _startWatcher = start;
                _stopWatcher = stop;
                Log.Info($"[G-Helper 监控] 已启动（精确模式，可记录退出码），监听 {_processName}");
                SeedCurrentProcess();
                return;
            }
            catch (Exception ex)
            {
                Log.Warn($"[G-Helper 监控] 精确模式不可用（{ex.Message}），降级到普通模式");
            }

            // 降级：普通权限的 WMI 实例事件，抓不到退出码但能抓退出时刻
            try
            {
                var start = new ManagementEventWatcher(
                    new WqlEventQuery("SELECT * FROM __InstanceCreationEvent WITHIN 1 WHERE TargetInstance ISA 'Win32_Process'"));
                start.EventArrived += OnStartInstance;
                start.Start();

                var stop = new ManagementEventWatcher(
                    new WqlEventQuery("SELECT * FROM __InstanceDeletionEvent WITHIN 1 WHERE TargetInstance ISA 'Win32_Process'"));
                stop.EventArrived += OnStopInstance;
                stop.Start();

                _startWatcher = start;
                _stopWatcher = stop;
                Log.Info($"[G-Helper 监控] 已启动（降级模式，只记退出时刻），监听 {_processName}");
                SeedCurrentProcess();
            }
            catch (Exception ex)
            {
                Log.Warn($"[G-Helper 监控] 降级模式也失败，监控不可用：{ex.Message}");
            }
        }

        /// <summary>记下启动时已经在跑的实例，避免漏掉开局就存在的进程。</summary>
        private void SeedCurrentProcess()
        {
            foreach (var p in System.Diagnostics.Process.GetProcessesByName(
                         Path.GetFileNameWithoutExtension(_processName)))
            {
                try { _lastStart = p.StartTime; } catch { }
            }
        }

        private void OnStartTrace(object sender, EventArrivedEventArgs e)
        {
            var pid = e.NewEvent.Properties["ProcessID"]?.Value;
            RecordStart(pid);
        }

        private void OnStopTrace(object sender, EventArrivedEventArgs e)
        {
            try
            {
                var pid = e.NewEvent.Properties["ProcessID"]?.Value;
                var rawExit = e.NewEvent.Properties["ExitStatus"]?.Value;
                var exit = rawExit == null ? "?" : Convert.ToUInt32(rawExit).ToString();
                RecordStop(pid, exit);
            }
            catch (Exception ex)
            {
                Log.Warn($"[G-Helper 监控] 处理精确退出事件失败：{ex.Message}");
            }
        }

        private void OnStartInstance(object sender, EventArrivedEventArgs e)
        {
            try
            {
                var ti = (ManagementBaseObject)e.NewEvent["TargetInstance"];
                if (!string.Equals(ti["Name"]?.ToString(), _processName, StringComparison.OrdinalIgnoreCase)) return;
                RecordStart(ti.Properties["ProcessId"]?.Value);
            }
            catch { }
        }

        private void OnStopInstance(object sender, EventArrivedEventArgs e)
        {
            try
            {
                var ti = (ManagementBaseObject)e.NewEvent["TargetInstance"];
                if (!string.Equals(ti["Name"]?.ToString(), _processName, StringComparison.OrdinalIgnoreCase)) return;
                RecordStop(ti.Properties["ProcessId"]?.Value, "?");
            }
            catch { }
        }

        private void RecordStart(object? pid)
        {
            _lastStart = DateTime.Now;
            Log.Info($"[G-Helper 监控] 进程启动 PID={pid} @ {DateTime.Now:HH:mm:ss}");
        }

        private void RecordStop(object? pid, string exit)
        {
            var lived = _lastStart == DateTime.MinValue
                ? "未知"
                : $"{(DateTime.Now - _lastStart).TotalSeconds:F0} 秒"
                  + (DateTime.Now - _lastStart < StableThreshold ? "（启动阶段）" : "");

            var verdict = exit == "?"
                ? "退出码未知（降级模式无权限读取）"
                : exit switch
                {
                    "0" => "正常退出（程序主动关闭）",
                    "1" => "异常退出（未处理错误）",
                    _ => $"非正常退出码 {exit}（可能被强制结束或崩溃）"
                };

            Log.Warn($"[G-Helper 监控] 进程退出 PID={pid} @ {DateTime.Now:HH:mm:ss}，退出码={exit}，存活={lived}，判定：{verdict}");
            Log.Warn("[G-Helper 监控] 退出前日志尾部：" + TailGHelperLog());
        }

        /// <summary>取 G-Helper 日志最后几行，压缩成一段，方便定位退出前在干什么。</summary>
        private static string TailGHelperLog()
        {
            try
            {
                var path = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "GHelper", "log.txt");
                if (!File.Exists(path)) return "（无日志）";

                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                var read = (int)Math.Min(4096, fs.Length);
                fs.Seek(-read, SeekOrigin.End);
                var buf = new byte[read];
                fs.Read(buf, 0, read);
                var text = System.Text.Encoding.UTF8.GetString(buf);
                var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
                var tail = string.Join(" | ", lines[^Math.Min(6, lines.Length)..]).Trim();
                return tail.Length > 500 ? tail[^500..] : tail;
            }
            catch
            {
                return "（读取失败）";
            }
        }

        public void Dispose()
        {
            try { _startWatcher?.Stop(); _startWatcher?.Dispose(); } catch { }
            try { _stopWatcher?.Stop(); _stopWatcher?.Dispose(); } catch { }
        }
    }
}
