<div align="center">

# TinyRig

**ファン制御、CPU電力制限、センサー監視、ストレステストを一つにまとめた、軽量でクリーンな Windows ハードウェアユーティリティ。**

[English](./README.md) | [简体中文](./README_zh-CN.md) | **日本語** | [Deutsch](./README_de.md)

[![Platform](https://img.shields.io/badge/Platform-Windows%2010%20%2F%2011-0078D6?logo=windows)](https://github.com/Tiny1223484840/TinyRig/releases)
[![Release](https://img.shields.io/github/v/release/Tiny1223484840/TinyRig?include_prereleases)](https://github.com/Tiny1223484840/TinyRig/releases)
[![Build](https://img.shields.io/github/actions/workflow/status/Tiny1223484840/TinyRig/build.yml?label=Windows%20Build)](https://github.com/Tiny1223484840/TinyRig/actions)
[![License](https://img.shields.io/github/license/Tiny1223484840/TinyRig)](./LICENSE)

</div>

---

## 概要

**TinyRig** は、肥大化した OEM コントロールセンターを置き換えるための軽量なオープンソース Windows ハードウェア管理ツールです。コンパクトなウィンドウ（`860×560`）と左サイドバー構成により、ファンカーブ、リアルタイムセンサー監視、CPU 電力プリセット、ハードウェア情報、ストレステストを一画面で素早く操作できます。

<!-- Windows 実機で撮影したスクリーンショットに差し替えてください -->
> **プレビュー**
>
> ![TinyRig メイン画面](./docs/screenshots/main-preview.png)

---

## 主な機能

### ファン制御
- 実ハードウェアへの直接制御（シミュレーション／モックモードは完全に削除済み）。
- 温度—ファン速度のカスタムカーブ編集とコンパクトなライブステータスバー。
- **BIOS 自動フェイルセーフ：** アプリ終了、異常クラッシュ、またはセンサー取得失敗時に自動的にファン制御を BIOS / EC に返還します。
- PawnIO EC 非対応環境では LibreHardwareMonitorLib による読み取り専用監視へ安全にフォールバックします。

### ハードウェア・センサー監視
- 従来の密な表形式を避けた、見やすいグループ折りたたみ UI。
- CPU（負荷・クロック・温度・電力）、メモリ、GPU（負荷・温度・電力・VRAM）、ファン、マザーボード、ストレージを網羅。
- **現在値 / 最小 / 最大 / 平均** 表示、ワンクリック統計リセット、検索フィルタ、ポーリング間隔変更に対応。
- 任意の指標を上部のコンパクトバーやシステムトレイへピン留め可能。

### CPU 電力制限と電源連動
- **内蔵プリセット 3 種：** 静音省電力（Silent）、日常均衡（Balanced）、性能解放（Performance）。
- **カスタムプリセット：** 持続電力（STAPM / PL1）、Slow PPT、Fast PPT / PL2、温度制限（Tctl / TjMax）、最大プロセッサ状態を作成・編集・削除可能（上下限バリデーション付き）。
- **AC / バッテリー自動切替：** 電源状態変化を検知し、割り当てたプリセットへ自動切替。全 x86 環境向けの Windows 電源ポリシー調整と、外部 `ryzenadj.exe`（任意配置）による AMD Ryzen SMU 制御に対応。

### ハードウェア情報と CPU ストレステスト
- CPU、マザーボード/BIOS、GPU、メモリ、ストレージ、OS、ディスプレイ（WMI/EDID によるパネル ID・解像度・リフレッシュレート・物理サイズ）を構造化表示し、ワンクリックでテキストコピー。
- **シングルスレッド / マルチスレッド** ストレステストおよび時間指定ベンチマーク、リアルタイム温度・クロック・電力表示。
- **高温自動停止：** 手動停止に加え、臨界温度しきい値到達時の自動停止保護を搭載。

### ネイティブ Windows 統合
- 管理者権限（`requireAdministrator`）で起動し、低レベルハードウェアへアクセス。
- **Windows タスクスケジューラ**（`/SC ONLOGON /RL HIGHEST`）による UAC ブロック回避の自動起動。
- 標準インストーラー `TinyRig-Setup.exe`（設定保持オプション付きアンインストール対応）。

---

## 動作環境

- **OS：** Windows 10 (64-bit) / Windows 11 (64-bit)
- **権限：** 管理者権限必須
- **対応ハードウェア：** 主流の Windows 10/11 x64 デスクトップ／ノート PC に対応。汎用マザーボード・GPU・クーラーのファン制御には `LibreHardwareMonitorLib` (`IControl`) を使用し、オプションで ThinkPad EC（[PawnIO](https://pawnio.eu/)）バックエンドも備えています。

---

## インストール

1. [Releases](https://github.com/Tiny1223484840/TinyRig/releases) から最新の `TinyRig-Setup.exe` をダウンロードして実行します。
2. インストール先、ショートカット、自動起動を選択して完了します。
3. **TinyRig** を起動し、UAC プロンプトで管理者権限を許可します。

また、`main` ブランチへのプッシュごとに GitHub Actions（`windows-latest`）で自動ビルドされ、**Actions** タブから成果物をダウンロードできます。

---

## ソースからのビルド

### 必要環境
- Windows 10 / 11 (64-bit)
- Git
- [Inno Setup 6](https://jrsoftware.org/isinfo.php)
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)（`net10.0-windows`、WPF / WinForms ワークロード）

### ビルド手順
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

インストーラーは `dist/TinyRig-Setup.exe` に出力されます。

---

## 安全上の注意と免責事項

> **警告 — ご利用前に必ずお読みください**
>
> TinyRig はハードウェアの低レベルインターフェース（EC、センサー、CPU 電源管理）を操作するため、**管理者権限** が必要です。
>
> - 不適切なファンカーブ、過大な電力制限、長時間のストレステストは、システムの不安定化・サーマルスロットリング・シャットダウン・ハードウェア劣化を招く可能性があります。
> - 本ソフトウェアは無保証（**"AS IS"**）で提供されます。利用に伴うデータ損失やハードウェア損傷について、作者および貢献者は一切の責任を負いません。

---

## ライセンスと謝辞

**MIT License** の下で公開されています。詳細は [LICENSE](./LICENSE) を参照してください。

*謝辞：*
- **[LibreHardwareMonitorLib](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor)** (`0.9.6`, `MPL-2.0`)
- **[System.Management](https://github.com/dotnet/runtime)** (`10.0.2`, `MIT`)
- **[PawnIO.Modules](https://github.com/namazso/PawnIO.Modules)** (`0.2.12`, `LGPL-2.1-or-later`) — `modules/LpcThinkpadEC.bin`, `modules/LpcACPIEC.bin`（無改変同梱、全文は `modules/COPYING`）
- **[RyzenAdj](https://github.com/FlyGoat/RyzenAdj)** (`LGPL-3.0`, 任意・非同梱)
- 参照：[TPFanCtrl2](https://github.com/mackid1993/TPFanCtrl2)、Linux kernel [`thinkpad_acpi.c`](https://git.kernel.org/pub/scm/linux/kernel/git/torvalds/linux.git/tree/drivers/platform/x86/thinkpad_acpi.c)。詳細は [THIRD-PARTY-NOTICES.md](./THIRD-PARTY-NOTICES.md) をご覧ください。
