namespace PerfBoard.Sensors
{
    /// <summary>一个无线外设的电量读数。设备类型供 UI 选图标/排序用。</summary>
    public sealed class PeripheralBatteryReading
    {
        /// <summary>设备名，例如 Example Mouse、Example Keyboard、Example Buds。</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>电量百分比。读不到时整个设备不会出现在列表里。</summary>
        public float? Percent { get; set; }

        /// <summary>读数时效：实时 / 缓存 / 充电中。缓存=PnP 属性偶发读空时回退的上次值。</summary>
        public string Source { get; set; } = string.Empty;

        /// <summary>手柄插着 USB-C 时为 true：电量为 null，界面上写「充电中」而不是「—」。</summary>
        public bool Charging { get; set; }

        /// <summary>设备类型：keyboard / mouse / headset / gamepad / phone / hid / other。</summary>
        public string Kind { get; set; } = "other";

        /// <summary>读取通路：PnP / XInput / GATT / 2.4G（2.4G=YJX 公模鼠标私有 HID）。</summary>
        public string Via { get; set; } = string.Empty;

        /// <summary>
        /// 唯一标识：蓝牙设备是 MAC，XInput 是槽位，私有协议是设备名。
        /// 两台同名设备（比如两只一模一样的鼠标）靠它区分，界面上同名的会补一个短编号。
        /// </summary>
        public string Id { get; set; } = string.Empty;
    }
}
