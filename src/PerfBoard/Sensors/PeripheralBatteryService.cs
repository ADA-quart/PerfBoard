using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using PerfBoard.Core;
// 不再 using 任何 Windows.Devices.* (WinRT)。实测 WinRT 蓝牙调用在后台线程上
// 反复同步阻塞 + 创建/释放 COM 对象会写坏 .NET 托管堆，导致随机 FailFast 崩溃
// （dump 实锤：崩在 BluetoothDevice.FromIdAsync 内部 / GC heap invalid）。

namespace PerfBoard.Sensors
{
    /// <summary>
    /// 读无线外设电量，三路纯 Win32 合并（不用任何 WinRT），覆盖 Windows「设置 → 蓝牙和设备」里能看到的设备：
    ///   1) PnP 属性 DEVPKEY_Bluetooth_Battery —— 主力，BLE 和经典蓝牙耳机（HFP）都走这里；
    ///   2) XInput —— 无线手柄（手柄不报 PnP 电量）；
    ///   3) YJX/EWEADN 公模 2.4G 接收器鼠标 —— 私有 HID 协议。
    ///
    /// 曾经还有第四路 GATT（WinRT）+ 用 WinRT 查蓝牙连接状态过滤断开设备，但 dump 实锤：
    /// 在后台线程反复同步阻塞 WinRT async / 创建释放 COM 对象会写坏 .NET 托管堆，
    /// 导致随机 FailFast 崩溃（exit 80131506 / ExecutionEngineException）。
    /// 现在改用纯 PnP 的 DEVPKEY_Device_IsConnected（cfgmgr32，GUID 83DA6326… pid 15）
    /// 判断设备是否真连着：既不碰 WinRT、不会崩，又能把断开后仍 present 的配对残留挡掉。
    ///
    /// 关键细节：
    /// - 一台物理设备在 Windows 里有多个 PnP 节点（根节点 + 各服务节点），按 instance id 里的
    ///   MAC 地址归并成一个读数，否则鼠标/耳机会重复显示好几条。
    /// - Windows 在设备断开后仍保留配对节点（present=True）和最后的电量值。所以实时读取和缓存
    ///   回退都要再过一道 IsConnected，否则一堆旧设备会一直挂在面板上。
    /// - PnP 电量属性偶发读不到（同一台设备连读两次，第二次可能为空），所以保留上次成功读到的
    ///   值做兜底，并标记「缓存」；缓存能否回退同样看 IsConnected（纯 cfgmgr32）。
    /// - 少数设备的 IsConnected 属性读不到，此时保守放行，不让兼容性问题把在用设备藏掉。
    /// - 2.4G 接收器鼠标、PS/2 键盘、USB 有线手柄没有标准电量接口，读不到是正常的，不是故障。
    ///
    /// 读外设比读传感器慢，主线程定期触发一次后台读取，结果缓存给每次采样用。
    /// </summary>
    public sealed class PeripheralBatteryService : IDisposable
    {
        private static readonly TimeSpan ReadInterval = TimeSpan.FromSeconds(4);
        /// <summary>设备插拔后允许的最短重读间隔：防止刚插入时 PnP 节点还没稳定，连续触发多次读取。</summary>
        private static readonly TimeSpan RefreshDebounce = TimeSpan.FromMilliseconds(700);

        // instance id 里的 MAC。注意服务节点形如 BTHENUM\{0000111E-...-00805F9B34FB}_VID&..._..._AABBCCDDEE01_C00000000，
        // 里面 UUID 尾段 00805F9B34FB 也是 12 位 hex，不能当 MAC。优先取 DEV_XXXX，否则取末尾 _XXXXXXXXXXXX_ 段。
        private static readonly Regex DevMacPattern = new(@"\\DEV_([0-9A-Fa-f]{12})", RegexOptions.Compiled);
        private static readonly Regex TailMacPattern = new(@"[&_]([0-9A-Fa-f]{12})(?:[&_]|$)", RegexOptions.Compiled);

