using System.Text.Json.Serialization;

namespace TinyRig.Core.Models;

/// <summary>
/// 一次风扇输出目标。档位 0–7 与 ThinkPad EC 的 0x00–0x07 对应，64（0x40）表示全速。
/// </summary>
public readonly record struct FanSetting(FanSettingKind Kind, int Value)
{
    public const int FullSpeedLevel = 64;

    public static IReadOnlyList<int> Levels { get; } = new[] { 0, 1, 2, 3, 4, 5, 6, 7, FullSpeedLevel };

    public static FanSetting Level(int level) => new(FanSettingKind.Level, level);

    public static FanSetting Rpm(int rpm) => new(FanSettingKind.Rpm, rpm);

    public static FanSetting FullSpeed => Level(FullSpeedLevel);

    [JsonIgnore]
    public bool IsFullSpeed => Kind == FanSettingKind.Level && Value == FullSpeedLevel;

    [JsonIgnore]
    public bool IsValid => Kind switch
    {
        FanSettingKind.Level => IsValidLevel(Value),
        FanSettingKind.Rpm => Value is >= 500 and <= 8000,
        _ => false,
    };

    public static bool IsValidLevel(int level) => level is >= 0 and <= 7 or FullSpeedLevel;

    [JsonIgnore]
    public string DisplayName => Kind switch
    {
        FanSettingKind.Level => Value switch
        {
            0 => "关闭（0 档）",
            FullSpeedLevel => "全速模式（0x40）",
            >= 1 and <= 7 => $"{Value} 档",
            _ => $"无效档位 {Value}",
        },
        FanSettingKind.Rpm => $"{Value} RPM",
        _ => "无效设置",
    };

    [JsonIgnore]
    public string ShortName => Kind switch
    {
        FanSettingKind.Level => Value switch
        {
            0 => "Off",
            FullSpeedLevel => "Max",
            _ => $"L{Value}",
        },
        FanSettingKind.Rpm => $"{Value} RPM",
        _ => "—",
    };

    public override string ToString() => DisplayName;
}
