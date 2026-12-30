using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using TinyRig.Core.Models;

namespace TinyRig.Core.SystemInfo;

/// <summary>
/// 读取整机硬件参数：CPU、主板/BIOS、GPU、内存条、显示器（WMI/EDID + 刷新率/物理尺寸）、存储与操作系统。
/// </summary>
public sealed class HardwareSpecsService
{
    public Task<SystemHardwareSpecs> CollectAsync(CancellationToken cancellationToken = default)
    {
        return Task.Run(CollectCore, cancellationToken);
    }

    private static SystemHardwareSpecs CollectCore()
    {
        var items = new List<HardwareSpecItem>();

        CollectCpu(items);
        CollectMotherboardAndBios(items);
        CollectGpu(items);
        CollectMemory(items);
        CollectDisplays(items);
        CollectStorage(items);
        CollectOs(items);

        var sb = new StringBuilder();
        sb.AppendLine($"TinyRig Hardware Report — {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine(new string('-', 48));
        string? lastCategory = null;
        foreach (var item in items)
        {
            if (item.Category != lastCategory)
            {
                if (lastCategory is not null)
                {
                    sb.AppendLine();
                }

                sb.AppendLine($"[{item.Category}]");
                lastCategory = item.Category;
            }

            sb.AppendLine($"  {item.Label}: {item.Value}");
        }

        return new SystemHardwareSpecs(items, sb.ToString().TrimEnd(), DateTimeOffset.Now);
    }

    private static void CollectCpu(List<HardwareSpecItem> items)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT Name, Manufacturer, NumberOfCores, NumberOfLogicalProcessors, MaxClockSpeed, L2CacheSize, L3CacheSize, Description FROM Win32_Processor");
            foreach (ManagementObject obj in searcher.Get())
            {
                items.Add(new HardwareSpecItem("CPU", "型号", Clean(obj["Name"])));
                items.Add(new HardwareSpecItem("CPU", "厂商 / 架构", $"{Clean(obj["Manufacturer"])} · {Clean(obj["Description"])}"));
                items.Add(new HardwareSpecItem("CPU", "核心 / 线程", $"{obj["NumberOfCores"] ?? "—"} 核 / {obj["NumberOfLogicalProcessors"] ?? "—"} 线程"));
                var maxMhz = obj["MaxClockSpeed"];
                if (maxMhz is not null && double.TryParse(maxMhz.ToString(), out var mhz) && mhz > 0)
                {
                    items.Add(new HardwareSpecItem("CPU", "基础 / 最大频率", $"{mhz / 1000.0:0.00} GHz"));
                }

                var l2 = ToLong(obj["L2CacheSize"]);
                var l3 = ToLong(obj["L3CacheSize"]);
                if (l2 > 0 || l3 > 0)
                {
                    items.Add(new HardwareSpecItem("CPU", "缓存 (L2 / L3)", $"{l2 / 1024.0:0.#} MB / {l3 / 1024.0:0.#} MB"));
                }

                break;
            }
        }
        catch (Exception ex)
        {
            items.Add(new HardwareSpecItem("CPU", "读取失败", ex.Message));
        }
    }

    private static void CollectMotherboardAndBios(List<HardwareSpecItem> items)
    {
        try
        {
            using var bb = new ManagementObjectSearcher("SELECT Manufacturer, Product FROM Win32_BaseBoard");
            foreach (ManagementObject obj in bb.Get())
            {
                items.Add(new HardwareSpecItem("主板与 BIOS", "制造商", Clean(obj["Manufacturer"])));
                items.Add(new HardwareSpecItem("主板与 BIOS", "型号", Clean(obj["Product"])));
                break;
            }

            using var bios = new ManagementObjectSearcher("SELECT SMBIOSBIOSVersion, ReleaseDate FROM Win32_BIOS");
            foreach (ManagementObject obj in bios.Get())
            {
                var date = FormatWmiDate(obj["ReleaseDate"]?.ToString());
                var ver = Clean(obj["SMBIOSBIOSVersion"]);
                items.Add(new HardwareSpecItem("主板与 BIOS", "BIOS 版本", string.IsNullOrEmpty(date) ? ver : $"{ver} ({date})"));
                break;
            }
        }
        catch (Exception ex)
        {
            items.Add(new HardwareSpecItem("主板与 BIOS", "读取失败", ex.Message));
        }
    }

    private static void CollectGpu(List<HardwareSpecItem> items)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT Name, AdapterRAM, DriverVersion FROM Win32_VideoController");
            var index = 1;
            foreach (ManagementObject obj in searcher.Get())
            {
                var name = Clean(obj["Name"]);
                var ramBytes = ToLong(obj["AdapterRAM"]);
                var vram = ramBytes > 0 ? $"{ramBytes / (1024.0 * 1024 * 1024):0.##} GB" : "共享/未知";
                var drv = Clean(obj["DriverVersion"]);
                items.Add(new HardwareSpecItem("显卡 (GPU)", $"显卡 {index}", $"{name} · 显存 {vram} · 驱动 {drv}"));
                index++;
            }
        }
        catch (Exception ex)
        {
            items.Add(new HardwareSpecItem("显卡 (GPU)", "读取失败", ex.Message));
        }
    }

    private static void CollectMemory(List<HardwareSpecItem> items)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT BankLabel, Capacity, Speed, ConfiguredClockSpeed, Manufacturer, PartNumber FROM Win32_PhysicalMemory");
            var sticks = new List<string>();
            long totalBytes = 0;
            foreach (ManagementObject obj in searcher.Get())
            {
                var cap = ToLong(obj["Capacity"]);
                totalBytes += cap;
                var speed = obj["ConfiguredClockSpeed"] ?? obj["Speed"];
                var mfg = Clean(obj["Manufacturer"]);
                var part = Clean(obj["PartNumber"]);
                sticks.Add($"{cap / (1024.0 * 1024 * 1024):0} GB @ {speed ?? "—"} MT/s ({mfg} {part})".Trim());
            }

            items.Add(new HardwareSpecItem("内存 (RAM)", "总容量 / 通道数", $"{totalBytes / (1024.0 * 1024 * 1024):0.#} GB · {sticks.Count} 条插槽已用"));
            for (var i = 0; i < sticks.Count; i++)
            {
                items.Add(new HardwareSpecItem("内存 (RAM)", $"插槽 {i + 1}", sticks[i]));
            }
        }
        catch (Exception ex)
        {
            items.Add(new HardwareSpecItem("内存 (RAM)", "读取失败", ex.Message));
        }
    }

    private static void CollectDisplays(List<HardwareSpecItem> items)
    {
        var sizes = new Dictionary<string, (int WidthCm, int HeightCm)>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var sizeSearcher = new ManagementObjectSearcher(
                @"root\wmi",
                "SELECT InstanceName, MaxHorizontalImageSize, MaxVerticalImageSize FROM WmiMonitorBasicDisplayParams");
            foreach (ManagementObject obj in sizeSearcher.Get())
            {
                var instance = obj["InstanceName"]?.ToString() ?? string.Empty;
                var w = Convert.ToInt32(obj["MaxHorizontalImageSize"] ?? 0);
                var h = Convert.ToInt32(obj["MaxVerticalImageSize"] ?? 0);
                if (!string.IsNullOrEmpty(instance) && w > 0 && h > 0)
                {
                    sizes[instance] = (w, h);
                }
            }
        }
        catch
        {
            // Ignore when EDID basic display params are unavailable.
        }

        var (resW, resH, refreshHz) = GetPrimaryDisplayMode();
        var count = 0;
        try
        {
            using var idSearcher = new ManagementObjectSearcher(
                @"root\wmi",
                "SELECT InstanceName, ManufacturerName, ProductCodeID, UserFriendlyName FROM WmiMonitorID");
            foreach (ManagementObject obj in idSearcher.Get())
            {
                count++;
                var instance = obj["InstanceName"]?.ToString() ?? string.Empty;
                var mfg = DecodeEdidString(obj["ManufacturerName"] as ushort[]);
                var product = DecodeEdidString(obj["ProductCodeID"] as ushort[]);
                var friendly = DecodeEdidString(obj["UserFriendlyName"] as ushort[]);
                var panelName = string.IsNullOrWhiteSpace(friendly) ? $"{mfg} {product}".Trim() : friendly;
                if (string.IsNullOrWhiteSpace(panelName))
                {
                    panelName = "未知显示器";
                }

                var sizeText = string.Empty;
                if (sizes.TryGetValue(instance, out var cm))
                {
                    var inches = Math.Sqrt(cm.WidthCm * cm.WidthCm + cm.HeightCm * cm.HeightCm) / 2.54;
                    sizeText = $" · {inches:0.0}\" ({cm.WidthCm * 10}×{cm.HeightCm * 10} mm)";
                }

                var modeText = (count == 1 && resW > 0)
                    ? $" · {resW}×{resH} @ {refreshHz} Hz"
                    : string.Empty;
                items.Add(new HardwareSpecItem("显示器 (EDID)", $"面板 {count}", $"{panelName}{modeText}{sizeText}"));
            }
        }
        catch
        {
            // Fall through to primary mode fallback.
        }

        if (count == 0 && resW > 0)
        {
            items.Add(new HardwareSpecItem("显示器 (EDID)", "主显示器", $"{resW}×{resH} @ {refreshHz} Hz"));
        }
    }

    private static void CollectStorage(List<HardwareSpecItem> items)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Model, Size, InterfaceType FROM Win32_DiskDrive");
            var idx = 1;
            foreach (ManagementObject obj in searcher.Get())
            {
                var sizeGb = ToLong(obj["Size"]) / (1000.0 * 1000 * 1000);
                var model = Clean(obj["Model"]);
                var iface = Clean(obj["InterfaceType"]);
                items.Add(new HardwareSpecItem("存储设备", $"磁盘 {idx}", $"{model} · {sizeGb:0.#} GB ({iface})"));
                idx++;
            }
        }
        catch (Exception ex)
        {
            items.Add(new HardwareSpecItem("存储设备", "读取失败", ex.Message));
        }
    }

    private static void CollectOs(List<HardwareSpecItem> items)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Caption, Version, BuildNumber, OSArchitecture FROM Win32_OperatingSystem");
            foreach (ManagementObject obj in searcher.Get())
            {
                items.Add(new HardwareSpecItem("操作系统", "系统版本", $"{Clean(obj["Caption"])} ({Clean(obj["OSArchitecture"])})"));
                items.Add(new HardwareSpecItem("操作系统", "版本号 / Build", $"{Clean(obj["Version"])} · Build {Clean(obj["BuildNumber"])}"));
                break;
            }
        }
        catch (Exception ex)
        {
            items.Add(new HardwareSpecItem("操作系统", "读取失败", ex.Message));
        }
    }

    private static (int Width, int Height, int RefreshHz) GetPrimaryDisplayMode()
    {
        try
        {
            var devMode = new DevMode();
            devMode.dmSize = (short)Marshal.SizeOf<DevMode>();
            if (EnumDisplaySettingsW(null, -1, ref devMode))
            {
                return (devMode.dmPelsWidth, devMode.dmPelsHeight, devMode.dmDisplayFrequency);
            }
        }
        catch
        {
            // Ignore.
        }

        return (0, 0, 0);
    }

    private static string DecodeEdidString(ushort[]? raw)
    {
        if (raw is null || raw.Length == 0)
        {
            return string.Empty;
        }

        var sb = new StringBuilder(raw.Length);
        foreach (var ch in raw)
        {
            if (ch == 0)
            {
                break;
            }

            sb.Append((char)ch);
        }

        return sb.ToString().Trim();
    }

    private static string Clean(object? value)
    {
        var text = value?.ToString()?.Trim();
        return string.IsNullOrWhiteSpace(text) ? "—" : text;
    }

    private static long ToLong(object? value)
    {
        if (value is null)
        {
            return 0;
        }

        return long.TryParse(value.ToString(), out var parsed) ? parsed : 0;
    }

    private static string FormatWmiDate(string? wmiDate)
    {
        if (string.IsNullOrEmpty(wmiDate) || wmiDate.Length < 8)
        {
            return string.Empty;
        }

        return $"{wmiDate[..4]}-{wmiDate[4..6]}-{wmiDate[6..8]}";
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DevMode
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string dmDeviceName;
        public short dmSpecVersion;
        public short dmDriverVersion;
        public short dmSize;
        public short dmDriverExtra;
        public int dmFields;
        public int dmPositionX;
        public int dmPositionY;
        public int dmDisplayOrientation;
        public int dmDisplayFixedOutput;
        public short dmColor;
        public short dmDuplex;
        public short dmYResolution;
        public short dmTTOption;
        public short dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string dmFormName;
        public short dmLogPixels;
        public int dmBitsPerPel;
        public int dmPelsWidth;
        public int dmPelsHeight;
        public int dmDisplayFlags;
        public int dmDisplayFrequency;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplaySettingsW(string? deviceName, int modeNum, ref DevMode devMode);
}
