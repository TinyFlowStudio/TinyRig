using System;
using TinyRig.Core.Models;

namespace TinyRig.App.Models;

public sealed class LogEntry
{
    public LogEntry(DateTimeOffset timestamp, LogLevel level, string message)
    {
        Timestamp = timestamp;
        Level = level;
        Message = message;
    }

    public DateTimeOffset Timestamp { get; }

    public LogLevel Level { get; }

    public string Message { get; }

    public string TimeText => Timestamp.LocalDateTime.ToString("HH:mm:ss");

    public string LevelKey => Level switch
    {
        LogLevel.Warning => "Warning",
        LogLevel.Error => "Error",
        _ => "Info",
    };

    public string LevelText => Level switch
    {
        LogLevel.Warning => "WARN",
        LogLevel.Error => "ERR",
        _ => "INFO",
    };
}
