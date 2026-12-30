using System.Diagnostics;
using System.Management;
using System.Runtime.InteropServices;
using TinyRig.Core.Logging;
using TinyRig.Core.Models;

namespace TinyRig.Core.Power;

/// <summary>
/// CPU 功耗墙与 Windows 电源策略服务。
/// 优先使用外部 ryzenadj.exe（如已放置于程序目录或 PATH）下发 AMD SMU 功耗限制；
/// 同时通过 Windows powercfg.exe 调整处理器最大状态与睿频策略，确保在所有 x86 平台上均可安全降级工作。
/// </summary>
public sealed class CpuPowerService
{
    private const string ProcessorSubgroupGuid = "54533251-82be-4824-96c1-47b60b740d00";
    private const string MaxProcessorStateGuid = "bc5038f7-23e0-4960-96da-33abaf5935ec";
    private const string BoostModeGuid = "be337238-0d82-4146-a960-4f3749d470c7";

    private readonly ILogSink _log;
    private readonly string? _ryzenAdjPath;

    public CpuPowerService(ILogSink? log = null)
    {
        _log = log ?? NullLogSink.Instance;
        _ryzenAdjPath = FindRyzenAdj();
        Capabilities = DetectCapabilities();
    }

    public CpuPowerCapabilities Capabilities { get; }

    public PowerSourceKind GetCurrentPowerSource()
    {
        try
        {
            if (GetSystemPowerStatus(out var status))
            {
                return status.ACLineStatus switch
                {
                    1 => PowerSourceKind.Ac,
                    0 => PowerSourceKind.Battery,
                    _ => PowerSourceKind.Unknown,
                };
            }
        }
        catch
        {
            // Ignore on unsupported environments.
        }

        return PowerSourceKind.Unknown;
    }

    public async Task<OperationResult> ApplyPresetAsync(PowerPreset preset, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(preset);
        var validation = PowerPreset.Validate(preset);
        if (validation is not null)
        {
            return OperationResult.Fail(validation);
        }

        return await Task.Run(() => ApplyPresetCore(preset), cancellationToken).ConfigureAwait(false);
    }

    private OperationResult ApplyPresetCore(PowerPreset preset)
    {
        var messages = new List<string>();
        var anyApplied = false;

        // 1. Always apply safe Windows Processor Power Management limits.
        var maxState = Math.Clamp(preset.MaxProcessorStatePercent, 50, 100);
        var boostValue = preset.Id == PowerPreset.SilentId ? 0 : 2; // 0=Disabled, 2=Aggressive
        if (RunPowerCfg($"/setacvalueindex SCHEME_CURRENT {ProcessorSubgroupGuid} {MaxProcessorStateGuid} {maxState}") &&
            RunPowerCfg($"/setdcvalueindex SCHEME_CURRENT {ProcessorSubgroupGuid} {MaxProcessorStateGuid} {maxState}"))
        {
            _ = RunPowerCfg($"/setacvalueindex SCHEME_CURRENT {ProcessorSubgroupGuid} {BoostModeGuid} {boostValue}");
            _ = RunPowerCfg($"/setdcvalueindex SCHEME_CURRENT {ProcessorSubgroupGuid} {BoostModeGuid} {boostValue}");
            _ = RunPowerCfg("/setactive SCHEME_CURRENT");
            anyApplied = true;
            messages.Add($"已应用 Windows 电源策略（最大处理器状态 {maxState}%）");
        }

        // 2. AMD Ryzen SMU tuning via optional external ryzenadj.exe (not bundled).
        if (Capabilities.Vendor == CpuVendorKind.Amd && Capabilities.SupportsRyzenAdj && _ryzenAdjPath is not null)
        {
            var stapmMw = (int)Math.Round(preset.SustainedWatts * 1000);
            var slowMw = (int)Math.Round(preset.SlowPptWatts * 1000);
            var fastMw = (int)Math.Round(preset.FastPptWatts * 1000);
            var tctl = (int)Math.Round(preset.TempLimitCelsius);

            var args = $"--stapm-limit={stapmMw} --slow-limit={slowMw} --fast-limit={fastMw} --tctl-temp={tctl}";
            var (ok, err) = RunProcess(_ryzenAdjPath, args);
            if (ok)
            {
                anyApplied = true;
                messages.Add($"已下发 Ryzen SMU 功耗墙（STAPM {preset.SustainedWatts:0}W / Slow {preset.SlowPptWatts:0}W / Fast {preset.FastPptWatts:0}W / Tctl {tctl}°C）");
            }
            else
            {
                messages.Add($"RyzenAdj 下发失败：{err}");
            }
        }
        else if (Capabilities.Vendor == CpuVendorKind.Intel)
        {
            messages.Add("当前 Intel 平台暂未内置直接 MSR PL1/PL2 写入驱动，已通过 Windows 电源策略安全调校。");
        }
        else if (Capabilities.Vendor == CpuVendorKind.Amd)
        {
            messages.Add("未检测到 ryzenadj.exe，已通过 Windows 电源策略安全降级应用；如需完整 STAPM/PPT 写入，可将 ryzenadj.exe 置于程序目录。");
        }

        var summary = string.Join("；", messages);
        if (anyApplied)
        {
            _log.Info($"功耗预设「{preset.Name}」已应用：{summary}");
            return OperationResult.Ok(summary);
        }

        _log.Warn($"功耗预设「{preset.Name}」应用未完成：{summary}");
        return OperationResult.Fail(string.IsNullOrWhiteSpace(summary) ? "当前平台不支持功耗墙调校指令。" : summary);
    }

