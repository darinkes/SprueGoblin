using SprueGoblin.Core.Catalog;
using SprueGoblin.Core.Enrichment;
using SprueGoblin.Core.Scanning;

namespace SprueGoblin.Tests.Catalog;

public sealed class EnrichmentStorageTests : IDisposable
{
    private static readonly DateTimeOffset s_scannedAt = new(2026, 11, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset s_enrichedAt = new(2026, 11, 2, 9, 30, 0, TimeSpan.Zero);

    private static readonly KitEnrichment s_answer = new(
        Faction: "Dusk Guard",
        UnitType: "Infantry",
        ProxyFor: "Pike Goblins",
        Description: "Five rotting soldiers with pike knives.",
        Tags: ["nettle", "blade"],
        IsNsfw: false,
        Confidence: 0.8,
        Parts: [new PartEnrichment("files/body.stl", PartRole.Model, "A kneeling soldier.")]);

    private readonly TemporaryFolder _folder = new();
    private readonly CatalogDatabase _catalog;
    private readonly string _root;

    public EnrichmentStorageTests()
    {
        _catalog = new CatalogDatabase(_folder.Combine("catalog.db"));
        _root = _folder.Combine("library");
    }

    public void Dispose()
    {
        _catalog.Dispose();
        _folder.Dispose();
    }

    [Fact]
    public void Enrichment_RoundTrips()
    {
        long kitId = Save(Kit("dusk_guard/Squad"));

        _catalog.SaveEnrichment(kitId, "ollama", "qwen3.5:35b-a3b", s_answer, s_enrichedAt);
        StoredEnrichment stored = _catalog.GetEnrichment(kitId)!;

        Assert.Equal("ollama", stored.Provider);
        Assert.Equal("qwen3.5:35b-a3b", stored.Model);
        Assert.Equal(s_enrichedAt, stored.CreatedAt);
        Assert.Equal(s_answer with { Tags = [.. s_answer.Tags], Parts = [.. s_answer.Parts] }, stored.Enrichment, new EnrichmentComparer());
    }

    [Fact]
    public void Enrichment_FollowsTheKitWhenItsFolderIsRenamed()
    {
        long oldId = Save(Kit("dusk_guard/Squad"));
        _catalog.SaveEnrichment(oldId, "ollama", "qwen", s_answer, s_enrichedAt);

        long newId = Save(Kit("dusk_guard/Renamed squad"));

        Assert.NotEqual(oldId, newId);
        Assert.Equal("Dusk Guard", _catalog.GetEnrichment(newId)?.Enrichment.Faction);
    }

    [Fact]
    public void Enrichment_IsGoneWhenThePartsChange()
    {
        long kitId = Save(Kit("dusk_guard/Squad"));
        _catalog.SaveEnrichment(kitId, "ollama", "qwen", s_answer, s_enrichedAt);

        Save(Kit("dusk_guard/Squad", extraPart: "files/new arm.stl"));

        Assert.Null(_catalog.GetEnrichment(kitId));
    }

    [Fact]
    public void Enrichment_IsSearchable()
    {
        long kitId = Save(Kit("dusk_guard/Squad"));

        _catalog.SaveEnrichment(kitId, "ollama", "qwen", s_answer, s_enrichedAt);

        Assert.Single(_catalog.Search("pike goblins"));
        Assert.Single(_catalog.Search("rotting"));
        Assert.Single(_catalog.Search("blade"));
        Assert.Single(_catalog.Search("dusk guard"));

        // The user's tags stay apart: the kit page saves what it shows there as theirs.
        Assert.Empty(_catalog.GetTags(kitId));
    }

    [Fact]
    public void KitsWithoutEnrichment_AreThoseWithPartsAndNoAnswer()
    {
        // Kits with the same parts share one answer, so the waiting kit has an extra part.
        long doneId = Save(Kit("dusk_guard/Done"), Kit("dusk_guard/Waiting", extraPart: "files/arm.stl"), Kit("dusk_guard/Empty", parts: false));
        _catalog.SaveEnrichment(doneId, "ollama", "qwen", s_answer, s_enrichedAt);

        IReadOnlyList<long> waiting = _catalog.GetKitsWithoutEnrichment();

        Assert.Equal([_catalog.Search("").Single(kit => kit.Title == "Waiting").Id], waiting);
    }

    [Fact]
    public void Factions_AreOfferedAndFilter()
    {
        // Different parts, so each kit has an answer of its own.
        Save(Kit("cinder/Squad"), Kit("cinder/Devil", extraPart: "files/wing.stl"), Kit("cinder/Unknown", extraPart: "files/bit.stl"));
        IReadOnlyList<KitSummary> kits = _catalog.Search("");
        _catalog.SaveEnrichment(kits.Single(kit => kit.Title == "Squad").Id, "ollama", "qwen", s_answer, s_enrichedAt);
        _catalog.SaveEnrichment(kits.Single(kit => kit.Title == "Devil").Id, "ollama", "qwen", s_answer with { Faction = "Cinder Devils (Kiln)" }, s_enrichedAt);

        Assert.Equal(["Cinder Devils (Kiln)", "Dusk Guard"], _catalog.GetFilterOptions().Factions);
        Assert.Equal(["Devil"], _catalog.Search(new KitQuery(Faction: "Cinder Devils (Kiln)")).Select(kit => kit.Title));
    }

    [Fact]
    public void Queue_KeepsItsOrder_AndTakesEachKitOnce()
    {
        (long a, long b, long c) = SaveThree();

        _catalog.AddToQueue([a, b]);
        _catalog.AddToQueue([b, c]);

        Assert.Equal([a, b, c], _catalog.GetQueue().Select(entry => entry.KitId));
    }

    [Fact]
    public void Queue_CanTakeKitsFirst()
    {
        (long a, long b, long c) = SaveThree();
        _catalog.AddToQueue([a, b]);

        _catalog.AddToQueue([c, b], first: true);

        Assert.Equal([c, b, a], _catalog.GetQueue().Select(entry => entry.KitId));
    }

    [Fact]
    public void Queue_LosesAKitWhenRemovedOrAnswered()
    {
        (long a, long b, long c) = SaveThree();
        _catalog.AddToQueue([a, b, c]);

        _catalog.RemoveFromQueue([a]);
        _catalog.SaveEnrichment(b, "ollama", "qwen", s_answer, s_enrichedAt);

        Assert.Equal([c], _catalog.GetQueue().Select(entry => entry.KitId));
    }

    [Fact]
    public void Queue_RemembersWhyAKitFailed_UntilItIsAddedFirstAgain()
    {
        (long a, _, _) = SaveThree();
        _catalog.AddToQueue([a]);

        _catalog.SetQueueProblem(a, "No answer within 300 seconds.");
        Assert.Equal("No answer within 300 seconds.", Assert.Single(_catalog.GetQueue()).Problem);

        _catalog.AddToQueue([a], first: true);
        Assert.Null(Assert.Single(_catalog.GetQueue()).Problem);
    }

    [Fact]
    public void Queue_SurvivesARenamedFolder()
    {
        long oldId = Save(Kit("dusk_guard/Squad"));
        _catalog.AddToQueue([oldId]);

        long newId = Save(Kit("dusk_guard/Renamed squad"));

        Assert.Equal([newId], _catalog.GetQueue().Select(entry => entry.KitId));
    }

    private (long A, long B, long C) SaveThree()
    {
        Save(Kit("dusk_guard/A"), Kit("dusk_guard/B", extraPart: "files/b.stl"), Kit("dusk_guard/C", extraPart: "files/c.stl"));
        IReadOnlyList<KitSummary> kits = _catalog.Search("");
        return (kits.Single(kit => kit.Title == "A").Id, kits.Single(kit => kit.Title == "B").Id, kits.Single(kit => kit.Title == "C").Id);
    }

    private long Save(params Kit[] kits)
    {
        _catalog.SaveScan(_root, kits, s_scannedAt);
        return _catalog.Search("").First(kit => kit.Title == kits[0].Title).Id;
    }

    private static Kit Kit(string path, string? extraPart = null, bool parts = true)
    {
        List<KitFile> files = [];
        if (parts)
        {
            files.Add(Mesh("files/body.stl"));
            files.Add(Mesh("files/head.stl"));
        }

        if (extraPart is not null)
        {
            files.Add(Mesh(extraPart));
        }

        return new Kit(path, "dusk_guard", Path.GetFileName(path), IsLooseFile: false, new SourceInfo(), null,
            [.. files.Select(file => file with { File = file.File with { RelativePath = $"{path}/{file.File.RelativePath}" } })]);
    }

    private static KitFile Mesh(string pathInKit)
    {
        return new KitFile(new LibraryFile(pathInKit, 1000, DateTime.UnixEpoch, FileKind.BinaryStl, 12, $"fp-{pathInKit}"));
    }

    /// <summary>Records holding lists compare the lists by reference; this compares their items.</summary>
    private sealed class EnrichmentComparer : IEqualityComparer<KitEnrichment>
    {
        public bool Equals(KitEnrichment? x, KitEnrichment? y)
        {
            return x is not null && y is not null
                && (x.Faction, x.UnitType, x.ProxyFor, x.Description, x.IsNsfw, x.Confidence)
                    == (y.Faction, y.UnitType, y.ProxyFor, y.Description, y.IsNsfw, y.Confidence)
                && x.Tags.SequenceEqual(y.Tags)
                && x.Parts.SequenceEqual(y.Parts);
        }

        public int GetHashCode(KitEnrichment obj)
        {
            return obj.Faction.GetHashCode(StringComparison.Ordinal);
        }
    }
}
