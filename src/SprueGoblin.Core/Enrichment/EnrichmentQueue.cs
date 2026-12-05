using System.Diagnostics;
using SprueGoblin.Core.Catalog;

namespace SprueGoblin.Core.Enrichment;

/// <summary>
/// The kits waiting for the AI, stored in the catalog, and the workers that work through them: one for a server
/// nearby, which answers one question at a time anyway, several for a service on the internet (see
/// <see cref="EnrichmentRunner.Parallelism"/>). It runs by itself while it holds kits, an AI server is set up and it
/// is not paused. A queue left from the last session waits paused until the user resumes it, so a restart never
/// starts hours of work unasked.
/// </summary>
/// <remarks>
/// Call it from one thread, the UI thread in the app: the workers continue on the caller's context, and
/// <see cref="Changed"/> is raised there. Its state is guarded all the same, so it holds where there is no such
/// context, as in tests.
/// </remarks>
/// <param name="createRunner">Asks the AI server in the settings; null while none is set up.</param>
public sealed class EnrichmentQueue(CatalogDatabase catalog, Func<EnrichmentRunner?> createRunner)
{
    private readonly Stopwatch _runClock = new();
    private readonly Lock _lock = new();

    // The kits being described right now, each with the means to stop it.
    private readonly Dictionary<long, CancellationTokenSource> _running = [];
    private Task _loop = Task.CompletedTask;
    private int _failedInARow;
    private int _done;
    private int _failed;

    // The model of the running run; the settings may name another one meanwhile.
    private string? _runModel;

    /// <summary>Something about the queue changed: its kits, the running kits, progress or the paused state.</summary>
    public event Action? Changed;

    /// <summary>Paused by the user, by three failures in a row, or because a queue was left from the last session.</summary>
    public bool IsPaused { get; private set; } = catalog.GetQueue().Count > 0;

    /// <summary>Works through the queue; false again before the last change of a run is announced.</summary>
    public bool IsRunning { get; private set; }

    /// <summary>The kits the AI is asked about right now; empty while nothing runs.</summary>
    public IReadOnlyList<long> CurrentKitIds
    {
        get
        {
            lock (_lock)
            {
                return [.. _running.Keys];
            }
        }
    }

    /// <summary>The AI is being started for the first kit; see <see cref="IKitEnricher.IsReady"/>.</summary>
    public bool IsStartingAi { get; private set; }

    /// <summary>The service's request limit is reached and the workers wait; see <see cref="IKitEnricher.IsWaitingForLimit"/>.</summary>
    public bool IsWaitingForLimit => IsRunning && _runner?.IsWaitingForLimit == true;

    // The runner of the running run, to ask whether it waits.
    private EnrichmentRunner? _runner;

    /// <summary>Why the queue paused itself, e.g. the server could not be reached; null otherwise.</summary>
    public string? Problem { get; private set; }

    /// <summary>Kits answered in this run; a run starts when the queue starts working and ends when it stops.</summary>
    public int Done
    {
        get
        {
            lock (_lock)
            {
                return _done;
            }
        }
    }

    /// <summary>Kits that failed in this run.</summary>
    public int Failed
    {
        get
        {
            lock (_lock)
            {
                return _failed;
            }
        }
    }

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

    /// <summary>Takes kits out; a running one is stopped and the next one starts.</summary>
    public void Remove(IReadOnlyList<long> kitIds)
    {
        catalog.RemoveFromQueue(kitIds);
        lock (_lock)
        {
            foreach (long kitId in kitIds)
            {
                if (_running.TryGetValue(kitId, out CancellationTokenSource? running))
                {
                    running.Cancel();
                }
            }
        }

        OnChanged();
    }

    /// <summary>Stops after cancelling the running kits, which keep their places at the front.</summary>
    public void Pause()
    {
        IsPaused = true;
        CancelRunning();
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

    /// <summary>Takes every kit out, waiting, failed or running; the running ones are stopped.</summary>
    public void Clear()
    {
        catalog.RemoveFromQueue([.. catalog.GetQueue().Select(entry => entry.KitId)]);
        CancelRunning();
        OnChanged();
    }

    /// <summary>Stops for good, e.g. when the window closes; waits until the running kits have given up.</summary>
    public Task StopAsync()
    {
        IsPaused = true;
        CancelRunning();
        return _loop;
    }

    private void CancelRunning()
    {
        lock (_lock)
        {
            foreach (CancellationTokenSource running in _running.Values)
            {
                running.Cancel();
            }
        }
    }

    private void EnsureRunning()
    {
        if (IsRunning || IsPaused || createRunner() is not { } runner)
        {
            return;
        }

        lock (_lock)
        {
            _done = 0;
            _failed = 0;
            _failedInARow = 0;
        }

        _runClock.Restart();
        IsRunning = true;
        _loop = RunAsync(runner);
    }

    private async Task RunAsync(EnrichmentRunner runner)
    {
        _runModel = runner.ModelName;
        _runner = runner;
        runner.WaitingChanged += OnChanged;
        try
        {
            Task[] workers = [.. Enumerable.Range(0, Math.Max(1, runner.Parallelism)).Select(_ => WorkAsync(runner))];
            await Task.WhenAll(workers);
        }
        finally
        {
            runner.WaitingChanged -= OnChanged;
            _runner = null;
            _runClock.Stop();
            IsRunning = false;
            OnChanged();
        }
    }

    /// <summary>One worker: takes the next kit nobody works on, until there is none or the queue pauses.</summary>
    private async Task WorkAsync(EnrichmentRunner runner)
    {
        while (!IsPaused && TakeNext() is (long kitId, CancellationTokenSource cancellation))
        {
            await DescribeAsync(runner, kitId, cancellation);
        }
    }

    /// <summary>The first waiting kit that no other worker has taken, now marked as running; null when none is left.</summary>
    private (long KitId, CancellationTokenSource Cancellation)? TakeNext()
    {
        IReadOnlyList<QueueEntry> queue = catalog.GetQueue();
        lock (_lock)
        {
            if (queue.FirstOrDefault(entry => entry.Problem is null && !_running.ContainsKey(entry.KitId)) is not { } next)
            {
                return null;
            }

            var cancellation = new CancellationTokenSource();
            _running[next.KitId] = cancellation;
            return (next.KitId, cancellation);
        }
    }

    private async Task DescribeAsync(EnrichmentRunner runner, long kitId, CancellationTokenSource cancellation)
    {
        IsStartingAi = !runner.IsReady;
        OnChanged();
        try
        {
            await runner.EnrichOneAsync(kitId, cancellation.Token);
            lock (_lock)
            {
                _done++;
                _failedInARow = 0;
            }
        }
        catch (EnrichmentException e)
        {
            catalog.SetQueueProblem(kitId, e.Message);
            bool serverGone;
            lock (_lock)
            {
                _failed++;
                _failedInARow++;
                serverGone = _failedInARow == EnrichmentRunner.FailuresInARowToStop;
            }

            if (serverGone)
            {
                // The server is most likely gone; trying the rest would fail them all.
                IsPaused = true;
                Problem = e.Message;
                CancelRunning();
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            // Removed or paused while it ran: nothing to note, the workers decide what comes next.
        }
        finally
        {
            lock (_lock)
            {
                _running.Remove(kitId);
            }

            cancellation.Dispose();
            IsStartingAi = false;
        }
    }

    private void OnChanged()
    {
        Changed?.Invoke();
    }
}
