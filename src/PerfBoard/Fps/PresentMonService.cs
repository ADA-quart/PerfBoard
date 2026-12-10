using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using PerfBoard.Core;

namespace PerfBoard.Fps
{
    /// <summary>
    /// 把 Intel PresentMon 当子进程跑，从它的标准输出读 CSV。
    /// PresentMon 用 ETW 读帧数据，不往游戏进程里注入任何东西。
    /// </summary>
    public sealed class PresentMonService : IDisposable
    {
        private sealed class ChainState
        {
            public readonly List<(double FrameTime, double TimeMs, long Arrival)> Recent = new();
            public long Frames;
            public double TotalMs;
        }

        /// <summary>
        /// ETW session 名必须每次唯一。以前固定叫 "PerfBoard"，程序崩溃后残留的同名
        /// session 会让新 PresentMon 启动即退出（日志：a trace session named "PerfBoard"
        /// is already running and it will be stopped），表现为帧率一直出不来。
        /// 带上 PID 和时间戳，避免任何冲突；Stop() 时各自清掉自己的。
        /// </summary>
        private static string NewSessionName() =>
            $"PerfBoard_{Environment.ProcessId}_{DateTime.UtcNow.Ticks & 0xFFFFFFF:X}";

        private readonly string _exePath;
        private readonly bool _excludeDroppedFrames;
        private readonly object _sync = new();

        private readonly Dictionary<string, ChainState> _chains = new(StringComparer.OrdinalIgnoreCase);
        private Dictionary<string, int>? _columns;
        private Process? _process;
        private string _target = string.Empty;
        private int _sampleRows;
        /// <summary>上次启动时刻：PresentMon 秒退时避免每秒重启一遍刷日志。</summary>
        private DateTime _lastStart = DateTime.MinValue;
        /// <summary>最后一次真正收到数据行的时刻，用来识别"进程活着但采集卡死"的假活状态。</summary>
        private DateTime _lastDataAt = DateTime.MinValue;

        public PresentMonService(string exePath, bool excludeDroppedFrames)
        {
            _exePath = exePath;
            _excludeDroppedFrames = excludeDroppedFrames;
        }

        public bool IsRunning
        {
            get
            {
                var p = _process;
                return p != null && !p.HasExited;
            }
        }

        public string CurrentTarget => _target;

        /// <summary>
        /// 进程还活着但长时间没有任何数据行 = 采集卡死（假活）。
        /// 这种状态 IsRunning 是 true，旧逻辑不会重启，帧率就一直空白。
        /// 启动后给 8 秒宽限期（游戏加载时可能暂时没帧）。
        /// </summary>
        public bool IsStalled
        {
            get
            {
                var p = _process;
                if (p == null || p.HasExited) return false;
                if (DateTime.Now - _lastStart < TimeSpan.FromSeconds(8)) return false;
                return DateTime.Now - _lastDataAt > TimeSpan.FromSeconds(8);
            }
        }

        /// <summary>PresentMon 子进程累计吃掉的 CPU 时间（秒），没在跑时返回 null</summary>
        public double? TryGetCpuSeconds()
        {
            var p = _process;
            if (p == null) return null;
            try
            {
                if (p.HasExited) return null;
                return p.TotalProcessorTime.TotalSeconds;
            }
            catch
            {
                return null;
            }
        }

        public static string DefaultExecutablePath =>
            Path.Combine(AppContext.BaseDirectory, "presentmon", "PresentMon.exe");

        public void Start(string processName, int processId = 0)
        {
            // 刚启动过还不到 1.5 秒就别重复拉起：如果它秒退了，逐 tick 重启会刷屏。
            // 正常游戏切换不会比这更快，不影响使用。
            if (DateTime.Now - _lastStart < TimeSpan.FromMilliseconds(1500)) return;
            _lastStart = DateTime.Now;

            Stop();

            if (!File.Exists(_exePath))
            {
                Log.Error($"找不到 PresentMon：{_exePath}");
                return;
            }

            var exeName = processName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                ? processName
                : processName + ".exe";

            var psi = new ProcessStartInfo(_exePath)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };

