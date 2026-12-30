using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Threading;
using TinyRig.App.Models;
using TinyRig.App.Services;
using TinyRig.Core.Abstractions;
using TinyRig.Core.Backends.ThinkPad;
using TinyRig.Core.Control;
using TinyRig.Core.Logging;
using TinyRig.Core.Models;

namespace TinyRig.App.ViewModels;

public sealed class MainViewModel : ObservableObject
{
    private const int MaxVisibleLogs = 80;

    public static IReadOnlyList<double> SafetyThresholdValues { get; } =
        Enumerable.Range(70, 31).Select(v => (double)v).ToArray();

    public static IReadOnlyList<double> RecoveryDeltaValues { get; } =
        Enumerable.Range(2, 14).Select(v => (double)v).ToArray();

    public static IReadOnlyList<double> HysteresisValues { get; } =
        Enumerable.Range(0, 11).Select(v => (double)v).ToArray();

    public static IReadOnlyList<int> PollingValues { get; } = new[] { 1, 2, 3, 5 };

    private readonly FanControlEngine _engine;
    private readonly BackendBundle _backend;
    private readonly LogStore _logStore;
    private readonly IAppActions _actions;
    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _applyTimer;
    private readonly DispatcherTimer _saveOnlyTimer;
    private readonly IReadOnlyList<FanActionOption> _actionOptions;

    private AppSettings _settings;
    private bool _initializing = true;
    private bool _applyInFlight;
    private bool _applyQueued;
    private bool _saveOnlyPending;
    private bool _suppressRuleChanged;
    private bool _autoStartBusy;
    private long _lastSequence;

    private int _activeTabIndex;
    private int _pollingIntervalSeconds;
    private double _safetyThreshold;
    private double _safetyRecoveryDelta;
    private double _hysteresis;
    private bool _minimizeToTray;
    private bool _autoStart;
    private ThemePreference _themePreference;
    private AppLanguage _language;
    private FanActionOption _manualLevelOption;
    private bool _isLogExpanded;

    private double? _coreTemp;
    private int? _fanRpm;
    private FanControlMode _mode;
    private ProtectionReason _protection = ProtectionReason.None;
    private string? _protectionMessage;
    private FanSetting? _activeSetting;
    private string? _stageSummary;
    private string? _ruleValidationMessage;
    private string _probeSummaryText = string.Empty;

