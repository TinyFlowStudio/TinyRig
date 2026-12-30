using System.Diagnostics;

namespace TinyRig.Core.Backends.ThinkPad;

public sealed class ThinkPadEcException : Exception
{
    public ThinkPadEcException(string message)
        : base(message)
    {
    }

    public ThinkPadEcException(string message, Exception? innerException)
        : base(message, innerException)
    {
    }
}

public sealed class ThinkPadEcTransport : IDisposable
{
    public const ushort Type1DataPort = 0x1600;
    public const ushort Type1ControlPort = 0x1604;
    public const ushort Type2DataPort = 0x0062;
    public const ushort Type2ControlPort = 0x0066;

    public const byte FanControlRegister = 0x2F;
    public const byte FanRpmLsbRegister = 0x84;
    public const byte FanRpmMsbRegister = 0x85;
    public const byte FanBiosAutoValue = 0x80;
    public const byte FanFullSpeedValue = 0x40;

    private const byte StatusObf = 0x01;
    private const byte StatusIbf = 0x02;
    private const byte CommandRead = 0x80;
    private const byte CommandWrite = 0x81;
    private const int TimeoutMilliseconds = 500;

    private readonly object _gate = new();
    private PawnIoModuleDevice? _device;
    private int _disposed;

    public ThinkPadEcTransport(PawnIoModuleDevice device, ushort dataPort, ushort controlPort, string moduleName)
    {
        _device = device ?? throw new ArgumentNullException(nameof(device));
        DataPort = dataPort;
        ControlPort = controlPort;
        ModuleName = moduleName;
    }

    public ushort DataPort { get; }

    public ushort ControlPort { get; }

    public string ModuleName { get; }

    public string PortDescription => $"EC 0x{DataPort:X4}/0x{ControlPort:X4}";

    public bool TryValidate(out string error)
    {
        try
        {
            for (var offset = 0x78; offset <= 0x7F; offset++)
            {
                var value = ReadByte((byte)offset);
                if (value is > 0 and < 128)
                {
                    error = string.Empty;
                    return true;
                }
            }

            error = "EC 端口可访问，但 0x78–0x7F 没有返回有效温度。";
            return false;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public byte ReadByte(byte offset)
    {
        lock (_gate)
        {
            var device = RequireDevice();
            WaitControllerReady(device);

            device.WritePort(ControlPort, CommandRead);
            WaitIbfClear(device);

            device.WritePort(DataPort, offset);
            WaitIbfClear(device);

            WaitObfBriefly(device);
            return device.ReadPort(DataPort);
        }
    }

    public void WriteByte(byte offset, byte value)
    {
        lock (_gate)
        {
            var device = RequireDevice();
            WaitControllerReady(device);

            device.WritePort(ControlPort, CommandWrite);
            WaitIbfClear(device);

            device.WritePort(DataPort, offset);
            WaitIbfClear(device);

            device.WritePort(DataPort, value);
            WaitIbfClear(device);
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        var device = Interlocked.Exchange(ref _device, null);
        device?.Dispose();
    }

    private void WaitControllerReady(PawnIoModuleDevice device)
    {
        var stopwatch = Stopwatch.StartNew();
        while (stopwatch.ElapsedMilliseconds < TimeoutMilliseconds)
        {
            var status = device.ReadPort(ControlPort);
            if (status == 0xFF)
            {
                throw new ThinkPadEcException($"EC 控制端口 0x{ControlPort:X4} 返回 0xFF。");
            }

            if ((status & StatusObf) != 0)
            {
                _ = device.ReadPort(DataPort);
            }
            else if ((status & StatusIbf) == 0)
            {
                return;
            }

            Thread.Sleep(1);
        }

        throw new ThinkPadEcException($"等待 EC 就绪超时（{TimeoutMilliseconds} ms）。");
    }

    private void WaitIbfClear(PawnIoModuleDevice device)
    {
        var stopwatch = Stopwatch.StartNew();
        while (stopwatch.ElapsedMilliseconds < TimeoutMilliseconds)
        {
            var status = device.ReadPort(ControlPort);
            if (status == 0xFF)
            {
                throw new ThinkPadEcException($"EC 控制端口 0x{ControlPort:X4} 返回 0xFF。");
            }

            if ((status & StatusIbf) == 0)
            {
                return;
            }

            Thread.Sleep(1);
        }

        throw new ThinkPadEcException($"等待 EC IBF 清空超时（{TimeoutMilliseconds} ms）。");
    }

    private void WaitObfBriefly(PawnIoModuleDevice device)
    {
        var stopwatch = Stopwatch.StartNew();
        while (stopwatch.ElapsedMilliseconds < 3)
        {
            var status = device.ReadPort(ControlPort);
            if (status == 0xFF)
            {
                throw new ThinkPadEcException($"EC 控制端口 0x{ControlPort:X4} 返回 0xFF。");
            }

            if ((status & StatusObf) != 0)
            {
                return;
            }

            Thread.SpinWait(40);
        }
    }

    private PawnIoModuleDevice RequireDevice()
        => _device ?? throw new ObjectDisposedException(nameof(ThinkPadEcTransport));
}
