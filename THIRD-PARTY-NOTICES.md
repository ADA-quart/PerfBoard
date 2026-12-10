# 第三方组件与开源协议

PerfBoard 本体以 [MIT License](LICENSE) 发布。下面列出构建、运行时捆绑或参考过的第三方组件。
本项目只是**引用**这些组件（NuGet 包 / 独立 exe），没有把它们的源码复制进本项目，
因此这些组件的协议不会传染 PerfBoard 本体；但按各自协议要求，分发二进制时保留声明与协议文本。

## 1. 随程序分发的组件（在 `dist/` 中）

| 组件 | 版本 | 协议 | 来源 |
|---|---|---|---|
| [LibreHardwareMonitorLib](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) | 0.9.6 | **MPL-2.0** | NuGet |
| [DiskInfoToolkit](https://github.com/Blacktempel/DiskInfoToolkit) | 1.1.2 | **MPL-2.0** | NuGet（LHM 依赖） |
| [RAMSPDToolkit-NDD](https://github.com/Blacktempel/RAMSPDToolkit) | 1.4.2 | **MPL-2.0** | NuGet（LHM 依赖） |
| [BlackSharp.Core](https://github.com/Blacktempel/BlackSharp) | 1.0.4 | **MPL-2.0** | NuGet（传递依赖） |
| [HidSharp](https://software.seekye.com/hidsharp) | 2.6.4 | **Apache-2.0** | NuGet（LHM 依赖） |
| [System.Diagnostics.PerformanceCounter](https://dot.net/) | 8.0.0 | MIT | NuGet |
| [PresentMon](https://github.com/GameTechDev/PresentMon) | 2.6.1 x64 | **MIT** | 独立 exe，放在 `presentmon/PresentMon.exe` |
| Mono.Posix.NETStandard | 1.0.0 | MIT | NuGet（LHM 依赖） |
| Microsoft .NET 8 运行时与 WPF 程序集 | 8.0.x | MIT | 自包含发布带入 |
| Microsoft.Windows.SDK.NET / WinRT.Runtime | — | Microsoft Windows SDK 许可 | 蓝牙 GATT API 需要 |

### MPL-2.0 组件的源码获取

MPL-2.0 要求在分发可执行文件时告知如何取得对应源码。上述 MPL 组件的源码仓库：

- LibreHardwareMonitorLib：<https://github.com/LibreHardwareMonitor/LibreHardwareMonitor>
- DiskInfoToolkit：<https://github.com/Blacktempel/DiskInfoToolkit>
- RAMSPDToolkit：<https://github.com/Blacktempel/RAMSPDToolkit>
- BlackSharp：<https://github.com/Blacktempel/BlackSharp>

这些组件均以 NuGet 包形式引用，未修改其源码；若将来修改，需按 MPL-2.0 第 3 条以 MPL 提供修改后的文件。

MPL-2.0 协议全文见随发布包附带的 `licenses/MPL-2.0.txt`，线上版本：
<https://www.mozilla.org/media/MPL/2.0/index.txt>

### Apache-2.0 组件

HidSharp 的协议全文见 `licenses/Apache-2.0.txt`；其版权声明：

```
HIDSharp
Copyright 2010-2025 James F. Bellinger <http://software.seekye.com/hidsharp>
Licensed under the Apache License, Version 2.0
```

### MIT 组件

PresentMon 的版权声明（MIT）：

```
Copyright (C) 2017-2024 Intel Corporation
Permission is hereby granted, free of charge, to any person obtaining a copy of this
software and associated documentation files (the "Software"), to deal in the Software
without restriction, including without limitation the rights to use, copy, modify,
merge, publish, distribute, sublicense, and/or sell copies of the Software...
```

完整 MIT 文本见 `licenses/MIT.txt`。

## 2. 参考过的开源项目（未复制代码）

以下项目只作为实现思路 / 公开协议文档的参考，相关代码在本项目中独立编写，未引入其源码：

- [HeyOkay/HaloBattery](https://github.com/HeyOkay/HaloBattery)（MIT）—— PnP / XInput / GATT 读取通路的设计参考
- [towner-10/mchose-rs](https://github.com/towner-10/mchose-rs)（MIT）—— 2.4G 鼠标协议说明
- [hex-dump/perihub](https://github.com/hex-dump/perihub) —— 2.4G 鼠标协议文档
- [naevui/claws-mouse-linux](https://github.com/naevui/claws-mouse-linux)（MIT）—— 同上
- [mimuruu/EWEADN-GS02-Pro-Control](https://github.com/mimuruu/EWEADN-GS02-Pro-Control)（MIT）—— 同上

## 3. 构建工具

- .NET SDK 8.0 —— 仅构建时使用，不随产物分发（发布包里带的是 .NET 运行时，协议见上表）。
