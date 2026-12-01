namespace SprueGoblin.Core.Diagnostics;

public enum LogLevel
{
    /// <summary>Only in a detailed log: what was exchanged with the AI and other bulky details.</summary>
    Debug,
    Info,
    Warning,
    Error,
}

/// <summary>
/// What the app did and what went wrong, for the user to attach to a problem report. It stays on the computer
/// and is never sent anywhere.
/// </summary>
public interface IAppLog
{
    /// <summary>
    /// The user turned on the detailed log: <see cref="LogLevel.Debug"/> entries are kept. Ask before building a
    /// large debug entry, so a normal log costs nothing.
    /// </summary>
    bool IsDetailed { get; }

    /// <param name="area">What the entry is about, one word to search for: "Start", "Scan", "AI", "Crash".</param>
    void Write(LogLevel level, string area, string message, Exception? exception = null);
}

public static class AppLogExtensions
{
    public static void Debug(this IAppLog log, string area, string message)
    {
        log.Write(LogLevel.Debug, area, message);
    }

    public static void Info(this IAppLog log, string area, string message)
    {
        log.Write(LogLevel.Info, area, message);
    }

    public static void Warning(this IAppLog log, string area, string message, Exception? exception = null)
    {
        log.Write(LogLevel.Warning, area, message, exception);
    }

    public static void Error(this IAppLog log, string area, string message, Exception? exception = null)
    {
        log.Write(LogLevel.Error, area, message, exception);
    }
}

/// <summary>For tests and for code that runs without a log.</summary>
public sealed class NullAppLog : IAppLog
{
    public static NullAppLog Instance { get; } = new();

    private NullAppLog()
    {
    }

    public bool IsDetailed => false;

    public void Write(LogLevel level, string area, string message, Exception? exception = null)
    {
    }
}
