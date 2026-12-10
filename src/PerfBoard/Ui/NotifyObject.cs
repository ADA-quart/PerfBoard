using System.ComponentModel;

namespace PerfBoard.Ui
{
    /// <summary>
    /// 仪表盘每秒整体刷新一次，所以不做逐属性通知，
    /// 直接用空属性名告诉 WPF"所有绑定都重新取值"。
    /// </summary>
    public abstract class NotifyObject : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;

        public void Refresh()
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
        }
    }
}
