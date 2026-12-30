using System.Text.Json;
using System.Text.Json.Serialization;

namespace TinyRig.Core.Models;

/// <summary>本地持久化配置。所有字段在保存/加载时都会经过 <see cref="Normalize"/> 修正。</summary>
public sealed class AppSettings
{
    public const int CurrentSchemaVersion = 2;

    public static IReadOnlyList<int> AllowedPollingIntervalsMs { get; } = new[] { 500, 1000, 2000, 3000, 5000 };

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    public int PollingIntervalMs { get; set; } = 1000;

    public double SafetyThresholdCelsius { get; set; } = 85;

    public double SafetyRecoveryDeltaCelsius { get; set; } = 5;

    public double SmartHysteresisCelsius { get; set; } = 3;

    public List<SmartRule> SmartRules { get; set; } = CreateDefaultRules();

    public FanSetting ManualSetting { get; set; } = FanSetting.Level(3);

    public FanControlMode LastMode { get; set; } = FanControlMode.BiosAuto;

    public bool MinimizeToTrayOnClose { get; set; } = true;

    public bool AutoStart { get; set; }

    public ThemePreference Theme { get; set; } = ThemePreference.System;

    public AppLanguage Language { get; set; } = AppLanguage.ZhCn;

    public List<string> PinnedHeaderSensorIds { get; set; } = new();

    public List<string> PinnedTraySensorIds { get; set; } = new();

    public List<PowerPreset> PowerPresets { get; set; } = PowerPreset.CreateBuiltIns();

    public string ActivePowerPresetId { get; set; } = PowerPreset.BalancedId;

    public bool AutoSwitchPowerPreset { get; set; }

    public string AcPowerPresetId { get; set; } = PowerPreset.PerformanceId;

    public string DcPowerPresetId { get; set; } = PowerPreset.SilentId;

    public double StressThermalCutoffCelsius { get; set; } = 92;

    public static List<SmartRule> CreateDefaultRules() => new()
    {
        new SmartRule { Enabled = true, ThresholdCelsius = 45, Action = FanSetting.Level(1) },
        new SmartRule { Enabled = true, ThresholdCelsius = 54, Action = FanSetting.Level(2) },
        new SmartRule { Enabled = true, ThresholdCelsius = 62, Action = FanSetting.Level(3) },
        new SmartRule { Enabled = true, ThresholdCelsius = 70, Action = FanSetting.Level(4) },
        new SmartRule { Enabled = true, ThresholdCelsius = 77, Action = FanSetting.Level(5) },
        new SmartRule { Enabled = true, ThresholdCelsius = 82, Action = FanSetting.Level(7) },
    };

    public AppSettings Clone()
    {
        return new AppSettings
        {
            SchemaVersion = SchemaVersion,
            PollingIntervalMs = PollingIntervalMs,
            SafetyThresholdCelsius = SafetyThresholdCelsius,
            SafetyRecoveryDeltaCelsius = SafetyRecoveryDeltaCelsius,
            SmartHysteresisCelsius = SmartHysteresisCelsius,
            SmartRules = SmartRules?.Select(r => new SmartRule
            {
                Enabled = r.Enabled,
                ThresholdCelsius = r.ThresholdCelsius,
                Action = r.Action,
            }).ToList() ?? new List<SmartRule>(),
            ManualSetting = ManualSetting,
            LastMode = LastMode,
            MinimizeToTrayOnClose = MinimizeToTrayOnClose,
            AutoStart = AutoStart,
            Theme = Theme,
            Language = Language,
            PinnedHeaderSensorIds = PinnedHeaderSensorIds?.Distinct().ToList() ?? new List<string>(),
            PinnedTraySensorIds = PinnedTraySensorIds?.Distinct().ToList() ?? new List<string>(),
            PowerPresets = PowerPresets?.Select(p => p.Clone()).ToList() ?? PowerPreset.CreateBuiltIns(),
            ActivePowerPresetId = ActivePowerPresetId,
            AutoSwitchPowerPreset = AutoSwitchPowerPreset,
            AcPowerPresetId = AcPowerPresetId,
            DcPowerPresetId = DcPowerPresetId,
            StressThermalCutoffCelsius = StressThermalCutoffCelsius,
        };
    }

