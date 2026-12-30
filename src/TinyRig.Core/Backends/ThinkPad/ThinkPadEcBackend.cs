using System.Security.Cryptography;
using TinyRig.Core.Abstractions;
using TinyRig.Core.Logging;
using TinyRig.Core.Models;

namespace TinyRig.Core.Backends.ThinkPad;

public sealed record ThinkPadHardwareProbeResult(
    bool IsAdministrator,
    bool IsThinkPad,
    string DeviceModel,
    bool PawnIoServiceInstalled,
    bool PawnIoDeviceAccessible,
    string PawnIoMessage,
    bool ModulesReady,
    string ModulesMessage,
    string ModulesDirectory);

public static class ThinkPadBackend
{
    public const string LpcThinkpadEcFile = "LpcThinkpadEC.bin";
    public const string LpcAcpiEcFile = "LpcACPIEC.bin";

    private const string LpcThinkpadEcSha256 = "54BBF7F10D3511ABFFF167597485926DDF1587045F6AE849671CFAA85F97A1DB";
    private const string LpcAcpiEcSha256 = "C38FD116E7AFF4D1FDB0A494E296BE0A6708E5A22FC72F14587442FB7F8F7906";

    public static string DefaultModulesDirectory => Path.Combine(AppContext.BaseDirectory, "modules");

    public static ThinkPadHardwareProbeResult Probe(string? modulesDirectory = null)
    {
        var directory = modulesDirectory ?? DefaultModulesDirectory;
        var identity = ThinkPadDetector.Detect();
        var serviceInstalled = PawnIoModuleDevice.IsServiceRegistered;
        var (accessible, openError) = PawnIoModuleDevice.TestOpen();
        var pawnMessage = accessible
            ? "PawnIO 设备可访问"
            : PawnIoException.Describe(openError, "打开 PawnIO 设备");

        var thinkpadModuleOk = IsOfficialModule(Path.Combine(directory, LpcThinkpadEcFile), LpcThinkpadEcSha256);
        var acpiModuleOk = IsOfficialModule(Path.Combine(directory, LpcAcpiEcFile), LpcAcpiEcSha256);
        var modulesReady = thinkpadModuleOk || acpiModuleOk;
        var modulesMessage = (thinkpadModuleOk, acpiModuleOk) switch
        {
            (true, true) => "官方模块完整（LpcThinkpadEC + LpcACPIEC），SHA-256 校验通过",
            (true, false) => "检测到 LpcThinkpadEC（SHA-256 通过）",
            (false, true) => "检测到 LpcACPIEC（SHA-256 通过）",
            _ => "未找到可用的官方模块或校验失败",
        };

        return new ThinkPadHardwareProbeResult(
            WindowsEnvironment.IsAdministrator,
            identity.IsThinkPad,
            identity.Model,
            serviceInstalled,
            accessible,
            pawnMessage,
            modulesReady,
            modulesMessage,
            directory);
    }

    public static bool TryCreate(
        string? modulesDirectory,
        ILogSink? log,
        out BackendBundle? bundle,
        out string error)
    {
        bundle = null;
        error = string.Empty;
        log ??= NullLogSink.Instance;
        var directory = modulesDirectory ?? DefaultModulesDirectory;

        var identity = ThinkPadDetector.Detect();
        if (!identity.IsThinkPad)
        {
            error = $"当前设备（{identity.Model}）非 ThinkPad EC 平台，风扇控制已进入只读监控模式。";
            return false;
        }

        if (!WindowsEnvironment.IsAdministrator)
        {
            error = "真实硬件控制需要管理员权限。";
            return false;
        }

        var candidates = new List<ModuleCandidate>();
        var thinkpadModulePath = Path.Combine(directory, LpcThinkpadEcFile);
        if (File.Exists(thinkpadModulePath))
        {
            candidates.Add(new ModuleCandidate(
                "LpcThinkpadEC",
                thinkpadModulePath,
                LpcThinkpadEcSha256,
                ThinkPadEcTransport.Type1DataPort,
                ThinkPadEcTransport.Type1ControlPort));
        }

        var acpiModulePath = Path.Combine(directory, LpcAcpiEcFile);
        if (File.Exists(acpiModulePath))
        {
            candidates.Add(new ModuleCandidate(
                "LpcACPIEC",
                acpiModulePath,
                LpcAcpiEcSha256,
                ThinkPadEcTransport.Type2DataPort,
                ThinkPadEcTransport.Type2ControlPort));
        }

        if (candidates.Count == 0)
        {
            error = $"未找到 PawnIO 模块文件（{directory}）。";
            return false;
        }

        var errors = new List<string>();
        foreach (var candidate in candidates)
        {
            PawnIoModuleDevice? device = null;
            try
            {
                log.Info($"正在连接 ThinkPad EC：{candidate.ModuleName}...");
                device = PawnIoModuleDevice.Open();
                device.LoadModule(candidate.FullPath, candidate.ExpectedSha256);

                var transport = new ThinkPadEcTransport(device, candidate.DataPort, candidate.ControlPort, candidate.ModuleName);
                device = null;

                if (!transport.TryValidate(out var validationError))
                {
                    errors.Add($"{candidate.ModuleName}：{validationError}");
                    transport.Dispose();
                    continue;
                }

                var provider = new ThinkPadEcTemperatureProvider(transport);
                var controller = new ThinkPadEcFanController(transport);
                bundle = new BackendBundle(
                    BackendKind.ThinkPadEc,
                    "ThinkPad EC (PawnIO)",
                    $"PawnIO · {candidate.ModuleName} · {transport.PortDescription}",
                    candidate.ModuleName,
                    provider,
                    controller);
                log.Info($"已连接 ThinkPad EC：{candidate.ModuleName} ({transport.PortDescription})。");
                return true;
            }
            catch (Exception ex)
            {
                errors.Add($"{candidate.ModuleName}：{ex.Message}");
                log.Warn($"连接 {candidate.ModuleName} 失败：{ex.Message}");
            }
            finally
            {
                device?.Dispose();
            }
        }

        error = string.Join("；", errors);
        return false;
    }

