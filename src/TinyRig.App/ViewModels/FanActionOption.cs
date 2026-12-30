using TinyRig.Core.Models;

namespace TinyRig.App.ViewModels;

public sealed class FanActionOption
{
    public FanActionOption(FanSetting setting, string displayName)
    {
        Setting = setting;
        DisplayName = displayName;
    }

    public FanSetting Setting { get; }

    public string DisplayName { get; }

    public override string ToString() => DisplayName;
}
