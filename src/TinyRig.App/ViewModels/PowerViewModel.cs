using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using TinyRig.App.Services;
using TinyRig.Core.Models;
using TinyRig.Core.Power;

namespace TinyRig.App.ViewModels;

public sealed class PowerPresetItemViewModel : ObservableObject
{
    private bool _isActive;

    public PowerPresetItemViewModel(PowerPreset model, bool isActive)
    {
        Model = model.Clone();
        _isActive = isActive;
    }

    public PowerPreset Model { get; private set; }

    public string Id => Model.Id;

    public string Name => Model.Name;

    public string Description => Model.Description;

    public bool IsBuiltIn => Model.IsBuiltIn;

    public bool IsCustom => !Model.IsBuiltIn;

    public string SummaryText => $"STAPM/PL1 {Model.SustainedWatts:0}W · Slow {Model.SlowPptWatts:0}W · Fast/PL2 {Model.FastPptWatts:0}W · {Model.TempLimitCelsius:0}°C";

    public bool IsActive
    {
        get => _isActive;
        set => SetProperty(ref _isActive, value);
    }

    public void UpdateModel(PowerPreset model)
    {
        Model = model.Clone();
        OnPropertiesChanged(nameof(Name), nameof(Description), nameof(SummaryText));
    }
}

public sealed class PowerViewModel : ObservableObject
{
    private readonly CpuPowerService _powerService;
    private readonly IAppActions _actions;
    private readonly Func<AppSettings> _getSettings;

    private PowerPresetItemViewModel? _selectedPreset;
    private string _editName = string.Empty;
    private string _editSustained = "28";
    private string _editSlow = "35";
    private string _editFast = "45";
    private string _editTemp = "85";
    private string _editMaxState = "100";
    private bool _autoSwitchEnabled;
    private PowerPresetItemViewModel? _acPreset;
    private PowerPresetItemViewModel? _dcPreset;
    private PowerSourceKind _currentPowerSource;
    private string _statusMessage = string.Empty;
    private bool _hasError;

    public PowerViewModel(
        CpuPowerService powerService,
        AppSettings settings,
        IAppActions actions,
        Func<AppSettings> getSettings)
    {
        _powerService = powerService;
        _actions = actions;
        _getSettings = getSettings;

        foreach (var preset in settings.PowerPresets)
        {
            Presets.Add(new PowerPresetItemViewModel(preset, preset.Id == settings.ActivePowerPresetId));
        }

        _autoSwitchEnabled = settings.AutoSwitchPowerPreset;
        _acPreset = Presets.FirstOrDefault(p => p.Id == settings.AcPowerPresetId) ?? Presets.FirstOrDefault();
        _dcPreset = Presets.FirstOrDefault(p => p.Id == settings.DcPowerPresetId) ?? Presets.FirstOrDefault();
        // Commands must exist before SelectedPreset is assigned: its setter notifies all commands.
        ApplySelectedCommand = new AsyncRelayCommand(ApplySelectedAsync, () => SelectedPreset is not null);
        NewPresetCommand = new RelayCommand(_ => CreateCustomPreset());
        SaveEditCommand = new RelayCommand(_ => SaveSelectedPresetEdits(), _ => SelectedPreset is not null && !SelectedPreset.IsBuiltIn);
        DeletePresetCommand = new RelayCommand(_ => DeleteSelectedPreset(), _ => SelectedPreset is not null && !SelectedPreset.IsBuiltIn);

        SelectedPreset = Presets.FirstOrDefault(p => p.Id == settings.ActivePowerPresetId) ?? Presets.FirstOrDefault();
        _currentPowerSource = _powerService.GetCurrentPowerSource();
    }

    public ObservableCollection<PowerPresetItemViewModel> Presets { get; } = new();

    public AsyncRelayCommand ApplySelectedCommand { get; }

    public RelayCommand NewPresetCommand { get; }

    public RelayCommand SaveEditCommand { get; }

    public RelayCommand DeletePresetCommand { get; }

    public string PlatformNotice => _powerService.Capabilities.StatusMessage;

    public string CpuName => _powerService.Capabilities.CpuName;

