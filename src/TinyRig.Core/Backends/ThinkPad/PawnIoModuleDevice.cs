using System.Buffers.Binary;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace TinyRig.Core.Backends.ThinkPad;

public sealed class PawnIoException : Exception
{
    public PawnIoException(int errorCode, string action, string? customMessage = null)
        : base(customMessage ?? Describe(errorCode, action))
    {
        ErrorCode = errorCode;
        Action = action;
    }

    public PawnIoException(string message, Exception innerException)
        : base(message, innerException)
    {
        ErrorCode = 0;
        Action = string.Empty;
    }

    public int ErrorCode { get; }

    public string Action { get; }

    public static string Describe(int errorCode, string action)
    {
        var reason = errorCode switch
        {
            2 or 3 => "未找到 PawnIO 设备。请安装官方已签名驱动（https://pawnio.eu）并重启电脑。",
            5 => "访问被拒绝。请以管理员身份运行 TinyRig，并检查安全软件是否拦截 PawnIO。",
            31 => "设备没有正确响应。请重启电脑后重试。",
            87 => "请求参数无效。可能是 PawnIO 模块与驱动版本不兼容。",
            126 => "找不到加载模块所需的系统组件。",
            577 => "驱动签名验证失败，请确认安装的是官方正式版 PawnIO。",
            1275 => "驱动被 Windows 阻止加载（易受攻击驱动阻止列表/内核隔离/安全软件）。",
            1 => "操作不受支持（机型或 EC 端口不受该模块支持）。",
            _ => $"系统错误 {errorCode}：{SafeSystemMessage(errorCode)}",
        };

        return $"{action}失败：{reason}";
    }

    private static string SafeSystemMessage(int errorCode)
    {
        try
        {
            return new Win32Exception(errorCode).Message;
        }
        catch
        {
            return "未知错误";
        }
    }
}

public sealed class PawnIoModuleDevice : IDisposable
{
    public const string DevicePath = @"\\?\GLOBALROOT\Device\PawnIO";

    private const uint GenericRead = 0x80000000;
    private const uint GenericWrite = 0x40000000;
    private const uint OpenExisting = 3;
    private const uint FileAttributeNormal = 0x80;
    private const uint PawnIoDeviceType = 41394; // 0xA1B2
    private const uint IoctlLoadBinary = (PawnIoDeviceType << 16) | (0x821 << 2);
    private const uint IoctlExecuteFunction = (PawnIoDeviceType << 16) | (0x841 << 2);
    private const int FunctionNameBytes = 32;

    private SafeFileHandle? _handle;
    private int _disposed;

    private PawnIoModuleDevice(SafeFileHandle handle)
    {
        _handle = handle;
    }

    public static bool IsServiceRegistered
    {
        get
        {
            try
            {
                using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\PawnIO");
                return key is not null;
            }
            catch
            {
                return false;
            }
        }
    }

    public static (bool Success, int ErrorCode) TestOpen()
    {
        var handle = CreateFileW(
            DevicePath,
            GenericRead | GenericWrite,
            shareMode: 0,
            securityAttributes: IntPtr.Zero,
            disposition: OpenExisting,
            flagsAndAttributes: FileAttributeNormal,
            templateFile: IntPtr.Zero);

        if (handle.IsInvalid)
        {
            var error = Marshal.GetLastWin32Error();
            handle.Dispose();
            return (false, error);
        }

        handle.Dispose();
        return (true, 0);
    }

    public static PawnIoModuleDevice Open()
    {
        var handle = CreateFileW(
            DevicePath,
            GenericRead | GenericWrite,
            shareMode: 0,
            securityAttributes: IntPtr.Zero,
            disposition: OpenExisting,
            flagsAndAttributes: FileAttributeNormal,
            templateFile: IntPtr.Zero);

        if (handle.IsInvalid)
        {
            var error = Marshal.GetLastWin32Error();
            handle.Dispose();
            throw new PawnIoException(error, "打开 PawnIO 设备");
        }

        return new PawnIoModuleDevice(handle);
    }

