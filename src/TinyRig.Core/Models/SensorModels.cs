namespace TinyRig.Core.Models;

/// <summary>单个硬件传感器的实时读数与统计值。</summary>
public sealed record SensorSample(
    string Id,
    string HardwareName,
    string SensorName,
    SensorCategory Category,
    string ValueType,
    string Unit,
    double Current,
    double Min,
    double Max,
    double Average,
    bool IsKeyMetric);

/// <summary>一次完整的硬件传感器轮询快照。</summary>
public sealed record HardwareMonitorSnapshot(
    DateTimeOffset Timestamp,
    IReadOnlyList<SensorSample> Sensors,
    double? CpuPackageTempCelsius,
    double? CpuPackagePowerWatts,
    double? CpuClockMhz,
    double? CpuTotalLoadPercent,
    double? GpuTempCelsius,
    double? GpuLoadPercent,
    double? MemoryLoadPercent,
    int? PrimaryFanRpm,
    string? Warning);
