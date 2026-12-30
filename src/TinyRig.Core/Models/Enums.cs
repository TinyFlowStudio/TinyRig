namespace TinyRig.Core.Models;

/// <summary>用户可选择的风扇控制模式。</summary>
public enum FanControlMode
{
    BiosAuto = 0,
    Smart = 1,
    Manual = 2,
}

/// <summary>风扇输出的指定方式：离散档位或目标转速。</summary>
public enum FanSettingKind
{
    Level = 0,
    Rpm = 1,
}

/// <summary>温度传感器在界面中的大致角色。</summary>
public enum SensorRole
{
    Cpu = 0,
    Gpu = 1,
    Motherboard = 2,
    Other = 3,
}

/// <summary>安全保护当前生效的原因。</summary>
public enum ProtectionReason
{
    None = 0,
    HighTemperature = 1,
    SensorFault = 2,
}

/// <summary>真实硬件后端类型（兼容通用 Windows PC 与笔记本 EC）。</summary>
public enum BackendKind
{
    UniversalHardware = 0,
    ThinkPadEc = 1,
    ReadOnlyHardware = 2,
}

public enum LogLevel
{
    Info = 0,
    Warning = 1,
    Error = 2,
}

public enum ControlAlertKind
{
    HighTemperature = 0,
    SensorFault = 1,
    ControlFailure = 2,
}

public enum ThemePreference
{
    System = 0,
    Light = 1,
    Dark = 2,
}

public enum AppLanguage
{
    ZhCn = 0,
    EnUs = 1,
}

public enum SensorCategory
{
    Cpu = 0,
    Memory = 1,
    Gpu = 2,
    Fan = 3,
    Motherboard = 4,
    Storage = 5,
    Battery = 6,
    Other = 7,
}

public enum PowerSourceKind
{
    Unknown = 0,
    Ac = 1,
    Battery = 2,
}

public enum CpuVendorKind
{
    Unknown = 0,
    Amd = 1,
    Intel = 2,
}

public enum StressMode
{
    MultiThread = 0,
    SingleThread = 1,
}

public enum StressDurationKind
{
    Continuous = 0,
    Timed = 1,
}
