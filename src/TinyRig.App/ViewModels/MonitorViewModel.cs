using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using TinyRig.App.Services;
using TinyRig.Core.Models;
using TinyRig.Core.Monitoring;

namespace TinyRig.App.ViewModels;

public sealed class SensorRowViewModel : ObservableObject
{
    private double _current;
    private double _min;
    private double _max;
    private double _average;
    private bool _pinHeader;
    private bool _pinTray;

    public SensorRowViewModel(
        SensorSample sample,
        bool pinHeader,
        bool pinTray,
        Action<SensorRowViewModel> onPinChanged)
    {
        Id = sample.Id;
        HardwareName = sample.HardwareName;
        SensorName = sample.SensorName;
        Category = sample.Category;
        ValueType = sample.ValueType;
        Unit = sample.Unit;
        IsKeyMetric = sample.IsKeyMetric;
        _current = sample.Current;
        _min = sample.Min;
        _max = sample.Max;
        _average = sample.Average;
        _pinHeader = pinHeader;
        _pinTray = pinTray;
        _onPinChanged = onPinChanged;
    }

    private readonly Action<SensorRowViewModel> _onPinChanged;

    public string Id { get; }

    public string HardwareName { get; }

    public string SensorName { get; }

    public SensorCategory Category { get; }

    public string ValueType { get; }

    public string Unit { get; }

    public bool IsKeyMetric { get; }

    public string CurrentText => FormatValue(_current);

    public string MinText => FormatValue(_min);

    public string MaxText => FormatValue(_max);

    public string AvgText => FormatValue(_average);

    public string ShortLabel => SensorName.Length > 14 ? SensorName[..14] : SensorName;

    public bool PinHeader
    {
        get => _pinHeader;
        set
        {
            if (SetProperty(ref _pinHeader, value))
            {
                _onPinChanged(this);
            }
        }
    }

    public bool PinTray
    {
        get => _pinTray;
        set
        {
            if (SetProperty(ref _pinTray, value))
            {
                _onPinChanged(this);
            }
        }
    }

    public void Update(SensorSample sample)
    {
        _current = sample.Current;
        _min = sample.Min;
        _max = sample.Max;
        _average = sample.Average;
        OnPropertiesChanged(nameof(CurrentText), nameof(MinText), nameof(MaxText), nameof(AvgText));
    }

    private string FormatValue(double value)
    {
        if (Unit == "B/s")
        {
            if (value >= 1024 * 1024)
            {
                return $"{value / (1024.0 * 1024.0):0.0} MB/s";
            }

            if (value >= 1024)
            {
                return $"{value / 1024.0:0} KB/s";
            }

            return $"{value:0} B/s";
        }

        return Unit == "RPM"
            ? $"{value.ToString("N0", CultureInfo.InvariantCulture)} RPM"
            : $"{value:0.#} {Unit}".Trim();
    }
}

public sealed class SensorGroupViewModel : ObservableObject
{
    private bool _isExpanded;

    public SensorGroupViewModel(SensorCategory category, string title, bool defaultExpanded)
    {
        Category = category;
        Title = title;
        _isExpanded = defaultExpanded;
    }

    public SensorCategory Category { get; }

    public string Title { get; }

    public ObservableCollection<SensorRowViewModel> Rows { get; } = new();

    public bool IsExpanded
    {
        get => _isExpanded;
        set => SetProperty(ref _isExpanded, value);
    }

    public int Count => Rows.Count;

    public string CountText => $"{Rows.Count} 项";
}

public sealed class PinnedMetricViewModel : ObservableObject
{
    private string _valueText = "—";

    public PinnedMetricViewModel(string id, string label, string valueText)
    {
        Id = id;
        Label = label;
        _valueText = valueText;
    }

    public string Id { get; }

    public string Label { get; }

    public string ValueText
    {
        get => _valueText;
        set => SetProperty(ref _valueText, value);
    }
}

public sealed class MonitorViewModel : ObservableObject
{
    public static IReadOnlyList<int> PollingOptionsMs { get; } = new[] { 500, 1000, 2000, 3000, 5000 };

    private readonly HardwareMonitorService _monitor;
    private readonly IAppActions _actions;
    private readonly Dictionary<string, SensorRowViewModel> _rowsById = new(StringComparer.Ordinal);
    private readonly HashSet<string> _pinnedHeaderIds;
    private readonly HashSet<string> _pinnedTrayIds;

