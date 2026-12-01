using Microsoft.Data.Sqlite;
using SprueGoblin.Core.Catalog;
using SprueGoblin.Core.Enrichment;
using SprueGoblin.Core.Scanning;

namespace SprueGoblin.Tests.Catalog;

public sealed class AnswerEditTests : IDisposable
{
    private static readonly DateTimeOffset s_scannedAt = new(2026, 11, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly TemporaryFolder _folder = new();
    private readonly string _path;
    private CatalogDatabase _catalog;

    public AnswerEditTests()
    {
        _path = _folder.Combine("catalog.db");
        _catalog = new CatalogDatabase(_path);
        _catalog.SaveScan(_folder.Combine("library"), [Kit("Pike goblins"), Kit("Cutthroats")], s_scannedAt);
        Describe("Pike goblins", "Dusk Guard", "Infantry", "Pike Goblins", ["nettle", "blade"]);
    }

    public void Dispose()
    {
        _catalog.Dispose();
        _folder.Dispose();
    }

    [Fact]
    public void AnEdit_WinsEverywhereTheAnswerShows()
    {
        _catalog.SaveAnswerEdits(Id("Pike goblins"), AnswerEdits.None with { Faction = "Cinder Legion" });

        KitSummary kit = Summary("Pike goblins");
        IReadOnlyList<TagCount> counts = _catalog.GetTagCounts(new KitQuery());

        Assert.Equal(("Cinder Legion", "Infantry"), (kit.Faction, kit.UnitType));
        Assert.Equal(1, Count(counts, TagKind.Faction, "Cinder Legion"));
        Assert.Equal(0, Count(counts, TagKind.Faction, "Dusk Guard"));
        Assert.Equal(["Pike goblins"], _catalog.Search("star knights").Select(found => found.Title));
        Assert.Empty(_catalog.Search("dusk guard"));
    }

    [Fact]
    public void Corrections_TeachTheAnswerGuide()
    {
        // A faction typed in joins the user's list; a corrected unit type counts for the unit the kit stands in for.
        _catalog.SaveAnswerEdits(Id("Pike goblins"), AnswerEdits.None with { Faction = "Cinder Legion", UnitType = "Character" });
        _catalog.SaveAnswerEdits(Id("Cutthroats"), AnswerEdits.None with { Description = "Only the text." });

        Assert.Equal(["Cinder Legion"], _catalog.GetCorrectedFactions());
        Assert.Equal([("Pike Goblins", "Character")], _catalog.GetCorrectedProxyUnitTypes());
    }

    [Fact]
    public void DescribingAgain_KeepsTheEdits()
    {
        _catalog.SaveAnswerEdits(Id("Pike goblins"), AnswerEdits.None with { Faction = "Cinder Legion", HiddenTags = ["blade"] });

        Describe("Pike goblins", "Tower Sons", "Character", "", ["blade", "tempest"]);

        KitSummary kit = Summary("Pike goblins");
        Assert.Equal(("Cinder Legion", "Character"), (kit.Faction, kit.UnitType));
        Assert.Equal(["tempest"], kit.AiTags);
    }

    [Fact]
    public void AHiddenAiTag_IsGoneFromCardsAndFilters_ButTheAnswerKeepsIt()
    {
        _catalog.SaveAnswerEdits(Id("Pike goblins"), AnswerEdits.None with { HiddenTags = ["Blade"] });

        Assert.Equal(["nettle"], Summary("Pike goblins").AiTags);
        Assert.Equal(0, Count(_catalog.GetTagCounts(new KitQuery()), TagKind.AiTag, "blade"));
        Assert.Equal(["nettle", "blade"], _catalog.GetEnrichment(Id("Pike goblins"))!.Enrichment.Tags);
        Assert.Equal(["blade"], _catalog.GetAnswerEdits(Id("Pike goblins")).HiddenTags);
    }

    [Fact]
    public void AKitTheAiNeverSaw_CanGetAFactionToo()
    {
        _catalog.SaveAnswerEdits(Id("Cutthroats"), AnswerEdits.None with { Faction = "Cinder Legion", UnitType = "Infantry" });

        KitSummary kit = Summary("Cutthroats");
        Assert.Equal(("Cinder Legion", "Infantry"), (kit.Faction, kit.UnitType));
        Assert.False(kit.IsDescribed);
        Assert.Equal(1, Count(_catalog.GetTagCounts(new KitQuery()), TagKind.Status, KitTags.NotDescribed));
    }

    [Fact]
    public void AnEmptyText_ClearsTheAnswer_NullKeepsIt()
    {
        // "No proxy" is an answer of its own, so it must survive the next description.
        _catalog.SaveAnswerEdits(Id("Pike goblins"), AnswerEdits.None with { ProxyFor = "", Description = " Five soldiers. " });

        AnswerEdits edits = _catalog.GetAnswerEdits(Id("Pike goblins"));

        Assert.Equal(("", "Five soldiers.", null, null), (edits.ProxyFor, edits.Description, edits.Faction, edits.UnitType));
        Assert.Equal("Dusk Guard", Summary("Pike goblins").Faction);
    }

    [Fact]
    public void NoEdits_GoBackToTheAnswer()
    {
        long kitId = Id("Pike goblins");
        _catalog.SaveAnswerEdits(kitId, AnswerEdits.None with { Faction = "Cinder Legion", HiddenTags = ["blade"] });

        _catalog.SaveAnswerEdits(kitId, AnswerEdits.None);

        Assert.True(_catalog.GetAnswerEdits(kitId).IsEmpty);
        Assert.Equal("Dusk Guard", Summary("Pike goblins").Faction);
        Assert.Equal(["blade", "nettle"], Summary("Pike goblins").AiTags);
    }

    [Fact]
    public void OlderCatalog_GetsTheEditTablesOnUpgrade()
    {
        _catalog.Dispose();
        using (var connection = new SqliteConnection($"Data Source={_path};Pooling=False"))
        {
            connection.Open();
            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = """
                DROP VIEW kit_answers; DROP VIEW kit_answer_tags; DROP TABLE kit_answer_edits; DROP TABLE kit_hidden_ai_tags;
                ALTER TABLE kit_enrichments DROP COLUMN prompt_version;
                PRAGMA user_version = 5;
                """;
            command.ExecuteNonQuery();
        }

        _catalog = new CatalogDatabase(_path);
        _catalog.SaveAnswerEdits(Id("Pike goblins"), AnswerEdits.None with { UnitType = "Character" });

        Assert.Equal("Character", Summary("Pike goblins").UnitType);
    }

    private static int Count(IReadOnlyList<TagCount> counts, TagKind kind, string name)
    {
        return counts.SingleOrDefault(count => count.Kind == kind && count.Name == name)?.Count ?? 0;
    }

    private KitSummary Summary(string title)
    {
        return _catalog.Search("").Single(kit => kit.Title == title);
    }

    private long Id(string title)
    {
        return Summary(title).Id;
    }

    private void Describe(string title, string faction, string unitType, string proxyFor, IReadOnlyList<string> tags)
    {
        var answer = new KitEnrichment(faction, unitType, proxyFor, "Soldiers.", tags, IsNsfw: false, 0.5, []);
        _catalog.SaveEnrichment(Id(title), "test", "model", answer, s_scannedAt);
    }

    private static Kit Kit(string title)
    {
        var file = new LibraryFile($"cinder/{title}/body.stl", 1000, DateTime.UnixEpoch, FileKind.BinaryStl, 12, $"fp-{title}");
        return new Kit($"cinder/{title}", "cinder", title, IsLooseFile: false, new SourceInfo(), null, [new KitFile(file)]);
    }
}