        private readonly object _gate = new();
        private IReadOnlyList<string> _ignore = Array.Empty<string>();
        private IReadOnlyList<PeripheralBatteryReading> _cache = Array.Empty<PeripheralBatteryReading>();
        // MAC -> 上次成功读到的完整读数。PnP 属性偶发读空时整条回退，
        // 所以名字和类型也要留着，否则设备会突然变成一个没有名字的「蓝牙设备 xxxx」。
        private readonly Dictionary<string, PeripheralBatteryReading> _lastLevels = new();
        private readonly YjxBatteryReader _yjx = new();               // 2.4G 公模鼠标（仅空闲时低频查询）
        private PeripheralBatteryReading? _yjxCache;
        private long _yjxCacheAtMs;
        private int _yjxRunning;
        private int? _loggedYjxPercent;
        private long _lastYjxQueryMs = long.MinValue / 2;
        private long _lastMouseActiveMs = Environment.TickCount64;
        private int _cursorX, _cursorY;
        private bool _hasCursor;
        private DateTime _lastAttempt = DateTime.MinValue;
        private string _lastNodeSignature = string.Empty;
        private bool _logged;
        private bool _reading;

        /// <summary>鼠标至少这么久没动（光标没移动、鼠标键没按下）才允许发 2.4G 查询，避免打断正在传输的鼠标报告。</summary>
        private static readonly TimeSpan YjxIdleBeforeQuery = TimeSpan.FromSeconds(10);
        /// <summary>两次 2.4G 查询的最小间隔（低频）。</summary>
        private static readonly TimeSpan YjxQueryInterval = TimeSpan.FromSeconds(60);
        /// <summary>2.4G 缓存超过这么久没刷新过就不再显示，避免接收器拔掉后还挂着一台幽灵鼠标。</summary>
        private static readonly TimeSpan YjxCacheTtl = TimeSpan.FromMinutes(30);

        /// <summary>
        /// 是否读取 2.4G 鼠标（YJX/EWEADN 公模接收器）私有电量协议。
        /// 实测在鼠标活跃时查询会干扰接收器、产生损坏的鼠标报告（指针跳动 + 误右键），
        /// 所以只允许在鼠标空闲 10 秒之后、且两次查询间隔不少于 60 秒时才发一帧。
        /// </summary>
        public bool Read24GMouseBattery { get; set; } = true;

        /// <summary>
        /// 只返回缓存，绝不阻塞调用方（UI 线程）。到点了就后台启一次读取，读完后
        /// 由后台线程写回缓存，下一次 tick 自然就取到新值。外设读取首次约 0.6 秒，
        /// 绝不能让 UI 线程同步等它 —— 那会让副屏面板每几秒顿一下。
        ///
        /// 插拔的即时性：每 tick 都算一次「在线 PnP 节点 + 手柄槽位」的签名（纯 cfgmgr32，
        /// 毫秒级，不读任何属性）。签名一变立刻后台重读，不用等 4 秒常规周期。
        /// </summary>
        public IReadOnlyList<PeripheralBatteryReading> Read()
        {
            TrackMouseActivity();
            MaybeStartYjxQuery();

            var signature = NodeSignature();
            lock (_gate)
            {
                var changed = signature != _lastNodeSignature;
                var due = DateTime.Now - _lastAttempt >= (changed ? RefreshDebounce : ReadInterval);
                if (!_reading && due)
                {
                    _lastNodeSignature = signature;
                    _lastAttempt = DateTime.Now;
                    _reading = true;
                    // 火后不管：异常与日志都在后台任务里处理，这里不 Wait
                    _ = Task.Run(RefreshCache);
                }

                // 忽略名单在返回处过滤：设置里一改立刻生效（下次 tick），不用等后台重读，
                // 也不会污染缓存——把名字删掉后设备马上回来。
                if (_ignore.Count == 0) return _cache;
                return _cache.Where(b => !IsIgnored(b)).ToList();
            }
        }

        /// <summary>在 UI 线程的每次 tick 调用：光标移动或任一鼠标键按下都算“活跃”。</summary>
        private void TrackMouseActivity()
        {
            var now = Environment.TickCount64;
            if (GetCursorPos(out var p))
            {
                if (!_hasCursor || p.X != _cursorX || p.Y != _cursorY)
                {
                    _cursorX = p.X;
                    _cursorY = p.Y;
                    _hasCursor = true;
                    Interlocked.Exchange(ref _lastMouseActiveMs, now);
                }
            }

            foreach (var vk in MouseButtons)
            {
                if ((GetAsyncKeyState(vk) & 0x8000) != 0)
                {
                    Interlocked.Exchange(ref _lastMouseActiveMs, now);
                    break;
                }
            }
        }

        private static readonly int[] MouseButtons = { 0x01, 0x02, 0x04, 0x05, 0x06 };