    public void Normalize()
    {
        SchemaVersion = CurrentSchemaVersion;

        if (!Enum.IsDefined(LastMode))
        {
            LastMode = FanControlMode.BiosAuto;
        }

        if (!Enum.IsDefined(Theme))
        {
            Theme = ThemePreference.System;
        }

        if (!Enum.IsDefined(Language))
        {
            Language = AppLanguage.ZhCn;
        }

        if (!AllowedPollingIntervalsMs.Contains(PollingIntervalMs))
        {
            PollingIntervalMs = AllowedPollingIntervalsMs
                .OrderBy(v => Math.Abs(v - PollingIntervalMs))
                .First();
        }

        SafetyThresholdCelsius = Math.Clamp(Math.Round(SafetyThresholdCelsius), 70, 100);
        SafetyRecoveryDeltaCelsius = Math.Clamp(Math.Round(SafetyRecoveryDeltaCelsius), 2, 15);
        SmartHysteresisCelsius = Math.Clamp(Math.Round(SmartHysteresisCelsius), 0, 10);
        StressThermalCutoffCelsius = Math.Clamp(Math.Round(StressThermalCutoffCelsius), 70, 100);

        var rules = (SmartRules ?? new List<SmartRule>())
            .Where(r => r is not null)
            .Select(r => new SmartRule
            {
                Enabled = r.Enabled,
                ThresholdCelsius = Math.Clamp(Math.Round(r.ThresholdCelsius), 30, 105),
                Action = NormalizeSmartAction(r.Action),
            })
            .OrderBy(r => r.ThresholdCelsius)
            .Take(12)
            .ToList();

        if (rules.Count == 0)
        {
            rules = CreateDefaultRules();
        }

        if (!rules.Any(r => r.Enabled))
        {
            rules[0].Enabled = true;
        }

        SmartRules = rules;
        ManualSetting = NormalizeManualSetting(ManualSetting);
        PinnedHeaderSensorIds = (PinnedHeaderSensorIds ?? new List<string>()).Where(s => !string.IsNullOrWhiteSpace(s)).Distinct().Take(6).ToList();
        PinnedTraySensorIds = (PinnedTraySensorIds ?? new List<string>()).Where(s => !string.IsNullOrWhiteSpace(s)).Distinct().Take(4).ToList();

        var builtIns = PowerPreset.CreateBuiltIns();
        var merged = new List<PowerPreset>();
        foreach (var bi in builtIns)
        {
            merged.Add(bi);
        }

        foreach (var p in (PowerPresets ?? new List<PowerPreset>()).Where(p => p is not null && !p.IsBuiltIn))
        {
            if (merged.Any(x => x.Id == p.Id))
            {
                continue;
            }

            p.IsBuiltIn = false;
            p.Normalize();
            merged.Add(p);
        }

        PowerPresets = merged;

        if (!PowerPresets.Any(p => p.Id == ActivePowerPresetId))
        {
            ActivePowerPresetId = PowerPreset.BalancedId;
        }

        if (!PowerPresets.Any(p => p.Id == AcPowerPresetId))
        {
            AcPowerPresetId = PowerPreset.PerformanceId;
        }

        if (!PowerPresets.Any(p => p.Id == DcPowerPresetId))
        {
            DcPowerPresetId = PowerPreset.SilentId;
        }
    }

    public static string? ValidateSmartRules(IReadOnlyList<SmartRule>? rules)
    {
        if (rules is null || rules.Count == 0)
        {
            return "至少保留一条温控规则。";
        }

        if (rules.Count > 12)
        {
            return "温控规则最多 12 条。";
        }

        if (!rules.Any(r => r.Enabled))
        {
            return "至少启用一条温控规则。";
        }

        foreach (var rule in rules)
        {
            if (rule.ThresholdCelsius is < 30 or > 105)
            {
                return "规则温度必须在 30°C 到 105°C 之间。";
            }

            if (rule.Action.Kind != FanSettingKind.Level || !FanSetting.IsValidLevel(rule.Action.Value))
            {
                return "智能温控规则的风扇动作必须是 0–7 档或全速模式。";
            }
        }

        return null;
    }

    private static FanSetting NormalizeSmartAction(FanSetting action)
    {
        return action.Kind == FanSettingKind.Level && FanSetting.IsValidLevel(action.Value)
            ? action
            : FanSetting.Level(2);
    }

    private static FanSetting NormalizeManualSetting(FanSetting setting)
    {
        if (setting.Kind == FanSettingKind.Level)
        {
            return FanSetting.IsValidLevel(setting.Value) ? setting : FanSetting.Level(3);
        }

        if (setting.Kind == FanSettingKind.Rpm)
        {
            var rpm = Math.Clamp((int)Math.Round(setting.Value / 100.0) * 100, 1000, 6000);
            return FanSetting.Rpm(rpm);
        }

        return FanSetting.Level(3);
    }
}

public static class AppSettingsJson
{
    public static JsonSerializerOptions Options { get; } = CreateOptions();

    public static string Serialize(AppSettings settings) => JsonSerializer.Serialize(settings, Options);

    public static AppSettings Deserialize(string json)
    {
        var settings = JsonSerializer.Deserialize<AppSettings>(json, Options) ?? new AppSettings();
        settings.Normalize();
        return settings;
    }

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        };
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }
}
