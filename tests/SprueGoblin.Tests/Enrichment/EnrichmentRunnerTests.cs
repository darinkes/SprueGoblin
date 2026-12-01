using SprueGoblin.Core.Catalog;
using SprueGoblin.Core.Diagnostics;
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
    public async Task EnrichOne_SavesTheAnswer()
    {
        long kitId = SaveKit("Brass Behemoth");
        var enricher = new FakeEnricher();

        await Runner(enricher).EnrichOneAsync(kitId, TestContext.Current.CancellationToken);

        StoredEnrichment stored = Assert.IsType<StoredEnrichment>(_catalog.GetEnrichment(kitId));
        Assert.Equal("ollama", stored.Provider);
        Assert.Equal("fake-model", stored.Model);
        Assert.Equal("Faction of Brass Behemoth", stored.Enrichment.Faction);
    }

    [Fact]
    public async Task EnrichOne_KeepsTheQuestion_WithTheAnswer()
    {
        long kitId = SaveKit("Brass Behemoth");

        await Runner(new FakeEnricher()).EnrichOneAsync(kitId, TestContext.Current.CancellationToken);

        string question = _catalog.GetEnrichment(kitId)!.Question!;
        Assert.Equal(EnrichmentPrompt.Describe(EnrichmentRequestBuilder.Build(_catalog, kitId, _ => null, _ => null)), question);
        Assert.Contains("Title: Brass Behemoth", question, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EnrichOne_ReportsAFailure_AndSavesNothing()
    {
        long kitId = SaveKit("Brass Behemoth");

        await Assert.ThrowsAsync<EnrichmentException>(() =>
            Runner(new FakeEnricher { FailFor = ["Brass Behemoth"] }).EnrichOneAsync(kitId, TestContext.Current.CancellationToken));

        Assert.Null(_catalog.GetEnrichment(kitId));
    }

    [Fact]
    public async Task EnrichOne_LogsTheKit_TheModel_AndHowLongItTook()
    {
        long kitId = SaveKit("Brass Behemoth");
        var log = new RecordingLog();

        await Runner(new FakeEnricher(), log).EnrichOneAsync(kitId, TestContext.Current.CancellationToken);

        RecordingLog.Entry entry = Assert.Single(log.Entries);
        Assert.Equal((LogLevel.Info, "AI"), (entry.Level, entry.Area));
        Assert.Matches($"""^Kit {kitId} "Brass Behemoth": answered by fake-model in \d+\.\d s, 0 pictures$""", entry.Message);
    }

    [Fact]
    public async Task EnrichOne_LogsAFailure_WithWhatWentWrong()
    {
        long kitId = SaveKit("Brass Behemoth");
        var log = new RecordingLog();

        await Assert.ThrowsAsync<EnrichmentException>(() =>
            Runner(new FakeEnricher { FailFor = ["Brass Behemoth"] }, log).EnrichOneAsync(kitId, TestContext.Current.CancellationToken));

        RecordingLog.Entry entry = Assert.Single(log.Entries);
        Assert.Equal((LogLevel.Warning, "AI"), (entry.Level, entry.Area));
        Assert.Matches($"""^Kit {kitId} "Brass Behemoth": no answer from fake-model after \d+\.\d s$""", entry.Message);
        Assert.IsType<EnrichmentException>(entry.Exception);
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

    private EnrichmentRunner Runner(FakeEnricher enricher, IAppLog? log = null)
    {
        return new EnrichmentRunner(_catalog, enricher, "ollama", kitId => EnrichmentRequestBuilder.Build(_catalog, kitId, _ => null, _ => null), log);
    }

    private long SaveKit(string title)
    {
        var file = new LibraryFile($"{title}/body.stl", 1000, DateTime.UnixEpoch, FileKind.BinaryStl, 12, $"fp-{title}");
        _catalog.SaveScan(_folder.Combine("library"), [new Kit(title, "", title, IsLooseFile: false, new SourceInfo(), null, [new KitFile(file)])], s_scannedAt);
        return _catalog.Search("").Single().Id;
    }
}