    public void LoadModule(string modulePath, string expectedSha256)
    {
        EnsureOpen();
        if (!File.Exists(modulePath))
        {
            throw new PawnIoException(0, "加载 PawnIO 模块", $"找不到模块文件“{modulePath}”。");
        }

        byte[] blob = File.ReadAllBytes(modulePath);
        var actualHash = Convert.ToHexString(SHA256.HashData(blob));
        if (!actualHash.Equals(expectedSha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new PawnIoException(
                0,
                "加载 PawnIO 模块",
                $"模块“{Path.GetFileName(modulePath)}”的 SHA-256 校验失败，已拒绝加载。");
        }

        var ok = DeviceIoControl(
            _handle!,
            IoctlLoadBinary,
            blob,
            blob.Length,
            null,
            0,
            out _,
            IntPtr.Zero);

        if (!ok)
        {
            throw new PawnIoException(Marshal.GetLastWin32Error(), $"加载 PawnIO 模块“{Path.GetFileName(modulePath)}”");
        }
    }

    public byte ReadPort(ushort port)
    {
        var input = new[] { (ulong)port };
        var output = new ulong[1];
        Execute("ioctl_pio_read", input, input.Length, output, output.Length);
        return (byte)output[0];
    }

    public void WritePort(ushort port, byte value)
    {
        var input = new[] { (ulong)port, (ulong)value };
        Execute("ioctl_pio_write", input, input.Length, null, 0);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        try
        {
            _handle?.Dispose();
        }
        catch
        {
            // Ignore.
        }

        _handle = null;
    }

    private void Execute(string functionName, ulong[] inputs, int inputCount, ulong[]? outputs, int outputCount)
    {
        EnsureOpen();
        var nameBytes = Encoding.ASCII.GetBytes(functionName);
        if (nameBytes.Length >= FunctionNameBytes)
        {
            throw new ArgumentException("PawnIO 函数名过长。", nameof(functionName));
        }

        var inputBuffer = new byte[FunctionNameBytes + inputCount * sizeof(ulong)];
        Array.Copy(nameBytes, inputBuffer, nameBytes.Length);
        for (var i = 0; i < inputCount; i++)
        {
            BinaryPrimitives.WriteUInt64LittleEndian(inputBuffer.AsSpan(FunctionNameBytes + i * sizeof(ulong)), inputs[i]);
        }

        byte[]? outputBuffer = outputCount > 0 ? new byte[outputCount * sizeof(ulong)] : null;
        var ok = DeviceIoControl(
            _handle!,
            IoctlExecuteFunction,
            inputBuffer,
            inputBuffer.Length,
            outputBuffer,
            outputBuffer?.Length ?? 0,
            out _,
            IntPtr.Zero);

        if (!ok)
        {
            throw new PawnIoException(Marshal.GetLastWin32Error(), $"执行模块函数 {functionName}");
        }

        if (outputBuffer is not null && outputs is not null)
        {
            for (var i = 0; i < outputCount && i < outputs.Length; i++)
            {
                outputs[i] = BinaryPrimitives.ReadUInt64LittleEndian(outputBuffer.AsSpan(i * sizeof(ulong)));
            }
        }
    }

    private void EnsureOpen()
    {
        if (_handle is null || _handle.IsInvalid || _handle.IsClosed)
        {
            throw new ObjectDisposedException(nameof(PawnIoModuleDevice));
        }
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(
        string fileName,
        uint desiredAccess,
        uint shareMode,
        IntPtr securityAttributes,
        uint disposition,
        uint flagsAndAttributes,
        IntPtr templateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(
        SafeFileHandle device,
        uint ioControlCode,
        [In] byte[]? inBuffer,
        int inBufferSize,
        [Out] byte[]? outBuffer,
        int outBufferSize,
        out int bytesReturned,
        IntPtr overlapped);
}
