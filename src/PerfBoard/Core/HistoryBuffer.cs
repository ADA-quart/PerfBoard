using System;

namespace PerfBoard.Core
{
    /// <summary>固定长度的历史数据环形缓冲，用于画曲线。</summary>
    public sealed class HistoryBuffer
    {
        private readonly double[] _data;
        private int _head;
        private int _count;

        public HistoryBuffer(int capacity)
        {
            _data = new double[Math.Max(2, capacity)];
        }

        public int Count => _count;

        public void Push(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value)) return;
            _data[_head] = value;
            _head = (_head + 1) % _data.Length;
            if (_count < _data.Length) _count++;
        }

        public void Clear()
        {
            _head = 0;
            _count = 0;
        }

        /// <summary>按时间先后顺序返回一份拷贝（每次都是新数组，方便 WPF 绑定刷新）。</summary>
        public double[] Snapshot()
        {
            var result = new double[_count];
            var start = (_head - _count + _data.Length) % _data.Length;
            for (var i = 0; i < _count; i++)
            {
                result[i] = _data[(start + i) % _data.Length];
            }
            return result;
        }
    }
}