    public MainViewModel(
        FanControlEngine engine,
        BackendBundle backend,
        LogStore logStore,
        IAppActions actions,
        LocalizationService loc,
        MonitorViewModel monitorVm,
        PowerViewModel powerVm,
        SpecsAndStressViewModel specsVm)
    {
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        _backend = backend ?? throw new ArgumentNullException(nameof(backend));
        _logStore = logStore ?? throw new ArgumentNullException(nameof(logStore));
        _actions = actions ?? throw new ArgumentNullException(nameof(actions));
        Loc = loc ?? throw new ArgumentNullException(nameof(loc));
        Monitor = monitorVm ?? throw new ArgumentNullException(nameof(monitorVm));
        Power = powerVm ?? throw new ArgumentNullException(nameof(powerVm));
        Specs = specsVm ?? throw new ArgumentNullException(nameof(specsVm));

        _dispatcher = Dispatcher.CurrentDispatcher;
        _settings = engine.CurrentSettings;
        _actionOptions = BuildActionOptions();

        _pollingIntervalSeconds = Math.Max(1, _settings.PollingIntervalMs / 1000);
        _safetyThreshold = _settings.SafetyThresholdCelsius;
        _safetyRecoveryDelta = _settings.SafetyRecoveryDeltaCelsius;
        _hysteresis = _settings.SmartHysteresisCelsius;
        _minimizeToTray = _settings.MinimizeToTrayOnClose;
        _autoStart = _settings.AutoStart;
        _themePreference = _settings.Theme;
        _language = _settings.Language;
        _manualLevelOption = FindLevelOption(_settings.ManualSetting.Kind == FanSettingKind.Level ? _settings.ManualSetting.Value : 3);
        _mode = engine.Mode;

        foreach (var rule in _settings.SmartRules)
        {
            var ruleVm = new SmartRuleViewModel(_actionOptions, rule);
            ruleVm.Changed += OnRuleChanged;
            Rules.Add(ruleVm);
        }

        foreach (var entry in _logStore.GetRecent().Take(MaxVisibleLogs))
        {
            Logs.Add(entry);
        }

        Monitor.PinsChanged += (headerIds, trayIds) =>
        {
            _settings.PinnedHeaderSensorIds = headerIds.ToList();
            _settings.PinnedTraySensorIds = trayIds.ToList();
            _actions.PersistSettings(_settings);
        };

        Loc.LanguageChanged += _ => OnPropertiesChanged(
            nameof(NavFanLabel), nameof(NavMonitorLabel), nameof(NavPowerLabel),
            nameof(NavSpecsLabel), nameof(NavSettingsLabel));

        OpenDataFolderCommand = new RelayCommand(_ => _actions.OpenDataFolder());
        SetBiosCommand = new AsyncRelayCommand(() => ChangeModeAsync(FanControlMode.BiosAuto), () => CanSwitchModes);
        SetSmartCommand = new AsyncRelayCommand(() => ChangeModeAsync(FanControlMode.Smart), () => CanControlFan && CanSwitchModes);
        SetManualCommand = new AsyncRelayCommand(() => ChangeModeAsync(FanControlMode.Manual), () => CanControlFan && CanSwitchModes);
        AddRuleCommand = new RelayCommand(_ => AddRule());
        RemoveRuleCommand = new RelayCommand(p => RemoveRule(p as SmartRuleViewModel));
        ToggleLogCommand = new RelayCommand(_ => IsLogExpanded = !IsLogExpanded);
        RefreshProbeCommand = new RelayCommand(_ => RefreshProbeSummary());

        _applyTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(350),
        };
        _applyTimer.Tick += OnApplyTimerTick;

