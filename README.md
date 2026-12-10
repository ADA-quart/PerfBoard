# PerfBoard

副屏性能面板：把帧率、CPU / GPU、内存 / 磁盘 / 网络、电池和无线外设电量显示在一块独立的显示器上。
游戏运行时自动弹出，退出后自动收起。纯本地运行，不上传任何数据。

## 功能

- **帧率**：基于 [PresentMon](https://github.com/GameTechDev/PresentMon)（ETW 抓帧，不注入游戏进程），显示当前 / 平均帧率、1% low、0.1% low、帧时间
- **硬件**：CPU / GPU 占用、温度、功耗、频率、显存、风扇转速（LibreHardwareMonitor + NVML）
- **系统**：内存、磁盘读写与温度、网络上下行、整机功耗
- **外设电量**：蓝牙鼠标 / 键盘 / 耳机、XInput 手柄、2.4G 公模鼠标；同名设备自动补短编号，类型可在设置里手动指定（头戴 / 入耳耳机）
- **三种风格**：机舱仪表（`gauge`）、终端字符（`terminal`）、卡片（`card`）
- **托盘**：开关副屏面板、切换风格、截图保存到桌面、开机自启、打开日志

## 环境与运行

- Windows 10 19041 及以上，**.NET 8 桌面运行时**（用 `dist/` 的话自带，无需安装）
- 需要 **管理员权限**：PresentMon 和 LibreHardwareMonitor 都要
- 副屏：默认取第一块非主屏，可在设置里改成主屏或指定显示器

直接运行 `dist/PerfBoard.exe`。首次运行会在 exe 同目录生成 `config.json`。

## 从源码构建

需要 [.NET SDK 8.0](https://dotnet.microsoft.com/download/dotnet/8.0)：

```bat
dotnet publish src/PerfBoard/PerfBoard.csproj -c Release -r win-x64 --self-contained true -o dist
```

预览面板（不需要管理员权限，用假数据渲染 PNG）：

```bat
preview.bat
```

或手动：

```bat
dotnet build src/PerfBoard.Preview/PerfBoard.Preview.csproj -c Release
dotnet src/PerfBoard.Preview/bin/Release/net8.0-windows/PerfBoard.Preview.dll --style terminal --out preview.png
```

参数：`--style gauge|terminal|icons`、`--width`、`--height`、`--stress`（多设备 + 长标题）、`--debug`、`--white`。

## 配置

`config.json` 在 `dist/` 下，改完重启生效；也可以用托盘的「设置…」图形界面修改。常用项：

- `Style`：`gauge` / `terminal` / `card`
- `TargetMonitor`：`secondary` / `primary` / 显示器序号 / 设备名
- `Whitelist` / `Blocklist`：游戏进程白名单，自动识别忽略名单
- `EnableAutoFallback` / `FallbackGpuLoadThreshold`：占满主屏 + 显卡占用超阈值时自动识别为游戏
- `ShowFps` / `ShowCpu` / `ShowGpu` / `ShowMemory` / `ShowDisk` / `ShowNetwork` / `ShowFanBattery` / `ShowPeripherals`
- `PeripheralKindOverrides`：设备名 → 类型（`headset-over` / `headset-earbud` / `keyboard` / `mouse` 等）

> 浏览器、视频 / 音乐播放器写死在 `GameDetector.AlwaysIgnored` 里，永远不会被自动识别成游戏；
> 想统计网页游戏，把浏览器加进 `Whitelist` 即可（白名单优先）。

## 项目结构

```
src/PerfBoard/          主程序（WPF）
  Core/                 配置、调色板、格式化、Win32
  Sensors/              硬件、外设电量采集
  Fps/                  PresentMon 进程与 CSV 解析
  Game/                 游戏检测
  Ui/                   三种面板风格与设置窗口
src/PerfBoard.Preview/   离屏渲染预览器，直接链接主程序的界面源码
vendor/presentmon/       PresentMon 可执行文件
dist/                   发布产物（含 config.json）
```

## 开源协议

PerfBoard 本体：**MIT License**，见 [LICENSE](LICENSE)。

第三方组件（LibreHardwareMonitorLib 等 **MPL-2.0**、HidSharp **Apache-2.0**、PresentMon **MIT** 等）
的完整清单、版权声明与源码获取方式见 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)，
协议全文在 `licenses/`。发布二进制时请一并附带这些文件。
