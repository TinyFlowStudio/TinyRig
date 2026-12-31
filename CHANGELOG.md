# Changelog

All notable changes to TinyRig are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [1.0.0] - 2026-12-31

### Added

- Initial public TinyRig v1.0.0 release: a compact Windows hardware utility covering fan control, sensor monitoring, CPU power presets, hardware specifications, and CPU stress testing.
- Universal Windows PC fan control through LibreHardwareMonitorLib (`IControl`), with an optional ThinkPad EC (PawnIO) backend and automatic BIOS failsafe handover.
- Five focused UI modules: Fan Control, Hardware Monitor, Power Limits, Specs & Stress Test, and Settings.
- Windows installer via Inno Setup plus a self-contained `win-x64` portable package.

### Fixed

- Fixed a startup `NullReferenceException` in `PowerViewModel`: the constructor restored `SelectedPreset` before initializing `ApplySelectedCommand`, `SaveEditCommand`, and `DeletePresetCommand`, so the setter notified commands that did not exist yet. Commands are now created first, and the setter uses null-safe notifications.

### Changed

- Startup failures now write the full exception and stack trace to the TinyRig log before the Chinese error dialog is shown, making future launch problems diagnosable from the log.
- Rebuilt the `v1.0.0` installer and portable release assets from `main` commit `45fb5aa`; see [docs/DEVELOPMENT_LOG.md](./docs/DEVELOPMENT_LOG.md) for verification details and SHA-256 checksums.

[1.0.0]: https://github.com/TinyFlowStudio/TinyRig/releases/tag/v1.0.0
