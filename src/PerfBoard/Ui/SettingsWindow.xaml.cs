using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using PerfBoard.Autostart;
using PerfBoard.Core;
using PerfBoard.Sensors;

namespace PerfBoard.Ui
{
    public partial class SettingsWindow : Window
    {
        private readonly AppConfig _config;
        private readonly Action _onSaved;
        private readonly Func<IReadOnlyList<PeripheralBatteryReading>>? _peripherals;

        /// <summary>当前检测到的设备 → 类型下拉框，保存时按它写回配置。</summary>
        private readonly List<(string Name, ComboBox Box)> _peripheralRows = new();

        /// <summary>说明文字用的灰色，和 XAML 里那些 Foreground="#555" 一致。</summary>
        private static readonly System.Windows.Media.Brush Hint =
            new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x55, 0x55, 0x55));

        public SettingsWindow(AppConfig config, Action onSaved,
            Func<IReadOnlyList<PeripheralBatteryReading>>? peripherals = null)
        {
            InitializeComponent();
            _config = config;
            _onSaved = onSaved;
            _peripherals = peripherals;
            Load();
        }

        private void Load()
        {
            WhitelistBox.Text = string.Join(Environment.NewLine, _config.Whitelist);
            BlocklistBox.Text = string.Join(Environment.NewLine, _config.Blocklist);
            FallbackCheck.IsChecked = _config.EnableAutoFallback;
            ThresholdSlider.Value = _config.FallbackGpuLoadThreshold;
            ThresholdLabel.Text = $"{_config.FallbackGpuLoadThreshold:F0}%";
            ExcludeDroppedCheck.IsChecked = _config.ExcludeDroppedFrames;
            GraceBox.Text = _config.GraceSeconds.ToString();

            ShowFpsCheck.IsChecked = _config.ShowFps;
            ShowCpuCheck.IsChecked = _config.ShowCpu;
            ShowGpuCheck.IsChecked = _config.ShowGpu;
            ShowMemoryCheck.IsChecked = _config.ShowMemory;
            ShowDiskCheck.IsChecked = _config.ShowDisk;
            ShowNetworkCheck.IsChecked = _config.ShowNetwork;
            ShowFanBatteryCheck.IsChecked = _config.ShowFanBattery;
            ShowPeripheralsCheck.IsChecked = _config.ShowPeripherals;
            Read24GMouseCheck.IsChecked = _config.Read24GMouseBattery;
            PeripheralIgnoreBox.Text = string.Join(Environment.NewLine, _config.PeripheralIgnoreList);
            GHelperBoostCheck.IsChecked = _config.GHelperGameBoost;
            GHelperBoostOnUsbcCheck.IsChecked = _config.GHelperBoostOnUsbc;
            GHelperWhitelistOnlyCheck.IsChecked = _config.GHelperRequireWhitelist;
            GHelperAutoRestartCheck.IsChecked = _config.GHelperAutoRestart;
            GHelperDebounceBox.Text = _config.GHelperDebounceSeconds.ToString();

            BuildPeripheralRows();

            AutostartCheck.IsChecked = AutostartManager.IsEnabled(_config.AutostartTaskName);

            MonitorBox.Items.Clear();
            MonitorBox.Items.Add(new MonitorChoice("第一块非主屏（推荐）", "secondary"));
            MonitorBox.Items.Add(new MonitorChoice("主屏", "primary"));
            foreach (var monitor in Monitors.Enumerate())
            {
                MonitorBox.Items.Add(new MonitorChoice(monitor.ToString(), monitor.DeviceName));
            }

            var selected = MonitorBox.Items.Cast<MonitorChoice>()
                .FirstOrDefault(c => string.Equals(c.Value, _config.TargetMonitor, StringComparison.OrdinalIgnoreCase));
            MonitorBox.SelectedItem = selected ?? MonitorBox.Items[0];

            foreach (var item in RefreshBox.Items.Cast<System.Windows.Controls.ComboBoxItem>())
            {
                if (item.Tag is string tag && int.TryParse(tag, out var ms) && ms == _config.RefreshIntervalMs)
                {
                    RefreshBox.SelectedItem = item;
                    break;
                }
            }

            if (RefreshBox.SelectedItem == null) RefreshBox.SelectedIndex = 1;
        }

        private void ThresholdSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            ThresholdLabel.Text = $"{e.NewValue:F0}%";
        }

        /// <summary>
        /// 列出当前能读到的外设，每台一个类型下拉框。
        /// 列表来自最近一次采样，所以没连上的设备不会出现在这里——它们的类型覆盖原样保留。
        /// </summary>
        private void BuildPeripheralRows()
        {
            PeripheralBox.Children.Clear();
            _peripheralRows.Clear();

            var devices = _peripherals?.Invoke() ?? Array.Empty<PeripheralBatteryReading>();
            if (devices.Count == 0)
            {
                PeripheralBox.Children.Add(new TextBlock
                {
                    Text = "现在没有检测到能读电量的无线外设（蓝牙设备要连上才有读数）。",
                    Foreground = Hint,
                    TextWrapping = TextWrapping.Wrap
                });
                return;
            }

            foreach (var device in devices)
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };

                var name = new TextBlock
                {
                    Text = device.Name,
                    Width = 260,
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis
                };
                row.Children.Add(name);

                var box = new ComboBox { Width = 180, VerticalAlignment = VerticalAlignment.Center };
                box.Items.Add(new KindChoice("自动（按名称猜）", string.Empty));
                box.Items.Add(new KindChoice("键盘", "keyboard"));
                box.Items.Add(new KindChoice("鼠标", "mouse"));
                box.Items.Add(new KindChoice("头戴耳机", "headset-over"));
                box.Items.Add(new KindChoice("入耳耳机", "headset-earbud"));
                box.Items.Add(new KindChoice("手柄", "gamepad"));
                box.Items.Add(new KindChoice("手机", "phone"));
                box.Items.Add(new KindChoice("其他", "other"));

                // 选中已有的覆盖；没覆盖过就停在「自动」
                var current = DeviceKinds.OverrideOf(device.Name, _config.PeripheralKindOverrides) ?? string.Empty;
                box.SelectedItem = box.Items.Cast<KindChoice>()
                    .FirstOrDefault(c => string.Equals(c.Value, current, StringComparison.OrdinalIgnoreCase))
                                   ?? box.Items[0];

                row.Children.Add(box);
                PeripheralBox.Children.Add(row);
                _peripheralRows.Add((device.Name, box));
            }
        }

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            _config.Whitelist = SplitLines(WhitelistBox.Text);
            _config.Blocklist = SplitLines(BlocklistBox.Text);
            _config.EnableAutoFallback = FallbackCheck.IsChecked == true;
            _config.FallbackGpuLoadThreshold = ThresholdSlider.Value;
            _config.ExcludeDroppedFrames = ExcludeDroppedCheck.IsChecked == true;

            if (int.TryParse(GraceBox.Text, out var grace)) _config.GraceSeconds = grace;

            _config.ShowFps = ShowFpsCheck.IsChecked == true;
            _config.ShowCpu = ShowCpuCheck.IsChecked == true;
            _config.ShowGpu = ShowGpuCheck.IsChecked == true;
            _config.ShowMemory = ShowMemoryCheck.IsChecked == true;
            _config.ShowDisk = ShowDiskCheck.IsChecked == true;
            _config.ShowNetwork = ShowNetworkCheck.IsChecked == true;
            _config.ShowFanBattery = ShowFanBatteryCheck.IsChecked == true;
            _config.ShowPeripherals = ShowPeripheralsCheck.IsChecked == true;
            _config.Read24GMouseBattery = Read24GMouseCheck.IsChecked == true;
            _config.PeripheralIgnoreList = SplitLines(PeripheralIgnoreBox.Text);
            _config.GHelperGameBoost = GHelperBoostCheck.IsChecked == true;
            _config.GHelperBoostOnUsbc = GHelperBoostOnUsbcCheck.IsChecked == true;
            _config.GHelperRequireWhitelist = GHelperWhitelistOnlyCheck.IsChecked == true;
            _config.GHelperAutoRestart = GHelperAutoRestartCheck.IsChecked == true;
            if (int.TryParse(GHelperDebounceBox.Text.Trim(), out var debounce))
                _config.GHelperDebounceSeconds = debounce;

            // 外设类型覆盖：先把这台设备能命中的旧键删掉，再按选择重写，
            // 这样从「头戴耳机」改回「自动」时旧覆盖才会真正消失。
            foreach (var (name, box) in _peripheralRows)
            {
                foreach (var key in _config.PeripheralKindOverrides.Keys.ToList())
                {
                    if (name.Contains(key, StringComparison.OrdinalIgnoreCase) ||
                        key.Contains(name, StringComparison.OrdinalIgnoreCase))
                    {
                        _config.PeripheralKindOverrides.Remove(key);
                    }
                }

                if (box.SelectedItem is KindChoice kindChoice && kindChoice.Value.Length > 0)
                {
                    _config.PeripheralKindOverrides[name] = kindChoice.Value;
                }
            }

            if (MonitorBox.SelectedItem is MonitorChoice choice) _config.TargetMonitor = choice.Value;
            if (RefreshBox.SelectedItem is System.Windows.Controls.ComboBoxItem refreshItem &&
                refreshItem.Tag is string refreshTag &&
                int.TryParse(refreshTag, out var refreshMs))
            {
                _config.RefreshIntervalMs = refreshMs;
            }

            _config.Normalize();
            _config.Save();

            var exePath = System.Diagnostics.Process.GetCurrentProcess().MainModule?.FileName
                          ?? System.IO.Path.Combine(AppContext.BaseDirectory, "PerfBoard.exe");

            if (AutostartCheck.IsChecked == true)
            {
                AutostartManager.Enable(_config.AutostartTaskName, exePath);
            }
            else
            {
                AutostartManager.Disable(_config.AutostartTaskName);
            }

            _onSaved();
            Close();
        }

        private void Cancel_Click(object sender, RoutedEventArgs e) => Close();

        private static System.Collections.Generic.List<string> SplitLines(string text) =>
            text.Split(new[] { '\r', '\n', ',', ';' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(s => s.Trim())
                .Where(s => s.Length > 0)
                .ToList();

        private sealed class MonitorChoice
        {
            public MonitorChoice(string text, string value)
            {
                Text = text;
                Value = value;
            }

            public string Text { get; }
            public string Value { get; }

            public override string ToString() => Text;
        }

        /// <summary>类型下拉框的一项：显示中文，值是写进配置的类型名。</summary>
        private sealed class KindChoice
        {
            public KindChoice(string text, string value)
            {
                Text = text;
                Value = value;
            }

            public string Text { get; }
            public string Value { get; }

            public override string ToString() => Text;
        }
    }
}
