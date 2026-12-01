using System.Globalization;
using System.Text;

namespace SprueGoblin.Core.Diagnostics;

/// <summary>
/// The log in the data folder, <c>logs/SprueGoblin.log</c>: one line per entry, starting with the local time, and
/// whatever belongs to it (more lines of the message, an exception) indented below. Once the file would grow
/// past <paramref name="maximumBytes"/>, it becomes <c>SprueGoblin.1.log</c>, replacing the one before, so the
/// log never takes more than twice that. A detailed log holds whole questions and answers of the AI, a few KB per
/// kit, so it may grow to <paramref name="detailedMaximumBytes"/>.
/// </summary>
public sealed class FileAppLog(
    string dataDirectory,
    long maximumBytes = FileAppLog.DefaultMaximumBytes,
    long detailedMaximumBytes = FileAppLog.DefaultDetailedMaximumBytes,
    TimeProvider? time = null) : IAppLog
{
    public const long DefaultMaximumBytes = 1024 * 1024;

    public const long DefaultDetailedMaximumBytes = 8 * 1024 * 1024;

    private const string Indent = "    ";

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly Lock _gate = new();
    private volatile bool _detailed;

    /// <summary>Keeps <see cref="LogLevel.Debug"/> entries too; the user switches it in the settings.</summary>
    public bool Detailed
    {
        get => _detailed;
        set => _detailed = value;
    }

    public bool IsDetailed => _detailed;

    public string Directory { get; } = System.IO.Path.Combine(dataDirectory, "logs");

    public string Path => System.IO.Path.Combine(Directory, "SprueGoblin.log");

    private string OlderPath => System.IO.Path.Combine(Directory, "SprueGoblin.1.log");

    public void Write(LogLevel level, string area, string message, Exception? exception = null)
    {
        bool detailed = _detailed;
        if (level == LogLevel.Debug && !detailed)
        {
            return;
        }

        string entry = Format(_time.GetLocalNow(), level, area, message, exception);
        int bytes = Encoding.UTF8.GetByteCount(entry);
        long limit = detailed ? Math.Max(maximumBytes, detailedMaximumBytes) : maximumBytes;
        lock (_gate)
        {
            try
            {
                System.IO.Directory.CreateDirectory(Directory);
                var file = new FileInfo(Path);
                if (file.Exists && file.Length > 0 && file.Length + bytes > limit)
                {
                    File.Move(Path, OlderPath, overwrite: true);
                }

                File.AppendAllText(Path, entry);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // A log that cannot be written must never take the app down with it; the entry is lost.
            }
        }
    }

    private static string Format(DateTimeOffset now, LogLevel level, string area, string message, Exception? exception)
    {
        var entry = new StringBuilder();
        string[] lines = message.ReplaceLineEndings("\n").Split('\n');
        entry.Append(CultureInfo.InvariantCulture, $"{now:yyyy-MM-dd HH:mm:ss.fff}  {LevelName(level),-5}  {area}  {lines[0]}\n");
        AppendIndented(entry, lines.Skip(1));
        if (exception is not null)
        {
            AppendIndented(entry, exception.ToString().ReplaceLineEndings("\n").Split('\n'));
        }

        return entry.ToString();
    }

    private static void AppendIndented(StringBuilder entry, IEnumerable<string> lines)
    {
        foreach (string line in lines)
        {
            entry.Append(Indent).Append(line).Append('\n');
        }
    }

    private static string LevelName(LogLevel level)
    {
        return level switch
        {
            LogLevel.Debug => "DEBUG",
            LogLevel.Warning => "WARN",
            LogLevel.Error => "ERROR",
            _ => "INFO",
        };
    }
}
