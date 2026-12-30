using LibreHardwareMonitor.Hardware;
using TinyRig.Core.Logging;
using TinyRig.Core.Models;

namespace TinyRig.Core.Monitoring;

/// <summary>
/// 基于 LibreHardwareMonitorLib 的异步硬件传感器监控服务。
/// 在后台线程轮询并维护每个传感器的 Current / Min / Max / Average 统计值。
/// </summary>
public sealed class HardwareMonitorService : IDisposable
{
    private readonly ILogSink _log;
    private readonly object _statsLock = new();
    private readonly object _lifecycleLock = new();
    private readonly Dictionary<string, SensorStatsAccumulator> _stats = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IControl> _controls = new(StringComparer.Ordinal);
    private readonly List<string> _controlDescriptions = new();
    private readonly object _controlsLock = new();
    private readonly UpdateVisitor _visitor = new();

    private readonly TaskCompletionSource<bool> _firstScanDone = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Computer? _computer;
    private CancellationTokenSource? _cts;
    private Task? _loopTask;
    private int _pollingIntervalMs = 1000;
    private bool _disposed;

    public HardwareMonitorService(ILogSink? log = null)
    {
        _log = log ?? NullLogSink.Instance;
    }

    public event Action<HardwareMonitorSnapshot>? SnapshotUpdated;

    public HardwareMonitorSnapshot? LatestSnapshot { get; private set; }

    public int PollingIntervalMs
    {
        get => Volatile.Read(ref _pollingIntervalMs);
        set => Volatile.Write(ref _pollingIntervalMs, Math.Clamp(value, 500, 10_000));
    }

    public void Start(int initialIntervalMs = 1000)
    {
        if (_disposed)
        {
            return;
        }

        PollingIntervalMs = initialIntervalMs;
        lock (_lifecycleLock)
        {
            if (_cts is not null)
            {
                return;
            }

            _cts = new CancellationTokenSource();
            var token = _cts.Token;
            _loopTask = Task.Run(() => RunLoopAsync(token), token);
        }
    }

    public Task WaitForInitialScanAsync(TimeSpan timeout)
        => _firstScanDone.Task.WaitAsync(timeout).ContinueWith(_ => { }, TaskScheduler.Default);

    public int ControllableFanCount
    {
        get
        {
            lock (_controlsLock)
            {
                return _controls.Count;
            }
        }
    }

    public IReadOnlyList<string> GetControllableFanNames()
    {
        lock (_controlsLock)
        {
            return _controlDescriptions.ToArray();
        }
    }

    public int ApplyAllFanPercent(float percent)
    {
        var applied = 0;
        var clamped = Math.Clamp(percent, 0f, 100f);
        lock (_controlsLock)
        {
            foreach (var control in _controls.Values)
            {
                try
                {
                    var min = control.MinSoftwareValue;
                    var max = control.MaxSoftwareValue > min ? control.MaxSoftwareValue : 100f;
                    var target = Math.Clamp(clamped, min, max);
                    control.SetSoftware(target);
                    applied++;
                }
                catch
                {
                    // Skip individual channels that reject writes on this board.
                }
            }
        }

        return applied;
    }

    public void RestoreAllFansDefault()
    {
        lock (_controlsLock)
        {
            foreach (var control in _controls.Values)
            {
                try
                {
                    control.SetDefault();
                }
                catch
                {
                    // Keep restoring remaining channels.
                }
            }
        }
    }

