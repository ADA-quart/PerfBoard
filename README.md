# PerfBoard

[![Release](https://img.shields.io/github/v/release/ADA-quart/PerfBoard)](https://github.com/ADA-quart/PerfBoard/releases/latest)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue)](LICENSE)
[![Platform](https://img.shields.io/badge/platform-Windows%2010%2019041%2B-blue)](https://www.microsoft.com/windows/)
[![.NET 8](https://img.shields.io/badge/.NET-8.0-512BD4?logo=dotnet)](https://dotnet.microsoft.com/download/dotnet/8.0)
[![Issues](https://img.shields.io/github/issues/ADA-quart/PerfBoard)](https://github.com/ADA-quart/PerfBoard/issues)

本地离线运行的副屏性能面板：把帧率、CPU / GPU、内存 / 磁盘 / 网络、电池和无线外设电量放到一块独立的显示器上。检测到游戏自动弹出，退出后自动收起；托盘菜单可以随时关掉面板而不退出程序。**纯本地运行，不上传任何数据。**

Offline secondary-monitor performance dashboard for Windows — PresentMon FPS, hardware sensors and wireless peripheral battery levels, in three switchable styles.

## 截图

<img src="docs/screenshots/gauge.png" width="380" alt="机舱仪表风格"> <img src="docs/screenshots/terminal.png" width="380" alt="终端字符风格">

机舱仪表 `gauge` ｜ 终端字符 `terminal` ｜ 卡片 `card`（截图由预览器用假数据离屏渲染）

## 下载

从 [Releases](https://github.com/ADA-quart/PerfBoard/releases/latest) 下载 `PerfBoard-v*-win-x64.zip`，解压后双击 `PerfBoard.exe`。自包含 .NET 8，无需另外安装运行时；会弹 UAC，因为 PresentMon 和 LibreHardwareMonitor 需要管理员权限。

## 功能

- **帧率**：基于 [PresentMon](https://github.com/GameTechDev/PresentMon)（ETW 抓帧，不注入游戏进程），显示当前 / 平均帧率、1% low、0.1% low、帧时间；两条曲线同速推进
- **硬件**：CPU / GPU 占用、温度、功耗、频率、显存、风扇转速（LibreHardwareMonitor + NVML）
- **系统**：内存、磁盘读写与温度、网络上下行、整机功耗
- **外设电量**：蓝牙鼠标 / 键盘 / 耳机、XInput 手柄、2.4G 公模鼠标；按类型显示矢量图标，同名设备自动补短编号，耳机类型可在设置里指定头戴 / 入耳
- **三种风格**：机舱仪表（`gauge`）、终端字符（`terminal`）、卡片（`card`）
- **游戏识别**：白名单优先；浏览器、视频 / 音乐播放器永不参与自动识别，看视频不会误判成游戏
- **G-Helper 联动**（可选）：检测到白名单游戏时自动让 G-Helper 切增强模式，退出后恢复基线；带防抖，误判不会切错
- **托盘**：开关副屏面板、切换风格、截图保存到桌面、开机自启、打开日志

## 环境与运行

- Windows 10 19041 及以上，x64
- **管理员权限**（读传感器和抓帧必需）
- 副屏：默认取第一块非主屏，可在设置里改成主屏或指定显示器

首次运行会在 exe 同目录生成 `config.json`，改完重启生效；也可以用托盘的「设置…」图形界面修改。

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

`config.json` 常用项：

- `Style`：`gauge` / `terminal` / `card`
- `TargetMonitor`：`secondary` / `primary` / 显示器序号 / 设备名
- `Whitelist` / `Blocklist`：游戏进程白名单，自动识别忽略名单
- `EnableAutoFallback` / `FallbackGpuLoadThreshold`：占满主屏 + 显卡占用超阈值时自动识别为游戏
- `ShowFps` / `ShowCpu` / `ShowGpu` / `ShowMemory` / `ShowDisk` / `ShowNetwork` / `ShowFanBattery` / `ShowPeripherals`
- `PeripheralKindOverrides`：设备名 → 类型（`headset-over` / `headset-earbud` / `keyboard` / `mouse` 等）
- `GHelperGameBoost`：检测到游戏时自动切 G-Helper 增强模式（需 G-Helper 运行中且保留默认热键 Ctrl+Shift+Alt+F16/F17/F18）
- `GHelperRequireWhitelist`：只认白名单游戏（默认开，防止看视频的误判切错模式）；`GHelperDebounceSeconds`：切换防抖秒数（默认 3）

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
docs/screenshots/        README 截图
```

`dist/` 是构建产物，不进源码仓库。

## 开源协议

PerfBoard 本体：**MIT License**，见 [LICENSE](LICENSE)。

第三方组件（LibreHardwareMonitorLib 等 **MPL-2.0**、HidSharp **Apache-2.0**、PresentMon **MIT** 等）
的完整清单、版权声明与源码获取方式见 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)，
协议全文在 `licenses/`。发布二进制时请一并附带这些文件。

传感器实现参考过 [HaloBattery](https://github.com/HeyOkay/HaloBattery)、mchose-rs、claws-mouse-linux、
EWEADN-GS02-Pro-Control 等开源项目，未复制其代码，致谢同样见 THIRD-PARTY-NOTICES.md。
