namespace PerfBoard.Game
{
    /// <summary>
    /// 预览器自带的 DetectionResult，字段和主程序里的一模一样。
    /// 这样 ViewModels.cs 可以原样链接过来，不用为了预览去改主程序。
    /// </summary>
    public sealed class DetectionResult
    {
        public string ProcessName = string.Empty;
        public int ProcessId;
        public string Source = string.Empty;
        public string WindowTitle = string.Empty;
    }
}
