using SprueGoblin.Core.Diagnostics;

namespace SprueGoblin.Tests;

/// <summary>Keeps what the code under test logs, to look at afterwards.</summary>
internal sealed class RecordingLog : IAppLog
{
    private readonly List<Entry> _entries = [];

    public bool IsDetailed { get; set; }

    public IReadOnlyList<Entry> Entries
    {
        get
        {
            lock (_entries)
            {
                return [.. _entries];
            }
        }
    }

    public void Write(LogLevel level, string area, string message, Exception? exception = null)
    {
        lock (_entries)
        {
            _entries.Add(new Entry(level, area, message, exception));
        }
    }

    public sealed record Entry(LogLevel Level, string Area, string Message, Exception? Exception);
}
