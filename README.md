<div align="center">

# TinyRig

**A lightweight, clean Windows PC hardware utility for fan curves, CPU power limits, sensor monitoring, and stress testing.**

**English** | [简体中文](./README_zh-CN.md) | [日本語](./README_ja.md) | [Deutsch](./README_de.md)

[![Platform](https://img.shields.io/badge/Platform-Windows%2010%20%2F%2011-0078D6?logo=windows)](https://github.com/TinyFlowStudio/TinyRig/releases)
[![Release](https://img.shields.io/github/v/release/TinyFlowStudio/TinyRig?include_prereleases)](https://github.com/TinyFlowStudio/TinyRig/releases)
[![Build](https://img.shields.io/github/actions/workflow/status/TinyFlowStudio/TinyRig/build.yml?label=Windows%20Build)](https://github.com/TinyFlowStudio/TinyRig/actions)
[![License](https://img.shields.io/github/license/TinyFlowStudio/TinyRig)](./LICENSE)

</div>

---

## Overview

**TinyRig** is an open-source, all-in-one Windows PC hardware utility built to replace bloated OEM control centers. Designed around a compact desktop window (`860×560`) with a clean left-sidebar layout, it puts fan curves, real-time sensors, CPU power presets, hardware specs, and stress testing in one fast, low-overhead interface.

<!-- Replace with actual screenshot captured on Windows -->
> **Preview**
>
> ![TinyRig Main Interface](./docs/screenshots/main-preview.png)

---

## Features

### Fan Control
- **Universal Windows PC Support:** Primary fan control uses `LibreHardwareMonitorLib` (`IControl`) to drive PWM fans on mainstream desktop motherboards (SuperIO), GPUs (NVIDIA/AMD/Intel), AIO coolers, and supported laptops (`0%–100%` mapping).
- Optional built-in ThinkPad EC backend (`PawnIO`) is automatically used when a supported ThinkPad laptop has no generic PWM channels.
- Custom temperature-to-fan-speed curves with compact live telemetry strips (simulation/mock mode has been completely removed).
- **Automatic BIOS Failsafe:** Automatically hands fan control back to the system BIOS/EC on app exit, unexpected crash, or sensor read failure.

### Hardware & Sensor Monitor
- Clean, modern alternative to dense legacy sensor tables.
- Tracks CPU (total/per-core load, clock, package temperature, power), Memory, GPU (load, temp, power, VRAM), Fans, Motherboard sensors, and Storage temperatures/activity.
- Displays **Current / Min / Max / Avg** statistics with one-click reset, category collapsing, search filtering, and custom polling intervals.
- Pin favorite metrics to the compact header bar or system tray.

### CPU Power Limits & Auto-Switching
- Streamlined power tuning without overwhelming clutter.
- **3 Built-in Presets:**
  - **Silent:** Lower power and thermal ceilings for quiet light workloads.
  - **Balanced:** Recommended everyday balance of acoustics and performance.
  - **Performance:** Higher sustained/boost power limits for heavy workloads.
- **Custom Presets:** Create, edit, and delete profiles configuring sustained power (STAPM / PL1), Slow PPT, Fast PPT / PL2, thermal limits (Tctl / TjMax), and max processor state, with built-in range validation.
- **AC / Battery Automation:** Automatically switch presets when plugging in or unplugging power. Uses Windows power scheme controls across all x86 platforms and optional external `ryzenadj.exe` for AMD Ryzen SMU limits.

### Hardware Specs & CPU Stress Test
- Structured system overview covering CPU, Motherboard/BIOS, GPU, Memory modules, Storage, OS, and Display details (panel ID, resolution, refresh rate, and physical dimensions via WMI/EDID) with one-click text copy.
- Built-in **Single-Thread** and **Multi-Thread** CPU stress testing and timed benchmarking with live temperature, clock, and power readouts.
- **Thermal Auto-Stop:** Manual instant stop plus configurable high-temperature cutoff protection.

### Native Windows Integration
- Runs with Administrator privileges (`requireAdministrator` UAC manifest) for low-level hardware access.
- Reliable **Start with Windows** support via Windows Task Scheduler (`schtasks /SC ONLOGON /RL HIGHEST`), bypassing UAC startup blocks.
- Standard Windows installer (`TinyRig-Setup.exe`) with clean uninstallation and optional config retention.

---

## System Requirements

- **OS:** Windows 10 (64-bit) or Windows 11 (64-bit)
- **Privileges:** Administrator rights required for EC/sensor/power register access
- **Hardware Support:** Works across most Windows 10/11 x64 desktops, laptops, and workstations. Generic motherboard/GPU/cooler fan control uses `LibreHardwareMonitorLib` (`IControl`); installing the signed [PawnIO](https://pawnio.eu/) driver is recommended for full SuperIO/MSR/EC access on modern Windows 11 systems. Optional ThinkPad EC control is included as an extra laptop backend.

---

## Installation

### Option 1: Windows Installer (Recommended)
1. Download the latest `TinyRig-Setup.exe` from the [Releases](https://github.com/TinyFlowStudio/TinyRig/releases) page.
2. Run the installer, choose your installation directory, and optionally enable desktop shortcuts and auto-start.
3. Launch **TinyRig** and approve the UAC Administrator prompt.

### Option 2: Automated CI Builds
Every push to the `main` branch triggers a `windows-latest` GitHub Actions workflow. Pre-release installers (`TinyRig-Setup.exe`) and portable zip builds can be downloaded from the **Actions** tab artifacts.

---

## Building from Source

> **Note:** TinyRig targets Windows hardware interfaces (`net10.0-windows` / WPF) and must be compiled on **Windows** (or via the included GitHub Actions `windows-latest` workflow).

### Prerequisites
- Windows 10 / 11 (64-bit)
- Git
- [Inno Setup 6](https://jrsoftware.org/isinfo.php) (for generating `TinyRig-Setup.exe`)
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) (`net10.0-windows`, WPF & Windows Forms desktop workload)

### Build Steps
```powershell
# 1. Clone the repository
git clone https://github.com/TinyFlowStudio/TinyRig.git
cd TinyRig

# 2. Restore, build, and run core tests
dotnet restore TinyRig.sln
dotnet build TinyRig.sln -c Release --no-restore
dotnet run --project tests/TinyRig.CoreTests/TinyRig.CoreTests.csproj -c Release --no-build

# 3. Publish self-contained single-file win-x64 binary
dotnet publish src/TinyRig.App/TinyRig.App.csproj -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:DebugSymbols=false `
  -o publish/TinyRig-win-x64

# 4. Package the Windows installer with Inno Setup
iscc installer/TinyRig.iss
```

The compiled installer will be generated at `dist/TinyRig-Setup.exe`.

---

## Safety & Disclaimer

> **WARNING — READ BEFORE USE**
>
> TinyRig interacts directly with low-level hardware interfaces (Embedded Controller, hardware sensors, and CPU power management settings) and requires **Administrator privileges**.
>
> - **Use at your own risk:** Improper fan curves, aggressive power limits, or prolonged stress tests can cause system instability, thermal throttling, unexpected shutdowns, or hardware degradation.
> - **Safety protections are best-effort:** While TinyRig enforces parameter bounds, thermal cutoffs during stress tests, and automatic BIOS fan handover upon exit, no software can guarantee 100% protection against abnormal hardware states.
> - **No warranty:** This software is provided **"AS IS"**, without warranty of any kind. The author and contributors assume no liability for data loss, hardware damage, or voided warranties resulting from the use of this tool.

---

## License & Acknowledgments

Licensed under the **MIT License** — see the [LICENSE](./LICENSE) file for details.

*Acknowledgments:*
- **[LibreHardwareMonitorLib](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor)** (`0.9.6`, `MPL-2.0`) — Real-time hardware sensor monitoring.
- **[System.Management](https://github.com/dotnet/runtime)** (`10.0.2`, `MIT`) — WMI hardware specifications and EDID queries.
- **[PawnIO.Modules](https://github.com/namazso/PawnIO.Modules)** (`0.2.12`, `LGPL-2.1-or-later`) — Bundled unmodified signed EC modules (`LpcThinkpadEC.bin`, `LpcACPIEC.bin`; full license text in `modules/COPYING`). The signed [PawnIO](https://pawnio.eu/) driver is installed separately by the user.
- **[RyzenAdj](https://github.com/FlyGoat/RyzenAdj)** (`LGPL-3.0`) — Optional external CLI (not bundled) for AMD Ryzen SMU limits.
- Protocol references: [TPFanCtrl2](https://github.com/mackid1993/TPFanCtrl2) and Linux kernel [`thinkpad_acpi.c`](https://git.kernel.org/pub/scm/linux/kernel/git/torvalds/linux.git/tree/drivers/platform/x86/thinkpad_acpi.c). See [THIRD-PARTY-NOTICES.md](./THIRD-PARTY-NOTICES.md) for full details.

---

## Development & Release Records

- [Changelog](./CHANGELOG.md)
- [Development & verification log](./docs/DEVELOPMENT_LOG.md)
- [v1.0.0 release notes](./docs/releases/v1.0.0.md)
