using Avalonia.Threading;
using SprueGoblin.Core.Diagnostics;

namespace SprueGoblin.App.Services;

/// <summary>
/// Writes an exception nobody caught to the log before the app ends, so a crash leaves its stack trace behind.
/// The app still ends as before: nothing here marks an exception as handled.
/// </summary>
public static class CrashLog
{
    private static IAppLog s_log = NullAppLog.Instance;

    // The UI thread's exception reaches the dispatcher first and then the process: written once.
    private static Exception? s_lastWritten;

    public static void Install(IAppLog log)
    {
        s_log = log;
        Dispatcher.UIThread.UnhandledException += (_, e) => Write(e.Exception, "on the UI thread");
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception exception)
            {
                Write(exception, "that ends the app");
            }
        };

        // A task started and left alone (fire and forget) failed; the app goes on, but something didn't happen.
        TaskScheduler.UnobservedTaskException += (_, e) => s_log.Warning("Crash", "A background task failed unnoticed", e.Exception);
    }

    private static void Write(Exception exception, string where)
    {
        if (ReferenceEquals(Interlocked.Exchange(ref s_lastWritten, exception), exception))
        {
            return;
        }

        s_log.Error("Crash", $"Unhandled exception {where}", exception);
    }
}
