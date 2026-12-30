using TinyRig.Core.Abstractions;
using TinyRig.Core.Models;
using TinyRig.Core.Monitoring;

namespace TinyRig.Core.Backends.Fallback;

/// <summary>
/// 非 ThinkPad 或未安装 PawnIO 驱动时的真实硬件只读后端（绝非模拟数据）。
/// 温度与风扇转速直接来自 <see cref="HardwareMonitorService"/> (LibreHardwareMonitorLib)。
/// </summary>
public static class ReadOnlyHardwareBackend
{
    public static BackendBundle Create(HardwareMonitorService monitorService, string reason)
    {
        var provider = new MonitorTemperatureProvider(monitorService);
        var controller = new ReadOnlyFanController(monitorService);
        return new BackendBundle(
            BackendKind.ReadOnlyHardware,
            "真实硬件（只读监控）",
            reason,
            null,
            provider,
            controller);
    }

    private sealed class MonitorTemperatureProvider : ITemperatureProvider
    {
        private readonly HardwareMonitorService _monitor;

        public MonitorTemperatureProvider(HardwareMonitorService monitor)
        {
            _monitor = monitor;
        }

        public string Name => "LibreHardwareMonitor 温度源";

        public IReadOnlyList<TemperatureReading> Read()
        {
            var snapshot = _monitor.LatestSnapshot;
            if (snapshot is null)
            {
                return Array.Empty<TemperatureReading>();
            }

            var list = new List<TemperatureReading>();
            foreach (var s in snapshot.Sensors)
            {
                if (!s.ValueType.Equals("Temperature", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var role = s.Category switch
                {
                    SensorCategory.Cpu => SensorRole.Cpu,
                    SensorCategory.Gpu => SensorRole.Gpu,
                    SensorCategory.Motherboard => SensorRole.Motherboard,
                    _ => SensorRole.Other,
                };
                list.Add(new TemperatureReading(s.Id, $"{s.HardwareName} · {s.SensorName}", role, s.Current));
            }

            return list;
        }

        public void Dispose()
        {
            // Shared HardwareMonitorService is disposed by App shell.
        }
    }

    private sealed class ReadOnlyFanController : IFanController
    {
        private readonly HardwareMonitorService _monitor;

        public ReadOnlyFanController(HardwareMonitorService monitor)
        {
            _monitor = monitor;
        }

        public string Name => "只读风扇监控";

        public FanControllerCapabilities Capabilities => FanControllerCapabilities.ReadOnly;

        public FanState ReadState()
        {
            var rpm = _monitor.LatestSnapshot?.PrimaryFanRpm;
            return new FanState(rpm, IsBiosAuto: true, AppliedSetting: null, RawStatus: "ReadOnly");
        }

        public void Apply(FanSetting setting)
        {
            throw new NotSupportedException("当前设备不支持通过 EC 写入风扇转速，已保持只读监控。");
        }

        public void RestoreBios()
        {
            // Always managed by BIOS in read-only mode.
        }

        public void Dispose()
        {
            // Shared HardwareMonitorService is disposed by App shell.
        }
    }
}
