using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using PerfBoard.Autostart;
using PerfBoard.Core;
using PerfBoard.Game;

namespace PerfBoard.Tray
{
    public sealed class TrayController : IDisposable
    {
        private readonly AppConfig _config;
        private readonly Action<bool> _onSetVisible;
        private readonly Action _onOpenSettings;
        private readonly Action<string> _onRemember;
        private readonly Action<string> _onStyle;
        private readonly Action _onScreenshot;
        private readonly Action _onExit;

        private readonly NotifyIcon _icon;
        private readonly ContextMenuStrip _menu;
        private readonly ToolStripMenuItem _toggleItem;
        private readonly ToolStripMenuItem _rememberItem;
        private readonly ToolStripMenuItem _autostartItem;
        private readonly List<(string Key, ToolStripMenuItem Item)> _styleItems = new();

        private string _rememberCandidate = string.Empty;
        private bool _visible;

        public TrayController(
            AppConfig config,
            Action<bool> onSetVisible,
            Action onOpenSettings,
            Action<string> onRemember,
            Action<string> onStyle,
            Action onScreenshot,
            Action onExit)
        {
            _config = config;
            _onSetVisible = onSetVisible;
            _onOpenSettings = onOpenSettings;
            _onRemember = onRemember;
            _onStyle = onStyle;
            _onScreenshot = onScreenshot;
            _onExit = onExit;

            // 点这一项 = 把副屏面板关掉/重新打开。关掉之后即使检测到游戏也不再显示，
            // 不用退出整个程序（程序继续在后台跑，托盘图标还在）。
            _toggleItem = new ToolStripMenuItem("显示副屏", null, (_, _) => _onSetVisible(!_visible));
            _rememberItem = new ToolStripMenuItem("把当前游戏加入白名单", null, (_, _) => Remember())
            {
                Enabled = false
            };
            _autostartItem = new ToolStripMenuItem("开机自启", null, (_, _) => ToggleAutostart());

            var styleMenu = new ToolStripMenuItem("面板风格");
            foreach (var (key, name) in new[]
                     {
                         ("gauge", "机舱仪表"),
                         ("terminal", "终端字符"),
                         ("card", "卡片")
                     })
            {
                var item = new ToolStripMenuItem(name) { Tag = key };
                item.Click += (_, _) =>
                {
                    _onStyle(key);
                    RefreshStyleChecks();
                };
                styleMenu.DropDownItems.Add(item);
                _styleItems.Add((key, item));
            }

            _menu = new ContextMenuStrip();
            _menu.Items.Add(_toggleItem);
            _menu.Items.Add(_rememberItem);
            _menu.Items.Add(new ToolStripSeparator());
            _menu.Items.Add(styleMenu);
            _menu.Items.Add(_autostartItem);
            _menu.Items.Add(new ToolStripMenuItem("截图保存到桌面", null, (_, _) => _onScreenshot()));
            _menu.Items.Add(new ToolStripMenuItem("设置…", null, (_, _) => _onOpenSettings()));
            _menu.Items.Add(new ToolStripMenuItem("打开日志文件夹", null, (_, _) => OpenLogFolder()));
            _menu.Items.Add(new ToolStripSeparator());
            _menu.Items.Add(new ToolStripMenuItem("退出", null, (_, _) => _onExit()));
            _menu.Opening += (_, _) =>
            {
                RefreshAutostartState();
                RefreshStyleChecks();
            };

            _icon = new NotifyIcon
            {
                Icon = CreateIcon(),
                Text = "PerfBoard 副屏性能面板",
                Visible = true,
                ContextMenuStrip = _menu
            };

            _icon.DoubleClick += (_, _) => _onOpenSettings();
            RefreshAutostartState();
        }

        public void UpdateState(DetectionResult? game, bool visible)
        {
            _visible = visible;
            _toggleItem.Text = visible ? "关闭副屏面板" : "显示副屏面板";

            if (game != null && game.Source == "自动识别")
            {
                _rememberCandidate = game.ProcessName;
                _rememberItem.Enabled = true;
                _rememberItem.Text = $"把 {game.ProcessName} 加入白名单";
            }
            else
            {
                _rememberCandidate = string.Empty;
                _rememberItem.Enabled = false;
                _rememberItem.Text = "把当前游戏加入白名单";
            }
        }

        public void RefreshAutostartState()
        {
            try
            {
                _autostartItem.Checked = AutostartManager.IsEnabled(_config.AutostartTaskName);
            }
            catch
            {
                _autostartItem.Checked = false;
            }
        }

        private void RefreshStyleChecks()
        {
            foreach (var (key, item) in _styleItems)
            {
                item.Checked = string.Equals(key, _config.Style, StringComparison.OrdinalIgnoreCase);
            }
        }

        private void Remember()
        {
            if (_rememberCandidate.Length == 0) return;
            _onRemember(_rememberCandidate);
        }

        private void ToggleAutostart()
        {
            var exePath = System.Diagnostics.Process.GetCurrentProcess().MainModule?.FileName
                          ?? System.IO.Path.Combine(AppContext.BaseDirectory, "PerfBoard.exe");

            bool ok;
            if (_autostartItem.Checked)
            {
                ok = AutostartManager.Disable(_config.AutostartTaskName);
            }
            else
            {
                ok = AutostartManager.Enable(_config.AutostartTaskName, exePath);
            }

            RefreshAutostartState();

            _icon.BalloonTipTitle = "PerfBoard";
            _icon.BalloonTipText = ok
                ? (_autostartItem.Checked ? "已开启开机自启" : "已关闭开机自启")
                : "设置开机自启失败，详情看日志";
            _icon.ShowBalloonTip(3000);
        }

        /// <summary>弹出托盘气泡提示。</summary>
        public void Notify(string title, string text)
        {
            try
            {
                _icon.BalloonTipTitle = title;
                _icon.BalloonTipText = text;
                _icon.ShowBalloonTip(3000);
            }
            catch
            {
                // 提示失败无所谓，日志里已经有了
            }
        }

        private static void OpenLogFolder()
        {
            try
            {
                System.IO.Directory.CreateDirectory(Log.Directory);
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = Log.Directory,
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                Log.Error("打开日志文件夹失败", ex);
            }
        }

        private static Icon CreateIcon()
        {
            using var bitmap = new Bitmap(32, 32);
            using (var g = Graphics.FromImage(bitmap))
            {
                g.Clear(Color.Transparent);
                using var background = new SolidBrush(Color.FromArgb(255, 17, 22, 34));
                g.FillRectangle(background, 2, 2, 28, 28);

                using var green = new SolidBrush(Color.FromArgb(255, 74, 222, 128));
                using var blue = new SolidBrush(Color.FromArgb(255, 56, 189, 248));
                using var violet = new SolidBrush(Color.FromArgb(255, 167, 139, 250));
                g.FillRectangle(green, 6, 18, 5, 8);
                g.FillRectangle(blue, 13, 12, 5, 14);
                g.FillRectangle(violet, 20, 7, 5, 19);
            }

            return Icon.FromHandle(bitmap.GetHicon());
        }

        public void Dispose()
        {
            _icon.Visible = false;
            _icon.Dispose();
            _menu.Dispose();
        }
    }
}
