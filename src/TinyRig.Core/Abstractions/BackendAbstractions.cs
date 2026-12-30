using TinyRig.Core.Models;

namespace TinyRig.Core.Abstractions;

public interface ITemperatureProvider : IDisposable
{
    string Name { get; }

    IReadOnlyList<TemperatureReading> Read();
}

public interface IFanController : IDisposable
{
    string Name { get; }

    FanControllerCapabilities Capabilities { get; }

    FanState ReadState();

    void Apply(FanSetting setting);

    void RestoreBios();
}

public sealed class BackendBundle : IDisposable
{
    private int _disposed;

    public BackendBundle(
        BackendKind kind,
        string displayName,
        string transportDescription,
        string? moduleName,
        ITemperatureProvider temperatureProvider,
        IFanController fanController)
    {
        Kind = kind;
        DisplayName = displayName;
        TransportDescription = transportDescription;
        ModuleName = moduleName;
        TemperatureProvider = temperatureProvider;
        FanController = fanController;
    }

    public BackendKind Kind { get; }

    public string DisplayName { get; }

    public string TransportDescription { get; }

    public string? ModuleName { get; }

    public ITemperatureProvider TemperatureProvider { get; }

    public IFanController FanController { get; }

    public bool CanControlFan => Kind is BackendKind.UniversalHardware or BackendKind.ThinkPadEc
                                 && FanController.Capabilities.SupportsWriteControl;

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        try
        {
            FanController.Dispose();
        }
        catch
        {
            // Ignore disposal exceptions during shutdown.
        }

        try
        {
            TemperatureProvider.Dispose();
        }
        catch
        {
            // Ignore disposal exceptions during shutdown.
        }
    }
}