    public string PowerSourceText => _currentPowerSource switch
    {
        PowerSourceKind.Ac => "接通电源 (AC)",
        PowerSourceKind.Battery => "使用电池 (DC)",
        _ => "未知电源状态",
    };

    public bool IsOnBattery => _currentPowerSource == PowerSourceKind.Battery;

    public PowerPresetItemViewModel? SelectedPreset
    {
        get => _selectedPreset;
        set
        {
            if (SetProperty(ref _selectedPreset, value))
            {
                LoadEditorFromSelection();
                ApplySelectedCommand?.RaiseCanExecuteChanged();
                SaveEditCommand?.RaiseCanExecuteChanged();
                DeletePresetCommand?.RaiseCanExecuteChanged();
                OnPropertyChanged(nameof(CanEditSelected));
            }
        }
    }

    public bool CanEditSelected => _selectedPreset is not null && !_selectedPreset.IsBuiltIn;

    public string EditName
    {
        get => _editName;
        set => SetProperty(ref _editName, value);
    }

    public string EditSustained
    {
        get => _editSustained;
        set => SetProperty(ref _editSustained, value);
    }

    public string EditSlow
    {
        get => _editSlow;
        set => SetProperty(ref _editSlow, value);
    }

    public string EditFast
    {
        get => _editFast;
        set => SetProperty(ref _editFast, value);
    }

    public string EditTemp
    {
        get => _editTemp;
        set => SetProperty(ref _editTemp, value);
    }

    public string EditMaxState
    {
        get => _editMaxState;
        set => SetProperty(ref _editMaxState, value);
    }

    public bool AutoSwitchEnabled
    {
        get => _autoSwitchEnabled;
        set
        {
            if (SetProperty(ref _autoSwitchEnabled, value))
            {
                PersistPowerSettings();
                if (value)
                {
                    _ = CheckAndApplyAutoSwitchAsync();
                }
            }
        }
    }

    public PowerPresetItemViewModel? AcPreset
    {
        get => _acPreset;
        set
        {
            if (SetProperty(ref _acPreset, value))
            {
                PersistPowerSettings();
            }
        }
    }

