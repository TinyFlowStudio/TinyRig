using TinyRig.Core.Abstractions;
using TinyRig.Core.Models;
using TinyRig.Core.Monitoring;

namespace TinyRig.Core.Backends.Universal;

/// <summary>
/// 通用 Windows PC 风扇控制后端（基于 LibreHardwareMonitorLib IControl 接口）。
/// 兼容主流台式机主板（SuperIO）、独立显卡（NVIDIA/AMD/Intel）、水冷控制器与支持 EC 的笔记本。
/// </summary>
public static class UniversalFanBackend
{
    public static bool TryCreate(
        HardwareMonitorService monitorService,
        out BackendBundle? bundle,
        out string reason)
    {
        bundle = null;
        var count = monitorService.ControllableFanCount;
        if (count <= 0)
        {
            reason = "未在当前主板上检测到可写入的风扇 PWM 控制通道（可能需安装 PawnIO 驱动，或笔记本固件锁定了风扇接口）。";
            return false;
        }

        var names = monitorService.GetControllableFanNames();
        var desc = count == 1
            ? $"通用 PWM 控制 · {names[0]}"
            : $"通用 PWM 控制 · 共 {count} 个风扇通道（主板/GPU/控制器）";

        bundle = new BackendBundle(
            BackendKind.UniversalHardware,
            "通用硬件风扇控制",
            desc,
            "LibreHardwareMonitorLib",
            new UniversalTemperatureProvider(monitorService),
            new UniversalFanController(monitorService));
        reason = string.Empty;
        return true;
    }

    /// <summary>将离散档位（0–7、64 全速）映射为通用 PWM 百分比（0–100%）。</summary>
    public static float LevelToPercent(FanSetting setting)
    {
        if (setting.Kind == FanSettingKind.Rpm)
        {
            return Math.Clamp(setting.Value / 60f, 0f, 100f);
        }

        return setting.Value switch
        {
            0 => 0f,
            1 => 25f,
            2 => 35f,
            3 => 45f,
            4 => 58f,
            5 => 70f,
            6 => 82f,
            7 => 92f,
            FanSetting.FullSpeedLevel => 100f,
            _ => 50f,
        };
    }

    private sealed class UniversalTemperatureProvider : ITemperatureProvider
    {
        private readonly HardwareMonitorService _monitor;

        public UniversalTemperatureProvider(HardwareMonitorService monitor)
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

    private sealed class UniversalFanController : IFanController
    {
        private readonly HardwareMonitorService _monitor;
        private bool _isBiosAuto = true;
        private FanSetting? _lastSetting;

        public UniversalFanController(HardwareMonitorService monitor)
        {
            _monitor = monitor;
        }

        public string Name => "通用硬件风扇控制器 (LHM)";

        public FanControllerCapabilities Capabilities => FanControllerCapabilities.Universal;

        public FanState ReadState()
        {
            var rpm = _monitor.LatestSnapshot?.PrimaryFanRpm;
            var status = _isBiosAuto
                ? "BIOS/Default"
                : _lastSetting.HasValue
                    ? $"{LevelToPercent(_lastSetting.Value):0}%"
                    : "Manual";
            return new FanState(rpm, _isBiosAuto, _isBiosAuto ? null : _lastSetting, status);
        }

        public void Apply(FanSetting setting)
        {
            var percent = LevelToPercent(setting);
            var applied = _monitor.ApplyAllFanPercent(percent);
            if (applied <= 0)
            {
                throw new InvalidOperationException("未能写入任何风扇 PWM 通道，请确认已以管理员身份运行且硬件支持软件调速。");
            }

            _isBiosAuto = false;
            _lastSetting = setting;
        }

        public void RestoreBios()
        {
            _monitor.RestoreAllFansDefault();
            _isBiosAuto = true;
            _lastSetting = null;
        }

        public void Dispose()
        {
            RestoreBios();
        }
    }
}
