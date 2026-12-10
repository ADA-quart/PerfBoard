using System;
using System.Globalization;

namespace PerfBoard.Core
{
    internal static class Fmt
    {
        public const string Missing = "—";

        /// <summary>数值转字符串；没有数据时返回破折号而不是 0。</summary>
        public static string Num(float? value, int decimals = 0)
        {
            if (value == null || float.IsNaN(value.Value) || float.IsInfinity(value.Value)) return Missing;
            return value.Value.ToString("F" + decimals, CultureInfo.InvariantCulture);
        }

        public static string Num(double? value, int decimals = 0)
        {
            if (value == null || double.IsNaN(value.Value) || double.IsInfinity(value.Value)) return Missing;
            return value.Value.ToString("F" + decimals, CultureInfo.InvariantCulture);
        }

        /// <summary>字节/秒 转成 (数值, 单位)，自动在 B/KB/MB/GB 之间切换。</summary>
        public static (string Value, string Unit) Rate(double? bytesPerSecond)
        {
            if (bytesPerSecond == null || double.IsNaN(bytesPerSecond.Value) || bytesPerSecond.Value < 0)
            {
                return (Missing, string.Empty);
            }

            var v = bytesPerSecond.Value;
            if (v < 1024) return (v.ToString("F0", CultureInfo.InvariantCulture), "B/s");
            if (v < 1024 * 1024) return ((v / 1024).ToString("F1", CultureInfo.InvariantCulture), "KB/s");
            if (v < 1024.0 * 1024 * 1024) return ((v / 1024 / 1024).ToString("F1", CultureInfo.InvariantCulture), "MB/s");
            return ((v / 1024 / 1024 / 1024).ToString("F2", CultureInfo.InvariantCulture), "GB/s");
        }

        public static string Gigabytes(float? gb, int decimals = 1) =>
            gb == null ? Missing : gb.Value.ToString("F" + decimals, CultureInfo.InvariantCulture);

        public static double Clamp01(double v) => v < 0 ? 0 : v > 1 ? 1 : v;

        public static double Fraction(float? value, double max)
        {
            if (value == null || max <= 0) return 0;
            return Clamp01(value.Value / max);
        }

        /// <summary>把很长的硬件名缩短，避免撑破标题栏。</summary>
        public static string Shorten(string? text, int max = 34)
        {
            if (string.IsNullOrWhiteSpace(text)) return string.Empty;
            var s = text.Trim();
            return s.Length <= max ? s : s[..max];
        }
    }
}
