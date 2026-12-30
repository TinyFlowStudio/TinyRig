namespace TinyRig.Core.Models;

public sealed record HardwareSpecItem(string Category, string Label, string Value);

public sealed record SystemHardwareSpecs(
    IReadOnlyList<HardwareSpecItem> Items,
    string FormattedSummary,
    DateTimeOffset CollectedAt);

public sealed record StressProgressSnapshot(
    bool IsRunning,
    StressMode Mode,
    StressDurationKind DurationKind,
    TimeSpan Elapsed,
    TimeSpan? TargetDuration,
    double Score,
    double OpsPerSecond,
    bool StoppedByThermalCutoff,
    string StatusMessage);
