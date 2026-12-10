using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Devices.Enumeration;
using Windows.Storage.Streams;
using PerfBoard.Core;

namespace PerfBoard.Sensors
{
    /// <summary>
    /// 读无线外设电量，三路合并，覆盖 Windows「设置 → 蓝牙和设备」里能看到的那些设备：
    ///   1) PnP 属性 DEVPKEY_Bluetooth_Battery —— 主力，BLE 和经典蓝牙耳机（HFP）都走这里；
    ///   2) XInput —— 无线手柄（手柄不报 PnP 电量）；
    ///   3) GATT 电池服务 0x180F —— 兜底，补 PnP 偶尔读不到的 BLE 设备。
    ///
    /// 老版本只读 GATT，漏掉了所有经典蓝牙耳机（实测 Example Buds 在 Windows 设置里显示 100%，
    /// 但 GATT 里根本没有它）。参考开源实现 HeyOkay/HaloBattery (MIT) 改成三路。
    ///
    /// 关键细节：
    /// - 一台物理设备在 Windows 里有多个 PnP 节点（根节点 + 各服务节点），按 instance id 里的
    ///   MAC 地址归并成一个读数，否则鼠标/耳机会重复显示好几条。
    /// - PnP 电量属性偶发读不到（同一台设备连读两次，第二次可能为空），所以保留上次成功读到的
    ///   值做兜底，并标记「缓存」。
    /// - 断开的设备不显示：GATT 和 PnP 都可能残留上次连接的旧值，而且 BLE 设备即使关机
    ///   仍会保留 present 节点（AlwaysShowDeviceAsConnected）。必须再用 WinRT 的
    ///   ConnectionStatus 过滤；但要在后台做，且开 GATT 服务前先验证，避免断开节点卡 39 秒。
    /// - 2.4G 接收器鼠标、PS/2 键盘、USB 有线手柄没有标准电量接口，读不到是正常的，不是故障。
    ///
    /// 读外设比读传感器慢，主线程每 15 秒触发一次，结果缓存给每次采样用。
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
        private IReadOnlyList<PeripheralBatteryReading> _cache = Array.Empty<PeripheralBatteryReading>();
        // MAC -> 上次成功读到的完整读数。PnP 属性偶发读空时整条回退，
        // 所以名字和类型也要留着，否则设备会突然变成一个没有名字的「蓝牙设备 xxxx」。
        private readonly Dictionary<string, PeripheralBatteryReading> _lastLevels = new();
        private readonly YjxBatteryReader _yjx = new();               // 2.4G 公模鼠标
        private DateTime _lastAttempt = DateTime.MinValue;
        private string _lastNodeSignature = string.Empty;
        private bool _logged;
        private bool _reading;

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
                return _cache;
            }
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

        /// <summary>
        /// 真正"连着"的蓝牙设备 MAC。PnP 的 present 节点不可靠：BLE 设备配对后
        /// 即使关机/断开，Windows 也会保留 present 节点（AlwaysShowDeviceAsConnected），
        /// 还留着上次电量。这里用 WinRT 的连接状态过滤，实测未连接的
        /// F01-keyboard / BT5.2Mouse / MOONDROP Pudding 都会被排除。
        /// 只在后台读取线程调用，不占 UI 线程；实测约 0.2~0.4 秒。
        /// </summary>
        private static HashSet<string> ConnectedBluetoothMacs()
        {
            var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            try
            {
                foreach (var info in DeviceInformation.FindAllAsync(BluetoothDevice.GetDeviceSelector())
                             .GetAwaiter().GetResult())
                {
                    try
                    {
                        using var device = BluetoothDevice.FromIdAsync(info.Id).GetAwaiter().GetResult();
                        if (device?.ConnectionStatus == BluetoothConnectionStatus.Connected)
                            result.Add(device.BluetoothAddress.ToString("X12"));
                    }
                    catch
                    {
                        // 单个设备查不到就跳过，不能让一台异常设备毁掉整轮读取
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Warn("查询经典蓝牙连接状态失败：" + ex.Message);
            }

            try
            {
                foreach (var info in DeviceInformation.FindAllAsync(BluetoothLEDevice.GetDeviceSelector())
                             .GetAwaiter().GetResult())
                {
                    try
                    {
                        using var device = BluetoothLEDevice.FromIdAsync(info.Id).GetAwaiter().GetResult();
                        if (device?.ConnectionStatus == BluetoothConnectionStatus.Connected)
                            result.Add(device.BluetoothAddress.ToString("X12"));
                    }
                    catch
                    {
                        // 同上
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Warn("查询 BLE 连接状态失败：" + ex.Message);
            }

            return result;
        }

        /// <summary>
        /// 打开 GATT 服务前先验连接状态。GattDeviceService.FromIdAsync 在设备已断开时
        /// 会卡到 39 秒（实测），必须先确认设备在线，别让它去碰残留节点。
        /// </summary>
        private static bool IsBleDeviceConnected(string deviceId)
        {
            try
            {
                using var device = BluetoothLEDevice.FromIdAsync(deviceId).GetAwaiter().GetResult();
                return device?.ConnectionStatus == BluetoothConnectionStatus.Connected;
            }
            catch
            {
                return false;
            }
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
            var connected = ConnectedBluetoothMacs();

            // 1) PnP 属性：BLE + 经典蓝牙耳机
            try
            {
                foreach (var (name, percent, instanceId) in PnpBatteryReader.Read())
                {
                    var mac = MacOf(instanceId);
                    if (mac == null) continue;

                    // present 节点不等于真的连着：BLE 设备配对后即使关机也会留在设备树里，
                    // 电量还是上次的值。必须用 WinRT 连接状态再过一遍。
                    if (!connected.Contains(mac)) continue;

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

            // 3) GATT 兜底：PnP 没读到、但确实暴露电池服务的 BLE 设备
            try
            {
                foreach (var reading in ReadGatt())
                {
                    var key = "gatt:" + reading.Name;
                    if (result.Values.Any(r => r.Name == reading.Name)) continue; // PnP 已覆盖，不重复
                    reading.Id = key;
                    result[key] = reading;
                }
            }
            catch (Exception ex)
            {
                Log.Warn("外设电量 GATT 读取失败：" + ex.Message);
            }

            // 4) YJX/EWEADN 公模 2.4G 鼠标（如某款公模鼠标 / VID_A8A5:PID_2255）。
            //    这类设备不报 GATT、也没有 PnP 电量属性，只能走它的私有 HID 协议。
            //    协议来自 MIT 项目公开文档，本实现独立编写，无外部依赖。
            try
            {
                foreach (var (name, percent, charging) in _yjx.Read())
                {
                    if (result.Values.Any(r => r.Name == name)) continue;
                    result["yjx:" + name] = new PeripheralBatteryReading
                    {
                        Id = "yjx:" + name,
                        Name = name,
                        Percent = percent,
                        Source = "实时",
                        Kind = "mouse",
                        Via = "2.4G"
                    };
                }
            }
            catch (Exception ex)
            {
                Log.Warn("外设电量 YJX 读取失败：" + ex.Message);
            }

            // 保留上次成功读到的值：PnP 属性偶发为空，但设备还在线时不能突然消失。
            // 名字、类型、通路都沿用上次的，界面上才认得出是哪台设备。
            // 在线判断用 WinRT 的真实连接状态（后台线程里查，约 0.2~0.4 秒）。
            // 只看 PnP present 节点会让已断开的 BLE 设备赖着不走；
            // 直接对断开节点开 GATT 服务又会卡 39 秒，所以这里先验连接、再开服务。
            foreach (var (mac, last) in _lastLevels)
            {
                if (result.ContainsKey(mac)) continue;
                if (!connected.Contains(mac)) continue;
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

        /// <summary>PnP 电量属性偶发读不到时的兜底通路：标准 GATT 电池服务。</summary>
        private static List<PeripheralBatteryReading> ReadGatt()
        {
            var result = new List<PeripheralBatteryReading>();
            var selector = GattDeviceService.GetDeviceSelectorFromUuid(GattServiceUuids.Battery);
            var infos = DeviceInformation.FindAllAsync(selector).GetAwaiter().GetResult();

            foreach (var info in infos)
            {
                GattDeviceService? service = null;
                try
                {
                    // 断开的 GATT 节点上 FromIdAsync 会卡到 39 秒，先验连接状态。
                    if (!IsBleDeviceConnected(info.Id)) continue;

                    service = GattDeviceService.FromIdAsync(info.Id).GetAwaiter().GetResult();
                    if (service == null) continue;

                    var level = service.GetAllCharacteristics()
                        .FirstOrDefault(c => c.Uuid == GattCharacteristicUuids.BatteryLevel);
                    if (level == null) continue;

                    bool connected;
                    using (var device = service.Device)
                    {
                        connected = device.ConnectionStatus == BluetoothConnectionStatus.Connected;
                    }
                    if (!connected) continue; // 断连设备的缓存是残留旧值，不显示

                    var percent = ReadPercent(level, BluetoothCacheMode.Uncached);
                    var source = "实时";
                    if (percent == null)
                    {
                        percent = ReadPercent(level, BluetoothCacheMode.Cached);
                        source = "缓存";
                    }
                    if (percent == null) continue;

                    result.Add(new PeripheralBatteryReading
                    {
                        Name = string.IsNullOrWhiteSpace(info.Name) ? "蓝牙设备" : info.Name,
                        Percent = percent.Value,
                        Source = source,
                        Kind = KindOf(info.Id, info.Name),
                        Via = "GATT"
                    });
                }
                catch (Exception ex)
                {
                    Log.Warn($"外设电量 GATT {info.Name} 读取失败：{ex.Message}");
                }
                finally
                {
                    service?.Dispose();
                }
            }
            return result;
        }

        private static float? ReadPercent(GattCharacteristic characteristic, BluetoothCacheMode mode)
        {
            var result = characteristic.ReadValueAsync(mode).GetAwaiter().GetResult();
            if (result.Status != GattCommunicationStatus.Success) return null;
            if (result.Value == null || result.Value.Length == 0) return null;

            var reader = DataReader.FromBuffer(result.Value);
            var value = reader.ReadByte();
            return value <= 100 ? value : null;
        }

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
