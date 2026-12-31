<div align="center">

# TinyRig

**轻量、清爽的 Windows 硬件控制中心——集风扇调速、CPU 功耗墙、传感器监控与压力测试于一体。**

[English](./README.md) | **简体中文** | [日本語](./README_ja.md) | [Deutsch](./README_de.md)

[![Platform](https://img.shields.io/badge/Platform-Windows%2010%20%2F%2011-0078D6?logo=windows)](https://github.com/TinyFlowStudio/TinyRig/releases)
[![Release](https://img.shields.io/github/v/release/TinyFlowStudio/TinyRig?include_prereleases)](https://github.com/TinyFlowStudio/TinyRig/releases)
[![Build](https://img.shields.io/github/actions/workflow/status/TinyFlowStudio/TinyRig/build.yml?label=Windows%20Build)](https://github.com/TinyFlowStudio/TinyRig/actions)
[![License](https://img.shields.io/github/license/TinyFlowStudio/TinyRig)](./LICENSE)

</div>

---

## 项目简介

**TinyRig** 是一款面向 Windows 平台的轻量级开源硬件管理工具，旨在替代臃肿的原厂控制中心。软件采用紧凑桌面窗口（`860×560`）与清晰的左侧导航栏设计，将风扇曲线控制、实时硬件监控、CPU 功耗预设、本机硬件参数检测及压力测试收束到一个简洁、低占用的界面中。

<!-- 在 Windows 实机运行后替换为实际截图 -->
> **界面预览**
>
> ![TinyRig 主界面预览](./docs/screenshots/main-preview.png)

---

## 核心功能

### 风扇控制
- **兼容主流 Windows 电脑：** 主控引擎基于 `LibreHardwareMonitorLib` (`IControl`) 通用 PWM 控制接口，支持主流台式机主板（SuperIO）、独立显卡（NVIDIA/AMD/Intel）、一体水冷控制器及兼容笔记本风扇（0%–100% 映射）。
- 在无通用 PWM 通道的 ThinkPad 笔记本上自动启用内置 ThinkPad EC（PawnIO）扩展后端；其他锁定固件的机型安全降级为只读监控。
- 支持自定义温控曲线，核心温度与风扇转速采用紧凑指标条呈现（已彻底移除 Dry-Run 与模拟测试模式）。
- **自动安全兜底：** 程序正常退出、异常崩溃或连续读取硬件传感器失败时，自动将风扇控制权交还系统 BIOS / EC，防止高温失控。

### 硬件与传感器监控
- 参考 HWiNFO64 的全面监控能力，同时采用清爽现代的扁平分组界面。
- 全面覆盖 CPU（总占用、单核占用、频率、封装温度与功耗）、内存、GPU（占用、温度、功耗、显存）、风扇转速、主板传感器及硬盘温度/读写状态。
- 支持显示每项指标的 **当前值 / 最小值 / 最大值 / 平均值**，支持一键重置统计、分类折叠展开、关键词搜索过滤与自定义刷新间隔。
- 支持将常用关键指标固定到顶部概览或系统托盘。

### CPU 功率限制与电源联动
- 精简重构功耗调校体验，专注高频核心参数，拒绝冗余堆砌。
- **内置 3 套预设：**
  - **静音省电：** 更低的功耗与温度上限，适合轻办公与低噪场景。
  - **日常均衡：** 兼顾性能释放与风扇噪音的默认推荐档位。
  - **性能释放：** 更高的持续/瞬时功耗上限，适合重负载任务。
- **自定义预设：** 支持新建、编辑、删除预设，可配置持续功耗（STAPM / PL1）、长时功耗（Slow PPT）、短时睿频功耗（Fast PPT / PL2）、温度墙（Tctl / TjMax）及最大处理器状态，并内置参数上下限安全校验。
- **插电 / 电池自动切换：** 实时监听 Windows 电源状态变化，自动切换绑定的预设方案；支持通过 Windows 电源策略安全调校，若检测到外部 `ryzenadj.exe` 可联动下发 AMD Ryzen SMU 功耗墙。

### 硬件参数与 CPU 压力测试
- 结构化展示整机配置：CPU、主板与 BIOS、显卡、内存条规格、硬盘、操作系统，以及通过 WMI/EDID 读取的显示器信息（面板标识、分辨率、刷新率、物理尺寸），支持一键复制配置文本。
- 支持 **单核（Single-Thread）** 与 **多核（Multi-Thread）** 压力测试及定时基准跑分，压测界面实时联动显示 CPU 温度、频率与功耗。
- **高温自动熔断保护：** 支持随时手动停止，并可在触达临界温度阈值时自动中止压测。

### 原生 Windows 体验
- 启动时自动通过 UAC 请求管理员权限（`requireAdministrator`），满足底层硬件读写需求。
- 通过 **Windows 任务计划程序（Task Scheduler）** 实现可靠的无感开机自启（`/SC ONLOGON /RL HIGHEST`），避免被 UAC 拦截。
- 提供标准 Windows 安装包（`TinyRig-Setup.exe`），支持自定义路径、快捷方式及干净卸载（可选保留用户配置）。

---

## 运行环境

- **操作系统：** Windows 10 (64位) 或 Windows 11 (64位)
- **运行权限：** 需要管理员权限（用于访问底层传感器、EC 及功耗策略）
- **硬件兼容性：** 面向通用 Windows 10/11 x64 台式机、笔记本与工作站设计。通用主板/显卡/水冷风扇控制基于 `LibreHardwareMonitorLib`；在启用内核隔离的 Windows 11 系统上建议安装官方签名 [PawnIO](https://pawnio.eu/) 驱动以获得完整 SuperIO/EC 访问能力。ThinkPad EC 仅作为可选附加笔记本后端保留。

---

## 安装方式

### 方式一：使用安装程序（推荐）
1. 前往 [Releases](https://github.com/TinyFlowStudio/TinyRig/releases) 页面下载最新版本的 `TinyRig-Setup.exe`。
2. 双击运行安装向导，选择安装目录，并按需勾选桌面快捷方式与开机自启。
3. 启动 **TinyRig**，在弹出的 UAC 窗口中授予管理员权限即可使用。

### 方式二：获取云端自动构建产物
每次代码推送至 `main` 分支都会触发基于 `windows-latest` 的 GitHub Actions 自动编译与打包，你也可以在仓库的 **Actions** 页面下载最新的 `TinyRig-Setup.exe` 与便携版压缩包。

---

## 从源码构建

> **提示：** TinyRig 依赖 Windows 底层硬件接口（`net10.0-windows` / WPF），需在 **Windows 环境** 下本地编译，或通过仓库自带的 GitHub Actions（`windows-latest`）自动编译打包。

### 环境准备
- Windows 10 / 11（64位）
- Git
- [Inno Setup 6](https://jrsoftware.org/isinfo.php)（用于打包 `TinyRig-Setup.exe`）
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)（`net10.0-windows`，包含 WPF 与 Windows Forms 桌面工作负载）

### 构建步骤
```powershell
# 1. 克隆仓库
git clone https://github.com/TinyFlowStudio/TinyRig.git
cd TinyRig

# 2. 还原依赖、编译并运行核心自测
dotnet restore TinyRig.sln
dotnet build TinyRig.sln -c Release --no-restore
dotnet run --project tests/TinyRig.CoreTests/TinyRig.CoreTests.csproj -c Release --no-build

# 3. 发布 win-x64 自包含单文件程序
dotnet publish src/TinyRig.App/TinyRig.App.csproj -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:DebugSymbols=false `
  -o publish/TinyRig-win-x64

# 4. 使用 Inno Setup 打包 Windows 安装程序
iscc installer/TinyRig.iss
```

打包完成后，安装程序将输出至 `dist/TinyRig-Setup.exe`。

---

## 安全与免责声明

> **重要警告 — 使用前请仔细阅读**
>
> TinyRig 会直接读写系统底层硬件接口（包括嵌入式控制器 EC、硬件传感器及 CPU 电源管理设置），且运行期间需要 **管理员权限**。
>
> - **风险自担：** 不合理的风扇曲线、过激的功耗墙设置或长时间满载压力测试，可能导致系统不稳定、过热降频、意外关机，甚至缩短硬件寿命或造成损坏。
> - **安全机制并非绝对：** 尽管 TinyRig 内置了参数范围校验、压测高温自动停止以及退出时交还 BIOS 风扇控制等保护措施，但任何软件都无法保证在所有异常硬件状态下 100% 避免风险。
> - **免责条款：** 本软件按 **“现状”（AS IS）** 提供，不附带任何明示或暗示的担保。作者及贡献者不对因使用本软件而导致的任何数据丢失、硬件损坏或保修失效承担责任。

---

## 开源协议与致谢

本项目基于 **MIT License** 协议开源，详情请参阅 [LICENSE](./LICENSE) 文件。

*致谢：*
- **[LibreHardwareMonitorLib](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor)**（`0.9.6`，`MPL-2.0`）— 实时硬件传感器监控。
- **[System.Management](https://github.com/dotnet/runtime)**（`10.0.2`，`MIT`）— WMI 硬件参数与显示器 EDID 查询。
- **[PawnIO.Modules](https://github.com/namazso/PawnIO.Modules)**（`0.2.12`，`LGPL-2.1-or-later`）— 随包附带未修改的官方签名 EC 模块（`LpcThinkpadEC.bin`、`LpcACPIEC.bin`，完整协议见 `modules/COPYING`）。[PawnIO](https://pawnio.eu/) 驱动本身需由用户自行安装。
- **[RyzenAdj](https://github.com/FlyGoat/RyzenAdj)**（`LGPL-3.0`）— 可选外部命令行工具（不随包分发），用于 AMD Ryzen SMU 功耗限制。
- 寄存器与协议参考：[TPFanCtrl2](https://github.com/mackid1993/TPFanCtrl2) 与 Linux 内核 [`thinkpad_acpi.c`](https://git.kernel.org/pub/scm/linux/kernel/git/torvalds/linux.git/tree/drivers/platform/x86/thinkpad_acpi.c)。完整说明见 [THIRD-PARTY-NOTICES.md](./THIRD-PARTY-NOTICES.md)。

---

## 开发与发布记录

- [版本变更日志](./CHANGELOG.md)
- [开发与验证记录](./docs/DEVELOPMENT_LOG.md)
- [v1.0.0 Release 说明](./docs/releases/v1.0.0.md)