    private string _searchText = string.Empty;
    private bool _showAdvanced;
    private int _selectedPollingMs;
    private string _statusMessage = "正在初始化硬件传感器…";
    private string _cpuSummary = "—";
    private string _gpuSummary = "—";
    private string _memSummary = "—";

    public MonitorViewModel(
        HardwareMonitorService monitor,
        AppSettings settings,
        IAppActions actions)
    {
        _monitor = monitor;
        _actions = actions;
        _selectedPollingMs = settings.PollingIntervalMs;
        _pinnedHeaderIds = new HashSet<string>(settings.PinnedHeaderSensorIds, StringComparer.Ordinal);
        _pinnedTrayIds = new HashSet<string>(settings.PinnedTraySensorIds, StringComparer.Ordinal);

        ResetStatsCommand = new RelayCommand(_ => ResetStats());
        ToggleAdvancedCommand = new RelayCommand(_ =>
        {
            ShowAdvanced = !ShowAdvanced;
            RebuildGroups();
        });
    }

    public event Action<IReadOnlyList<string>, IReadOnlyList<string>>? PinsChanged;

    public ObservableCollection<SensorGroupViewModel> Groups { get; } = new();

    public ObservableCollection<PinnedMetricViewModel> HeaderPinnedMetrics { get; } = new();

    public IReadOnlyList<int> PollingIntervalOptions => PollingOptionsMs;

    public RelayCommand ResetStatsCommand { get; }

