namespace TinyRig.Core.Models;

/// <summary>CPU 功率限制预设模型。</summary>
public sealed class PowerPreset
{
    public const string SilentId = "builtin-silent";
    public const string BalancedId = "builtin-balanced";
    public const string PerformanceId = "builtin-performance";

    public const double MinWatts = 5;
    public const double MaxWatts = 200;
    public const double MinTempLimit = 60;
    public const double MaxTempLimit = 100;

    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Name { get; set; } = "自定义预设";

    public string Description { get; set; } = string.Empty;

    public bool IsBuiltIn { get; set; }

    /// <summary>持续功耗墙（AMD STAPM / Intel PL1），单位 W。</summary>
    public double SustainedWatts { get; set; } = 28;

    /// <summary>长时功耗墙（AMD Slow PPT），单位 W。</summary>
    public double SlowPptWatts { get; set; } = 35;

    /// <summary>短时睿频功耗墙（AMD Fast PPT / Intel PL2），单位 W。</summary>
    public double FastPptWatts { get; set; } = 45;

    /// <summary>温度墙上限（AMD Tctl / Intel TjMax 目标），单位 °C。</summary>
    public double TempLimitCelsius { get; set; } = 85;

    /// <summary>Windows 处理器最大状态百分比（50–100%）。</summary>
    public int MaxProcessorStatePercent { get; set; } = 100;

    public PowerPreset Clone() => new()
    {
        Id = Id,
        Name = Name,
        Description = Description,
        IsBuiltIn = IsBuiltIn,
        SustainedWatts = SustainedWatts,
        SlowPptWatts = SlowPptWatts,
        FastPptWatts = FastPptWatts,
        TempLimitCelsius = TempLimitCelsius,
        MaxProcessorStatePercent = MaxProcessorStatePercent,
    };

    public void Normalize()
    {
        if (string.IsNullOrWhiteSpace(Id))
        {
            Id = Guid.NewGuid().ToString("N");
        }

        Name = string.IsNullOrWhiteSpace(Name) ? "未命名预设" : Name.Trim();
        SustainedWatts = Math.Clamp(Math.Round(SustainedWatts, 1), MinWatts, MaxWatts);
        SlowPptWatts = Math.Clamp(Math.Round(SlowPptWatts, 1), SustainedWatts, MaxWatts);
        FastPptWatts = Math.Clamp(Math.Round(FastPptWatts, 1), SlowPptWatts, MaxWatts);
        TempLimitCelsius = Math.Clamp(Math.Round(TempLimitCelsius), MinTempLimit, MaxTempLimit);
        MaxProcessorStatePercent = Math.Clamp(MaxProcessorStatePercent, 50, 100);
    }

    public static string? Validate(PowerPreset preset)
    {
        if (preset is null)
        {
            return "预设不能为空。";
        }

        if (string.IsNullOrWhiteSpace(preset.Name))
        {
            return "预设名称不能为空。";
        }

        if (preset.SustainedWatts is < MinWatts or > MaxWatts)
        {
            return $"持续功耗（STAPM / PL1）必须在 {MinWatts}–{MaxWatts} W 之间。";
        }

        if (preset.SlowPptWatts < preset.SustainedWatts || preset.SlowPptWatts > MaxWatts)
        {
            return $"长时功耗（Slow PPT）必须不低于持续功耗且不超过 {MaxWatts} W。";
        }

        if (preset.FastPptWatts < preset.SlowPptWatts || preset.FastPptWatts > MaxWatts)
        {
            return $"短时睿频功耗（Fast PPT / PL2）必须不低于长时功耗且不超过 {MaxWatts} W。";
        }

        if (preset.TempLimitCelsius is < MinTempLimit or > MaxTempLimit)
        {
            return $"温度墙必须在 {MinTempLimit}–{MaxTempLimit} °C 之间。";
        }

        if (preset.MaxProcessorStatePercent is < 50 or > 100)
        {
            return "处理器最大状态必须在 50–100% 之间。";
        }

        return null;
    }

    public static List<PowerPreset> CreateBuiltIns() => new()
    {
        new PowerPreset
        {
            Id = SilentId,
            Name = "静音省电",
            Description = "低功耗墙与低温度上限，适合轻办公与低噪场景。",
            IsBuiltIn = true,
            SustainedWatts = 15,
            SlowPptWatts = 20,
            FastPptWatts = 25,
            TempLimitCelsius = 75,
            MaxProcessorStatePercent = 99,
        },
        new PowerPreset
        {
            Id = BalancedId,
            Name = "日常均衡",
            Description = "兼顾性能释放与风扇噪音的默认推荐档位。",
            IsBuiltIn = true,
            SustainedWatts = 28,
            SlowPptWatts = 35,
            FastPptWatts = 45,
            TempLimitCelsius = 85,
            MaxProcessorStatePercent = 100,
        },
        new PowerPreset
        {
            Id = PerformanceId,
            Name = "性能释放",
            Description = "较高的持续与睿频功耗上限，适合渲染、编译等重负载任务。",
            IsBuiltIn = true,
            SustainedWatts = 45,
            SlowPptWatts = 55,
            FastPptWatts = 65,
            TempLimitCelsius = 95,
            MaxProcessorStatePercent = 100,
        },
    };
}

/// <summary>当前 CPU 平台功耗调校能力描述。</summary>
public sealed record CpuPowerCapabilities(
    CpuVendorKind Vendor,
    string CpuName,
    bool SupportsWindowsPowerLimit,
    bool SupportsRyzenAdj,
    bool SupportsDirectIntelMsr,
    string StatusMessage);
