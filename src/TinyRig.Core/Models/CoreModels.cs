namespace TinyRig.Core.Models;

/// <summary>从风扇控制器回读到的状态。</summary>
public sealed record FanState(
    int? Rpm,
    bool IsBiosAuto,
    FanSetting? AppliedSetting,
    string? RawStatus = null);

/// <summary>单个温度传感器的一次读数（摄氏度）。</summary>
public sealed record TemperatureReading(string Id, string Name, SensorRole Role, double Celsius);

/// <summary>智能温控规则：温度达到阈值时输出指定档位。</summary>
public sealed class SmartRule
{
    public bool Enabled { get; set; } = true;

    public double ThresholdCelsius { get; set; }

    public FanSetting Action { get; set; }
}

/// <summary>风扇控制后端声明的能力。</summary>
public sealed record FanControllerCapabilities(
    IReadOnlyList<int> SupportedLevels,
    bool SupportsWriteControl,
    bool SupportsTargetRpm,
    int MinRpm,
    int MaxRpm,
    int RpmStep,
    bool HasTachometer)
{
    public static FanControllerCapabilities Universal { get; } = new(
        FanSetting.Levels,
        SupportsWriteControl: true,
        SupportsTargetRpm: false,
        MinRpm: 0,
        MaxRpm: 0,
        RpmStep: 0,
        HasTachometer: true);

    public static FanControllerCapabilities ThinkPad { get; } = new(
        FanSetting.Levels,
        SupportsWriteControl: true,
        SupportsTargetRpm: false,
        MinRpm: 0,
        MaxRpm: 0,
        RpmStep: 0,
        HasTachometer: true);

    public static FanControllerCapabilities ReadOnly { get; } = new(
        Array.Empty<int>(),
        SupportsWriteControl: false,
        SupportsTargetRpm: false,
        MinRpm: 0,
        MaxRpm: 0,
        RpmStep: 0,
        HasTachometer: true);

    public bool Supports(FanSetting setting)
    {
        if (!SupportsWriteControl || !setting.IsValid)
        {
            return false;
        }

        if (setting.Kind == FanSettingKind.Level)
        {
            return SupportedLevels.Contains(setting.Value);
        }

        if (!SupportsTargetRpm || RpmStep <= 0)
        {
            return false;
        }

        return setting.Value >= MinRpm
            && setting.Value <= MaxRpm
            && (setting.Value - MinRpm) % RpmStep == 0;
    }
}

/// <summary>控制引擎发布给界面的只读状态快照。</summary>
public sealed record SystemStatus(
    DateTimeOffset Timestamp,
    IReadOnlyList<TemperatureReading> Temperatures,
    double? CoreTemperatureCelsius,
    TemperatureReading? CpuReading,
    int? FanRpm,
    FanControlMode Mode,
    ProtectionReason Protection,
    string? ProtectionMessage,
    FanSetting? ActiveSetting,
    string? StageSummary,
    BackendKind BackendKind,
    string BackendName,
    string TransportDescription,
    string? ModuleName,
    long Sequence,
    string? LastError)
{
    public bool CanControlFan => BackendKind is BackendKind.UniversalHardware or BackendKind.ThinkPadEc;

    public bool IsProtectionActive => Protection != ProtectionReason.None;
}

public sealed record OperationResult(bool Success, string Message)
{
    public static OperationResult Ok(string message = "") => new(true, message);

    public static OperationResult Fail(string message) => new(false, message);
}

public sealed record ControlAlert(ControlAlertKind Kind, string Title, string Message, bool IsCritical);
