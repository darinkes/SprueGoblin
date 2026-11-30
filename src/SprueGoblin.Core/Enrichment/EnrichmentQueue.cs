using System.Diagnostics;
using SprueGoblin.Core.Catalog;

namespace SprueGoblin.Core.Enrichment;

/// <summary>
/// The kits waiting for the AI, stored in the catalog, and the loop that works through them one after the other.
/// It runs by itself while it holds kits, an AI server is set up and it is not paused. A queue left from the last
/// session waits paused until the user resumes it, so a restart never starts hours of work unasked.
/// </summary>
/// <remarks>
/// Call it from one thread, the UI thread in the app: the loop continues on the caller's context, and
/// <see cref="Changed"/> is raised there.
/// </remarks>
/// <param name="createRunner">Asks the AI server in the settings; null while none is set up.</param>
public sealed class EnrichmentQueue(CatalogDatabase catalog, Func<EnrichmentRunner?> createRunner)
{
    private readonly Stopwatch _runClock = new();
    private CancellationTokenSource? _current;
    private Task _loop = Task.CompletedTask;
    private int _failedInARow;

    // The model of the running run; the settings may name another one meanwhile.
    private string? _runModel;

    /// <summary>Something about the queue changed: its kits, the running kit, progress or the paused state.</summary>
    public event Action? Changed;

    /// <summary>Paused by the user, by three failures in a row, or because a queue was left from the last session.</summary>
    public bool IsPaused { get; private set; } = catalog.GetQueue().Count > 0;

    /// <summary>Works through the queue; false again before the last change of a run is announced.</summary>
    public bool IsRunning { get; private set; }

    /// <summary>The kit the AI is asked about right now; null while nothing runs.</summary>
    public long? CurrentKitId { get; private set; }

    /// <summary>The AI is being started for the current kit; see <see cref="IKitEnricher.IsReady"/>.</summary>
    public bool IsStartingAi { get; private set; }

    /// <summary>Why the queue paused itself, e.g. the server could not be reached; null otherwise.</summary>
    public string? Problem { get; private set; }

    /// <summary>Kits answered in this run; a run starts when the queue starts working and ends when it stops.</summary>
    public int Done { get; private set; }

    /// <summary>Kits that failed in this run.</summary>
    public int Failed { get; private set; }

    /// <summary>The kits of this run: done, failed and still waiting.</summary>
    public int Total => Done + Failed + catalog.GetQueue().Count(entry => entry.Problem is null);

    /// <summary>At the pace of this run; null until its first kit is through.</summary>
    public TimeSpan? TimeLeft => EnrichmentRunner.TimeLeft(Done + Failed, Total, _runClock.Elapsed);

    /// <summary>The model that works the queue; null while no AI server is set up.</summary>
    public string? ModelName => IsRunning ? _runModel : createRunner()?.ModelName;

    public bool HasAi => createRunner() is not null;

    /// <summary>Completes when the queue has nothing more to do for now: empty, paused or without an AI server.</summary>
    public Task Idle => _loop;

    /// <summary>
    /// Adds kits at the end, or with <paramref name="first"/> at the start; the latter is an explicit "describe this
    /// now" and resumes a paused queue.
    /// </summary>
    public void Add(IReadOnlyList<long> kitIds, bool first = false)
    {
        catalog.AddToQueue(kitIds, first);
        if (first && IsPaused)
        {
            Resume();
            return;
        }

        OnChanged();
        EnsureRunning();
    }

    /// <summary>Takes kits out; the running one is stopped and the next one starts.</summary>
    public void Remove(IReadOnlyList<long> kitIds)
    {
        catalog.RemoveFromQueue(kitIds);
        if (CurrentKitId is { } current && kitIds.Contains(current))
        {
            _current?.Cancel();
        }

        OnChanged();
    }

    /// <summary>Stops after cancelling the running kit, which keeps its place at the front.</summary>
    public void Pause()
    {
        IsPaused = true;
        _current?.Cancel();
        OnChanged();
    }

    /// <summary>Goes on, and tries the kits that failed again.</summary>
    public void Resume()
    {
        IsPaused = false;
        Problem = null;
        catalog.ClearQueueProblems();
        OnChanged();
        EnsureRunning();
    }

    /// <summary>The AI server in the settings may have changed: kits waiting for one start, unless paused.</summary>
    public void SettingsChanged()
    {
        OnChanged();
        EnsureRunning();
    }

    public void ClearFailed()
    {
        catalog.RemoveFailedFromQueue();
        OnChanged();
    }

    /// <summary>Stops for good, e.g. when the window closes; waits until the running kit has given up.</summary>
    public Task StopAsync()
    {
        IsPaused = true;
        _current?.Cancel();
        return _loop;
    }

    private void EnsureRunning()
    {
        if (IsRunning || IsPaused || createRunner() is not { } runner)
        {
            return;
        }

        Done = 0;
        Failed = 0;
        _failedInARow = 0;
        _runClock.Restart();
        IsRunning = true;
        _loop = RunAsync(runner);
    }

    private async Task RunAsync(EnrichmentRunner runner)
    {
        _runModel = runner.ModelName;
        try
        {
            while (!IsPaused && catalog.GetQueue().FirstOrDefault(entry => entry.Problem is null) is { } next)
            {
                await DescribeAsync(runner, next.KitId);
            }
        }
        finally
        {
            CurrentKitId = null;
            _runClock.Stop();
            IsRunning = false;
            OnChanged();
        }
    }

    private async Task DescribeAsync(EnrichmentRunner runner, long kitId)
    {
        using var current = new CancellationTokenSource();
        _current = current;
        CurrentKitId = kitId;
        IsStartingAi = !runner.IsReady;
        OnChanged();
        try
        {
            await runner.EnrichOneAsync(kitId, current.Token);
            Done++;
            _failedInARow = 0;
        }
        catch (EnrichmentException e)
        {
            catalog.SetQueueProblem(kitId, e.Message);
            Failed++;
            _failedInARow++;
            if (_failedInARow == EnrichmentRunner.FailuresInARowToStop)
            {
                // The server is most likely gone; trying the rest would fail them all.
                IsPaused = true;
                Problem = e.Message;
            }
        }
        catch (OperationCanceledException) when (current.IsCancellationRequested)
        {
            // Removed or paused while it ran: nothing to note, the loop decides what comes next.
        }
        finally
        {
            _current = null;
            CurrentKitId = null;
            IsStartingAi = false;
        }
    }

    private void OnChanged()
    {
        Changed?.Invoke();
    }
}
