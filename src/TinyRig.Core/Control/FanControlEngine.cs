using TinyRig.Core.Abstractions;
using TinyRig.Core.Logging;
using TinyRig.Core.Models;

namespace TinyRig.Core.Control;

/// <summary>
/// 与界面无关的风扇控制引擎。串行化所有底层读写，负责：
/// 温度采样、模式输出、智能曲线迟滞、高温/传感器故障保护、休眠与退出恢复 BIOS。
/// </summary>
public sealed class FanControlEngine : IDisposable
{
    private readonly object _lifecycleLock = new();
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly BackendBundle _backend;
    private readonly ILogSink _log;
    private readonly FanControllerCapabilities _capabilities;
    private readonly SmartCurveController _smartCurve = new();

    private AppSettings _settings;
    private FanControlMode _mode;
    private ProtectionReason _protection = ProtectionReason.None;
    private string? _protectionMessage;
    private FanSetting? _activeSetting;
    private FanSetting? _lastCommandedSetting;
    private bool _commandDirty = true;
    private bool _biosRestorePending = true;
    private bool _fallbackToFullSpeed;
    private bool _clearRestoreFailureLogged;
    private int _tempFailureCount;
    private int _goodTempStreak;
    private int _fanReadFailureCount;
    private string? _lastTemperatureError;
    private string? _lastError;
    private IReadOnlyList<TemperatureReading> _lastTemperatures = Array.Empty<TemperatureReading>();
    private double? _coreTemp;
    private int? _fanRpm;
    private SmartCurveDecision? _smartDecision;
    private long _sequence;
    private bool _reapplyAfterSuspend;
    private CancellationTokenSource? _cts;
    private Task? _loopTask;
    private volatile bool _isShutdown;
    private bool _disposed;

    public FanControlEngine(BackendBundle backend, AppSettings settings, ILogSink? log = null, bool startInBiosAuto = true)
    {
        _backend = backend ?? throw new ArgumentNullException(nameof(backend));
        _log = log ?? NullLogSink.Instance;
        _capabilities = backend.FanController.Capabilities
            ?? throw new InvalidOperationException("风扇控制器未声明能力。");

        _settings = (settings ?? new AppSettings()).Clone();
        _settings.Normalize();

        if (_capabilities.SupportsWriteControl && !_capabilities.Supports(_settings.ManualSetting))
        {
            var adjusted = SanitizeManualSetting(_settings.ManualSetting);
            _log.Warn($"当前后端不支持手动设置“{_settings.ManualSetting.DisplayName}”，已调整为“{adjusted.DisplayName}”。");
            _settings.ManualSetting = adjusted;
        }

        _mode = (startInBiosAuto || !_capabilities.SupportsWriteControl)
            ? FanControlMode.BiosAuto
            : _settings.LastMode;
        _biosRestorePending = _mode == FanControlMode.BiosAuto && _capabilities.SupportsWriteControl;
        _commandDirty = _mode != FanControlMode.BiosAuto && _capabilities.SupportsWriteControl;
        _settings.LastMode = _mode;

        if (_capabilities.SupportsWriteControl && startInBiosAuto)
        {
            _log.Info("硬件启动采用安全策略：初始模式为 BIOS 自动。");
        }
    }

    public event Action<SystemStatus>? StatusUpdated;

    public event Action<ControlAlert>? AlertRaised;

    public FanControlMode Mode => _mode;

    public ProtectionReason Protection => _protection;

    public FanControllerCapabilities Capabilities => _capabilities;

    public BackendBundle Backend => _backend;

    public AppSettings CurrentSettings => _settings.Clone();

    public string? LastError => _lastError;

    public bool IsShutdown => _isShutdown;

    public void Start()
    {
        ThrowIfDisposed();
        lock (_lifecycleLock)
        {
            if (_isShutdown)
            {
                throw new InvalidOperationException("控制引擎已关闭，无法重新启动。");
            }

            if (_cts is not null)
            {
                return;
            }

            _cts = new CancellationTokenSource();
            _loopTask = Task.Run(() => LoopAsync(_cts.Token));
        }
    }

