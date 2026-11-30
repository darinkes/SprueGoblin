using SprueGoblin.Core.Catalog;
using SprueGoblin.Core.Enrichment;
using SprueGoblin.Core.Scanning;

namespace SprueGoblin.Tests.Enrichment;

public sealed class EnrichmentRunnerTests : IDisposable
{
    private static readonly DateTimeOffset s_scannedAt = new(2026, 11, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly TemporaryFolder _folder = new();
    private readonly CatalogDatabase _catalog;

    public EnrichmentRunnerTests()
    {
        _catalog = new CatalogDatabase(_folder.Combine("catalog.db"));
    }

    public void Dispose()
    {
        _catalog.Dispose();
        _folder.Dispose();
    }

    [Fact]
    public async Task Run_SavesEveryAnswer()
    {
        long[] kits = SaveKits("Peat Walkers", "Brass Behemoth");
        var enricher = new FakeEnricher();

        EnrichmentRunResult result = await Runner(enricher).RunAsync(kits, progress: null, TestContext.Current.CancellationToken);

        Assert.Equal(new EnrichmentRunResult(Enriched: 2, Failed: 0, StoppedBecause: null), result);
        Assert.Equal(["Peat Walkers", "Brass Behemoth"], enricher.Asked);
        StoredEnrichment stored = Assert.IsType<StoredEnrichment>(_catalog.GetEnrichment(kits[1]));
        Assert.Equal("ollama", stored.Provider);
        Assert.Equal("fake-model", stored.Model);
        Assert.Equal("Faction of Brass Behemoth", stored.Enrichment.Faction);
        Assert.Empty(_catalog.GetKitsWithoutEnrichment());
    }

    [Fact]
    public async Task AKitThatFails_IsSkipped()
    {
        long[] kits = SaveKits("Peat Walkers", "Brass Behemoth", "Bogbloats");
        var enricher = new FakeEnricher { FailFor = ["Brass Behemoth"] };

        EnrichmentRunResult result = await Runner(enricher).RunAsync(kits, progress: null, TestContext.Current.CancellationToken);

        Assert.Equal(new EnrichmentRunResult(Enriched: 2, Failed: 1, StoppedBecause: null), result);
        Assert.Equal([kits[1]], _catalog.GetKitsWithoutEnrichment());
    }

    [Fact]
    public async Task WhenEveryKitFails_TheRunStopsSoon()
    {
        // An unreachable server fails every kit; there is no point in going through the whole library.
        long[] kits = SaveKits("a", "b", "c", "d", "e");
        var enricher = new FakeEnricher { FailFor = ["a", "b", "c", "d", "e"] };

        EnrichmentRunResult result = await Runner(enricher).RunAsync(kits, progress: null, TestContext.Current.CancellationToken);

        Assert.Equal(EnrichmentRunner.FailuresInARowToStop, enricher.Asked.Count);
        Assert.Equal(new EnrichmentRunResult(Enriched: 0, Failed: EnrichmentRunner.FailuresInARowToStop, StoppedBecause: "No answer for c."), result);
    }

    [Fact]
    public async Task Progress_NamesTheKitAndCounts()
    {
        long[] kits = SaveKits("Peat Walkers", "Brass Behemoth");
        var progress = new RecordingProgress();

        await Runner(new FakeEnricher { FailFor = ["Peat Walkers"] }).RunAsync(kits, progress, TestContext.Current.CancellationToken);

        Assert.Equal(
            [(0, 0, "Peat Walkers"), (1, 1, "Brass Behemoth"), (2, 1, null)],
            progress.Reports.Select(report => (report.Done, report.Failed, report.CurrentTitle)));
        Assert.All(progress.Reports, report => Assert.Equal(2, report.Total));
    }

    [Fact]
    public async Task Cancelling_KeepsWhatWasDone()
    {
        long[] kits = SaveKits("Peat Walkers", "Brass Behemoth");
        using var cancellation = new CancellationTokenSource();
        var enricher = new FakeEnricher { AfterAnswer = cancellation.Cancel };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Runner(enricher).RunAsync(kits, progress: null, cancellation.Token));

        Assert.Equal([kits[1]], _catalog.GetKitsWithoutEnrichment());
    }

    [Fact]
    public async Task AKitGoneSinceTheListWasMade_IsLeftOut()
    {
        long[] kits = SaveKits("Peat Walkers");
        var enricher = new FakeEnricher();

        EnrichmentRunResult result = await Runner(enricher).RunAsync([kits[0], 999], progress: null, TestContext.Current.CancellationToken);

        Assert.Equal(new EnrichmentRunResult(Enriched: 1, Failed: 0, StoppedBecause: null), result);
    }

    [Theory]
    [InlineData(0, 10, 0, null)]
    [InlineData(2, 10, 40, 160)]
    [InlineData(10, 10, 200, 0)]
    public void TimeLeft_FollowsThePaceSoFar(int done, int total, int secondsSoFar, int? expectedSeconds)
    {
        TimeSpan? left = EnrichmentRunner.TimeLeft(done, total, TimeSpan.FromSeconds(secondsSoFar));

        Assert.Equal(expectedSeconds is { } seconds ? TimeSpan.FromSeconds(seconds) : null, left);
    }

    private EnrichmentRunner Runner(FakeEnricher enricher)
    {
        return new EnrichmentRunner(_catalog, enricher, "ollama", kitId => EnrichmentRequestBuilder.Build(_catalog, kitId, _ => null, _ => null));
    }

    /// <summary>Saves one kit per title, each with a part of its own; returns their ids in the given order.</summary>
    private long[] SaveKits(params string[] titles)
    {
        Kit[] kits = [.. titles.Select(title =>
        {
            var file = new LibraryFile($"{title}/body.stl", 1000, DateTime.UnixEpoch, FileKind.BinaryStl, 12, $"fp-{title}");
            return new Kit(title, "", title, IsLooseFile: false, new SourceInfo(), null, [new KitFile(file)]);
        })];
        _catalog.SaveScan(_folder.Combine("library"), kits, s_scannedAt);
        IReadOnlyList<KitSummary> saved = _catalog.Search("");
        return [.. titles.Select(title => saved.Single(kit => kit.Title == title).Id)];
    }

    private sealed class FakeEnricher : IKitEnricher
    {
        public string ModelName => "fake-model";

        public string[] FailFor { get; init; } = [];

        public Action? AfterAnswer { get; init; }

        public List<string> Asked { get; } = [];

        public Task<KitEnrichment> EnrichAsync(EnrichmentRequest request, CancellationToken cancellationToken)
        {
            Asked.Add(request.Title);
            if (FailFor.Contains(request.Title))
            {
                throw new EnrichmentException($"No answer for {request.Title}.");
            }

            var answer = new KitEnrichment($"Faction of {request.Title}", "Infantry", "", "", [], IsNsfw: false, 0.5, []);
            AfterAnswer?.Invoke();
            return Task.FromResult(answer);
        }
    }

    /// <summary>Records reports as they come; a <see cref="Progress{T}"/> would post them later.</summary>
    private sealed class RecordingProgress : IProgress<EnrichmentProgress>
    {
        public List<EnrichmentProgress> Reports { get; } = [];

        public void Report(EnrichmentProgress value)
        {
            Reports.Add(value);
        }
    }
}