    public PowerPresetItemViewModel? DcPreset
    {
        get => _dcPreset;
        set
        {
            if (SetProperty(ref _dcPreset, value))
            {
                PersistPowerSettings();
            }
        }
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    public bool HasError
    {
        get => _hasError;
        private set => SetProperty(ref _hasError, value);
    }

    public async Task CheckAndApplyAutoSwitchAsync()
    {
        var source = _powerService.GetCurrentPowerSource();
        var changed = source != _currentPowerSource;
        _currentPowerSource = source;
        OnPropertiesChanged(nameof(PowerSourceText), nameof(IsOnBattery));

        if (!_autoSwitchEnabled || !changed)
        {
            return;
        }

        var target = source == PowerSourceKind.Ac ? _acPreset : _dcPreset;
        if (target is null)
        {
            return;
        }

        SelectedPreset = target;
        await ApplyPresetAsync(target);
    }

    public void RefreshPowerSourceIndicator()
    {
        var source = _powerService.GetCurrentPowerSource();
        if (source != _currentPowerSource)
        {
            _currentPowerSource = source;
            OnPropertiesChanged(nameof(PowerSourceText), nameof(IsOnBattery));
            if (_autoSwitchEnabled)
            {
                _ = ApplyBoundPresetForCurrentSourceAsync();
            }
        }
    }

    private async Task ApplyBoundPresetForCurrentSourceAsync()
    {
        var target = _currentPowerSource == PowerSourceKind.Ac ? _acPreset : _dcPreset;
        if (target is not null)
        {
            SelectedPreset = target;
            await ApplyPresetAsync(target);
        }
    }

    private async Task ApplySelectedAsync()
    {
        if (SelectedPreset is null)
        {
            return;
        }

        await ApplyPresetAsync(SelectedPreset);
    }

    private async Task ApplyPresetAsync(PowerPresetItemViewModel item)
    {
        var result = await _powerService.ApplyPresetAsync(item.Model);
        HasError = !result.Success;
        StatusMessage = result.Message;
        if (result.Success)
        {
            foreach (var p in Presets)
            {
                p.IsActive = p.Id == item.Id;
            }

            PersistPowerSettings(activeId: item.Id);
        }
    }

    private void CreateCustomPreset()
    {
        var model = new PowerPreset
        {
            Id = Guid.NewGuid().ToString("N"),
            Name = $"自定义 {Presets.Count(p => !p.IsBuiltIn) + 1}",
            Description = "用户自定义功耗限制预设",
            IsBuiltIn = false,
            SustainedWatts = 25,
            SlowPptWatts = 32,
            FastPptWatts = 40,
            TempLimitCelsius = 82,
            MaxProcessorStatePercent = 100,
        };
        var vm = new PowerPresetItemViewModel(model, isActive: false);
        Presets.Add(vm);
        SelectedPreset = vm;
        PersistPowerSettings();
        HasError = false;
        StatusMessage = "已新建自定义预设，调整右侧参数后点击「保存修改」。";
    }

    private void SaveSelectedPresetEdits()
    {
        if (SelectedPreset is null || SelectedPreset.IsBuiltIn)
        {
            return;
        }

        if (!double.TryParse(_editSustained, out var sustained)
            || !double.TryParse(_editSlow, out var slow)
            || !double.TryParse(_editFast, out var fast)
            || !double.TryParse(_editTemp, out var temp)
            || !int.TryParse(_editMaxState, out var maxState))
        {
            HasError = true;
            StatusMessage = "请输入有效的数值参数。";
            return;
        }

        var candidate = SelectedPreset.Model.Clone();
        candidate.Name = _editName.Trim();
        candidate.SustainedWatts = sustained;
        candidate.SlowPptWatts = slow;
        candidate.FastPptWatts = fast;
        candidate.TempLimitCelsius = temp;
        candidate.MaxProcessorStatePercent = maxState;

        var error = PowerPreset.Validate(candidate);
        if (error is not null)
        {
            HasError = true;
            StatusMessage = error;
            return;
        }

        SelectedPreset.UpdateModel(candidate);
        PersistPowerSettings();
        HasError = false;
        StatusMessage = $"已保存预设「{candidate.Name}」。";
    }

    private void DeleteSelectedPreset()
    {
        if (SelectedPreset is null || SelectedPreset.IsBuiltIn)
        {
            return;
        }

        var removed = SelectedPreset;
        var next = Presets.FirstOrDefault(p => p.Id != removed.Id);
        Presets.Remove(removed);
        if (_acPreset?.Id == removed.Id)
        {
            _acPreset = Presets.FirstOrDefault(p => p.Id == PowerPreset.PerformanceId) ?? next;
            OnPropertyChanged(nameof(AcPreset));
        }

        if (_dcPreset?.Id == removed.Id)
        {
            _dcPreset = Presets.FirstOrDefault(p => p.Id == PowerPreset.SilentId) ?? next;
            OnPropertyChanged(nameof(DcPreset));
        }

        SelectedPreset = next;
        PersistPowerSettings();
        HasError = false;
        StatusMessage = $"已删除预设「{removed.Name}」。";
    }

    private void LoadEditorFromSelection()
    {
        if (_selectedPreset is null)
        {
            return;
        }

        var m = _selectedPreset.Model;
        EditName = m.Name;
        EditSustained = m.SustainedWatts.ToString("0.#");
        EditSlow = m.SlowPptWatts.ToString("0.#");
        EditFast = m.FastPptWatts.ToString("0.#");
        EditTemp = m.TempLimitCelsius.ToString("0");
        EditMaxState = m.MaxProcessorStatePercent.ToString();
    }

    private void PersistPowerSettings(string? activeId = null)
    {
        var settings = _getSettings();
        settings.PowerPresets = Presets.Select(p => p.Model.Clone()).ToList();
        settings.AutoSwitchPowerPreset = _autoSwitchEnabled;
        settings.AcPowerPresetId = _acPreset?.Id ?? PowerPreset.PerformanceId;
        settings.DcPowerPresetId = _dcPreset?.Id ?? PowerPreset.SilentId;
        if (!string.IsNullOrEmpty(activeId))
        {
            settings.ActivePowerPresetId = activeId;
        }

        _actions.PersistSettings(settings);
    }
}