    private CpuPowerCapabilities DetectCapabilities()
    {
        var cpuName = "未知 CPU";
        var vendor = CpuVendorKind.Unknown;

        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Name, Manufacturer FROM Win32_Processor");
            foreach (ManagementObject obj in searcher.Get())
            {
                cpuName = obj["Name"]?.ToString()?.Trim() ?? cpuName;
                var mfg = obj["Manufacturer"]?.ToString() ?? string.Empty;
                if (mfg.Contains("AMD", StringComparison.OrdinalIgnoreCase) || cpuName.Contains("Ryzen", StringComparison.OrdinalIgnoreCase))
                {
                    vendor = CpuVendorKind.Amd;
                }
                else if (mfg.Contains("Intel", StringComparison.OrdinalIgnoreCase) || cpuName.Contains("Intel", StringComparison.OrdinalIgnoreCase))
                {
                    vendor = CpuVendorKind.Intel;
                }

                break;
            }
        }
        catch
        {
            // Fallback when WMI is unavailable.
        }

        var hasRyzenAdj = vendor == CpuVendorKind.Amd && _ryzenAdjPath is not null;
        var message = vendor switch
        {
            CpuVendorKind.Amd when hasRyzenAdj =>
                "已检测到 AMD Ryzen 平台及 ryzenadj.exe，支持 STAPM / Slow PPT / Fast PPT / Tctl 与 Windows 电源策略联动。",
            CpuVendorKind.Amd =>
                "已检测到 AMD 平台。当前未检测到外部 ryzenadj.exe，已自动降级为 Windows 电源策略调校（可将 ryzenadj.exe 放入程序目录启用完整 SMU 控制）。",
            CpuVendorKind.Intel =>
                "已检测到 Intel 平台。为保障 Windows 11 内核隔离安全，默认未内置未签名 MSR 驱动，当前通过 Windows 电源策略安全调校。",
            _ =>
                "未能识别具体 CPU 功耗调校指令集，当前使用 Windows 电源策略作为安全降级方案。",
        };

        return new CpuPowerCapabilities(
            vendor,
            cpuName,
            SupportsWindowsPowerLimit: true,
            SupportsRyzenAdj: hasRyzenAdj,
            SupportsDirectIntelMsr: false,
            StatusMessage: message);
    }

    private static string? FindRyzenAdj()
    {
        var local = Path.Combine(AppContext.BaseDirectory, "ryzenadj.exe");
        if (File.Exists(local))
        {
            return local;
        }

        var pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(pathEnv))
        {
            return null;
        }

        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var candidate = Path.Combine(dir.Trim(), "ryzenadj.exe");
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
            catch
            {
                // Ignore invalid PATH entries.
            }
        }

        return null;
    }

    private static bool RunPowerCfg(string arguments)
    {
        var (ok, _) = RunProcess("powercfg.exe", arguments);
        return ok;
    }

    private static (bool Success, string Error) RunProcess(string fileName, string arguments)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            using var proc = Process.Start(psi);
            if (proc is null)
            {
                return (false, "无法启动进程");
            }

            var errTask = proc.StandardError.ReadToEndAsync();
            if (!proc.WaitForExit(5000))
            {
                try
                {
                    proc.Kill(entireProcessTree: true);
                }
                catch
                {
                    // Ignore.
                }

                return (false, "执行超时");
            }

            var err = errTask.GetAwaiter().GetResult().Trim();
            return proc.ExitCode == 0
                ? (true, string.Empty)
                : (false, string.IsNullOrEmpty(err) ? $"退出码 {proc.ExitCode}" : err);
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SystemPowerStatus
    {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public int BatteryLifeTime;
        public int BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemPowerStatus(out SystemPowerStatus lpSystemPowerStatus);
}
