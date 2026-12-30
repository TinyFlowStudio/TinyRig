<div align="center">

# TinyRig

**Ein schlankes, aufgeräumtes Windows-Hardware-Utility für Lüfterkurven, CPU-Leistungslimits, Sensor-Monitoring und Stresstests.**

[English](./README.md) | [简体中文](./README_zh-CN.md) | [日本語](./README_ja.md) | **Deutsch**

[![Platform](https://img.shields.io/badge/Platform-Windows%2010%20%2F%2011-0078D6?logo=windows)](https://github.com/Tiny1223484840/TinyRig/releases)
[![Release](https://img.shields.io/github/v/release/Tiny1223484840/TinyRig?include_prereleases)](https://github.com/Tiny1223484840/TinyRig/releases)
[![Build](https://img.shields.io/github/actions/workflow/status/Tiny1223484840/TinyRig/build.yml?label=Windows%20Build)](https://github.com/Tiny1223484840/TinyRig/actions)
[![License](https://img.shields.io/github/license/Tiny1223484840/TinyRig)](./LICENSE)

</div>

---

## Überblick

**TinyRig** ist ein ressourcenschonendes Open-Source-Werkzeug für Windows, das überladene OEM-Kontrollzentren ersetzt. In einem kompakten Fenster (`860×560`) mit klarer Seitenleiste vereint es Lüfterkurven, Echtzeit-Sensoren, CPU-Leistungsprofile, Hardwaredetails und Stresstests.

<!-- Durch einen echten Windows-Screenshot ersetzen -->
> **Vorschau**
>
> ![TinyRig Hauptfenster](./docs/screenshots/main-preview.png)

---

## Funktionen

### Lüftersteuerung
- Direkte Hardware-Lüftersteuerung (Simulations-/Mock-Modus wurde vollständig entfernt).
- Benutzerdefinierte Temperatur-zu-Drehzahl-Kurven mit kompakten Telemetrie-Chips.
- **Automatischer BIOS-Failsafe:** Übergibt die Lüftersteuerung beim Beenden, bei Abstürzen oder bei wiederholten Sensorfehlern automatisch an BIOS/EC zurück.
- Auf Nicht-ThinkPad-Systemen ohne PawnIO-EC wird sicher auf reines Monitoring per LibreHardwareMonitorLib zurückgefallen.

### Hardware- & Sensor-Monitoring
- Moderne, übersichtliche Alternative zu dichten Tabellen.
- Überwacht CPU, Arbeitsspeicher, GPU, Lüfter, Mainboard-Sensoren und Datenträger.
- Zeigt **Aktuell / Min / Max / Ø** mit Ein-Klick-Reset, einklappbaren Kategorien, Suchfilter und einstellbarem Abfrageintervall.
- Wichtige Sensoren lassen sich an die Kopfleiste oder das Infobereich-Symbol anheften.

### CPU-Leistungslimits & Stromwechsel-Automatik
- **3 integrierte Profile:** Leise (Silent), Ausgewogen (Balanced) und Leistung (Performance).
- **Benutzerdefinierte Profile:** Anlegen, Bearbeiten und Löschen mit Werten für Dauerleistung (STAPM / PL1), Slow PPT, Fast PPT / PL2, Temperaturlimit (Tctl / TjMax) und max. Prozessorzustand inkl. Bereichsprüfung.
- **AC-/Akku-Automatik:** Automatischer Profilwechsel beim An- oder Abstecken des Netzteils. Nutzt Windows-Energieoptionen auf allen x86-Systemen sowie optionales externes `ryzenadj.exe` für AMD-Ryzen-SMU-Limits.

### Hardware-Spezifikationen & CPU-Stresstest
- Strukturierte Übersicht über CPU, Mainboard/BIOS, GPU, RAM-Module, Laufwerke, Betriebssystem und Display (WMI/EDID: Panel-ID, Auflösung, Bildwiederholrate, physische Größe) mit Ein-Klick-Kopie.
- **Single-Thread-** und **Multi-Thread-**Stresstest sowie zeitgesteuerter Benchmark mit Live-Temperatur, -Takt und -Leistung.
- **Thermische Abschaltung:** Sofortiger manueller Stopp und konfigurierbare Maximaltemperatur.

### Native Windows-Integration
- Startet mit Administratorrechten (`requireAdministrator` UAC-Manifest).
- Zuverlässiger Autostart über die **Windows-Aufgabenplanung** (`/SC ONLOGON /RL HIGHEST`), ohne von UAC blockiert zu werden.
- Standard-Installer `TinyRig-Setup.exe` mit sauberer Deinstallation und optionaler Konfigurationsübernahme.

---

## Systemanforderungen

- **Betriebssystem:** Windows 10 (64-Bit) oder Windows 11 (64-Bit)
- **Berechtigungen:** Administratorrechte erforderlich
- **Hardware:** Unterstützt gängige Windows-10/11-x64-Desktops und -Laptops. Die allgemeine Lüftersteuerung für Mainboard/GPU/Kühler erfolgt über `LibreHardwareMonitorLib` (`IControl`), ergänzt durch ein optionales ThinkPad-EC-Backend ([PawnIO](https://pawnio.eu/)).

---

## Installation

1. Laden Sie die aktuelle `TinyRig-Setup.exe` von den [Releases](https://github.com/Tiny1223484840/TinyRig/releases) herunter.
2. Führen Sie den Assistenten aus, wählen Sie Installationspfad sowie optionale Verknüpfungen/Autostart.
3. Starten Sie **TinyRig** und bestätigen Sie die UAC-Abfrage.

Bei jedem Push auf `main` erstellt GitHub Actions (`windows-latest`) automatisch aktuelle Artefakte im Tab **Actions**.

---

## Aus dem Quellcode kompilieren

### Voraussetzungen
- Windows 10 / 11 (64-Bit)
- Git
- [Inno Setup 6](https://jrsoftware.org/isinfo.php)
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) (`net10.0-windows`, WPF & WinForms)

### Bauschritte
```powershell
git clone https://github.com/Tiny1223484840/TinyRig.git
cd TinyRig

dotnet restore TinyRig.sln
dotnet build TinyRig.sln -c Release --no-restore
dotnet run --project tests/TinyRig.CoreTests/TinyRig.CoreTests.csproj -c Release --no-build

dotnet publish src/TinyRig.App/TinyRig.App.csproj -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:DebugSymbols=false `
  -o publish/TinyRig-win-x64

iscc installer/TinyRig.iss
```

Der Installer wird unter `dist/TinyRig-Setup.exe` abgelegt.

---

## Sicherheitshinweis & Haftungsausschluss

> **WARNUNG — VOR DER NUTZUNG LESEN**
>
> TinyRig greift direkt auf hardwarenahe Schnittstellen (EC, Sensoren, CPU-Energieverwaltung) zu und benötigt **Administratorrechte**.
>
> - Unsachgemäße Lüfterkurven, aggressive Power-Limits oder lange Stresstests können zu Instabilität, Drosselung, Abstürzen oder Hardwareverschleiß führen.
> - Diese Software wird **„wie besehen“ (AS IS)** ohne jegliche Gewährleistung bereitgestellt. Autoren und Mitwirkende haften nicht für Datenverlust oder Hardwareschäden.

---

## Lizenz & Danksagungen

Lizenziert unter der **MIT-Lizenz** — siehe [LICENSE](./LICENSE).

*Danksagungen:*
- **[LibreHardwareMonitorLib](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor)** (`0.9.6`, `MPL-2.0`)
- **[System.Management](https://github.com/dotnet/runtime)** (`10.0.2`, `MIT`)
- **[PawnIO.Modules](https://github.com/namazso/PawnIO.Modules)** (`0.2.12`, `LGPL-2.1-or-later`) — unverändert gebündelt (`modules/LpcThinkpadEC.bin`, `modules/LpcACPIEC.bin`; Lizenztext in `modules/COPYING`)
- **[RyzenAdj](https://github.com/FlyGoat/RyzenAdj)** (`LGPL-3.0`, optional, nicht enthalten)
- Referenzen: [TPFanCtrl2](https://github.com/mackid1993/TPFanCtrl2) und Linux-Kernel [`thinkpad_acpi.c`](https://git.kernel.org/pub/scm/linux/kernel/git/torvalds/linux.git/tree/drivers/platform/x86/thinkpad_acpi.c). Details siehe [THIRD-PARTY-NOTICES.md](./THIRD-PARTY-NOTICES.md).
