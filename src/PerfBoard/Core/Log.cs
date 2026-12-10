using System;
using System.IO;
using System.Linq;

namespace PerfBoard.Core
{
    internal static class Log
    {
        private static readonly object Sync = new();
        private static string _file = string.Empty;
        private static string _directory = string.Empty;

        public static string FilePath => _file;
        public static string Directory => _directory;

        public static void Init(string? directory = null)
        {
            _directory = directory ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "PerfBoard", "logs");
            try
            {
                System.IO.Directory.CreateDirectory(_directory);
                _file = Path.Combine(_directory, $"perfboard-{DateTime.Now:yyyyMMdd}.log");
                Trim();
            }
            catch
            {
                _file = string.Empty;
            }
            Info("==== PerfBoard 启动 ====");
        }

        public static void Info(string message) => Write("INFO", message);

        public static void Warn(string message) => Write("WARN", message);

        public static void Error(string message, Exception? ex = null)
        {
            Write("ERROR", ex == null ? message : message + " | " + ex);
        }

        private static void Write(string level, string message)
        {
            if (string.IsNullOrEmpty(_file)) return;
            var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {message}";
            try
            {
                lock (Sync)
                {
                    File.AppendAllText(_file, line + Environment.NewLine);
                }
            }
            catch
            {
                // 日志写不进去也不能影响主程序
            }
        }

        private static void Trim()
        {
            try
            {
                var files = System.IO.Directory.GetFiles(_directory, "perfboard-*.log")
                    .OrderByDescending(f => f)
                    .Skip(7)
                    .ToList();
                foreach (var f in files)
                {
                    File.Delete(f);
                }
            }
            catch
            {
                // 忽略
            }
        }
    }
}
