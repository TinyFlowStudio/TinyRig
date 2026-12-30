using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using System.Windows;
using TinyRig.App.Services;
using TinyRig.Core.Models;
using TinyRig.Core.StressTest;
using TinyRig.Core.SystemInfo;

namespace TinyRig.App.ViewModels;

public sealed class SpecsAndStressViewModel : ObservableObject
{
    public static IReadOnlyList<int> TimedDurationSecondsOptions { get; } = new[] { 15, 30, 60, 120 };
    public static IReadOnlyList<double> ThermalCutoffOptions { get; } = new double[] { 80, 85, 90, 92, 95, 98 };

    private readonly HardwareSpecsService _specsService;
    private readonly CpuStressService _stressService;
    private readonly IAppActions _actions;
    private readonly Func<double?> _tempReader;
    private readonly Func<AppSettings> _getSettings;

    private string _formattedSummary = string.Empty;
    private string _specsStatus = "点击刷新以读取整机硬件参数…";
    private bool _specsLoaded;
    private bool _isLoadingSpecs;

    private bool _isMultiThread = true;
    private bool _isTimedBenchmark;
    private int _selectedDurationSeconds = 30;
    private double _thermalCutoffCelsius = 92;
    private bool _isStressRunning;
    private double _progressPercent;
    private string _scoreText = "—";
    private string _elapsedText = "00:00";
    private string _stressStatus = "就绪。运行期间请留意散热与温度变化。";
    private bool _stoppedByThermal;

    private string _liveTempText = "— °C";
    private string _liveClockText = "— MHz";
    private string _livePowerText = "— W";

    public SpecsAndStressViewModel(
        HardwareSpecsService specsService,
        CpuStressService stressService,
        AppSettings settings,
        IAppActions actions,
        Func<double?> tempReader,
        Func<AppSettings> getSettings)
    {
        _specsService = specsService;
        _stressService = stressService;
        _actions = actions;
        _tempReader = tempReader;
        _getSettings = getSettings;
        _thermalCutoffCelsius = settings.StressThermalCutoffCelsius;

        RefreshSpecsCommand = new AsyncRelayCommand(LoadSpecsAsync);
        CopySpecsCommand = new RelayCommand(_ => CopySpecs(), _ => !string.IsNullOrEmpty(_formattedSummary));
        StartStressCommand = new RelayCommand(_ => StartStress(), _ => !_isStressRunning);
        StopStressCommand = new RelayCommand(_ => StopStress(), _ => _isStressRunning);
    }

    public ObservableCollection<HardwareSpecItem> SpecItems { get; } = new();

    public IReadOnlyList<int> DurationOptions => TimedDurationSecondsOptions;

    public IReadOnlyList<double> CutoffOptions => ThermalCutoffOptions;

    public AsyncRelayCommand RefreshSpecsCommand { get; }

    public RelayCommand CopySpecsCommand { get; }

    public RelayCommand StartStressCommand { get; }

    public RelayCommand StopStressCommand { get; }

    public string SpecsStatus
    {
        get => _specsStatus;
        private set => SetProperty(ref _specsStatus, value);
    }

    public bool IsLoadingSpecs
    {
        get => _isLoadingSpecs;
        private set => SetProperty(ref _isLoadingSpecs, value);
    }

    public bool IsMultiThread
    {
        get => _isMultiThread;
        set
        {
            if (SetProperty(ref _isMultiThread, value))
            {
                OnPropertyChanged(nameof(IsSingleThread));
            }
        }
    }

    public bool IsSingleThread
    {
        get => !_isMultiThread;
        set => IsMultiThread = !value;
    }

    public bool IsTimedBenchmark
    {
        get => _isTimedBenchmark;
        set
        {
            if (SetProperty(ref _isTimedBenchmark, value))
            {
                OnPropertyChanged(nameof(IsContinuous));
            }
        }
    }

    public bool IsContinuous
    {
        get => !_isTimedBenchmark;
        set => IsTimedBenchmark = !value;
    }

    public int SelectedDurationSeconds
    {
        get => _selectedDurationSeconds;
        set => SetProperty(ref _selectedDurationSeconds, value);
    }

    public double ThermalCutoffCelsius
    {
        get => _thermalCutoffCelsius;
        set
        {
            if (SetProperty(ref _thermalCutoffCelsius, value))
            {
                _stressService.UpdateThermalCutoff(value);
                var settings = _getSettings();
                settings.StressThermalCutoffCelsius = value;
                _actions.PersistSettings(settings);
            }
        }
    }