    public void ResetStatistics()
    {
        lock (_statsLock)
        {
            _stats.Clear();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        CancellationTokenSource? cts;
        Task? loop;
        lock (_lifecycleLock)
        {
            cts = _cts;
            loop = _loopTask;
            _cts = null;
            _loopTask = null;
        }

        cts?.Cancel();
        try
        {
            loop?.Wait(TimeSpan.FromSeconds(2));
        }
        catch
        {
            // Ignore shutdown cancellation/timeout.
        }

        cts?.Dispose();
        try
        {
            RestoreAllFansDefault();
        }
        catch
        {
            // Ignore restore errors on shutdown.
        }

        try
        {
            _computer?.Close();
        }
        catch
        {
            // Ignore close errors.
        }

        _computer = null;
    }

    private async Task RunLoopAsync(CancellationToken token)
    {
        string? initWarning = null;
        try
        {
            _computer = new Computer
            {
                IsCpuEnabled = true,
                IsGpuEnabled = true,
                IsMemoryEnabled = true,
                IsMotherboardEnabled = true,
                IsControllerEnabled = true,
                IsStorageEnabled = true,
                IsBatteryEnabled = true,
                IsNetworkEnabled = false,
                IsPsuEnabled = false,
            };
            _computer.Open();
            _log.Info("硬件传感器监控引擎已启动（LibreHardwareMonitorLib）。");
        }
        catch (Exception ex)
        {
            initWarning = $"部分硬件传感器初始化失败：{ex.Message}";
            _log.Warn(initWarning);
        }

        while (!token.IsCancellationRequested)
        {
            try
            {
                var snapshot = PollOnce(initWarning);
                LatestSnapshot = snapshot;
                _firstScanDone.TrySetResult(true);
                try
                {
                    SnapshotUpdated?.Invoke(snapshot);
                }
                catch (Exception ex)
                {
                    _log.Error($"硬件监控快照分发异常：{ex.Message}");
                }
            }
            catch (Exception ex)
            {
                _log.Warn($"硬件监控采样异常：{ex.Message}");
            }

            try
            {
                await Task.Delay(PollingIntervalMs, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private HardwareMonitorSnapshot PollOnce(string? initWarning)
    {
        var samples = new List<SensorSample>();
        string? warning = initWarning;

        if (_computer is not null)
        {
            try
            {
                _computer.Accept(_visitor);
                var foundControls = new Dictionary<string, IControl>(StringComparer.Ordinal);
                var foundDescriptions = new List<string>();
                foreach (var hardware in _computer.Hardware)
                {
                    CollectHardware(hardware, samples, foundControls, foundDescriptions);
                }

                lock (_controlsLock)
                {
                    _controls.Clear();
                    _controlDescriptions.Clear();
                    foreach (var kv in foundControls)
                    {
                        _controls[kv.Key] = kv.Value;
                    }

                    _controlDescriptions.AddRange(foundDescriptions);
                }
            }
            catch (Exception ex)
            {
                warning = $"读取传感器失败：{ex.Message}";
            }
        }

        double? cpuTemp = null;
        double? cpuPower = null;
        double? cpuClock = null;
        double? cpuLoad = null;
        double? gpuTemp = null;
        double? gpuLoad = null;
        double? memLoad = null;
        int? primaryFan = null;

        foreach (var s in samples)
        {
            if (s.Category == SensorCategory.Cpu)
            {
                if (cpuTemp is null && s.ValueType == "Temperature" &&
                    (s.SensorName.Contains("Package", StringComparison.OrdinalIgnoreCase)
                     || s.SensorName.Contains("Tctl", StringComparison.OrdinalIgnoreCase)
                     || s.SensorName.Contains("Tdie", StringComparison.OrdinalIgnoreCase)
                     || s.SensorName.Contains("Core Max", StringComparison.OrdinalIgnoreCase)
                     || s.SensorName.Contains("CPU", StringComparison.OrdinalIgnoreCase)))
                {
                    cpuTemp = s.Current;
                }
                else if (cpuPower is null && s.ValueType == "Power" &&
                         (s.SensorName.Contains("Package", StringComparison.OrdinalIgnoreCase)
                          || s.SensorName.Contains("Total", StringComparison.OrdinalIgnoreCase)))
                {
                    cpuPower = s.Current;
                }
                else if (s.ValueType == "Clock" && s.SensorName.Contains("Core", StringComparison.OrdinalIgnoreCase))
                {
                    cpuClock = cpuClock.HasValue ? Math.Max(cpuClock.Value, s.Current) : s.Current;
                }
                else if (cpuLoad is null && s.ValueType == "Load" &&
                         s.SensorName.Contains("Total", StringComparison.OrdinalIgnoreCase))
                {
                    cpuLoad = s.Current;
                }
            }
            else if (s.Category == SensorCategory.Gpu)
            {
                if (gpuTemp is null && s.ValueType == "Temperature" &&
                    (s.SensorName.Contains("Core", StringComparison.OrdinalIgnoreCase)
                     || s.SensorName.Contains("Hot Spot", StringComparison.OrdinalIgnoreCase)
                     || s.SensorName.Contains("GPU", StringComparison.OrdinalIgnoreCase)))
                {
                    gpuTemp = s.Current;
                }
                else if (gpuLoad is null && s.ValueType == "Load" &&
                         s.SensorName.Contains("Core", StringComparison.OrdinalIgnoreCase))
                {
                    gpuLoad = s.Current;
                }
            }
            else if (s.Category == SensorCategory.Memory)
            {
                if (memLoad is null && s.ValueType == "Load" &&
                    s.SensorName.Equals("Memory", StringComparison.OrdinalIgnoreCase))
                {
                    memLoad = s.Current;
                }
            }
            else if (s.Category == SensorCategory.Fan)
            {
                if (s.ValueType == "Fan" && s.Current > 0 && (primaryFan is null || s.Current > primaryFan.Value))
                {
                    primaryFan = (int)Math.Round(s.Current);
                }
            }
        }

        // Fallbacks when exact sensor names vary by vendor
        cpuTemp ??= samples.FirstOrDefault(s => s.Category == SensorCategory.Cpu && s.ValueType == "Temperature")?.Current;
        cpuPower ??= samples.FirstOrDefault(s => s.Category == SensorCategory.Cpu && s.ValueType == "Power")?.Current;
        gpuTemp ??= samples.FirstOrDefault(s => s.Category == SensorCategory.Gpu && s.ValueType == "Temperature")?.Current;

        return new HardwareMonitorSnapshot(
            DateTimeOffset.Now,
            samples,
            cpuTemp,
            cpuPower,
            cpuClock,
            cpuLoad,
            gpuTemp,
            gpuLoad,
            memLoad,
            primaryFan,
            warning);
    }

    private void CollectHardware(
        IHardware hardware,
        List<SensorSample> output,
        Dictionary<string, IControl> foundControls,
        List<string> foundDescriptions)
    {
        foreach (var sensor in hardware.Sensors)
        {
            if (sensor.SensorType == SensorType.Control && sensor.Control is not null)
            {
                var ctrlId = sensor.Identifier.ToString();
                foundControls[ctrlId] = sensor.Control;
                foundDescriptions.Add($"{hardware.Name} · {sensor.Name}");
            }

            if (sensor.Value is not float raw || float.IsNaN(raw) || float.IsInfinity(raw))
            {
                continue;
            }

            if (!ShouldIncludeSensor(sensor.SensorType))
            {
                continue;
            }

            var category = MapCategory(hardware.HardwareType, sensor.SensorType);
            var (unit, typeName, isKey) = DescribeSensor(sensor.SensorType, sensor.Name, category);
            var id = sensor.Identifier.ToString();
            var value = Math.Round((double)raw, sensor.SensorType == SensorType.Fan ? 0 : 1);

            double min, max, avg;
            lock (_statsLock)
            {
                if (!_stats.TryGetValue(id, out var acc))
                {
                    acc = new SensorStatsAccumulator(value);
                    _stats[id] = acc;
                }
                else
                {
                    acc.Add(value);
                }

                min = acc.Min;
                max = acc.Max;
                avg = acc.Average;
            }

            output.Add(new SensorSample(
                id,
                hardware.Name,
                sensor.Name,
                category,
                typeName,
                unit,
                value,
                min,
                max,
                avg,
                isKey));
        }

        foreach (var sub in hardware.SubHardware)
        {
            CollectHardware(sub, output, foundControls, foundDescriptions);
        }
    }

    private static bool ShouldIncludeSensor(SensorType type) => type switch
    {
        SensorType.Temperature => true,
        SensorType.Load => true,
        SensorType.Clock => true,
        SensorType.Power => true,
        SensorType.Fan => true,
        SensorType.Data => true,
        SensorType.SmallData => true,
        SensorType.Throughput => true,
        SensorType.Voltage => true,
        _ => false,
    };

    private static SensorCategory MapCategory(HardwareType hardwareType, SensorType sensorType)
    {
        if (sensorType == SensorType.Fan)
        {
            return SensorCategory.Fan;
        }

        return hardwareType switch
        {
            HardwareType.Cpu => SensorCategory.Cpu,
            HardwareType.Memory => SensorCategory.Memory,
            HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel => SensorCategory.Gpu,
            HardwareType.Motherboard or HardwareType.SuperIO or HardwareType.EmbeddedController => SensorCategory.Motherboard,
            HardwareType.Storage => SensorCategory.Storage,
            HardwareType.Battery => SensorCategory.Battery,
            _ => SensorCategory.Other,
        };
    }

    private static (string Unit, string TypeName, bool IsKeyMetric) DescribeSensor(
        SensorType type,
        string sensorName,
        SensorCategory category)
    {
        var (unit, typeName) = type switch
        {
            SensorType.Temperature => ("°C", "Temperature"),
            SensorType.Load => ("%", "Load"),
            SensorType.Clock => ("MHz", "Clock"),
            SensorType.Power => ("W", "Power"),
            SensorType.Fan => ("RPM", "Fan"),
            SensorType.Data => ("GB", "Data"),
            SensorType.SmallData => ("MB", "Memory"),
            SensorType.Throughput => ("B/s", "Throughput"),
            SensorType.Voltage => ("V", "Voltage"),
            _ => (string.Empty, type.ToString()),
        };

        var isKey = category switch
        {
            SensorCategory.Cpu => type == SensorType.Temperature &&
                                  (sensorName.Contains("Package", StringComparison.OrdinalIgnoreCase)
                                   || sensorName.Contains("Tctl", StringComparison.OrdinalIgnoreCase)
                                   || sensorName.Contains("Core Max", StringComparison.OrdinalIgnoreCase))
                                  || type == SensorType.Load && sensorName.Contains("Total", StringComparison.OrdinalIgnoreCase)
                                  || type == SensorType.Power && sensorName.Contains("Package", StringComparison.OrdinalIgnoreCase)
                                  || type == SensorType.Clock && sensorName.Contains("Core", StringComparison.OrdinalIgnoreCase),
            SensorCategory.Memory => type == SensorType.Load || type == SensorType.Data,
            SensorCategory.Gpu => type is SensorType.Temperature or SensorType.Load or SensorType.Power or SensorType.SmallData,
            SensorCategory.Fan => true,
            SensorCategory.Storage => type == SensorType.Temperature || type == SensorType.Throughput,
            SensorCategory.Motherboard => type == SensorType.Temperature,
            _ => false,
        };

        return (unit, typeName, isKey);
    }

    private sealed class SensorStatsAccumulator
    {
        private double _sum;
        private long _count;

        public SensorStatsAccumulator(double initial)
        {
            Min = initial;
            Max = initial;
            _sum = initial;
            _count = 1;
        }

        public double Min { get; private set; }

        public double Max { get; private set; }

        public double Average => _count == 0 ? 0 : Math.Round(_sum / _count, 1);

        public void Add(double value)
        {
            if (value < Min)
            {
                Min = value;
            }

            if (value > Max)
            {
                Max = value;
            }

            _sum += value;
            _count++;
        }
    }

    private sealed class UpdateVisitor : IVisitor
    {
        public void VisitComputer(IComputer computer)
        {
            computer.Traverse(this);
        }

        public void VisitHardware(IHardware hardware)
        {
            try
            {
                hardware.Update();
            }
            catch
            {
                // Keep polling other hardware nodes when one fails.
            }

            foreach (var sub in hardware.SubHardware)
            {
                sub.Accept(this);
            }
        }

        public void VisitSensor(ISensor sensor)
        {
        }

        public void VisitParameter(IParameter parameter)
        {
        }
    }
}
