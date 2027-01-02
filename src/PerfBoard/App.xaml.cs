using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using PerfBoard.Core;
using PerfBoard.Fps;
using PerfBoard.Game;
using PerfBoard.Sensors;
using PerfBoard.Tray;
using PerfBoard.Ui;

namespace PerfBoard
{
    public partial class App : System.Windows.Application
    {
        private Mutex? _mutex;
        private AppConfig _config = null!;
        private HardwareMonitorService _hardware = null!;
        private PresentMonService _presentMon = null!;
        private GameDetector _detector = null!;
        private GHelperLink? _gHelperLink;
        private GHelperWatch? _gHelperWatch;
        private OverlayWindow? _overlay;
        private TrayController? _tray;
        private DispatcherTimer? _timer;
        private SettingsWindow? _settings;
        private bool _manualShow;
        /// <summary>用户主动关掉了副屏面板：关掉之后即使检测到游戏也不显示，直到再点一次「显示副屏面板」。</summary>
        private bool _dismissed;
        private DateTime _lastNoTargetWarn = DateTime.MinValue;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            _mutex = new Mutex(true, "PerfBoard.SingleInstance", out var created);
            if (!created)
            {
                MessageBox.Show("PerfBoard 已经在运行了，请看右下角托盘图标。", "PerfBoard",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                Shutdown();
                return;
            }

            Log.Init();
            _config = AppConfig.Load();

            var args = e.Args;
            Log.Info("启动参数：" + (args.Length == 0 ? "(无)" : string.Join(" ", args)));
            Log.Info("配置文件：" + AppConfig.DefaultPath);
            Log.Info("PresentMon：" + PresentMonService.DefaultExecutablePath);

            _hardware = new HardwareMonitorService();
            _hardware.SetPeripheralIgnoreList(_config.PeripheralIgnoreList);
            _hardware.SetYjxBatteryEnabled(_config.Read24GMouseBattery);
            try
            {
                _hardware.Open();
            }
            catch (Exception ex)
            {
                Log.Error("打开硬件监控失败", ex);
            }

            _presentMon = new PresentMonService(PresentMonService.DefaultExecutablePath, _config.ExcludeDroppedFrames);
            _detector = new GameDetector(_config);
            _gHelperLink = new GHelperLink(_config, _hardware);

            // G-Helper 进程监控：记录启动/退出和退出码，排查"为什么会挂"。常驻，不依赖游戏状态。
            _gHelperWatch = new GHelperWatch();
            _gHelperWatch.Start();

            if (args.Contains("--dump-sensors"))
            {
                _hardware.DumpToLog();
                Log.Info("传感器清单已写入：" + Log.FilePath);
                Shutdown();
                return;
            }

            if (args.Contains("--self-test"))
            {
                RunSelfTest(args);
                return;
            }

            _overlay = new OverlayWindow(_config);
            _tray = new TrayController(_config, SetOverlayVisible, OpenSettings, RememberGame, SetStyle, SaveScreenshot, ExitApp);

            _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(_config.RefreshIntervalMs) };
            _timer.Tick += OnTick;
            _timer.Start();

            LogMonitors();
            OnTick(this, EventArgs.Empty);
        }

        private void OnTick(object? sender, EventArgs e)
        {
            try
            {
                var monitors = Monitors.Enumerate();
                var primary = Monitors.Primary(monitors);
                var target = Monitors.Resolve(_config.TargetMonitor, monitors);

                var hardware = _hardware.Update();
                var game = _detector.Detect(hardware, DateTime.Now, primary);

                // G-Helper 联动：检测到游戏切增强，退出后恢复基线（开关关着时会自动恢复一次）
                _gHelperLink?.Update(game != null, game?.Source);

                // 用户主动关掉了面板，或者没有目标显示器，就什么都不显示
                var show = (game != null || _manualShow) && !_dismissed && target != null;

                // 面板关着的时候不用抓帧率，省掉一个 PresentMon 进程
                if (show && game != null)
                {
                    // 三种情况都要（重）启动 PresentMon：
                    //  1. 进程秒退（IsRunning=false）——ETW session 冲突等
                    //  2. 目标游戏变了
                    //  3. 假活（进程在但 8 秒没数据）——权限不足导致进程名匹配不到时，
                    //     PresentMon 会空转不退、也 0 输出，旧逻辑看不出来。
                    if (_presentMon.IsStalled)
                    {
                        Log.Warn("[帧率] PresentMon 采集卡住，自动重启");
                        _presentMon.Start(game.ProcessName, game.ProcessId);
                    }
                    else if (!_presentMon.IsRunning || !IsTracking(game.ProcessName))
                        _presentMon.Start(game.ProcessName, game.ProcessId);
                }
                else if (_presentMon.IsRunning)
                {
                    _presentMon.Stop();
                }

                var fps = _presentMon.GetSnapshot();

                // 副屏断开（拔电）时 Windows 会强制关闭跨屏窗口。旧实例已经废了，
                // 重建一个，等副屏插回来就能继续显示；不重建的话面板永久消失。
                if (_overlay?.HasBeenClosed == true)
                {
                    _overlay = new OverlayWindow(_config);
                    Log.Info("[副屏面板] 已重建窗口实例");
                }

                if (target == null)
                {
                    if (DateTime.Now - _lastNoTargetWarn > TimeSpan.FromMinutes(1))
                    {
                        _lastNoTargetWarn = DateTime.Now;
                        Log.Warn($"找不到目标显示器（配置值 {_config.TargetMonitor}），副屏面板不显示。");
                    }
                }
                else
                {
                    _overlay?.ApplyMonitor(target);
                }

                if (_overlay != null)
                {
                    if (show) _overlay.ShowOverlay();
                    else _overlay.HideOverlay();
                    _overlay.Update(hardware, fps, game, _manualShow, _config.RefreshIntervalMs);
                }

                _tray?.UpdateState(game, show);
            }
            catch (Exception ex)
            {
                Log.Error("主循环出错", ex);
            }
        }

