# TinyRig 开发记录

本文件供维护者追踪构建、验证、缺陷修复与发布资产变化，不记录密钥、访问令牌、用户配置或临时日志原文。版本级摘要见 [CHANGELOG.md](../CHANGELOG.md)，Release 说明见 [v1.0.0.md](releases/v1.0.0.md)。

## 2026-12-31 — 修复启动空引用并重建 v1.0.0 发布资产

### 现象与复现

- 启动已安装的 TinyRig 时弹出“TinyRig 启动失败：Object reference not set to an instance of an object.”，主界面不会打开。
- 在本地 Release 构建上通过 `dotnet TinyRig.dll` 启动（绕过 `requireAdministrator` 清单限制，仅用于诊断）后稳定复现。应用日志位于 `%LOCALAPPDATA%\TinyRig\logs\tinyrig.log`，记录到的调用链为：

  ```text
  System.NullReferenceException: Object reference not set to an instance of an object.
     at TinyRig.App.ViewModels.PowerViewModel.set_SelectedPreset(...) in PowerViewModel.cs:line 126
     at TinyRig.App.ViewModels.PowerViewModel..ctor(...) in PowerViewModel.cs:line 86
     at TinyRig.App.App.InitializeApplication() in App.xaml.cs:line 281
     at TinyRig.App.App.OnStartup(StartupEventArgs e) in App.xaml.cs:line 86
  ```

### 根因

`PowerViewModel` 构造函数先执行 `SelectedPreset = ...`，而 `SelectedPreset` 的 setter 会立刻调用 `ApplySelectedCommand.RaiseCanExecuteChanged()`、`SaveEditCommand.RaiseCanExecuteChanged()` 和 `DeletePresetCommand.RaiseCanExecuteChanged()`。这三个命令此时尚未赋值，因此每次启动都会抛出空引用异常，与是否管理员、使用通用 PWM 后端还是 ThinkPad/只读后端无关。

### 修复

提交：`45fb5aa067618c8ea3e16f5b3f1ea0e53b08f5b3`（`fix: prevent startup NullReferenceException in PowerViewModel`，已推送至 `main`）。

| 文件 | 修改 |
| --- | --- |
| `src/TinyRig.App/ViewModels/PowerViewModel.cs` | 先创建全部命令，再恢复 `SelectedPreset`；setter 中的命令通知改为空安全调用 |
| `src/TinyRig.App/App.xaml.cs` | 启动异常除弹窗外，还把完整异常与堆栈写入应用日志 |

保留原有功能与安全兜底逻辑，未改动硬件读写、热保护与 BIOS 交还路径。

### 验证记录

验证环境：Windows 11 x64、.NET SDK `10.0.405`、Inno Setup `6.7.3`；依赖为 LibreHardwareMonitorLib `0.9.6` 与 System.Management `10.0.2`。

| 项目 | 结果 |
| --- | --- |
| `dotnet restore TinyRig.sln` | 成功 |
| `dotnet build TinyRig.sln -c Release --no-restore` | 0 错误；冷构建仍有 2 个既有 `CS0649` 警告（`MainViewModel._suppressRuleChanged` 未被使用），与本次缺陷无关，未改动 |
| `dotnet run --project tests/TinyRig.CoreTests/... -c Release --no-build` | **8 项通过，0 项失败** |
| 修复后启动冒烟 | 通过 `dotnet TinyRig.dll` 启动，主窗口“TinyRig”正常出现，无错误对话框；日志不再记录启动异常 |
| 单文件发布 | 成功，`publish/TinyRig-win-x64/TinyRig.exe` 为 77,858,232 字节，SHA-256 `04cde7d11d646f068900c216a27f2f6042d6195371e70b266eea204c1dc089db` |
| Inno Setup 打包 | 成功，生成 `dist/TinyRig-Setup.exe` |
| 便携 zip | 成功；解压后的 `TinyRig.exe` 与 `modules` 下文件均与发布目录 SHA-256 一致 |
| GitHub Actions | 推送 `45fb5aa` 后 `Build Windows Installer` 运行成功：[run 52922428629](https://github.com/TinyFlowStudio/TinyRig/actions/runs/52922428629) |

说明：应用清单要求管理员权限，本轮启动冒烟使用 `dotnet TinyRig.dll` 以当前用户运行，用于验证与权限无关的 UI 构造缺陷；未在本轮重新进行管理员实机硬件控制测试。

### v1.0.0 发布资产（修复后）

| 资产 | 大小（字节） | SHA-256 |
| --- | ---: | --- |
| `TinyRig-Setup.exe` | 72,421,384 | `61d3bd382877aa83df74f2adcf6d2a93e53892a6fad5c338f62646d45183e356` |
| `TinyRig-win-x64-portable.zip` | 71,889,865 | `783c1e3bcc081b41c8ee1ed397572929be5375b8a236673803f558bd828e952a` |

- 下载页：<https://github.com/TinyFlowStudio/TinyRig/releases/tag/v1.0.0>
- 上传后通过 GitHub Release API 与 `HEAD` 请求核对：状态 `uploaded`、文件大小一致、远端 `digest` 与本地 SHA-256 一致、HTTP 200。

### 发布与运维备注

- 已安装的 `C:\Program Files\TinyRig` 不会自动更新；请重新下载并运行修复后的 `TinyRig-Setup.exe` 覆盖安装，或使用新的便携包。
- 标签 `v1.0.0` 仍指向原始提交 `83a2580`；两个 Release 资产是从 `main` 上的修复提交 `45fb5aa` 重建并覆盖上传的，因此 GitHub 按该标签自动生成的源码归档仍是修复前代码。若需让标签源码归档也包含修复，需要单独决定是否移动标签。
- 本地 Inno Setup `6.7.3` 为当前用户安装，不含可选的 `ChineseSimplified.isl`；安装脚本按设计回退到英文语言项并成功编译。CI 环境则由 GitHub Actions 自行准备 Inno Setup。