            // 用 PID 精确匹配：绝区零这类带反作弊的游戏可能以不同完整性级别运行，
            // PresentMon 权限不足时会把进程名显示成 <unknown>，--process_name 就匹配不到，
            // 表现为进程活着但 0 输出、帧率一直空白。PID 不受进程名解析影响，优先用它。
            if (processId > 0)
            {
                psi.ArgumentList.Add("--process_id");
                psi.ArgumentList.Add(processId.ToString(CultureInfo.InvariantCulture));
            }
            else
            {
                psi.ArgumentList.Add("--process_name");
                psi.ArgumentList.Add(exeName);
            }
            psi.ArgumentList.Add("--output_stdout");
            psi.ArgumentList.Add("--no_console_stats");
            psi.ArgumentList.Add("--no_track_gpu");
            psi.ArgumentList.Add("--no_track_input");
            psi.ArgumentList.Add("--terminate_on_proc_exit");
            // 不要用 --stop_existing_session： PresentMon 遇到同名 session 会"停掉旧的然后自己退出"，
            // 而不是接管继续跑。改成每次用唯一 session 名，从根上避免冲突。
            psi.ArgumentList.Add("--session_name");
            psi.ArgumentList.Add(NewSessionName());
            if (_excludeDroppedFrames) psi.ArgumentList.Add("--exclude_dropped");

            try
            {
                var process = Process.Start(psi);
                if (process == null)
                {
                    Log.Error("启动 PresentMon 失败");
                    return;
                }

                lock (_sync)
                {
                    _chains.Clear();
                    _columns = null;
                    _sampleRows = 0;
                    _lastDataAt = DateTime.Now;
                }

                _target = exeName;
                _process = process;

                var outThread = new Thread(ReadOutput) { IsBackground = true, Name = "PresentMon-stdout" };
                outThread.Start(process);

                var errThread = new Thread(ReadError) { IsBackground = true, Name = "PresentMon-stderr" };
                errThread.Start(process);

                Log.Info($"PresentMon 已启动，目标进程 {exeName}");
            }
            catch (Exception ex)
            {
                Log.Error("启动 PresentMon 失败", ex);
                _process = null;
            }
        }

        public void Stop()
        {
            var process = _process;
            _process = null;
            _target = string.Empty;

            if (process == null) return;

            try
            {
                if (!process.HasExited)
                {
                    process.Kill(true);
                }
            }
            catch
            {
                // 进程可能已经自己退出了
            }
            finally
            {
                process.Dispose();
            }

            lock (_sync)
            {
                _chains.Clear();
                _columns = null;
            }

            Log.Info("PresentMon 已停止");
        }