    public bool IsStressRunning
    {
        get => _isStressRunning;
        private set
        {
            if (SetProperty(ref _isStressRunning, value))
            {
                StartStressCommand.RaiseCanExecuteChanged();
                StopStressCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public double ProgressPercent
    {
        get => _progressPercent;
        private set => SetProperty(ref _progressPercent, value);
    }

    public string ScoreText
    {
        get => _scoreText;
        private set => SetProperty(ref _scoreText, value);
    }

    public string ElapsedText
    {
        get => _elapsedText;
        private set => SetProperty(ref _elapsedText, value);
    }

    public string StressStatus
    {
        get => _stressStatus;
        private set => SetProperty(ref _stressStatus, value);
    }

    public bool StoppedByThermal
    {
        get => _stoppedByThermal;
        private set => SetProperty(ref _stoppedByThermal, value);
    }

    public string LiveTempText
    {
        get => _liveTempText;
        private set => SetProperty(ref _liveTempText, value);
    }

    public string LiveClockText
    {
        get => _liveClockText;
        private set => SetProperty(ref _liveClockText, value);
    }

    public string LivePowerText
    {
        get => _livePowerText;
        private set => SetProperty(ref _livePowerText, value);
    }

    public async Task EnsureSpecsLoadedAsync()
    {
        if (!_specsLoaded && !_isLoadingSpecs)
        {
            await LoadSpecsAsync();
        }
    }

    public void UpdateLiveTelemetry(double? tempCelsius, double? clockMhz, double? powerWatts)
    {
        LiveTempText = tempCelsius.HasValue ? $"{tempCelsius.Value:0.0} °C" : "— °C";
        LiveClockText = clockMhz.HasValue ? $"{clockMhz.Value:0} MHz" : "— MHz";
        LivePowerText = powerWatts.HasValue ? $"{powerWatts.Value:0.0} W" : "— W";
    }

    public void OnStressProgress(StressProgressSnapshot snapshot)
    {
        IsStressRunning = snapshot.IsRunning;
        ElapsedText = snapshot.Elapsed.ToString(@"mm\:ss");
        ScoreText = snapshot.Score > 0 ? $"{snapshot.Score:0.0} pts" : "—";
        StoppedByThermal = snapshot.StoppedByThermalCutoff;
        StressStatus = snapshot.StatusMessage;

        if (snapshot.TargetDuration is { TotalSeconds: > 0 } target)
        {
            ProgressPercent = Math.Clamp(snapshot.Elapsed.TotalSeconds / target.TotalSeconds * 100.0, 0, 100);
        }
        else
        {
            ProgressPercent = snapshot.IsRunning ? 100 : 0;
        }
    }

    private async Task LoadSpecsAsync()
    {
        IsLoadingSpecs = true;
        SpecsStatus = "正在读取 WMI / EDID 硬件信息…";
        try
        {
            var specs = await _specsService.CollectAsync();
            SpecItems.Clear();
            foreach (var item in specs.Items)
            {
                SpecItems.Add(item);
            }

            _formattedSummary = specs.FormattedSummary;
            _specsLoaded = true;
            SpecsStatus = $"共 {specs.Items.Count} 项 · 更新于 {specs.CollectedAt.LocalDateTime:HH:mm:ss}";
            CopySpecsCommand.RaiseCanExecuteChanged();
        }
        catch (Exception ex)
        {
            SpecsStatus = $"读取硬件参数失败：{ex.Message}";
        }
        finally
        {
            IsLoadingSpecs = false;
        }
    }

    private void CopySpecs()
    {
        if (string.IsNullOrEmpty(_formattedSummary))
        {
            return;
        }

        try
        {
            Clipboard.SetText(_formattedSummary);
            SpecsStatus = "已复制全部硬件配置文本到剪贴板。";
        }
        catch (Exception ex)
        {
            SpecsStatus = $"复制失败：{ex.Message}";
        }
    }

    private void StartStress()
    {
        StoppedByThermal = false;
        ProgressPercent = 0;
        ScoreText = "—";
        ElapsedText = "00:00";
        var mode = _isMultiThread ? StressMode.MultiThread : StressMode.SingleThread;
        var durKind = _isTimedBenchmark ? StressDurationKind.Timed : StressDurationKind.Continuous;
        var dur = _isTimedBenchmark ? TimeSpan.FromSeconds(_selectedDurationSeconds) : (TimeSpan?)null;

        IsStressRunning = true;
        StressStatus = "正在启动压力测试…";
        _stressService.Start(mode, durKind, dur, _thermalCutoffCelsius, _tempReader);
    }

    private void StopStress()
    {
        _stressService.Stop();
        IsStressRunning = false;
    }
}
