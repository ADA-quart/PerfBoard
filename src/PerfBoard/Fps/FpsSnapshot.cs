using System;

namespace PerfBoard.Fps
{
    public sealed class FpsSnapshot
    {
        /// <summary>PresentMon 正在跑且已经收到过帧</summary>
        public bool Running;

        public string ProcessName = string.Empty;

        /// <summary>最近约 1 秒的帧率；游戏暂停或没数据时为 0</summary>
        public double CurrentFps;

        /// <summary>本次会话的平均帧率</summary>
        public double AverageFps;

        public double Low1Percent;
        public double Low01Percent;

        /// <summary>
        /// 最近约 1 秒的平均帧时间（毫秒）。
        /// 以前给的是「最后一帧」的帧时间 —— 单帧的值每帧都在跳，1 秒刷新一次的屏幕上看起来就是乱跳，
        /// 所以改成和帧率同一个窗口的平均值。
        /// </summary>
        public double AverageFrameTimeMs;

        public long TotalFrames;
        public double SessionSeconds;

        /// <summary>这个进程一共出现了几条交换链</summary>
        public int ChainCount;

        public string Error = string.Empty;
    }
}