        _saveOnlyTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(450),
        };
        _saveOnlyTimer.Tick += OnSaveOnlyTimerTick;

        _logStore.EntryAdded += OnLogEntry;
        RefreshProbeSummary();
        _initializing = false;
    }

    public LocalizationService Loc { get; }

    public MonitorViewModel Monitor { get; }

    public PowerViewModel Power { get; }

    public SpecsAndStressViewModel Specs { get; }

    public ObservableCollection<SmartRuleViewModel> Rules { get; } = new();

    public ObservableCollection<LogEntry> Logs { get; } = new();

    public IReadOnlyList<FanActionOption> ActionOptions => _actionOptions;

    public IReadOnlyList<double> SafetyThresholdOptions => SafetyThresholdValues;

    public IReadOnlyList<double> RecoveryDeltaOptions => RecoveryDeltaValues;

    public IReadOnlyList<double> HysteresisOptions => HysteresisValues;

    public IReadOnlyList<int> PollingIntervalOptions => PollingValues;

    public IReadOnlyList<ThemePreference> ThemeOptions { get; } =
        new[] { ThemePreference.System, ThemePreference.Light, ThemePreference.Dark };

    public IReadOnlyList<AppLanguage> LanguageOptions { get; } =
        new[] { AppLanguage.ZhCn, AppLanguage.EnUs };

    public RelayCommand OpenDataFolderCommand { get; }

    public AsyncRelayCommand SetBiosCommand { get; }

    public AsyncRelayCommand SetSmartCommand { get; }

    public AsyncRelayCommand SetManualCommand { get; }

    public RelayCommand AddRuleCommand { get; }

    public RelayCommand RemoveRuleCommand { get; }

    public RelayCommand ToggleLogCommand { get; }

    public RelayCommand RefreshProbeCommand { get; }

    // ----- Sidebar Navigation -----
    public int ActiveTabIndex
    {
        get => _activeTabIndex;
        set
        {
            if (SetProperty(ref _activeTabIndex, value))
            {
                OnPropertiesChanged(
                    nameof(IsFanTabActive),
                    nameof(IsMonitorTabActive),
                    nameof(IsPowerTabActive),
                    nameof(IsSpecsTabActive),
                    nameof(IsSettingsTabActive));
                if (value == 3)
                {
                    _ = Specs.EnsureSpecsLoadedAsync();
                }
            }
        }
    }

    public bool IsFanTabActive
    {
        get => _activeTabIndex == 0;
        set { if (value) ActiveTabIndex = 0; }
    }

    public bool IsMonitorTabActive
    {
        get => _activeTabIndex == 1;
        set { if (value) ActiveTabIndex = 1; }
    }

    public bool IsPowerTabActive
    {
        get => _activeTabIndex == 2;
        set { if (value) ActiveTabIndex = 2; }
    }

    public bool IsSpecsTabActive
    {
        get => _activeTabIndex == 3;
        set { if (value) ActiveTabIndex = 3; }
    }

    public bool IsSettingsTabActive
    {
        get => _activeTabIndex == 4;
        set { if (value) ActiveTabIndex = 4; }
    }

    public string NavFanLabel => Loc.NavFan;
    public string NavMonitorLabel => Loc.NavMonitor;
    public string NavPowerLabel => Loc.NavPower;
    public string NavSpecsLabel => Loc.NavSpecs;
    public string NavSettingsLabel => Loc.NavSettings;

    // ----- Backend & Telemetry -----
    public bool CanControlFan => _backend.CanControlFan;

    public bool IsReadOnlyFan => !_backend.CanControlFan;

    public string BackendHeadline => _backend.DisplayName;

    public string BackendDetail => _backend.TransportDescription;

    public string CoreTempText => _coreTemp.HasValue
        ? Math.Round(_coreTemp.Value, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture) + "°C"
        : "—°C";

    public string FanRpmText => _fanRpm.HasValue
        ? _fanRpm.Value.ToString("N0", CultureInfo.InvariantCulture) + " RPM"
        : "— RPM";

    public string ModeName => _mode switch
    {
        FanControlMode.BiosAuto => "BIOS 自动",
        FanControlMode.Smart => "智能温控",
        FanControlMode.Manual => "手动模式",
        _ => "—",
    };

    public string TemperatureState
    {
        get
        {
            if (_protection != ProtectionReason.None || (_coreTemp.HasValue && _coreTemp.Value >= _safetyThreshold))
            {
                return "Danger";
            }

            return _coreTemp.HasValue && _coreTemp.Value >= _safetyThreshold - 8 ? "Warm" : "Normal";
        }
    }

    public bool IsBiosSelected => _mode == FanControlMode.BiosAuto;

    public bool IsSmartSelected => _mode == FanControlMode.Smart;

    public bool IsManualSelected => _mode == FanControlMode.Manual;

    public bool IsBiosInfoVisible => _mode == FanControlMode.BiosAuto;

    public bool IsSmartEditorVisible => _mode == FanControlMode.Smart && CanControlFan;

    public bool IsManualEditorVisible => _mode == FanControlMode.Manual && CanControlFan;

    public bool IsProtectionActive => _protection != ProtectionReason.None;

    public bool CanSwitchModes => !IsProtectionActive;

    public string ProtectionTitle => _protection switch
    {
        ProtectionReason.HighTemperature => "高温保护已触发",
        ProtectionReason.SensorFault => "传感器/驱动故障保护",
        _ => string.Empty,
    };

    public string ProtectionMessage => _protectionMessage ?? string.Empty;

    public string StageSummaryText => _stageSummary ?? string.Empty;

    public string RuleValidationMessage => _ruleValidationMessage ?? string.Empty;

    public bool HasRuleValidationError => !string.IsNullOrEmpty(_ruleValidationMessage);

    public string ProbeSummaryText
    {
        get => _probeSummaryText;
        private set => SetProperty(ref _probeSummaryText, value);
    }

    // ----- Editable Fan & App Settings -----
    public int PollingIntervalSeconds
    {
        get => _pollingIntervalSeconds;
        set
        {
            if (!PollingValues.Contains(value) || !SetProperty(ref _pollingIntervalSeconds, value))
            {
                return;
            }

            _actions.UpdateMonitorPollingInterval(value * 1000);
            QueueApplySettings();
        }
    }

    public double SafetyThreshold
    {
        get => _safetyThreshold;
        set
        {
            var clamped = Math.Clamp(Math.Round(value), 70, 100);
            if (!SetProperty(ref _safetyThreshold, clamped))
            {
                return;
            }

            _ = ApplySettingsNowAsync();
        }
    }

    public double SafetyRecoveryDelta
    {
        get => _safetyRecoveryDelta;
        set
        {
            var clamped = Math.Clamp(Math.Round(value), 2, 15);
            if (!SetProperty(ref _safetyRecoveryDelta, clamped))
            {
                return;
            }

            _ = ApplySettingsNowAsync();
        }
    }

    public double Hysteresis
    {
        get => _hysteresis;
        set
        {
            var clamped = Math.Clamp(Math.Round(value), 0, 10);
            if (SetProperty(ref _hysteresis, clamped))
            {
                QueueApplySettings();
            }
        }
    }

    public FanActionOption SelectedManualLevelOption
    {
        get => _manualLevelOption;
        set
        {
            if (value is null || ReferenceEquals(value, _manualLevelOption))
            {
                return;
            }

            _manualLevelOption = value;
            OnPropertyChanged();
            QueueApplySettings();
        }
    }

    public bool MinimizeToTrayOnClose
    {
        get => _minimizeToTray;
        set
        {
            if (SetProperty(ref _minimizeToTray, value))
            {
                _settings.MinimizeToTrayOnClose = value;
                QueueSettingsSaveOnly();
            }
        }
    }

    public bool AutoStart
    {
        get => _autoStart;
        set
        {
            if (_autoStartBusy)
            {
                OnPropertyChanged();
                return;
            }

            if (SetProperty(ref _autoStart, value))
            {
                _ = ApplyAutoStartAsync(value);
            }
        }
    }

    public ThemePreference SelectedTheme
    {
        get => _themePreference;
        set
        {
            if (SetProperty(ref _themePreference, value))
            {
                _settings.Theme = value;
                _actions.ApplyTheme(value);
                QueueSettingsSaveOnly();
            }
        }
    }

    public AppLanguage SelectedLanguage
    {
        get => _language;
        set
        {
            if (SetProperty(ref _language, value))
            {
                _settings.Language = value;
                _actions.ApplyLanguage(value);
                QueueSettingsSaveOnly();
            }
        }
    }

    public bool IsLogExpanded
    {
        get => _isLogExpanded;
        set => SetProperty(ref _isLogExpanded, value);
    }

    public AppSettings GetCurrentSettings() => _settings;

    public void OnStatus(SystemStatus status)
    {
        if (status.Sequence <= _lastSequence)
        {
            return;
        }

        _lastSequence = status.Sequence;
        _coreTemp = status.CoreTemperatureCelsius;
        _fanRpm = status.FanRpm;
        _mode = status.Mode;
        _protection = status.Protection;
        _protectionMessage = status.ProtectionMessage;
        _activeSetting = status.ActiveSetting;
        _stageSummary = status.StageSummary;

        OnPropertiesChanged(
            nameof(CoreTempText),
            nameof(FanRpmText),
            nameof(ModeName),
            nameof(TemperatureState),
            nameof(IsBiosSelected),
            nameof(IsSmartSelected),
            nameof(IsManualSelected),
            nameof(IsBiosInfoVisible),
            nameof(IsSmartEditorVisible),
            nameof(IsManualEditorVisible),
            nameof(IsProtectionActive),
            nameof(CanSwitchModes),
            nameof(ProtectionTitle),
            nameof(ProtectionMessage),
            nameof(StageSummaryText));
        RaiseModeCommandStates();

        if (_settings.LastMode != status.Mode)
        {
            _settings.LastMode = status.Mode;
            _actions.PersistSettings(_settings);
        }
    }

    public async Task FlushAsync()
    {
        _saveOnlyTimer.Stop();
        PersistSaveOnly();
        _applyTimer.Stop();
        var deadline = Environment.TickCount64 + 2500;
        while (_applyInFlight && Environment.TickCount64 < deadline)
        {
            await Task.Delay(30);
        }

        await ApplySettingsNowAsync();
        PersistSaveOnly();
    }

    private void RefreshProbeSummary()
    {
        try
        {
            var probe = ThinkPadBackend.Probe(ThinkPadBackend.DefaultModulesDirectory);
            ProbeSummaryText =
                $"设备：{probe.DeviceModel}\n" +
                $"ThinkPad EC：{(probe.IsThinkPad ? "是" : "否")}  |  管理员：{(probe.IsAdministrator ? "是" : "否")}\n" +
                $"PawnIO：{probe.PawnIoMessage}\n" +
                $"官方模块：{probe.ModulesMessage}";
        }
        catch (Exception ex)
        {
            ProbeSummaryText = $"硬件诊断失败：{ex.Message}";
        }
    }

    private async Task ChangeModeAsync(FanControlMode mode)
    {
        var result = await _engine.SetModeAsync(mode);
        if (!result.Success)
        {
            await _actions.ShowMessageAsync("模式切换提示", result.Message);
        }
    }

    private async Task ApplyAutoStartAsync(bool enabled)
    {
        _autoStartBusy = true;
        try
        {
            var result = await _actions.SetAutoStartAsync(enabled);
            if (result.Success)
            {
                _settings.AutoStart = enabled;
                _actions.PersistSettings(_settings);
                _logStore.Info(result.Message);
            }
            else
            {
                _autoStart = !enabled;
                OnPropertyChanged(nameof(AutoStart));
                await _actions.ShowMessageAsync("开机自启设置失败", result.Message);
            }
        }
        finally
        {
            _autoStartBusy = false;
        }
    }

    private void AddRule()
    {
        if (Rules.Count >= 12)
        {
            SetRuleValidation("最多 12 条规则。");
            return;
        }

        var nextTemp = Rules.Count == 0 ? 50 : Math.Min(100, Rules.Max(r => r.Threshold) + 5);
        var model = new SmartRule { Enabled = true, ThresholdCelsius = nextTemp, Action = FanSetting.Level(4) };
        var vm = new SmartRuleViewModel(_actionOptions, model);
        vm.Changed += OnRuleChanged;
        Rules.Add(vm);
        QueueApplySettings();
    }

    private void RemoveRule(SmartRuleViewModel? rule)
    {
        if (rule is null || Rules.Count <= 1)
        {
            SetRuleValidation("至少保留一条温控规则。");
            return;
        }

        rule.Changed -= OnRuleChanged;
        Rules.Remove(rule);
        QueueApplySettings();
    }

    private void OnRuleChanged(object? sender, EventArgs e)
    {
        if (!_suppressRuleChanged)
        {
            QueueApplySettings();
        }
    }

    private void OnApplyTimerTick(object? sender, EventArgs e)
    {
        _applyTimer.Stop();
        _ = ApplySettingsNowAsync();
    }

    private void OnSaveOnlyTimerTick(object? sender, EventArgs e)
    {
        _saveOnlyTimer.Stop();
        PersistSaveOnly();
    }

    private void QueueApplySettings()
    {
        if (_initializing)
        {
            return;
        }

        _applyTimer.Stop();
        _applyTimer.Start();
    }

    private void QueueSettingsSaveOnly()
    {
        if (_initializing)
        {
            return;
        }

        _saveOnlyPending = true;
        _saveOnlyTimer.Stop();
        _saveOnlyTimer.Start();
    }

    private void PersistSaveOnly()
    {
        if (!_saveOnlyPending)
        {
            return;
        }

        _saveOnlyPending = false;
        _actions.PersistSettings(_settings);
    }

    private async Task ApplySettingsNowAsync()
    {
        if (_initializing)
        {
            return;
        }

        _applyTimer.Stop();
        if (_applyInFlight)
        {
            _applyQueued = true;
            return;
        }

        _applyInFlight = true;
        try
        {
            do
            {
                _applyQueued = false;
                await ApplySettingsOnceAsync();
            }
            while (_applyQueued);
        }
        finally
        {
            _applyInFlight = false;
        }
    }

    private async Task ApplySettingsOnceAsync()
    {
        var models = Rules.Select(r => r.ToModel()).ToList();
        var validation = AppSettings.ValidateSmartRules(models);
        List<SmartRule> rulesForEngine;
        if (validation is null)
        {
            rulesForEngine = models.OrderBy(r => r.ThresholdCelsius).ToList();
            SetRuleValidation(null);
        }
        else
        {
            SetRuleValidation(validation);
            rulesForEngine = _settings.SmartRules.Select(r => new SmartRule
            {
                Enabled = r.Enabled,
                ThresholdCelsius = r.ThresholdCelsius,
                Action = r.Action,
            }).ToList();
        }

        var next = _settings.Clone();
        next.PollingIntervalMs = _pollingIntervalSeconds * 1000;
        next.SafetyThresholdCelsius = _safetyThreshold;
        next.SafetyRecoveryDeltaCelsius = _safetyRecoveryDelta;
        next.SmartHysteresisCelsius = _hysteresis;
        next.SmartRules = rulesForEngine;
        next.ManualSetting = _manualLevelOption.Setting;
        next.MinimizeToTrayOnClose = _minimizeToTray;
        next.AutoStart = _autoStart;
        next.Theme = _themePreference;
        next.Language = _language;

        var applied = await _engine.UpdateSettingsAsync(next);
        applied.AutoStart = _autoStart;
        applied.Theme = _themePreference;
        applied.Language = _language;
        applied.PinnedHeaderSensorIds = _settings.PinnedHeaderSensorIds;
        applied.PinnedTraySensorIds = _settings.PinnedTraySensorIds;
        applied.PowerPresets = _settings.PowerPresets;
        applied.ActivePowerPresetId = _settings.ActivePowerPresetId;
        applied.AutoSwitchPowerPreset = _settings.AutoSwitchPowerPreset;
        applied.AcPowerPresetId = _settings.AcPowerPresetId;
        applied.DcPowerPresetId = _settings.DcPowerPresetId;
        applied.StressThermalCutoffCelsius = _settings.StressThermalCutoffCelsius;

        _settings = applied;
        _actions.PersistSettings(_settings);
    }

    private void SetRuleValidation(string? message)
    {
        _ruleValidationMessage = message;
        OnPropertiesChanged(nameof(RuleValidationMessage), nameof(HasRuleValidationError));
    }

    private void RaiseModeCommandStates()
    {
        SetBiosCommand.RaiseCanExecuteChanged();
        SetSmartCommand.RaiseCanExecuteChanged();
        SetManualCommand.RaiseCanExecuteChanged();
    }

    private void OnLogEntry(LogEntry entry)
    {
        _ = _dispatcher.BeginInvoke(new Action(() =>
        {
            Logs.Insert(0, entry);
            while (Logs.Count > MaxVisibleLogs)
            {
                Logs.RemoveAt(Logs.Count - 1);
            }
        }));
    }

    private static IReadOnlyList<FanActionOption> BuildActionOptions() => new[]
    {
        new FanActionOption(FanSetting.Level(0), "关闭 / 0%"),
        new FanActionOption(FanSetting.Level(1), "1 档 (~25%)"),
        new FanActionOption(FanSetting.Level(2), "2 档 (~35%)"),
        new FanActionOption(FanSetting.Level(3), "3 档 (~45%)"),
        new FanActionOption(FanSetting.Level(4), "4 档 (~58%)"),
        new FanActionOption(FanSetting.Level(5), "5 档 (~70%)"),
        new FanActionOption(FanSetting.Level(6), "6 档 (~82%)"),
        new FanActionOption(FanSetting.Level(7), "7 档 (~92%)"),
        new FanActionOption(FanSetting.FullSpeed, "全速 (100%)"),
    };

    private FanActionOption FindLevelOption(int level)
        => _actionOptions.FirstOrDefault(o => o.Setting.Value == level) ?? _actionOptions[3];
}
