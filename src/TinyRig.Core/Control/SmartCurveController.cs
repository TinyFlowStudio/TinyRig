using TinyRig.Core.Models;

namespace TinyRig.Core.Control;

public sealed record SmartCurveDecision(
    int StageIndex,
    int StageCount,
    double ThresholdCelsius,
    FanSetting Action,
    int RisingTargetIndex);

/// <summary>
/// 智能温控曲线状态机。
/// 升温时立即进入新档位；降温时必须低于“当前档位阈值 - 回差温度”才允许降档。
/// </summary>
public sealed class SmartCurveController
{
    private readonly List<SmartRule> _activeRules = new();
    private double _hysteresis = double.NaN;
    private int _currentIndex = -1;

    public int CurrentStageIndex => _currentIndex;

    public void Reset()
    {
        _currentIndex = -1;
    }

    public SmartCurveDecision Evaluate(double temperatureCelsius, IReadOnlyList<SmartRule> rules, double hysteresisCelsius)
    {
        ArgumentNullException.ThrowIfNull(rules);

        var active = rules
            .Where(r => r.Enabled)
            .OrderBy(r => r.ThresholdCelsius)
            .Select(r => new SmartRule
            {
                Enabled = true,
                ThresholdCelsius = r.ThresholdCelsius,
                Action = r.Action,
            })
            .ToList();

        if (active.Count == 0)
        {
            throw new InvalidOperationException("没有启用的智能温控规则。");
        }

        var hysteresis = Math.Max(0, hysteresisCelsius);
        if (!RulesEqual(_activeRules, active) || Math.Abs(_hysteresis - hysteresis) > 1e-9)
        {
            _activeRules.Clear();
            _activeRules.AddRange(active);
            _hysteresis = hysteresis;
            _currentIndex = -1;
        }

        var target = 0;
        for (var i = active.Count - 1; i >= 0; i--)
        {
            if (temperatureCelsius >= active[i].ThresholdCelsius)
            {
                target = i;
                break;
            }
        }

        if (_currentIndex < 0)
        {
            _currentIndex = target;
        }
        else if (target > _currentIndex)
        {
            _currentIndex = target;
        }
        else if (target < _currentIndex)
        {
            var next = _currentIndex;
            while (next > target && temperatureCelsius < active[next].ThresholdCelsius - hysteresis)
            {
                next--;
            }

            _currentIndex = next;
        }

        _currentIndex = Math.Clamp(_currentIndex, 0, active.Count - 1);
        return new SmartCurveDecision(
            _currentIndex,
            active.Count,
            active[_currentIndex].ThresholdCelsius,
            active[_currentIndex].Action,
            target);
    }

    private static bool RulesEqual(IReadOnlyList<SmartRule> left, IReadOnlyList<SmartRule> right)
    {
        if (left.Count != right.Count)
        {
            return false;
        }

        for (var i = 0; i < left.Count; i++)
        {
            if (!left[i].Enabled
                || left[i].Action != right[i].Action
                || Math.Abs(left[i].ThresholdCelsius - right[i].ThresholdCelsius) > 1e-9)
            {
                return false;
            }
        }

        return true;
    }
}