    public async Task<SystemStatus?> PollOnceAsync(CancellationToken cancellationToken = default)
    {
        if (_isShutdown)
        {
            return null;
        }

        ThrowIfDisposed();
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_isShutdown)
            {
                return null;
            }

            cancellationToken.ThrowIfCancellationRequested();
            return await Task.Run(PollCore, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<OperationResult> SetModeAsync(FanControlMode mode, CancellationToken cancellationToken = default)
    {
        if (_isShutdown)
        {
            return OperationResult.Fail("控制引擎已关闭，无法切换模式。");
        }

        ThrowIfDisposed();
        if (!Enum.IsDefined(mode))
        {
            return OperationResult.Fail("无效的控制模式。");
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_isShutdown)
            {
                return OperationResult.Fail("控制引擎已关闭，无法切换模式。");
            }

            return await Task.Run(() => SetModeCore(mode), cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<AppSettings> UpdateSettingsAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ThrowIfDisposed();

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await Task.Run(() => UpdateSettingsCore(settings), cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SuspendAsync(CancellationToken cancellationToken = default)
    {
        if (_isShutdown)
        {
            return;
        }

        ThrowIfDisposed();
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await Task.Run(SuspendCore, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task ShutdownAsync()
    {
        CancellationTokenSource? cts;
        Task? loop;
        lock (_lifecycleLock)
        {
            if (_isShutdown)
            {
                return;
            }

            _isShutdown = true;
            cts = _cts;
            loop = _loopTask;
            _cts = null;
            _loopTask = null;
        }

        cts?.Cancel();
        if (loop is not null)
        {
            try
            {
                await loop.WaitAsync(TimeSpan.FromSeconds(4)).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                _log.Warn("等待轮询循环停止超时，继续执行退出恢复。");
            }
            catch (OperationCanceledException)
            {
                // Expected on cancel.
            }
        }

        cts?.Dispose();

        var entered = false;
        try
        {
            entered = await _gate.WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
            if (entered)
            {
                await Task.Run(RestoreForShutdownCore).ConfigureAwait(false);
            }
            else
            {
                RestoreForShutdownCore();
            }
        }
        finally
        {
            if (entered)
            {
                _gate.Release();
            }
        }
    }

    public void EmergencyRestore()
    {
        if (_isShutdown && _disposed)
        {
            return;
        }

        try
        {
            RestoreForShutdownCore();
        }
        catch (Exception ex)
        {
            _log.Error($"紧急恢复 BIOS 自动控制失败：{ex.Message}");
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            _cts?.Cancel();
        }
        catch
        {
            // Ignore.
        }

        _cts?.Dispose();
        _cts = null;
        _gate.Dispose();
    }

    private async Task LoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await PollOnceAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                _log.Error($"轮询循环异常：{ex.Message}");
            }

            var delay = Math.Clamp(_settings.PollingIntervalMs, 500, 10_000);
            try
            {
                await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private SystemStatus PollCore()
    {
        var temperatureOk = TryReadTemperaturesCore();

        if (!temperatureOk)
        {
            _tempFailureCount++;
            _goodTempStreak = 0;
            if (_tempFailureCount == 1)
            {
                _log.Warn($"温度读取失败：{_lastTemperatureError ?? "未知错误"}");
            }

            if (_capabilities.SupportsWriteControl && _tempFailureCount >= 3 && _protection != ProtectionReason.SensorFault)
            {
                var detail = _lastTemperatureError ?? "未知错误";
                EnterProtectionCore(
                    ProtectionReason.SensorFault,
                    $"连续 3 次读取温度失败（{detail}）。");
            }
        }
        else
        {
            _tempFailureCount = 0;

            if (_protection == ProtectionReason.SensorFault)
            {
                _goodTempStreak++;
                if (_goodTempStreak >= 2)
                {
                    TryClearProtectionCore("温度读数已连续两次恢复正常");
                }
            }
            else if (_protection == ProtectionReason.HighTemperature
                && _coreTemp is double recoveredCore
                && recoveredCore <= _settings.SafetyThresholdCelsius - _settings.SafetyRecoveryDeltaCelsius)
            {
                TryClearProtectionCore($"核心温度已降至 {recoveredCore:0.0}°C，低于恢复线 {_settings.SafetyThresholdCelsius - _settings.SafetyRecoveryDeltaCelsius:0}°C");
            }
        }

        if (_capabilities.SupportsWriteControl
            && temperatureOk
            && _protection == ProtectionReason.None
            && _coreTemp is double core
            && core >= _settings.SafetyThresholdCelsius)
        {
            EnterProtectionCore(ProtectionReason.HighTemperature, BuildHighTemperatureReason(core));
        }

        if (_capabilities.SupportsWriteControl && _protection == ProtectionReason.None && temperatureOk)
        {
            if (_mode == FanControlMode.BiosAuto)
            {
                if (_biosRestorePending)
                {
                    try
                    {
                        _backend.FanController.RestoreBios();
                        _biosRestorePending = false;
                        _activeSetting = null;
                        _lastCommandedSetting = null;
                        _commandDirty = false;
                        _reapplyAfterSuspend = false;
                        _lastError = null;
                    }
                    catch (Exception ex)
                    {
                        _lastError = $"交还 BIOS 自动控制失败：{ex.Message}";
                        _log.Error(_lastError);
                    }
                }
            }
            else
            {
                ApplyDesiredControlCore();
            }
        }

        RefreshFanStateQuietly();
        return EmitStatusCore();
    }

    private OperationResult SetModeCore(FanControlMode requestedMode)
    {
        if (!_capabilities.SupportsWriteControl && requestedMode != FanControlMode.BiosAuto)
        {
            return OperationResult.Fail("当前硬件环境仅支持风扇只读监控（需要支持的 ThinkPad EC + PawnIO 驱动才能写入转速档位）。");
        }

        if (_protection != ProtectionReason.None && requestedMode != FanControlMode.BiosAuto)
        {
            return OperationResult.Fail(GetProtectionRejectionMessage());
        }

        var previousMode = _mode;

        switch (requestedMode)
        {
            case FanControlMode.BiosAuto:
                if (previousMode == FanControlMode.BiosAuto && _protection == ProtectionReason.None)
                {
                    return OperationResult.Ok("当前已是 BIOS 自动模式。");
                }

                if (_capabilities.SupportsWriteControl)
                {
                    try
                    {
                        _backend.FanController.RestoreBios();
                    }
                    catch (Exception ex)
                    {
                        _lastError = $"交还 BIOS 自动控制失败：{ex.Message}";
                        _log.Error(_lastError + " 当前模式保持不变。");
                        return OperationResult.Fail($"{_lastError}。当前模式保持不变，请检查权限/驱动后重试。");
                    }
                }

                _mode = FanControlMode.BiosAuto;
                _settings.LastMode = _mode;
                _activeSetting = null;
                _lastCommandedSetting = null;
                _commandDirty = false;
                _biosRestorePending = false;
                _fallbackToFullSpeed = false;
                _reapplyAfterSuspend = false;
                _smartDecision = null;
                _smartCurve.Reset();
                _lastError = null;
                _log.Info($"模式切换：{ModeName(previousMode)} → BIOS 自动，风扇控制权已交还主板。");
                RefreshFanStateQuietly();
                EmitStatusCore();
                return OperationResult.Ok("已切换到 BIOS 自动模式，风扇控制权已交还主板。");

            case FanControlMode.Smart:
                if (previousMode == FanControlMode.Smart && _protection == ProtectionReason.None && !_commandDirty)
                {
                    return OperationResult.Ok("当前已是智能温控模式。");
                }

                var smartPrecheck = CheckBeforeTakingControl();
                if (smartPrecheck is not null)
                {
                    return smartPrecheck;
                }

                var validation = AppSettings.ValidateSmartRules(_settings.SmartRules);
                if (validation is not null)
                {
                    return OperationResult.Fail(validation);
                }

                _mode = FanControlMode.Smart;
                _commandDirty = true;
                _biosRestorePending = false;
                _reapplyAfterSuspend = false;
                _smartCurve.Reset();
                _smartDecision = null;
                _activeSetting = null;
                _lastCommandedSetting = null;
                _lastError = null;
                _fallbackToFullSpeed = false;

                if (previousMode != FanControlMode.Smart)
                {
                    _log.Info($"模式切换：{ModeName(previousMode)} → 智能温控。");
                }

                ApplyDesiredControlCore();
                if (_mode == FanControlMode.BiosAuto)
                {
                    return FinishFailedModeSwitch();
                }

                _settings.LastMode = _mode;
                RefreshFanStateQuietly();
                EmitStatusCore();
                return OperationResult.Ok($"已切换到智能温控模式（当前输出：{_activeSetting?.DisplayName ?? "—"}）。");

            case FanControlMode.Manual:
                if (previousMode == FanControlMode.Manual && _protection == ProtectionReason.None && !_commandDirty)
                {
                    return OperationResult.Ok("当前已是手动模式。");
                }

                var manualPrecheck = CheckBeforeTakingControl();
                if (manualPrecheck is not null)
                {
                    return manualPrecheck;
                }

                _mode = FanControlMode.Manual;
                _commandDirty = true;
                _biosRestorePending = false;
                _reapplyAfterSuspend = false;
                _smartDecision = null;
                _smartCurve.Reset();
                _activeSetting = null;
                _lastCommandedSetting = null;
                _lastError = null;
                _fallbackToFullSpeed = false;

                if (previousMode != FanControlMode.Manual)
                {
                    _log.Info($"模式切换：{ModeName(previousMode)} → 手动模式。");
                }

                ApplyDesiredControlCore();
                if (_mode == FanControlMode.BiosAuto)
                {
                    return FinishFailedModeSwitch();
                }

                _settings.LastMode = _mode;
                RefreshFanStateQuietly();
                EmitStatusCore();
                return OperationResult.Ok($"已切换到手动模式（当前输出：{_activeSetting?.DisplayName ?? "—"}）。");

            default:
                return OperationResult.Fail("无效的控制模式。");
        }
    }

    private OperationResult? CheckBeforeTakingControl()
    {
        if (_coreTemp is not double core)
        {
            return OperationResult.Fail("尚未读取到有效温度，暂时无法启用智能/手动控制，请稍后重试。");
        }

        if (core >= _settings.SafetyThresholdCelsius)
        {
            if (_protection == ProtectionReason.None)
            {
                EnterProtectionCore(ProtectionReason.HighTemperature, BuildHighTemperatureReason(core));
                RefreshFanStateQuietly();
                EmitStatusCore();
            }

            return OperationResult.Fail($"核心温度 {core:0.0}°C 已达到安全阈值 {_settings.SafetyThresholdCelsius:0}°C，只能使用 BIOS 自动模式。");
        }

        return null;
    }

    private OperationResult FinishFailedModeSwitch()
    {
        _settings.LastMode = FanControlMode.BiosAuto;
        RefreshFanStateQuietly();
        EmitStatusCore();
        return OperationResult.Fail(_lastError ?? "风扇控制写入失败，已退回 BIOS 自动模式。");
    }

    private AppSettings UpdateSettingsCore(AppSettings incoming)
    {
        var normalized = incoming.Clone();
        normalized.Normalize();
        normalized.LastMode = _mode;

        if (_capabilities.SupportsWriteControl && !_capabilities.Supports(normalized.ManualSetting))
        {
            normalized.ManualSetting = SanitizeManualSetting(normalized.ManualSetting);
        }

        var old = _settings;
        var rulesChanged = !RulesEqual(old.SmartRules, normalized.SmartRules);
        var hysteresisChanged = Math.Abs(old.SmartHysteresisCelsius - normalized.SmartHysteresisCelsius) > 1e-9;
        var manualChanged = old.ManualSetting != normalized.ManualSetting;
        var safetyChanged = Math.Abs(old.SafetyThresholdCelsius - normalized.SafetyThresholdCelsius) > 1e-9
            || Math.Abs(old.SafetyRecoveryDeltaCelsius - normalized.SafetyRecoveryDeltaCelsius) > 1e-9;
        var pollingChanged = old.PollingIntervalMs != normalized.PollingIntervalMs;

        _settings = normalized;

        if (rulesChanged || hysteresisChanged)
        {
            _smartCurve.Reset();
            _smartDecision = null;
            if (_mode == FanControlMode.Smart && _protection == ProtectionReason.None)
            {
                _commandDirty = true;
            }
        }

        if (manualChanged && _mode == FanControlMode.Manual && _protection == ProtectionReason.None)
        {
            _commandDirty = true;
        }

        if (safetyChanged || rulesChanged || hysteresisChanged || manualChanged || pollingChanged)
        {
            _log.Info($"设置已更新：安全阈值 {_settings.SafetyThresholdCelsius:0}°C，回差 {_settings.SmartHysteresisCelsius:0}°C，采样间隔 {_settings.PollingIntervalMs / 1000.0:0.#} 秒。");
        }

        if (!_isShutdown && (safetyChanged || rulesChanged || hysteresisChanged || manualChanged))
        {
            PollCore();
        }

        return normalized;
    }

    private void ApplyDesiredControlCore()
    {
        if (!_capabilities.SupportsWriteControl || _coreTemp is not double core)
        {
            return;
        }

        FanSetting desired;
        if (_mode == FanControlMode.Smart)
        {
            try
            {
                _smartDecision = _smartCurve.Evaluate(core, _settings.SmartRules, _settings.SmartHysteresisCelsius);
                desired = _smartDecision.Action;
            }
            catch (Exception ex)
            {
                _lastError = $"智能温控规则无效：{ex.Message}";
                _log.Error(_lastError + " 已退回 BIOS 自动模式。");
                FallBackToBiosAfterControlFailure(_lastError, alert: true);
                return;
            }
        }
        else if (_mode == FanControlMode.Manual)
        {
            desired = _capabilities.Supports(_settings.ManualSetting)
                ? _settings.ManualSetting
                : SanitizeManualSetting(_settings.ManualSetting);
        }
        else
        {
            return;
        }

        if (!_commandDirty && _lastCommandedSetting == desired)
        {
            return;
        }

        var wasReapply = _reapplyAfterSuspend;
        try
        {
            _backend.FanController.Apply(desired);
            _lastCommandedSetting = desired;
            _activeSetting = desired;
            _commandDirty = false;
            _biosRestorePending = false;
            _lastError = null;
            if (wasReapply)
            {
                _log.Info($"系统恢复后已重新应用 {ModeName(_mode)}（输出：{desired.DisplayName}）。");
            }
        }
        catch (Exception ex)
        {
            _lastError = $"应用“{desired.DisplayName}”失败：{ex.Message}";
            _log.Error($"风扇控制写入失败：{_lastError}。正在退回 BIOS 自动模式。");
            FallBackToBiosAfterControlFailure(_lastError, alert: true);
        }
        finally
        {
            if (_mode != FanControlMode.BiosAuto)
            {
                _reapplyAfterSuspend = false;
            }
        }
    }

    private void FallBackToBiosAfterControlFailure(string reason, bool alert)
    {
        _mode = FanControlMode.BiosAuto;
        _settings.LastMode = FanControlMode.BiosAuto;
        _activeSetting = null;
        _lastCommandedSetting = null;
        _commandDirty = false;
        _biosRestorePending = false;
        _smartDecision = null;
        _smartCurve.Reset();
        _reapplyAfterSuspend = false;

        if (TryRestoreBiosCore())
        {
            _fallbackToFullSpeed = false;
            var fallbackMessage = $"{reason}。已退回 BIOS 自动模式。";
            _lastError = fallbackMessage;
            _log.Warn(fallbackMessage);
            if (alert)
            {
                RaiseAlert(new ControlAlert(
                    ControlAlertKind.ControlFailure,
                    "风扇控制写入失败",
                    fallbackMessage,
                    IsCritical: false));
            }

            return;
        }

        var restoreError = _lastError;
        if (TryApplyFullSpeedCore())
        {
            _fallbackToFullSpeed = true;
            _activeSetting = FanSetting.FullSpeed;
            _lastCommandedSetting = FanSetting.FullSpeed;
            ActivateFaultLockCore(
                $"{reason}。交还 BIOS 自动控制失败（{restoreError}），已强制全速运行以保证散热。");
            return;
        }

        ActivateFaultLockCore(
            $"{reason}。交还 BIOS 自动控制失败（{restoreError}），全速回退也失败（{_lastError}）。请立即保存工作并关机。");
    }

    private void ActivateFaultLockCore(string message)
    {
        var wasAlreadyActive = _protection != ProtectionReason.None;
        _protection = ProtectionReason.SensorFault;
        _protectionMessage = message;
        _lastError = message;
        _mode = FanControlMode.BiosAuto;
        _settings.LastMode = FanControlMode.BiosAuto;
        _smartCurve.Reset();
        _smartDecision = null;
        _goodTempStreak = 0;
        _commandDirty = false;
        _biosRestorePending = false;
        _reapplyAfterSuspend = false;
        _clearRestoreFailureLogged = false;
        _log.Error(message);

        if (!wasAlreadyActive)
        {
            RaiseAlert(new ControlAlert(
                ControlAlertKind.SensorFault,
                "风扇控制异常，已进入保护",
                message,
                IsCritical: true));
        }
    }

    private void EnterProtectionCore(ProtectionReason reason, string reasonText)
    {
        var wasAlreadyActive = _protection != ProtectionReason.None;
        _protection = reason;
        _mode = FanControlMode.BiosAuto;
        _settings.LastMode = FanControlMode.BiosAuto;
        _smartCurve.Reset();
        _smartDecision = null;
        _goodTempStreak = 0;
        _commandDirty = false;
        _biosRestorePending = false;
        _fallbackToFullSpeed = false;
        _reapplyAfterSuspend = false;
        _clearRestoreFailureLogged = false;
        var trimmedReason = reasonText.TrimEnd('。', '；', ';', '.', ' ');

        if (TryRestoreBiosCore())
        {
            _activeSetting = null;
            _lastCommandedSetting = null;
            _protectionMessage = $"{trimmedReason}，已强制交还 BIOS 自动控制。";
        }
        else
        {
            var restoreError = _lastError;
            if (TryApplyFullSpeedCore())
            {
                _fallbackToFullSpeed = true;
                _activeSetting = FanSetting.FullSpeed;
                _lastCommandedSetting = FanSetting.FullSpeed;
                _protectionMessage = $"{trimmedReason}；交还 BIOS 自动控制失败（{restoreError}），已强制全速运行以保证散热。";
            }
            else
            {
                _activeSetting = null;
                _lastCommandedSetting = null;
                _protectionMessage = $"{trimmedReason}；交还 BIOS 自动控制与全速保护均失败，请立即保存工作并关机。";
            }
        }

        _log.Error(_protectionMessage);

        if (!wasAlreadyActive || reason != ProtectionReason.SensorFault)
        {
            RaiseAlert(new ControlAlert(
                reason == ProtectionReason.HighTemperature ? ControlAlertKind.HighTemperature : ControlAlertKind.SensorFault,
                reason == ProtectionReason.HighTemperature ? "高温保护已触发" : "温度/驱动异常，已进入保护",
                _protectionMessage,
                IsCritical: true));
        }
    }

    private bool TryClearProtectionCore(string reason)
    {
        if (_protection == ProtectionReason.None)
        {
            return true;
        }

        if (_fallbackToFullSpeed && !TryRestoreBiosCore())
        {
            if (!_clearRestoreFailureLogged)
            {
                _clearRestoreFailureLogged = true;
                _log.Warn($"准备解除保护时交还 BIOS 自动控制失败：{_lastError}。将继续保持保护锁定并重试。");
            }

            return false;
        }

        _protection = ProtectionReason.None;
        _protectionMessage = null;
        _fallbackToFullSpeed = false;
        _clearRestoreFailureLogged = false;
        _mode = FanControlMode.BiosAuto;
        _settings.LastMode = FanControlMode.BiosAuto;
        _activeSetting = null;
        _lastCommandedSetting = null;
        _biosRestorePending = false;
        _commandDirty = false;
        _smartDecision = null;
        _smartCurve.Reset();
        _goodTempStreak = 0;
        _lastError = null;
        _log.Info($"{reason}。保护锁定解除，当前保持 BIOS 自动模式。");
        return true;
    }

    private bool TryReadTemperaturesCore()
    {
        try
        {
            var readings = _backend.TemperatureProvider.Read() ?? Array.Empty<TemperatureReading>();
            var valid = readings
                .Where(r => r is not null
                    && !double.IsNaN(r.Celsius)
                    && !double.IsInfinity(r.Celsius)
                    && r.Celsius > -20
                    && r.Celsius <= 150)
                .ToArray();

            if (valid.Length == 0)
            {
                throw new InvalidOperationException("未读取到有效的温度传感器数据");
            }

            _lastTemperatures = valid;
            _coreTemp = valid.Max(r => r.Celsius);
            _lastTemperatureError = null;
            return true;
        }
        catch (Exception ex)
        {
            _lastTemperatureError = ex.Message;
            return false;
        }
    }

    private void RefreshFanStateQuietly()
    {
        try
        {
            var state = _backend.FanController.ReadState();
            _fanRpm = state.Rpm;
            _fanReadFailureCount = 0;
        }
        catch (Exception ex)
        {
            _fanRpm = null;
            _fanReadFailureCount++;
            if (_fanReadFailureCount == 1 || _fanReadFailureCount % 30 == 0)
            {
                _log.Warn($"风扇状态读取失败：{ex.Message}");
            }
        }
    }

    private bool TryRestoreBiosCore()
    {
        if (!_capabilities.SupportsWriteControl)
        {
            return true;
        }

        try
        {
            _backend.FanController.RestoreBios();
            return true;
        }
        catch (Exception ex)
        {
            _lastError = $"交还 BIOS 自动控制失败：{ex.Message}";
            return false;
        }
    }

    private bool TryApplyFullSpeedCore()
    {
        if (!_capabilities.SupportsWriteControl)
        {
            return false;
        }

        try
        {
            _backend.FanController.Apply(FanSetting.FullSpeed);
            return true;
        }
        catch (Exception ex)
        {
            _lastError = $"强制全速失败：{ex.Message}";
            return false;
        }
    }

    private void SuspendCore()
    {
        if (!_capabilities.SupportsWriteControl)
        {
            return;
        }

        var restored = TryRestoreBiosCore();
        if (restored)
        {
            _activeSetting = null;
            _fallbackToFullSpeed = false;
            _lastCommandedSetting = null;
            _log.Info("系统即将休眠/关机，已交还 BIOS 自动控制。");
        }
        else if (TryApplyFullSpeedCore())
        {
            _activeSetting = FanSetting.FullSpeed;
            _fallbackToFullSpeed = true;
            _lastCommandedSetting = FanSetting.FullSpeed;
            _log.Error($"系统即将休眠/关机，交还 BIOS 自动控制失败（{_lastError}），已强制全速运行。");
        }

        _commandDirty = _mode != FanControlMode.BiosAuto && _protection == ProtectionReason.None;
        _reapplyAfterSuspend = _commandDirty;
        _biosRestorePending = _mode == FanControlMode.BiosAuto;
    }

    private void RestoreForShutdownCore()
    {
        if (!_capabilities.SupportsWriteControl)
        {
            return;
        }

        for (var attempt = 1; attempt <= 3; attempt++)
        {
            if (TryRestoreBiosCore())
            {
                _activeSetting = null;
                _fallbackToFullSpeed = false;
                _lastCommandedSetting = null;
                _log.Info("退出流程：风扇控制权已交还 BIOS 自动模式。");
                return;
            }

            if (attempt < 3)
            {
                Thread.Sleep(80);
            }
        }

        var restoreError = _lastError;
        if (TryApplyFullSpeedCore())
        {
            _log.Error($"退出流程：交还 BIOS 自动控制失败（{restoreError}），已强制全速运行。");
        }
        else
        {
            _log.Error($"退出流程：交还 BIOS 自动控制与全速回退均失败：{_lastError}");
        }
    }

    private SystemStatus EmitStatusCore()
    {
        var cpu = _lastTemperatures.FirstOrDefault(r => r.Role == SensorRole.Cpu);
        string? summary;
        if (!_capabilities.SupportsWriteControl)
        {
            summary = "只读硬件监控 · 未检测到可写入的风扇 EC 接口";
        }
        else if (_protection != ProtectionReason.None)
        {
            summary = "安全保护中 · 仅允许 BIOS 自动控制";
        }
        else if (_mode == FanControlMode.Smart)
        {
            summary = _smartDecision is { } decision
                ? $"规则 {decision.StageIndex + 1}/{decision.StageCount} · {decision.ThresholdCelsius:0}°C → {_activeSetting?.ShortName ?? "—"}"
                : "等待温度数据";
        }
        else if (_mode == FanControlMode.Manual)
        {
            summary = $"手动输出 · {_activeSetting?.DisplayName ?? "等待应用"}";
        }
        else
        {
            summary = "BIOS 固件托管 · 主板曲线自动调节";
        }

        _sequence++;
        var status = new SystemStatus(
            DateTimeOffset.Now,
            _lastTemperatures.ToArray(),
            _coreTemp,
            cpu,
            _fanRpm,
            _mode,
            _protection,
            _protectionMessage,
            _activeSetting,
            summary,
            _backend.Kind,
            _backend.DisplayName,
            _backend.TransportDescription,
            _backend.ModuleName,
            _sequence,
            _lastError);

        try
        {
            StatusUpdated?.Invoke(status);
        }
        catch (Exception ex)
        {
            _log.Error($"状态通知处理异常：{ex.Message}");
        }

        return status;
    }

    private void RaiseAlert(ControlAlert alert)
    {
        try
        {
            AlertRaised?.Invoke(alert);
        }
        catch (Exception ex)
        {
            _log.Error($"告警通知处理异常：{ex.Message}");
        }
    }

    private string GetProtectionRejectionMessage()
    {
        if (_protection == ProtectionReason.HighTemperature)
        {
            var recoveryLine = _settings.SafetyThresholdCelsius - _settings.SafetyRecoveryDeltaCelsius;
            return $"高温保护生效中：核心温度需降至 {recoveryLine:0}°C 以下才能退出 BIOS 自动模式。";
        }

        return "温度/驱动保护生效中：暂时只能使用 BIOS 自动模式，待读数稳定后会自动解除锁定。";
    }

    private string BuildHighTemperatureReason(double core)
        => $"核心温度 {core:0.0}°C 已达到安全阈值 {_settings.SafetyThresholdCelsius:0}°C。";

    private FanSetting SanitizeManualSetting(FanSetting setting)
    {
        if (setting.Kind == FanSettingKind.Level && _capabilities.SupportedLevels.Contains(setting.Value))
        {
            return setting;
        }

        var fallbackLevel = _capabilities.SupportedLevels.Contains(3)
            ? 3
            : _capabilities.SupportedLevels.FirstOrDefault();
        return FanSetting.Level(fallbackLevel);
    }

    private static bool RulesEqual(IReadOnlyList<SmartRule> left, IReadOnlyList<SmartRule> right)
    {
        if (left.Count != right.Count)
        {
            return false;
        }

        for (var i = 0; i < left.Count; i++)
        {
            if (left[i].Enabled != right[i].Enabled
                || left[i].Action != right[i].Action
                || Math.Abs(left[i].ThresholdCelsius - right[i].ThresholdCelsius) > 1e-9)
            {
                return false;
            }
        }

        return true;
    }

    private static string ModeName(FanControlMode mode) => mode switch
    {
        FanControlMode.BiosAuto => "BIOS 自动",
        FanControlMode.Smart => "智能温控",
        FanControlMode.Manual => "手动模式",
        _ => "未知模式",
    };

    private void ThrowIfDisposed()
    {
        if (_disposed)
        {
            throw new ObjectDisposedException(nameof(FanControlEngine));
        }
    }
}
