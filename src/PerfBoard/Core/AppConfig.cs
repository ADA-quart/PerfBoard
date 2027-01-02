using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace PerfBoard.Core
{
    public sealed class AppConfig
    {
        /// <summary>副屏选择：secondary=第一块非主屏，primary=主屏，数字=第几块屏(0起)，或直接写设备名如 \\.\DISPLAY2</summary>
        public string TargetMonitor { get; set; } = "secondary";

        /// <summary>界面刷新间隔（毫秒）</summary>
        public int RefreshIntervalMs { get; set; } = 1000;

        /// <summary>游戏进程白名单（不带 .exe 也能匹配）</summary>
        public List<string> Whitelist { get; set; } = new();

        /// <summary>白名单没命中时，是否把"占满主屏且显卡高负载"的程序当成游戏</summary>
        public bool EnableAutoFallback { get; set; } = true;

        /// <summary>自动兜底要求的显卡占用率（%）</summary>
        public double FallbackGpuLoadThreshold { get; set; } = 40;

        /// <summary>游戏进程消失后，副屏窗口保留多少秒再关闭</summary>
        public int GraceSeconds { get; set; } = 3;

        /// <summary>自动兜底时忽略的进程</summary>
        public List<string> Blocklist { get; set; } = new();

        /// <summary>是否剔除被丢弃的帧（只统计真正显示出来的帧）</summary>
        public bool ExcludeDroppedFrames { get; set; } = true;

        public bool ShowFps { get; set; } = true;
        public bool ShowCpu { get; set; } = true;
        public bool ShowGpu { get; set; } = true;
        public bool ShowMemory { get; set; } = true;
        public bool ShowDisk { get; set; } = true;
        public bool ShowNetwork { get; set; } = true;
        public bool ShowFanBattery { get; set; } = true;

        /// <summary>是否显示无线外设（蓝牙鼠标/键盘/耳机/手柄）的电量</summary>
        public bool ShowPeripherals { get; set; } = true;

        /// <summary>
        /// 是否轮询 2.4G 鼠标（YJX/EWEADN 公模接收器）的私有电量协议。
        /// 默认关闭：实测该查询会干扰接收器固件，导致同一时刻鼠标发出损坏的 HID 报告
        /// （表现为指针突然跳动 + 误触右键，inputwatch 抓到 R_DOWN 与 2056px 位移同一报告）。
        /// 仅在用户明确愿意承担该风险时开启。
        /// </summary>
        public bool Read24GMouseBattery { get; set; }

        /// <summary>
        /// 外设忽略名单：设备名或 MAC 的片段，命中的设备不显示电量。
        /// 自动过滤（IsConnected）已能挡掉绝大多数断开的残留，但个别设备的连接属性读不到时
        /// 可能仍挂在面板上；这里让用户可以手动把不想看的那一两台藏掉。
        /// 按子串、忽略大小写匹配，写一部分名字即可，和类型覆盖的口径一致。
        /// </summary>
        public List<string> PeripheralIgnoreList { get; set; } = new();

        /// <summary>
        /// 检测到游戏时是否自动让 G-Helper 切模式，退出后恢复基线。
        /// 基线：电池/PD=静音，圆口=平衡；游戏：电池=静音，PD=平衡，圆口=增强。
        /// 需要 G-Helper 正在运行且没改掉默认热键。默认关，设置里勾上才生效。
        /// </summary>
        public bool GHelperGameBoost { get; set; }

        /// <summary>
        /// PD / USB-C 充电时，游戏联动是否也切到增强。默认关：PD 供电能力有限，
        /// 游戏继续留在 G-Helper 给 USB-C 设定的基线（用户配置为平衡），避免一进游戏就冲功耗墙。
        /// </summary>
        public bool GHelperBoostOnUsbc { get; set; }

        /// <summary>G-Helper 联动的防抖秒数：游戏状态稳定超过这么久才切模式，避免窗口切换时来回跳。</summary>
        public int GHelperDebounceSeconds { get; set; } = 3;

        /// <summary>
        /// 联动只认白名单游戏（推荐开着）。自动识别靠"占满屏+显卡高负载"猜，全屏看视频会误判，
        /// 那种误判最多让副屏弹出来，不该拿去切性能模式。
        /// </summary>
        public bool GHelperRequireWhitelist { get; set; } = true;

        /// <summary>
        /// G-Helper 意外退出时是否自动拉起。仅当确实需要切换模式、且进程不在时尝试；
        /// 带冷却避免反复重启。默认开——G-Helper 掉了以后热键会丢进虚空，联动等于失效。
        /// </summary>
        public bool GHelperAutoRestart { get; set; } = true;

        /// <summary>
        /// 外设类型覆盖：设备名 → 类型（keyboard / mouse / headset-over / headset-earbud / gamepad / phone / other）。
        /// 后端只能从名称猜，耳机尤其猜不准；这里指定的类型优先于后端的猜测。
        /// 键先精确匹配，对不上再按「最长的子串」匹配，所以写一部分名字也行。
        /// </summary>
        public Dictionary<string, string> PeripheralKindOverrides { get; set; } = new();

        /// <summary>面板风格：gauge=机舱仪表，terminal=终端字符，card=卡片</summary>
        public string Style { get; set; } = "gauge";

        /// <summary>调试用：把舞台底色刷成白色。面板本身是纯黑底，黑边看不出来；白底能一眼看出窗口有没有铺满屏幕。</summary>
        public bool DebugWhiteBackground { get; set; }

        public string AutostartTaskName { get; set; } = "PerfBoard";

        private static readonly JsonSerializerOptions ReadOptions = new()
        {
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true
        };

        private static readonly JsonSerializerOptions WriteOptions = new()
        {
            WriteIndented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        public static string DefaultPath =>
            Path.Combine(AppContext.BaseDirectory, "config.json");

        public static AppConfig Load(string? path = null)
        {
            path ??= DefaultPath;
            AppConfig config;
            try
            {
                if (File.Exists(path))
                {
                    var json = File.ReadAllText(path);
                    config = JsonSerializer.Deserialize<AppConfig>(json, ReadOptions) ?? new AppConfig();
                }
                else
                {
                    config = new AppConfig();
                }
            }
            catch (Exception ex)
            {
                Log.Error($"读取配置失败，使用默认配置：{path}", ex);
                config = new AppConfig();
            }

            config.Normalize();
            return config;
        }

        public void Save(string? path = null)
        {
            path ??= DefaultPath;
            try
            {
                File.WriteAllText(path, JsonSerializer.Serialize(this, WriteOptions));
            }
            catch (Exception ex)
            {
                Log.Error($"保存配置失败：{path}", ex);
            }
        }

        /// <summary>外设类型覆盖里允许出现的类型。写错的值直接丢掉，免得界面拿到一个不认识的图标。</summary>
        public static readonly string[] KnownPeripheralKinds =
        {
            "keyboard", "mouse", "headset-over", "headset-earbud", "gamepad", "phone", "other"
        };

        public void Normalize()
        {
            Whitelist = Whitelist
                .Select(NormalizeProcessName)
                .Where(s => s.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            Blocklist = Blocklist
                .Select(NormalizeProcessName)
                .Where(s => s.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            PeripheralIgnoreList ??= new List<string>();
            PeripheralIgnoreList = PeripheralIgnoreList
                .Select(s => s.Trim())
                .Where(s => s.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (Whitelist.Count == 0)
            {
                Whitelist.AddRange(new[]
                {
                    "ZenlessZoneZero",
                    "aces",
                    "aces_BE",
                    "YuanShen",
                    "GenshinImpact",
                    "StarRail",
                    "WutheringWaves",
                    "b1-Win64-Shipping"
                });
            }

            if (Blocklist.Count == 0)
            {
                Blocklist.AddRange(new[]
                {
                    "explorer", "PerfBoard", "dwm", "SearchHost", "StartMenuExperienceHost",
                    "ShellExperienceHost", "TextInputHost", "ApplicationFrameHost",
                    "chrome", "msedge", "firefox", "QQ", "WeChat", "Weixin",
                    "steam", "steamwebhelper", "EpicGamesLauncher", "HoYoPlay",
                    "Gaijin.Launcher", "obs64", "WindowsTerminal", "cmd", "powershell"
                });
            }

            // G-Helper 联动防抖：0~30 秒，太短会来回跳，太长切模式没意义
            GHelperDebounceSeconds = Math.Clamp(GHelperDebounceSeconds, 0, 30);

            // 类型覆盖：键和值都整理一遍，认不出的类型丢弃；同名键去重，免得保存时抛异常
            PeripheralKindOverrides ??= new Dictionary<string, string>();
            PeripheralKindOverrides = PeripheralKindOverrides
                .Where(pair => !string.IsNullOrWhiteSpace(pair.Key)
                               && KnownPeripheralKinds.Contains(pair.Value, StringComparer.OrdinalIgnoreCase))
                .GroupBy(pair => pair.Key.Trim(), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key,
                    group => group.First().Value.Trim().ToLowerInvariant(),
                    StringComparer.OrdinalIgnoreCase);

            if (RefreshIntervalMs < 250) RefreshIntervalMs = 250;
            if (RefreshIntervalMs > 5000) RefreshIntervalMs = 5000;
            if (GraceSeconds < 0) GraceSeconds = 0;
            if (FallbackGpuLoadThreshold < 0) FallbackGpuLoadThreshold = 0;
            if (FallbackGpuLoadThreshold > 100) FallbackGpuLoadThreshold = 100;
            if (string.IsNullOrWhiteSpace(AutostartTaskName)) AutostartTaskName = "PerfBoard";
            if (string.IsNullOrWhiteSpace(TargetMonitor)) TargetMonitor = "secondary";
            if (Style is not ("gauge" or "terminal" or "card")) Style = "gauge";
        }

        /// <summary>去掉 .exe 后缀并转小写，和 PresentMon / 进程名的比较口径保持一致</summary>
        public static string NormalizeProcessName(string name)
        {
            var s = name.Trim();
            if (s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                s = s[..^4];
            }
            return s.ToLowerInvariant();
        }
    }
}