    public RelayCommand ToggleAdvancedCommand { get; }

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value ?? string.Empty))
            {
                RebuildGroups();
            }
        }
    }

    public bool ShowAdvanced
    {
        get => _showAdvanced;
        set
        {
            if (SetProperty(ref _showAdvanced, value))
            {
                OnPropertyChanged(nameof(AdvancedToggleLabel));
            }
        }
    }

    public string AdvancedToggleLabel => _showAdvanced ? "仅核心指标" : "显示全部传感器";

    public int SelectedPollingMs
    {
        get => _selectedPollingMs;
        set
        {
            if (!PollingOptionsMs.Contains(value) || !SetProperty(ref _selectedPollingMs, value))
            {
                return;
            }

            _actions.UpdateMonitorPollingInterval(value);
        }
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    public string CpuSummary
    {
        get => _cpuSummary;
        private set => SetProperty(ref _cpuSummary, value);
    }

    public string GpuSummary
    {
        get => _gpuSummary;
        private set => SetProperty(ref _gpuSummary, value);
    }

    public string MemSummary
    {
        get => _memSummary;
        private set => SetProperty(ref _memSummary, value);
    }

    public void OnSnapshot(HardwareMonitorSnapshot snapshot)
    {
        var addedAny = false;
        foreach (var sample in snapshot.Sensors)
        {
            if (_rowsById.TryGetValue(sample.Id, out var existing))
            {
                existing.Update(sample);
            }
            else
            {
                var row = new SensorRowViewModel(
                    sample,
                    _pinnedHeaderIds.Contains(sample.Id),
                    _pinnedTrayIds.Contains(sample.Id),
                    OnPinChanged);
                _rowsById[sample.Id] = row;
                addedAny = true;
            }
        }

        if (addedAny || Groups.Count == 0)
        {
            RebuildGroups();
        }

        CpuSummary = FormatPair(snapshot.CpuPackageTempCelsius, "°C", snapshot.CpuTotalLoadPercent, "%", snapshot.CpuPackagePowerWatts, "W");
        GpuSummary = FormatPair(snapshot.GpuTempCelsius, "°C", snapshot.GpuLoadPercent, "%", null, null);
        MemSummary = snapshot.MemoryLoadPercent.HasValue ? $"{snapshot.MemoryLoadPercent.Value:0.#}%" : "—";

        StatusMessage = !string.IsNullOrWhiteSpace(snapshot.Warning)
            ? snapshot.Warning!
            : $"已采集 {snapshot.Sensors.Count} 项传感器 · 更新于 {snapshot.Timestamp.LocalDateTime:HH:mm:ss}";

        RefreshPinnedViews();
    }

    private void ResetStats()
    {
        _monitor.ResetStatistics();
        StatusMessage = "已重置最小/最大/平均值统计，将在下次采样后重新累计。";
    }

    private void OnPinChanged(SensorRowViewModel row)
    {
        if (row.PinHeader)
        {
            if (_pinnedHeaderIds.Count < 6)
            {
                _pinnedHeaderIds.Add(row.Id);
            }
        }
        else
        {
            _pinnedHeaderIds.Remove(row.Id);
        }

        if (row.PinTray)
        {
            if (_pinnedTrayIds.Count < 4)
            {
                _pinnedTrayIds.Add(row.Id);
            }
        }
        else
        {
            _pinnedTrayIds.Remove(row.Id);
        }

        RefreshPinnedViews();
        PinsChanged?.Invoke(_pinnedHeaderIds.ToList(), _pinnedTrayIds.ToList());
    }

    private void RefreshPinnedViews()
    {
        HeaderPinnedMetrics.Clear();
        foreach (var id in _pinnedHeaderIds)
        {
            if (_rowsById.TryGetValue(id, out var row))
            {
                HeaderPinnedMetrics.Add(new PinnedMetricViewModel(row.Id, row.ShortLabel, row.CurrentText));
            }
        }

        var trayParts = new List<string>();
        foreach (var id in _pinnedTrayIds)
        {
            if (_rowsById.TryGetValue(id, out var row))
            {
                trayParts.Add($"{row.ShortLabel} {row.CurrentText}");
            }
        }

        _actions.UpdateTrayPinnedSummary(string.Join(" · ", trayParts));
    }

    private void RebuildGroups()
    {
        var filter = _searchText.Trim();
        var expandedMap = Groups.ToDictionary(g => g.Category, g => g.IsExpanded);

        var filtered = _rowsById.Values
            .Where(r => _showAdvanced || !string.IsNullOrEmpty(filter) || r.IsKeyMetric)
            .Where(r => string.IsNullOrEmpty(filter)
                        || r.SensorName.Contains(filter, StringComparison.OrdinalIgnoreCase)
                        || r.HardwareName.Contains(filter, StringComparison.OrdinalIgnoreCase)
                        || r.ValueType.Contains(filter, StringComparison.OrdinalIgnoreCase))
            .OrderBy(r => CategoryOrder(r.Category))
            .ThenBy(r => r.HardwareName)
            .ThenBy(r => r.SensorName)
            .GroupBy(r => r.Category);

        Groups.Clear();
        foreach (var g in filtered)
        {
            var defaultExpanded = g.Key is SensorCategory.Cpu or SensorCategory.Memory or SensorCategory.Gpu or SensorCategory.Fan
                                  || !string.IsNullOrEmpty(filter);
            var isExpanded = expandedMap.TryGetValue(g.Key, out var prev) ? prev : defaultExpanded;
            var groupVm = new SensorGroupViewModel(g.Key, CategoryTitle(g.Key), isExpanded);
            foreach (var row in g)
            {
                groupVm.Rows.Add(row);
            }

            Groups.Add(groupVm);
        }
    }

    private static string FormatPair(double? a, string unitA, double? b, string unitB, double? c, string? unitC)
    {
        var parts = new List<string>();
        if (a.HasValue)
        {
            parts.Add($"{a.Value:0}{unitA}");
        }

        if (b.HasValue)
        {
            parts.Add($"{b.Value:0}%");
        }

        if (c.HasValue && unitC is not null)
        {
            parts.Add($"{c.Value:0.0}{unitC}");
        }

        return parts.Count == 0 ? "—" : string.Join(" · ", parts);
    }

    private static int CategoryOrder(SensorCategory c) => c switch
    {
        SensorCategory.Cpu => 0,
        SensorCategory.Memory => 1,
        SensorCategory.Gpu => 2,
        SensorCategory.Fan => 3,
        SensorCategory.Motherboard => 4,
        SensorCategory.Storage => 5,
        SensorCategory.Battery => 6,
        _ => 7,
    };

    private static string CategoryTitle(SensorCategory c) => c switch
    {
        SensorCategory.Cpu => "处理器 (CPU)",
        SensorCategory.Memory => "内存 (Memory)",
        SensorCategory.Gpu => "显卡 (GPU)",
        SensorCategory.Fan => "风扇转速 (Fans)",
        SensorCategory.Motherboard => "主板传感器 (Motherboard)",
        SensorCategory.Storage => "存储硬盘 (Storage)",
        SensorCategory.Battery => "电池 (Battery)",
        _ => "其他",
    };
}
