using SprueGoblin.Core.Catalog;
using SprueGoblin.Core.Enrichment;
using SprueGoblin.Core.Scanning;

namespace SprueGoblin.Tests.Enrichment;

public sealed class EnrichmentQueueTests : IDisposable
{
    private static readonly DateTimeOffset s_scannedAt = new(2026, 11, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly TemporaryFolder _folder = new();
    private readonly CatalogDatabase _catalog;
    private readonly long[] _kits;

    public EnrichmentQueueTests()
    {
        _catalog = new CatalogDatabase(_folder.Combine("catalog.db"));
        string[] titles = ["a", "b", "c", "d", "e"];
        _catalog.SaveScan(_folder.Combine("library"), [.. titles.Select(title =>
        {
            var file = new LibraryFile($"{title}/body.stl", 1000, DateTime.UnixEpoch, FileKind.BinaryStl, 12, $"fp-{title}");
            return new Kit(title, "", title, IsLooseFile: false, new SourceInfo(), null, [new KitFile(file)]);
        })], s_scannedAt);
        IReadOnlyList<KitSummary> saved = _catalog.Search("");
        _kits = [.. titles.Select(title => saved.Single(kit => kit.Title == title).Id)];
    }

    public void Dispose()
    {
        _catalog.Dispose();
        _folder.Dispose();
    }

    [Fact]
    public async Task AddedKits_AreDescribedInOrder_AndLeaveTheQueue()
    {
        var enricher = new FakeEnricher();
        EnrichmentQueue queue = Queue(enricher);

        queue.Add([_kits[0], _kits[1]]);
        await queue.Idle;

        Assert.Equal(["a", "b"], enricher.Asked);
        Assert.Empty(_catalog.GetQueue());
        Assert.NotNull(_catalog.GetEnrichment(_kits[1]));
        Assert.Equal(2, queue.Done);
        Assert.False(queue.IsRunning);
    }

    [Fact]
    public async Task AFailedKit_StaysWithItsReason_AndTheNextOneRuns()
    {
        EnrichmentQueue queue = Queue(new FakeEnricher { FailFor = ["a"] });

        queue.Add([_kits[0], _kits[1]]);
        await queue.Idle;

        QueueEntry failed = Assert.Single(_catalog.GetQueue());
        Assert.Equal(_kits[0], failed.KitId);
        Assert.Equal("No answer for a.", failed.Problem);
        Assert.NotNull(_catalog.GetEnrichment(_kits[1]));
        Assert.Null(queue.Problem);
    }

    [Fact]
    public async Task ThreeFailuresInARow_PauseTheQueue()
    {
        var enricher = new FakeEnricher { FailFor = ["a", "b", "c", "d"] };
        EnrichmentQueue queue = Queue(enricher);

        queue.Add([.. _kits]);
        await queue.Idle;

        Assert.Equal(["a", "b", "c"], enricher.Asked);
        Assert.True(queue.IsPaused);
        Assert.Equal("No answer for c.", queue.Problem);
    }

    [Fact]
    public async Task Resume_TriesFailedKitsAgain()
    {
        var enricher = new FakeEnricher { FailFor = ["a"] };
        EnrichmentQueue queue = Queue(enricher);
        queue.Add([_kits[0]]);
        await queue.Idle;
        queue.Pause();

        queue.Resume();
        await queue.Idle;

        Assert.Equal(["a", "a"], enricher.Asked);
    }

    [Fact]
    public async Task AQueueFromTheLastSession_WaitsForResume()
    {
        _catalog.AddToQueue([_kits[0]]);
        var enricher = new FakeEnricher();

        EnrichmentQueue queue = Queue(enricher);
        await queue.Idle;

        Assert.True(queue.IsPaused);
        Assert.Empty(enricher.Asked);
        Assert.Equal("fake-model", queue.ModelName);

        queue.Resume();
        await queue.Idle;
        Assert.Equal(["a"], enricher.Asked);
    }

    [Fact]
    public async Task RemovingTheRunningKit_CancelsIt_AndGoesOn()
    {
        var holdA = new TaskCompletionSource();
        var enricher = new FakeEnricher { BeforeAnswer = (title, token) => title == "a" ? holdA.Task.WaitAsync(token) : Task.CompletedTask };
        EnrichmentQueue queue = Queue(enricher);
        queue.Add([_kits[0], _kits[1]]);
        Assert.Equal([_kits[0]], queue.CurrentKitIds);

        queue.Remove([_kits[0]]);
        await queue.Idle;

        Assert.Null(_catalog.GetEnrichment(_kits[0]));
        Assert.NotNull(_catalog.GetEnrichment(_kits[1]));
        Assert.Empty(_catalog.GetQueue());
    }

    [Fact]
    public async Task Pause_StopsTheRunningKit_WhichWaitsAtTheFront()
    {
        var hold = new TaskCompletionSource();
        EnrichmentQueue queue = Queue(new FakeEnricher { BeforeAnswer = (_, token) => hold.Task.WaitAsync(token) });
        queue.Add([_kits[0], _kits[1]]);

        queue.Pause();
        await queue.Idle;

        Assert.Equal([_kits[0], _kits[1]], _catalog.GetQueue().Select(entry => entry.KitId));
        Assert.All(_catalog.GetQueue(), entry => Assert.Null(entry.Problem));
        Assert.False(queue.IsRunning);
    }

    [Fact]
    public async Task WithoutAi_KitsWaitInTheQueue()
    {
        var queue = new EnrichmentQueue(_catalog, () => null);

        queue.Add([_kits[0]]);
        await queue.Idle;

        Assert.False(queue.HasAi);
        Assert.Single(_catalog.GetQueue());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheLastChange_SaysTheRunIsOver(bool fails)
    {
        // The status line reads the queue when it changes; it must not keep "Describing…" after the last kit.
        EnrichmentQueue queue = Queue(new FakeEnricher { FailFor = fails ? ["a"] : [] });
        List<bool> running = [];
        queue.Changed += () => running.Add(queue.IsRunning);

        queue.Add([_kits[0]]);
        await queue.Idle;

        Assert.False(running[^1]);
    }

    [Fact]
    public async Task KitsWaitingForAServer_StartOnceOneIsSetUp()
    {
        var enricher = new FakeEnricher();
        EnrichmentRunner? runner = null;
        var queue = new EnrichmentQueue(_catalog, () => runner);
        queue.Add([_kits[0]]);
        await queue.Idle;

        runner = new EnrichmentRunner(_catalog, enricher, "test", id => EnrichmentRequestBuilder.Build(_catalog, id, _ => null, _ => null));
        queue.SettingsChanged();
        await queue.Idle;

        Assert.Equal(["a"], enricher.Asked);
    }

    [Fact]
    public async Task Progress_CountsThisRun()
    {
        var hold = new TaskCompletionSource();
        EnrichmentQueue queue = Queue(new FakeEnricher { BeforeAnswer = (title, token) => title == "b" ? hold.Task.WaitAsync(token) : Task.CompletedTask });
        queue.Add([_kits[0], _kits[1], _kits[2]]);
        await WaitUntil(() => queue.CurrentKitIds.Contains(_kits[1]));

        Assert.Equal(1, queue.Done);
        Assert.Equal(3, queue.Total);

        hold.SetResult();
        await queue.Idle;
        Assert.Equal(3, queue.Done);
    }

    [Fact]
    public async Task ClearFailed_TakesOutWhatFailed()
    {
        EnrichmentQueue queue = Queue(new FakeEnricher { FailFor = ["a"] });
        queue.Add([_kits[0]]);
        await queue.Idle;

        queue.ClearFailed();

        Assert.Empty(_catalog.GetQueue());
    }

    [Fact]
    public async Task Clear_TakesOutEveryKit_AndStopsTheRunningOnes()
    {
        var hold = new TaskCompletionSource();
        var enricher = new FakeEnricher { BeforeAnswer = (_, token) => hold.Task.WaitAsync(token) };
        EnrichmentQueue queue = Queue(enricher, parallelism: 2);
        queue.Add([.. _kits]);
        await WaitUntil(() => queue.CurrentKitIds.Count == 2);

        queue.Clear();
        await queue.Idle;

        Assert.Empty(_catalog.GetQueue());
        Assert.Empty(queue.CurrentKitIds);
        Assert.Equal(0, queue.Done);
        Assert.Null(_catalog.GetEnrichment(_kits[0]));
    }

    [Fact]
    public async Task SeveralWorkers_DescribeThatManyKitsAtOnce_EachKitOnce()
    {
        var hold = new TaskCompletionSource();
        var enricher = new FakeEnricher { BeforeAnswer = (_, token) => hold.Task.WaitAsync(token) };
        EnrichmentQueue queue = Queue(enricher, parallelism: 3);

        queue.Add([.. _kits]);
        await WaitUntil(() => queue.CurrentKitIds.Count == 3);

        Assert.Equal([_kits[0], _kits[1], _kits[2]], queue.CurrentKitIds.Order());
        hold.SetResult();
        await queue.Idle;
        Assert.Equal(["a", "b", "c", "d", "e"], enricher.Asked.Order());
        Assert.Equal(5, queue.Done);
        Assert.Empty(_catalog.GetQueue());
        Assert.Empty(queue.CurrentKitIds);
    }

    [Fact]
    public async Task Pause_StopsEveryWorker_AndTheirKitsWaitAtTheFront()
    {
        var hold = new TaskCompletionSource();
        EnrichmentQueue queue = Queue(new FakeEnricher { BeforeAnswer = (_, token) => hold.Task.WaitAsync(token) }, parallelism: 3);
        queue.Add([.. _kits]);
        await WaitUntil(() => queue.CurrentKitIds.Count == 3);

        queue.Pause();
        await queue.Idle;

        Assert.Equal(_kits, _catalog.GetQueue().Select(entry => entry.KitId));
        Assert.All(_catalog.GetQueue(), entry => Assert.Null(entry.Problem));
        Assert.Empty(queue.CurrentKitIds);
    }

    [Fact]
    public async Task ThreeFailuresInARow_PauseEveryWorker()
    {
        EnrichmentQueue queue = Queue(new FakeEnricher { FailFor = ["a", "b", "c", "d", "e"] }, parallelism: 2);

        queue.Add([.. _kits]);
        await queue.Idle;

        // The other worker's kit may fail before the pause reaches it.
        Assert.True(queue.IsPaused);
        Assert.InRange(queue.Failed, 3, 4);
        Assert.NotNull(queue.Problem);
        Assert.Contains(_catalog.GetQueue(), entry => entry.Problem is null);
    }

    private EnrichmentQueue Queue(FakeEnricher enricher, int parallelism = 1)
    {
        return new EnrichmentQueue(_catalog, () => new EnrichmentRunner(_catalog, enricher, "test", id => EnrichmentRequestBuilder.Build(_catalog, id, _ => null, _ => null), parallelism: parallelism));
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (!condition())
        {
            await Task.Delay(10, timeout.Token);
        }
    }
}