        private void ReadOutput(object? state)
        {
            var process = (Process)state!;
            try
            {
                // 直接读字节自己判断编码：CSV 是 ASCII，但 PresentMon 的报错是 UTF-16LE，
                // 用固定编码解码会把整段 CSV 粘成一行
                using var stream = process.StandardOutput.BaseStream;
                var chunk = new byte[8192];
                var pending = new List<byte>();
                bool? wide = null;
                int read;

                while ((read = stream.Read(chunk, 0, chunk.Length)) > 0)
                {
                    for (var i = 0; i < read; i++) pending.Add(chunk[i]);
                    wide ??= LooksLikeUtf16(pending);

                    while (true)
                    {
                        var newline = FindNewline(pending, wide.Value);
                        if (newline < 0) break;

                        var lineBytes = new byte[newline];
                        pending.CopyTo(0, lineBytes, 0, newline);
                        pending.RemoveRange(0, newline + (wide.Value ? 2 : 1));

                        var line = (wide.Value ? Encoding.Unicode : Encoding.UTF8)
                            .GetString(lineBytes)
                            .Trim('\r', '\uFEFF');

                        if (line.Length > 0) HandleLine(line);
                    }

                    if (pending.Count > 1_000_000)
                    {
                        Log.Warn("PresentMon 输出里一直找不到换行，丢弃这段数据");
                        pending.Clear();
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Warn($"读取 PresentMon 输出中断：{ex.Message}");
            }
        }

        private static int FindNewline(List<byte> bytes, bool wide)
        {
            if (wide)
            {
                for (var i = 0; i + 1 < bytes.Count; i += 2)
                {
                    if (bytes[i] == 0x0A && bytes[i + 1] == 0x00) return i;
                }

                return -1;
            }

            for (var i = 0; i < bytes.Count; i++)
            {
                if (bytes[i] == 0x0A) return i;
            }

            return -1;
        }

        private void ReadError(object? state)
        {
            var process = (Process)state!;
            try
            {
                // PresentMon 的报错有时是 UTF-16LE、有时是 UTF-8，这里读原始字节自己判断
                using var stream = process.StandardError.BaseStream;
                using var buffer = new MemoryStream();
                var chunk = new byte[4096];
                int read;
                while ((read = stream.Read(chunk, 0, chunk.Length)) > 0)
                {
                    buffer.Write(chunk, 0, read);
                }

                var text = Decode(buffer.ToArray());
                foreach (var line in text.Split('\n'))
                {
                    var trimmed = line.Trim('\r', ' ', '\t');
                    if (trimmed.Length > 0) Log.Warn("PresentMon: " + trimmed);
                }
            }
            catch
            {
                // 进程被杀掉时正常
            }
        }

        private static string Decode(byte[] bytes) =>
            LooksLikeUtf16(bytes) ? Encoding.Unicode.GetString(bytes) : Encoding.UTF8.GetString(bytes);

        private static bool LooksLikeUtf16(IReadOnlyList<byte> bytes)
        {
            if (bytes.Count < 8) return false;

            var zeros = 0;
            for (var i = 1; i < bytes.Count; i += 2)
            {
                if (bytes[i] == 0) zeros++;
            }

            return zeros > bytes.Count / 4;
        }

        private void HandleLine(string line)
        {
            if (_columns == null)
            {
                var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                var headers = line.Split(',');
                for (var i = 0; i < headers.Length; i++)
                {
                    map[headers[i].Trim()] = i;
                }

                if (!map.ContainsKey("FrameTime") && !map.ContainsKey("MsBetweenPresents"))
                {
                    Log.Warn("PresentMon 表头里没有帧时间列：" + line);
                    return;
                }

                _columns = map;
                Log.Info("PresentMon 表头：" + line);
                return;
            }

            var parts = line.Split(',');
            var frameTimeIndex = _columns.TryGetValue("FrameTime", out var a)
                ? a
                : _columns["MsBetweenPresents"];
            if (frameTimeIndex >= parts.Length) return;

            if (!double.TryParse(parts[frameTimeIndex], NumberStyles.Float, CultureInfo.InvariantCulture, out var frameTime))
            {
                return;
            }

            // 过滤掉明显不合理的值，避免启动瞬间的脏数据把平均帧率拉歪
            if (frameTime <= 0 || frameTime > 5000) return;

            var chainKey = "default";
            if (_columns.TryGetValue("SwapChainAddress", out var scIndex) && scIndex < parts.Length)
            {
                chainKey = parts[scIndex];
            }

            // 管道会把输出攒成一批批送过来，用到达时间切窗口会被带偏，
            // 所以优先用 PresentMon 自己给的时间戳
            var timeMs = (double)Environment.TickCount64;
            if (_columns.TryGetValue("TimeInMs", out var timeIndex) && timeIndex < parts.Length &&
                double.TryParse(parts[timeIndex], NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) &&
                parsed > 0)
            {
                timeMs = parsed;
            }

            lock (_sync)
            {
                _lastDataAt = DateTime.Now;
                if (_sampleRows < 3)
                {
                    _sampleRows++;
                    Log.Info("PresentMon 数据行示例：" + line);
                }

                if (!_chains.TryGetValue(chainKey, out var chain))
                {
                    chain = new ChainState();
                    _chains[chainKey] = chain;
                }

                chain.Frames++;
                chain.TotalMs += frameTime;
                chain.Recent.Add((frameTime, timeMs, Environment.TickCount64));
                if (chain.Recent.Count > 8000)
                {
                    chain.Recent.RemoveRange(0, 4000);
                }
            }
        }

        public FpsSnapshot GetSnapshot()
        {
            var snapshot = new FpsSnapshot();

            lock (_sync)
            {
                if (_chains.Count == 0) return snapshot;

                var now = Environment.TickCount64;

                // 用 PresentMon 自己的时间戳切窗口，避免管道攒批把到达时间带偏
                var latestMs = 0.0;
                foreach (var chain in _chains.Values)
                {
                    if (chain.Recent.Count > 0 && chain.Recent[^1].TimeMs > latestMs)
                    {
                        latestMs = chain.Recent[^1].TimeMs;
                    }
                }

                // 一个游戏可能有多个交换链（主窗口、加载画面、小窗口），
                // 取最近 1 秒里出帧最多的那个当主交换链。
                ChainState? main = null;
                var bestRecentCount = -1;
                foreach (var chain in _chains.Values)
                {
                    var count = 0;
                    for (var i = chain.Recent.Count - 1; i >= 0; i--)
                    {
                        if (latestMs - chain.Recent[i].TimeMs > 1000) break;
                        count++;
                    }

                    if (count > bestRecentCount)
                    {
                        bestRecentCount = count;
                        main = chain;
                    }
                }

                if (main == null) return snapshot;

                snapshot.ChainCount = _chains.Count;

                snapshot.Running = true;
                snapshot.ProcessName = _target;
                snapshot.TotalFrames = main.Frames;
                snapshot.SessionSeconds = main.TotalMs / 1000.0;
                snapshot.AverageFps = main.TotalMs > 0 ? main.Frames * 1000.0 / main.TotalMs : 0;

                var recent = main.Recent;
                if (recent.Count > 0)
                {
                    var last = recent[^1];
                    // 超过 2 秒没有新帧就认为游戏暂停或切到后台了
                    if (now - last.Arrival <= 2000)
                    {
                        double sum = 0;
                        var n = 0;
                        for (var i = recent.Count - 1; i >= 0; i--)
                        {
                            sum += recent[i].FrameTime;
                            n++;
                            if (sum >= 1000) break;
                        }

                        snapshot.CurrentFps = n * 1000.0 / sum;
                        // 帧时间和帧率用同一个窗口的平均值：单帧的帧时间每帧都在跳，1 秒刷一次屏时看着就是乱跳
                        snapshot.AverageFrameTimeMs = sum / n;
                    }
                }

                var window = new List<double>();
                for (var i = recent.Count - 1; i >= 0; i--)
                {
                    if (latestMs - recent[i].TimeMs > 10000) break;
                    window.Add(recent[i].FrameTime);
                }

                if (window.Count > 0)
                {
                    window.Sort();
                    snapshot.Low1Percent = LowFromSorted(window, 0.01);
                    snapshot.Low01Percent = LowFromSorted(window, 0.001);
                }
            }

            return snapshot;
        }

        /// <summary>window 已按帧时间升序排好，取最慢的那部分算平均帧率。</summary>
        private static double LowFromSorted(List<double> ascending, double percent)
        {
            var n = Math.Max(1, (int)Math.Ceiling(ascending.Count * percent));
            double sum = 0;
            for (var i = ascending.Count - 1; i >= ascending.Count - n; i--)
            {
                sum += ascending[i];
            }

            return 1000.0 / (sum / n);
        }

        public void Dispose() => Stop();
    }
}