        private bool IsTracking(string processName) =>
            string.Equals(_presentMon.CurrentTarget, processName, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(_presentMon.CurrentTarget, processName + ".exe", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// 托盘里开关副屏面板。关掉之后程序继续跑（托盘图标还在，检测也在继续），
        /// 只是面板不再显示 —— 以前只能退出整个程序才能让副屏空出来。
        /// </summary>
        private void SetOverlayVisible(bool visible)
        {
            if (visible)
            {
                _dismissed = false;
                _manualShow = true;
            }
            else
            {
                _dismissed = true;
                _manualShow = false;
            }

            Log.Info(visible ? "手动显示副屏" : "已关闭副屏面板（程序继续运行）");
        }

        private void OpenSettings()
        {
            if (_settings != null && _settings.IsVisible)
            {
                _settings.Activate();
                return;
            }

            _settings = new SettingsWindow(_config, ApplyConfigChanges, () => _hardware.LatestPeripherals);
            _settings.Show();
        }

        private void ApplyConfigChanges()
        {
            _overlay?.InvalidateLayout();
            if (_timer != null) _timer.Interval = TimeSpan.FromMilliseconds(_config.RefreshIntervalMs);
            _detector.Reset();
            _tray?.RefreshAutostartState();
            _hardware.SetPeripheralIgnoreList(_config.PeripheralIgnoreList);
            _hardware.SetYjxBatteryEnabled(_config.Read24GMouseBattery);
            Log.Info("配置已更新");
        }

        private void RememberGame(string processName)
        {
            _config.Whitelist.Add(processName);
            _config.Normalize();
            _config.Save();
            Log.Info($"已把 {processName} 加入白名单");
        }

        private void SetStyle(string style)
        {
            _config.Style = style;
            _config.Save();
            _overlay?.InvalidateLayout();
            Log.Info($"面板风格切换为 {style}");
        }

        private void SaveScreenshot()
        {
            try
            {
                var overlay = _overlay;
                if (overlay == null || !overlay.IsVisible)
                {
                    Log.Warn("截图失败：副屏面板还没显示，先开一局游戏或在托盘点「立即显示副屏」。");
                    return;
                }

                var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                var directory = System.IO.Path.Combine(desktop, "PerfBoard 截图");
                System.IO.Directory.CreateDirectory(directory);

                var path = System.IO.Path.Combine(directory,
                    $"PerfBoard-{DateTime.Now:yyyyMMdd-HHmmss}.png");

                overlay.SaveScreenshot(path);
                Log.Info($"截图已保存：{path}");
                _tray?.Notify("截图已保存", path);
            }
            catch (Exception ex)
            {
                Log.Error("截图失败", ex);
                _tray?.Notify("截图失败", ex.Message);
            }
        }

        private void ExitApp()
        {
            _timer?.Stop();
            _presentMon.Stop();
            _hardware.Dispose();
            _tray?.Dispose();
            Shutdown();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            try
            {
                _presentMon?.Stop();
                _hardware?.Dispose();
                _gHelperWatch?.Dispose();
                _tray?.Dispose();
            }
            catch
            {
                // 退出阶段出错无所谓
            }

            base.OnExit(e);
        }

        private static void LogMonitors()
        {
            var monitors = Monitors.Enumerate();
            Log.Info($"检测到 {monitors.Count} 块显示器：");
            foreach (var monitor in monitors)
            {
                Log.Info("  " + monitor);
            }
        }

        private static string ValueOf(string[] args, string name)
        {
            var index = Array.IndexOf(args, name);
            return index >= 0 && index + 1 < args.Length ? args[index + 1] : string.Empty;
        }

        /// <summary>
        /// 自检：把副屏窗口亮出来，同时让 PresentMon 抓指定进程的出帧，
        /// 每秒把读到的数据写进日志，用来验证整条链路。
        /// 默认抓当前检测到的游戏；没有游戏时才退回桌面合成器 dwm.exe。
        /// </summary>
        private async void RunSelfTest(string[] args)
        {
            var forced = ValueOf(args, "--process");

            LogMonitors();
            _hardware.DumpToLog();

            var monitors = Monitors.Enumerate();
            var target = Monitors.Resolve(_config.TargetMonitor, monitors) ?? Monitors.Primary(monitors);

            _overlay = new OverlayWindow(_config);
            if (target != null)
            {
                _overlay.ApplyMonitor(target);
                _overlay.ShowOverlay();
            }

            var process = forced;
            if (process.Length == 0)
            {
                var game = _detector.Detect(_hardware.Update(), DateTime.Now, Monitors.Primary(monitors));
                if (game != null)
                {
                    process = game.ProcessName;
                    Log.Info($"[自检] 检测到游戏：{game.ProcessName} (PID {game.ProcessId})，来源：{game.Source}");
                }
                else
                {
                    process = "dwm";
                    Log.Warn("[自检] 没检测到游戏，改为抓桌面合成器 dwm.exe。" +
                             "它只在画面有变化时才出帧，帧率数字没有参考意义，请先开一个游戏再测。");
                }
            }

            _presentMon.Start(process);

            using var selfProcess = Process.GetCurrentProcess();
            var selfCpu = selfProcess.TotalProcessorTime;
            var childCpu = _presentMon.TryGetCpuSeconds();
            var totalSelfMs = 0.0;
            var totalChildMs = 0.0;
            var watch = new Stopwatch();

            for (var i = 1; i <= 20; i++)
            {
                await Task.Delay(1000);

                watch.Restart();
                var hardware = _hardware.Update();
                var hardwareMs = watch.Elapsed.TotalMilliseconds;

                watch.Restart();
                var fps = _presentMon.GetSnapshot();
                var fpsMs = watch.Elapsed.TotalMilliseconds;

                watch.Restart();
                _overlay?.Update(hardware, fps, null, true, 1000);
                var overlayMs = watch.Elapsed.TotalMilliseconds;

                var selfNow = selfProcess.TotalProcessorTime;
                var childNow = _presentMon.TryGetCpuSeconds();
                var selfMs = (selfNow - selfCpu).TotalMilliseconds;
                var childMs = childNow.HasValue && childCpu.HasValue
                    ? (childNow.Value - childCpu.Value) * 1000
                    : -1;
                selfCpu = selfNow;
                childCpu = childNow;
                totalSelfMs += selfMs;
                if (childMs >= 0) totalChildMs += childMs;

                Log.Info($"[自检] 第 {i} 秒 CPU 开销：PerfBoard 自身 {selfMs:F0} ms（单核 {selfMs / 10:F1}%）" +
                         (childMs < 0
                             ? "，PresentMon 读不到 CPU 时间"
                             : $"，PresentMon {childMs:F0} ms（单核 {childMs / 10:F1}%）") +
                         $" | 耗时：读硬件 {hardwareMs:F0} ms，取帧率 {fpsMs:F1} ms，刷新面板 {overlayMs:F0} ms");

                Log.Info($"[自检] 第 {i} 秒 目标={process} 交换链={fps.ChainCount} " +
                         $"FPS={fps.CurrentFps:F1} 平均={fps.AverageFps:F1} 1%low={fps.Low1Percent:F1} " +
                         $"0.1%low={fps.Low01Percent:F1} 帧数={fps.TotalFrames} 帧时间={fps.AverageFrameTimeMs:F2}ms | " +
                         $"CPU 占用={hardware.CpuLoad} 温度={hardware.CpuTemp} 功耗={hardware.CpuPower} 频率={hardware.CpuClockMhz} | " +
                         $"GPU {hardware.GpuName} 占用={hardware.GpuLoad} 温度={hardware.GpuTemp} 热点={hardware.GpuHotSpot} " +
                         $"功耗={hardware.GpuPower} 频率={hardware.GpuClockMhz} 显存={hardware.GpuVramUsedGb}/{hardware.GpuVramTotalGb} " +
                         $"显存占用={hardware.GpuMemLoad} 显卡风扇={hardware.GpuFanRpm}RPM/{hardware.GpuFanPercent}% | " +
                         $"内存 {hardware.RamUsedGb}/{hardware.RamTotalGb}GB 占用={hardware.RamLoad} | " +
                         $"磁盘 读={hardware.DiskReadBytesPerSecond} 写={hardware.DiskWriteBytesPerSecond} | " +
                         $"网络 下行={hardware.NetDownBytesPerSecond} 上行={hardware.NetUpBytesPerSecond} | " +
                         $"风扇={hardware.FanRpm} 电池={hardware.BatteryPercent}% {hardware.BatteryStatus} | " +
                         $"外设电量={(hardware.PeripheralBatteries.Count == 0 ? "无" : string.Join("、", hardware.PeripheralBatteries.Select(b => $"{b.Name} {b.Percent}% ({b.Source})")))}");
            }

            _hardware.LogLastTimings();

            Log.Info($"[自检] 20 秒合计 CPU 开销：PerfBoard 自身 {totalSelfMs:F0} ms（平均单核 {totalSelfMs / 200:F2}%），" +
                     $"PresentMon {totalChildMs:F0} ms（平均单核 {totalChildMs / 200:F2}%）");

            Log.Info("自检结束，日志文件：" + Log.FilePath);
            _presentMon.Stop();
            Shutdown();
        }
    }
}
