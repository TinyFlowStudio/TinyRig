using Microsoft.Win32;

namespace TinyRig.Core.Backends.ThinkPad;

public sealed record ThinkPadIdentity(bool IsThinkPad, string Manufacturer, string Model, string Detail);

internal static class ThinkPadDetector
{
    public static ThinkPadIdentity Detect()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS");
            if (key is null)
            {
                return new ThinkPadIdentity(false, string.Empty, "未知设备", "无法读取 BIOS 注册表信息");
            }

            var manufacturer = Read(key, "SystemManufacturer");
            var family = Read(key, "SystemFamily");
            var version = Read(key, "SystemVersion");
            var product = Read(key, "SystemProductName");

            var lenovo = manufacturer.Equals("LENOVO", StringComparison.OrdinalIgnoreCase)
                || manufacturer.Equals("IBM", StringComparison.OrdinalIgnoreCase);
            var thinkPadName = family.StartsWith("ThinkPad", StringComparison.OrdinalIgnoreCase)
                || version.StartsWith("ThinkPad", StringComparison.OrdinalIgnoreCase)
                || product.StartsWith("ThinkPad", StringComparison.OrdinalIgnoreCase);
            var isThinkPad = lenovo && thinkPadName;

            var friendlyName = !string.IsNullOrWhiteSpace(version) && version.StartsWith("ThinkPad", StringComparison.OrdinalIgnoreCase)
                ? version
                : !string.IsNullOrWhiteSpace(family) && family.StartsWith("ThinkPad", StringComparison.OrdinalIgnoreCase)
                    ? family
                    : !string.IsNullOrWhiteSpace(product) && product.StartsWith("ThinkPad", StringComparison.OrdinalIgnoreCase)
                        ? product
                        : string.IsNullOrWhiteSpace(product) ? "未知机型" : product;

            var model = string.IsNullOrWhiteSpace(product) || product.Equals(friendlyName, StringComparison.OrdinalIgnoreCase)
                ? friendlyName
                : $"{friendlyName} ({product})";
            var detail = string.Join(" / ", new[] { manufacturer, version, family, product }.Where(s => !string.IsNullOrWhiteSpace(s)));
            return new ThinkPadIdentity(isThinkPad, manufacturer, model, detail);
        }
        catch (Exception ex)
        {
            return new ThinkPadIdentity(false, string.Empty, "未知设备", $"读取机型信息失败：{ex.Message}");
        }
    }

    private static string Read(RegistryKey key, string name)
        => key.GetValue(name) as string ?? string.Empty;
}
