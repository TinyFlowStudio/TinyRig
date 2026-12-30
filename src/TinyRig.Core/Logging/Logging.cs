using TinyRig.Core.Models;

namespace TinyRig.Core.Logging;

public interface ILogSink
{
    void Log(LogLevel level, string message);
}

public static class LogSinkExtensions
{
    public static void Info(this ILogSink sink, string message) => sink.Log(LogLevel.Info, message);

    public static void Warn(this ILogSink sink, string message) => sink.Log(LogLevel.Warning, message);

    public static void Error(this ILogSink sink, string message) => sink.Log(LogLevel.Error, message);
}

public sealed class NullLogSink : ILogSink
{
    public static NullLogSink Instance { get; } = new();

    private NullLogSink()
    {
    }

    public void Log(LogLevel level, string message)
    {
    }
}