        /// <summary>
        /// 只有“鼠标空闲 ≥10 秒”且“距上次查询 ≥60 秒”才在后台发一次 2.4G 电量查询。
        /// 鼠标在动的时候绝不查——那正是接收器同时转发鼠标报告、最容易把报告搅坏的时机。
        /// </summary>
        private void MaybeStartYjxQuery()
        {
            if (!Read24GMouseBattery)
            {
                lock (_gate) _yjxCache = null;
                return;
            }

            var now = Environment.TickCount64;
            if (now - Interlocked.Read(ref _lastMouseActiveMs) < (long)YjxIdleBeforeQuery.TotalMilliseconds) return;
            if (now - Interlocked.Read(ref _lastYjxQueryMs) < (long)YjxQueryInterval.TotalMilliseconds) return;
            if (Interlocked.CompareExchange(ref _yjxRunning, 1, 0) != 0) return;

            Interlocked.Exchange(ref _lastYjxQueryMs, now);
            _ = Task.Run(RefreshYjx);
        }

        /// <summary>后台查一次 2.4G 鼠标电量，结果放缓存；不阻塞主刷新。</summary>
        private void RefreshYjx()
        {
            try
            {
                foreach (var (name, percent, charging) in _yjx.Read())
                {
                    var reading = new PeripheralBatteryReading
                    {
                        Id = "yjx:" + name,
                        Name = name,
                        Percent = percent,
                        Charging = charging,
                        Source = "实时",
                        Kind = "mouse",
                        Via = "2.4G"
                    };
                    lock (_gate)
                    {
                        _yjxCache = reading;
                        _yjxCacheAtMs = Environment.TickCount64;
                    }
                    if (_loggedYjxPercent != percent)
                    {
                        _loggedYjxPercent = percent;
                        Log.Info($"外设电量：{name} {percent}%（空闲查询/2.4G）");
                    }
                    return;
                }
            }
            catch (Exception ex)
            {
                Log.Warn("外设电量 YJX 读取失败：" + ex.Message);
            }
            finally
            {
                Interlocked.Exchange(ref _yjxRunning, 0);
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Point
        {
            public int X;
            public int Y;
        }

        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(out Point point);

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);

        /// <summary>更新忽略名单（设备名 / MAC 片段，忽略大小写）。</summary>
        public void SetIgnoreList(IReadOnlyList<string>? ignore)
        {
            lock (_gate)
            {
                _ignore = (ignore?.Where(s => !string.IsNullOrWhiteSpace(s))
                                  .Select(s => s.Trim())
                                  .ToArray()) ?? Array.Empty<string>();
            }
        }

        /// <summary>设备名或 ID（MAC）命中任一忽略片段即为真。</summary>
        private bool IsIgnored(PeripheralBatteryReading reading)
        {
            foreach (var fragment in _ignore)
            {
                if (reading.Name.Contains(fragment, StringComparison.OrdinalIgnoreCase) ||
                    (!string.IsNullOrEmpty(reading.Id) &&
                     reading.Id.Contains(fragment, StringComparison.OrdinalIgnoreCase)))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// 设备在线状态的轻量签名：在线蓝牙节点 ID + 手柄槽位。节点插拔后立刻变化，
        /// 用来取代原来「按 MAC 问 WinRT 连接状态」的做法 —— 那次查询曾卡住 39 秒。
        /// </summary>
        private static string NodeSignature()
        {
            try
            {
                return string.Join("|", PnpBatteryReader.OnlineIds()) + "#" + GamepadSlotSignature();
            }
            catch
            {
                return string.Empty; // 枚举失败就当没变化，下一轮常规周期兜底
            }
        }

        private static string GamepadSlotSignature()
        {
            var slots = new List<int>();
            for (var i = 0; i < 4; i++)
            {
                if (GamepadBatteryReader.IsConnected(i)) slots.Add(i);
            }
            return string.Join(",", slots);
        }

        /// <summary>后台执行实际读取并更新缓存。整段都在线程池，不占 UI 线程。</summary>
        private void RefreshCache()
        {
            try
            {
                var watch = Stopwatch.StartNew();
                var fresh = ReadAsync();
                watch.Stop();

                lock (_gate)
                {
                    _cache = fresh;
                    _reading = false;
                }

                if (!_logged)
                {
                    _logged = true;
                    Log.Info(fresh.Count == 0
                        ? "外设电量：没有发现可读取电量的设备"
                        : "外设电量：" + string.Join("、", fresh.Select(
                            b => $"{b.Name} {(b.Percent == null ? "读不到电量" : b.Percent + "%")} ({b.Source}/{b.Via})")));
                }
                if (watch.Elapsed.TotalMilliseconds > 800)
                    Log.Warn($"外设电量读取耗时 {watch.Elapsed.TotalMilliseconds:F0}ms（后台，不影响界面）");
            }
            catch (Exception ex)
            {
                Log.Warn("外设电量读取失败：" + ex.Message);
                lock (_gate) { _reading = false; }
            }
        }

        private IReadOnlyList<PeripheralBatteryReading> ReadAsync()
        {
            var result = new Dictionary<string, PeripheralBatteryReading>(); // key = MAC 或设备名

            // 1) PnP 属性：BLE + 经典蓝牙耳机。
            //    只认当前能读到 DEVPKEY_Bluetooth_Battery 的 present 节点；
            //    不再用 WinRT 查连接状态——那条路会写坏托管堆导致随机闪退。
            try
            {
                foreach (var (name, percent, instanceId) in PnpBatteryReader.Read())
                {
                    var mac = MacOf(instanceId);
                    if (mac == null) continue;

                    var kind = KindOf(instanceId, name);
                    result[mac] = new PeripheralBatteryReading
                    {
                        Id = mac,
                        Name = CleanName(name),
                        Percent = percent,
                        Source = "实时",
                        Kind = kind,
                        Via = "PnP"
                    };
                    _lastLevels[mac] = result[mac];
                }
            }
            catch (Exception ex)
            {
                Log.Warn("外设电量 PnP 读取失败：" + ex.Message);
            }

            // 2) XInput：手柄。无线按四档估电量；插 USB-C 标「充电中」；蓝牙连的没数据也照样显示。
            try
            {
                foreach (var (index, percent, charging) in GamepadBatteryReader.Read())
                {
                    var key = "xinput" + index;
                    result[key] = new PeripheralBatteryReading
                    {
                        Id = key,
                        Name = $"手柄 {index + 1}",
                        Percent = percent,
                        Charging = charging,
                        Source = charging ? "充电中" : percent == null ? "无电量" : "实时",
                        Kind = "gamepad",
                        Via = "XInput"
                    };
                }
            }
            catch (Exception ex)
            {
                Log.Warn("外设电量 XInput 读取失败：" + ex.Message);
            }

            // 3) GATT 兜底已移除：那条路靠 WinRT (GattDeviceService)，实测会写坏托管堆导致随机闪退。
            //    PnP 属性 + XInput + 2.4G 三条纯 Win32 通路已覆盖本机全部设备。

            // 4) YJX/EWEADN 公模 2.4G 鼠标（如某款公模鼠标 / VID_A8A5:PID_2255）。
            //    这类设备不报 GATT、也没有 PnP 电量属性，只能走它的私有 HID 协议。
            //    协议来自 MIT 项目公开文档，本实现独立编写，无外部依赖。
            // 4) 2.4G 鼠标（YJX/EWEADN 公模）：绝不在这里同步查询 —— 实测鼠标正在
            //    上报时往同一接收器插厂商命令会搅坏鼠标报告（指针跳动 + 误右键）。
            //    只取 MaybeStartYjxQuery() 在鼠标空闲 10 秒后、至多 60 秒一次查到的缓存。
            if (Read24GMouseBattery)
            {
                PeripheralBatteryReading? cachedYjx;
                long cachedAt;
                lock (_gate)
                {
                    cachedYjx = _yjxCache;
                    cachedAt = _yjxCacheAtMs;
                }
                if (cachedYjx != null &&
                    Environment.TickCount64 - cachedAt <= (long)YjxCacheTtl.TotalMilliseconds &&
                    !result.Values.Any(r => r.Name == cachedYjx.Name))
                    result[cachedYjx.Id] = cachedYjx;
            }

            // 保留上次成功读到的值：PnP 属性偶发为空，但设备真连着时不能突然消失。
            // 关键：这里必须用「真连接」的 MAC，不能只看 present 节点 —— Windows 在设备
            // 断开后仍保留配对节点（present=True），只看 present 会把旧电量一直挂在水面上。
            // IsConnected 是纯 cfgmgr32 属性（GUID 83DA6326… pid 15），不碰 WinRT。
            var presentMacs = PnpBatteryReader.OnlineIds(connectedOnly: true)
                .Select(MacOf)
                .Where(m => m != null)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var (mac, last) in _lastLevels)
            {
                if (result.ContainsKey(mac)) continue;
                if (!presentMacs.Contains(mac)) continue;
                result[mac] = new PeripheralBatteryReading
                {
                    Id = mac,
                    Name = last.Name,
                    Percent = last.Percent,
                    Source = "缓存",
                    Kind = last.Kind,
                    Via = last.Via
                };
            }

            // 按「类型 → 名称 → 编号」排：同类设备挨在一起，同名设备靠编号分先后，
            // 顺序不随读取通路的变化而跳动。
            return result.Values
                .OrderBy(r => KindRank(r.Kind))
                .ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(r => r.Id, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        /// <summary>界面上的分组顺序：键鼠在前，耳机手柄其次，认不出类型的垫底。</summary>
        private static int KindRank(string kind) => kind switch
        {
            "keyboard" => 0,
            "mouse" => 1,
            "headset" => 2,
            "headset-over" => 2,
            "headset-earbud" => 2,
            "gamepad" => 3,
            "phone" => 4,
            "hid" => 5,
            _ => 6
        };

        private static string? MacOf(string instanceId)
        {
            var dev = DevMacPattern.Match(instanceId);
            if (dev.Success) return dev.Groups[1].Value.ToUpperInvariant();

            // 服务节点：取最后一个 12 位 hex 段（UUID 片段在 {...} 里，不会被 _..._ 模式匹配）
            var matches = TailMacPattern.Matches(instanceId);
            return matches.Count > 0 ? matches[matches.Count - 1].Groups[1].Value.ToUpperInvariant() : null;
        }

        /// <summary>去掉 Windows 给耳机加的「Hands-Free AG」「Avrcp 传输」等服务后缀。</summary>
        private static string CleanName(string name)
        {
            foreach (var suffix in new[] { " Hands-Free AG", " Hands-Free", " Avrcp 传输", " Stereo" })
                if (name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                    return name.Substring(0, name.Length - suffix.Length);
            return name;
        }

        /// <summary>
        /// 从名称 / 服务 UUID 猜设备类型，给 UI 选图标用。
        /// 名称关键词优先于服务 UUID：BLE 鼠标的服务节点里带 HID UUID（0x1812），
        /// 只看 UUID 会把鼠标判成「hid」，而它的名字里明明写着 mouse。
        /// 耳机只能猜到「是耳机」，头戴还是入耳靠下面那组关键词，认不出的留通用图标，
        /// 由用户在设置里手动指定。
        /// </summary>
        private static string KindOf(string instanceId, string name)
        {
            var n = name.ToLowerInvariant();

            if (n.Contains("keyboard") || n.Contains("键盘")) return "keyboard";
            if (n.Contains("mouse") || n.Contains("鼠标")) return "mouse";
            if (n.Contains("gamepad") || n.Contains("controller") || n.Contains("手柄")) return "gamepad";

            if (HeadsetHint(n) is { } headset) return headset;

            if (n.Contains("phone") || n.Contains("panty") || n.Contains("手机")) return "phone";

            var id = instanceId.ToLowerInvariant();
            if (id.Contains("0000111e") || id.Contains("0000110b") || id.Contains("0000110c")) return "headset";
            if (id.Contains("00001812")) return "hid";
            return "other";
        }

        /// <summary>
        /// 耳机细分：入耳式 / 头戴式 / 只知道是耳机。关键词只是默认值，认不出的返回 null，
        /// 交给用户在设置里选（config 的 PeripheralKindOverrides 优先于这里）。
        /// </summary>
        private static string? HeadsetHint(string lowerName)
        {
            foreach (var hint in EarbudHints)
                if (lowerName.Contains(hint)) return "headset-earbud";

            foreach (var hint in OverEarHints)
                if (lowerName.Contains(hint)) return "headset-over";

            foreach (var hint in GenericHeadsetHints)
                if (lowerName.Contains(hint)) return "headset";

            return null;
        }

        private static readonly string[] EarbudHints =
        {
            "earbud", "ear bud", "tws", "airpods", "buds", "freebuds", "入耳"
        };

        private static readonly string[] OverEarHints =
        {
            "头戴", "headphone", "arctis", "kraken", "crusher", "cloud ii", "g pro x", "wh-1000", "wh-900"
        };

        private static readonly string[] GenericHeadsetHints =
        {
            "headset", "耳机", "audio", "soundbar"
        };

        public void Dispose()
        {
            _yjx.Dispose();
        }
    }
}
