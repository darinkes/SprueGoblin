using SprueGoblin.Core.Diagnostics;

namespace SprueGoblin.Tests.Diagnostics;

public sealed class FileAppLogTests
{
    private static readonly DateTimeOffset s_noon = new(2026, 12, 1, 12, 30, 5, 120, TimeSpan.Zero);

    [Fact]
    public void AnEntry_IsOneLineWithTimeLevelAreaAndMessage()
    {
        using var folder = new TemporaryFolder();
        var log = new FileAppLog(folder.Path, time: new FixedTime(s_noon));

        log.Info("Scan", "142 kits");

        Assert.Equal("2026-12-01 12:30:05.120  INFO   Scan  142 kits\n", ReadLog(folder));
    }

    [Fact]
    public void AnException_FollowsItsEntry_Indented()
    {
        using var folder = new TemporaryFolder();
        var log = new FileAppLog(folder.Path, time: new FixedTime(s_noon));

        log.Error("Crash", "Unhandled exception", Thrown(new InvalidOperationException("The catalog is closed.")));

        string[] lines = ReadLog(folder).TrimEnd('\n').Split('\n');
        Assert.Equal("2026-12-01 12:30:05.120  ERROR  Crash  Unhandled exception", lines[0]);
        Assert.Equal("    System.InvalidOperationException: The catalog is closed.", lines[1]);
        Assert.Contains(lines[2..], line => line.StartsWith("       at ", StringComparison.Ordinal) && line.Contains(nameof(Thrown), StringComparison.Ordinal));
    }

    [Fact]
    public void AMessageOverSeveralLines_KeepsEveryLineBelowItsEntry()
    {
        using var folder = new TemporaryFolder();
        var log = new FileAppLog(folder.Path, time: new FixedTime(s_noon));

        log.Warning("AI", "The server ended:\r\nout of memory\nbye");

        Assert.Equal(
            "2026-12-01 12:30:05.120  WARN   AI  The server ended:\n    out of memory\n    bye\n",
            ReadLog(folder));
    }

    [Fact]
    public void AFullLog_MovesToTheOlderFile_AndOnlyOneOlderFileIsKept()
    {
        using var folder = new TemporaryFolder();
        var log = new FileAppLog(folder.Path, maximumBytes: 100, time: new FixedTime(s_noon));

        log.Info("Scan", "first, long enough to fill most of the file");
        log.Info("Scan", "second, long enough to fill most of the file");
        log.Info("Scan", "third");

        Assert.Contains("third", ReadLog(folder), StringComparison.Ordinal);
        Assert.DoesNotContain("second", ReadLog(folder), StringComparison.Ordinal);
        string older = File.ReadAllText(folder.Combine(Path.Combine("logs", "SprueGoblin.1.log")));
        Assert.Contains("second", older, StringComparison.Ordinal);
        Assert.DoesNotContain("first", older, StringComparison.Ordinal);
        Assert.Equal(2, Directory.GetFiles(folder.Combine("logs")).Length);
    }

    [Fact]
    public void DebugEntries_AreLeftOut_UnlessTheLogIsDetailed()
    {
        using var folder = new TemporaryFolder();
        var log = new FileAppLog(folder.Path, time: new FixedTime(s_noon));

        log.Debug("AI", "left out");
        log.Detailed = true;
        log.Debug("AI", "written");

        Assert.Equal("2026-12-01 12:30:05.120  DEBUG  AI  written\n", ReadLog(folder));
        Assert.True(log.IsDetailed);
    }

    [Fact]
    public void ADetailedLog_GrowsLargerBeforeItMovesToTheOlderFile()
    {
        using var folder = new TemporaryFolder();
        var log = new FileAppLog(folder.Path, maximumBytes: 100, detailedMaximumBytes: 1000, time: new FixedTime(s_noon)) { Detailed = true };

        log.Debug("AI", "first, long enough to fill most of a normal file");
        log.Debug("AI", "second, long enough to fill most of a normal file");

        Assert.Contains("first", ReadLog(folder), StringComparison.Ordinal);
        Assert.False(File.Exists(folder.Combine(Path.Combine("logs", "SprueGoblin.1.log"))));
    }

    [Fact]
    public void ALogThatCannotBeWritten_DoesNotDisturbTheApp()
    {
        using var folder = new TemporaryFolder();

        // A file where the log folder should be: the folder cannot be made.
        File.WriteAllText(folder.Combine("logs"), "");
        var log = new FileAppLog(folder.Path, time: new FixedTime(s_noon));

        log.Error("Crash", "Unhandled exception", new InvalidOperationException());

        Assert.Equal(log.Path, folder.Combine(Path.Combine("logs", "SprueGoblin.log")));
    }

    [Fact]
    public async Task EntriesFromManyThreads_StayWhole()
    {
        using var folder = new TemporaryFolder();
        var log = new FileAppLog(folder.Path, time: new FixedTime(s_noon));

        await Task.WhenAll(Enumerable.Range(0, 8).Select(thread => Task.Run(() =>
        {
            for (int entry = 0; entry < 50; entry++)
            {
                log.Info("Render", $"thread {thread} entry {entry}");
            }
        }, TestContext.Current.CancellationToken)));

        string[] lines = ReadLog(folder).TrimEnd('\n').Split('\n');
        Assert.Equal(400, lines.Length);
        Assert.All(lines, line => Assert.Matches(@"^2026-12-01 12:30:05\.120  INFO   Render  thread \d entry \d+$", line));
    }

    private static string ReadLog(TemporaryFolder folder)
    {
        return File.ReadAllText(folder.Combine(Path.Combine("logs", "SprueGoblin.log")));
    }

    /// <summary>An exception with a stack trace, as a real one has.</summary>
    private static Exception Thrown(Exception exception)
    {
        try
        {
            throw exception;
        }
        catch (Exception e) when (e == exception)
        {
            return e;
        }
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;

        public override DateTimeOffset GetUtcNow()
        {
            return now;
        }
    }
}