    private static bool IsOfficialModule(string path, string expectedSha256)
    {
        try
        {
            if (!File.Exists(path))
            {
                return false;
            }

            var hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
            return hash.Equals(expectedSha256, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private sealed record ModuleCandidate(
        string ModuleName,
        string FullPath,
        string ExpectedSha256,
        ushort DataPort,
        ushort ControlPort);
}

public sealed class ThinkPadEcTemperatureProvider : ITemperatureProvider
{
    private static readonly SensorSpec[] Sensors =
    {
        new(0x78, "ec78", "CPU", SensorRole.Cpu),
        new(0x79, "ec79", "EC 传感器 2", SensorRole.Other),
        new(0x7A, "ec7a", "EC 传感器 3", SensorRole.Other),
        new(0x7B, "ec7b", "GPU 区域", SensorRole.Gpu),
        new(0x7C, "ec7c", "EC 传感器 5", SensorRole.Other),
        new(0x7D, "ec7d", "EC 传感器 6", SensorRole.Other),
        new(0x7E, "ec7e", "EC 传感器 7", SensorRole.Other),
        new(0x7F, "ec7f", "EC 传感器 8", SensorRole.Other),
        new(0xC0, "ecc0", "扩展传感器 9", SensorRole.Other),
        new(0xC1, "ecc1", "扩展传感器 10", SensorRole.Other),
        new(0xC2, "ecc2", "扩展传感器 11", SensorRole.Other),
        new(0xC3, "ecc3", "扩展传感器 12", SensorRole.Other),
    };

    private readonly ThinkPadEcTransport _transport;

    public ThinkPadEcTemperatureProvider(ThinkPadEcTransport transport)
    {
        _transport = transport ?? throw new ArgumentNullException(nameof(transport));
    }

    public string Name => "ThinkPad EC 温度源";

    public IReadOnlyList<TemperatureReading> Read()
    {
        var readings = new List<TemperatureReading>(Sensors.Length);
        Exception? lastError = null;

        byte cpuValue;
        try
        {
            cpuValue = ReadRegisterWithRetry(Sensors[0].Offset);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"读取 CPU EC 温度寄存器 0x78 失败：{ex.Message}", ex);
        }

        if (IsValidTemperatureByte(cpuValue))
        {
            readings.Add(ToReading(Sensors[0], cpuValue));
        }

        for (var i = 1; i < Sensors.Length; i++)
        {
            var sensor = Sensors[i];
            try
            {
                var value = ReadRegisterWithRetry(sensor.Offset);
                if (IsValidTemperatureByte(value))
                {
                    readings.Add(ToReading(sensor, value));
                }
            }
            catch (Exception ex)
            {
                lastError = ex;
            }
        }

        if (readings.Count == 0)
        {
            var suffix = lastError is null ? string.Empty : $"；{lastError.Message}";
            throw new InvalidOperationException($"ThinkPad EC 没有返回有效温度{suffix}");
        }

        return readings;
    }

    public void Dispose() => _transport.Dispose();

    private byte ReadRegisterWithRetry(byte offset)
    {
        Exception? firstError = null;
        for (var attempt = 0; attempt < 2; attempt++)
        {
            try
            {
                return _transport.ReadByte(offset);
            }
            catch (Exception ex)
            {
                firstError ??= ex;
                if (attempt == 0)
                {
                    Thread.Sleep(4);
                }
            }
        }

        throw new ThinkPadEcException($"读取 EC 0x{offset:X2} 失败：{firstError?.Message ?? "未知错误"}", firstError);
    }

    private static bool IsValidTemperatureByte(byte value) => value is > 0 and < 128;

    private static TemperatureReading ToReading(SensorSpec spec, byte value)
        => new(spec.Id, spec.Name, spec.Role, value);

    private readonly record struct SensorSpec(byte Offset, string Id, string Name, SensorRole Role);
}

public sealed class ThinkPadEcFanController : IFanController
{
    private readonly ThinkPadEcTransport _transport;

    public ThinkPadEcFanController(ThinkPadEcTransport transport)
    {
        _transport = transport ?? throw new ArgumentNullException(nameof(transport));
    }

    public string Name => "ThinkPad EC 风扇控制器";

    public FanControllerCapabilities Capabilities => FanControllerCapabilities.ThinkPad;

    public FanState ReadState()
    {
        var control = ReadRegister(ThinkPadEcTransport.FanControlRegister);
        var isAuto = (control & 0x80) != 0;
        FanSetting? applied = null;

        if (!isAuto)
        {
            applied = control switch
            {
                0x40 => FanSetting.FullSpeed,
                <= 7 => FanSetting.Level(control),
                _ => null,
            };
        }

        int? rpm = null;
        try
        {
            var lsb = ReadRegister(ThinkPadEcTransport.FanRpmLsbRegister);
            var msb = ReadRegister(ThinkPadEcTransport.FanRpmMsbRegister);
            var raw = lsb | (msb << 8);
            if (raw != 0xFFFF && raw <= 8000)
            {
                rpm = raw;
            }
        }
        catch
        {
            // Keep control state even if RPM read fails.
        }

        return new FanState(rpm, isAuto, applied, $"0x{control:X2}");
    }

    public void Apply(FanSetting setting)
    {
        if (setting.Kind != FanSettingKind.Level || !FanSetting.IsValidLevel(setting.Value))
        {
            throw new NotSupportedException("ThinkPad EC 仅支持 0–7 档和全速模式（0x40）。");
        }

        var target = setting.Value == FanSetting.FullSpeedLevel
            ? ThinkPadEcTransport.FanFullSpeedValue
            : (byte)setting.Value;

        Exception? lastError = null;
        for (var attempt = 1; attempt <= 2; attempt++)
        {
            try
            {
                _transport.WriteByte(ThinkPadEcTransport.FanControlRegister, target);
                Thread.Sleep(25);
                var actual = _transport.ReadByte(ThinkPadEcTransport.FanControlRegister);
                if (actual == target)
                {
                    return;
                }

                lastError = new ThinkPadEcException($"EC 回读不一致：写入 0x{target:X2}，回读 0x{actual:X2}。");
            }
            catch (Exception ex)
            {
                lastError = ex;
            }

            if (attempt == 1)
            {
                Thread.Sleep(25);
            }
        }

        throw new ThinkPadEcException(
            $"写入风扇输出“{setting.DisplayName}”失败：{lastError?.Message ?? "回读校验未通过"}。",
            lastError);
    }

    public void RestoreBios()
    {
        Exception? lastError = null;
        for (var attempt = 1; attempt <= 2; attempt++)
        {
            try
            {
                _transport.WriteByte(ThinkPadEcTransport.FanControlRegister, ThinkPadEcTransport.FanBiosAutoValue);
                Thread.Sleep(25);
                var actual = _transport.ReadByte(ThinkPadEcTransport.FanControlRegister);
                if ((actual & 0x80) != 0)
                {
                    return;
                }

                lastError = new ThinkPadEcException($"回读值 0x{actual:X2} 未显示 BIOS 自动模式位（0x80）。");
            }
            catch (Exception ex)
            {
                lastError = ex;
            }

            if (attempt == 1)
            {
                Thread.Sleep(25);
            }
        }

        throw new ThinkPadEcException(
            $"交还 BIOS 自动模式失败：{lastError?.Message ?? "回读校验未通过"}。",
            lastError);
    }

    public void Dispose() => _transport.Dispose();

    private byte ReadRegister(byte offset)
    {
        Exception? firstError = null;
        for (var attempt = 0; attempt < 2; attempt++)
        {
            try
            {
                return _transport.ReadByte(offset);
            }
            catch (Exception ex)
            {
                firstError ??= ex;
                if (attempt == 0)
                {
                    Thread.Sleep(4);
                }
            }
        }

        throw new ThinkPadEcException($"读取 EC 0x{offset:X2} 失败：{firstError?.Message ?? "未知错误"}", firstError);
    }
}
