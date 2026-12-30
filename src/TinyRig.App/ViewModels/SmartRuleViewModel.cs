using System;
using System.Collections.Generic;
using System.Linq;
using TinyRig.Core.Models;

namespace TinyRig.App.ViewModels;

public sealed class SmartRuleViewModel : ObservableObject
{
    public static IReadOnlyList<double> ThresholdValues { get; } =
        Enumerable.Range(30, 76).Select(v => (double)v).ToArray();

    private readonly IReadOnlyList<FanActionOption> _actionOptions;
    private bool _enabled;
    private double _threshold;
    private FanActionOption _selectedAction;
    private bool _suppress;

    public SmartRuleViewModel(IReadOnlyList<FanActionOption> actionOptions, SmartRule model)
    {
        _actionOptions = actionOptions;
        _selectedAction = actionOptions.First(o => o.Setting.Kind == FanSettingKind.Level && o.Setting.Value == 3);
        SetFromModel(model, notify: false);
    }

    public event EventHandler? Changed;

    public IReadOnlyList<FanActionOption> ActionOptions => _actionOptions;

    public IReadOnlyList<double> ThresholdOptions => ThresholdValues;

    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (SetProperty(ref _enabled, value))
            {
                RaiseChanged();
            }
        }
    }

    public double Threshold
    {
        get => _threshold;
        set
        {
            var clamped = Math.Clamp(Math.Round(value), 30, 105);
            if (SetProperty(ref _threshold, clamped))
            {
                RaiseChanged();
            }
        }
    }

    public FanActionOption SelectedAction
    {
        get => _selectedAction;
        set
        {
            if (value is null)
            {
                return;
            }

            if (SetProperty(ref _selectedAction, value))
            {
                RaiseChanged();
            }
        }
    }

    public SmartRule ToModel() => new()
    {
        Enabled = Enabled,
        ThresholdCelsius = Threshold,
        Action = SelectedAction.Setting,
    };

    public void SetFromModel(SmartRule model, bool notify)
    {
        _suppress = !notify;
        Enabled = model.Enabled;
        Threshold = model.ThresholdCelsius;
        var option = _actionOptions.FirstOrDefault(o =>
            o.Setting.Kind == FanSettingKind.Level && model.Action.Kind == FanSettingKind.Level
            && o.Setting.Value == model.Action.Value);
        if (option is not null)
        {
            SelectedAction = option;
        }

        _suppress = false;
    }

    private void RaiseChanged()
    {
        if (!_suppress)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }
}
