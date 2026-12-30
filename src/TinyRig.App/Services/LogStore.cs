using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using TinyRig.App.Models;
using TinyRig.Core.Logging;
using TinyRig.Core.Models;

namespace TinyRig.App.Services;

public sealed class LogStore : ILogSink
{
    private const int MaxRecentEntries = 200;
    private const long MaxLogBytes = 2 * 1024 * 1024;

    private readonly object _gate = new();
    private readonly List<LogEntry> _recent = new();
    private readonly string _logPath;

    public LogStore(string logDirectory)
    {
        LogDirectory = logDirectory;
        _logPath = Path.Combine(logDirectory, "tinyrig.log");
        try
        {
            Directory.CreateDirectory(logDirectory);
            if (File.Exists(_logPath) && new FileInfo(_logPath).Length > MaxLogBytes)
            {
                File.Move(_logPath, Path.Combine(logDirectory, "tinyrig.previous.log"), overwrite: true);
            }
        }
        catch
        {
            // Logging failure must never block startup.
        }
    }

    public string LogDirectory { get; }

    public event Action<LogEntry>? EntryAdded;

    public void Log(LogLevel level, string message)
    {
        var entry = new LogEntry(DateTimeOffset.Now, level, message);
        lock (_gate)
        {
            _recent.Insert(0, entry);
            if (_recent.Count > MaxRecentEntries)
            {
                _recent.RemoveRange(MaxRecentEntries, _recent.Count - MaxRecentEntries);
            }

            try
            {
                var line = $"[{entry.Timestamp:yyyy-MM-dd HH:mm:ss.fff}] [{entry.LevelKey.ToUpperInvariant()}] {message}{Environment.NewLine}";
                File.AppendAllText(_logPath, line, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            }
            catch
            {
                // Ignore file log errors.
            }
        }

        try
        {
            EntryAdded?.Invoke(entry);
        }
        catch
        {
            // Keep callers isolated.
        }
    }

    public IReadOnlyList<LogEntry> GetRecent()
    {
        lock (_gate)
        {
            return _recent.ToArray();
        }
    }
}
