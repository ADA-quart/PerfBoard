using System;
using System.Diagnostics;
using PerfBoard.Core;

namespace PerfBoard.Autostart
{
    /// <summary>用计划任务实现开机自启：最高权限运行，不会弹 UAC。</summary>
    public static class AutostartManager
    {
        public static bool IsEnabled(string taskName) => Run($"/Query /TN \"{taskName}\"") == 0;

        public static bool Enable(string taskName, string exePath) =>
            Run($"/Create /TN \"{taskName}\" /TR \"\\\"{exePath}\\\"\" /SC ONLOGON /RL HIGHEST /F") == 0;

        public static bool Disable(string taskName) => Run($"/Delete /TN \"{taskName}\" /F") == 0;

        private static int Run(string arguments)
        {
            try
            {
                var psi = new ProcessStartInfo("schtasks.exe")
                {
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };
                psi.Arguments = arguments;

                using var process = Process.Start(psi);
                if (process == null) return -1;

                var stdout = process.StandardOutput.ReadToEnd();
                var stderr = process.StandardError.ReadToEnd();
                process.WaitForExit(10000);

                Log.Info($"schtasks {arguments} -> 退出码 {process.ExitCode}");
                if (stdout.Trim().Length > 0) Log.Info("schtasks 输出：" + stdout.Trim());
                if (stderr.Trim().Length > 0) Log.Warn("schtasks 错误：" + stderr.Trim());

                return process.ExitCode;
            }
            catch (Exception ex)
            {
                Log.Error("调用 schtasks 失败", ex);
                return -1;
            }
        }
    }
}
