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
        _catalog.SaveScan(_folder.Combine("library"), [Kit("Spear goblins"), Kit("Tin soldiers")], s_scannedAt);
        Describe("Spear goblins", "Goblin Warband", "Infantry", "Spear Goblins", ["moon", "spear"]);
    }

    public void Dispose()
    {
        _catalog.Dispose();
        _folder.Dispose();
    }

    [Fact]
    public void AnEdit_WinsEverywhereTheAnswerShows()
    {
        _catalog.SaveAnswerEdits(Id("Spear goblins"), AnswerEdits.None with { Faction = "Clockwork Legion" });

        KitSummary kit = Summary("Spear goblins");
        IReadOnlyList<TagCount> counts = _catalog.GetTagCounts(new KitQuery());

        Assert.Equal(("Clockwork Legion", "Infantry"), (kit.Faction, kit.UnitType));
        Assert.Equal(1, Count(counts, TagKind.Faction, "Clockwork Legion"));
        Assert.Equal(0, Count(counts, TagKind.Faction, "Goblin Warband"));
        Assert.Equal(["Spear goblins"], _catalog.Search("clockwork legion").Select(found => found.Title));
        Assert.Empty(_catalog.Search("goblin warband"));
    }

    [Fact]
    public void Corrections_TeachTheAnswerGuide()
    {
        // A faction typed in joins the user's list; a corrected unit type counts for the unit the kit stands in for.
        _catalog.SaveAnswerEdits(Id("Spear goblins"), AnswerEdits.None with { Faction = "Clockwork Legion", UnitType = "Character" });
        _catalog.SaveAnswerEdits(Id("Tin soldiers"), AnswerEdits.None with { Description = "Only the text." });

        Assert.Equal(["Clockwork Legion"], _catalog.GetCorrectedFactions());
        Assert.Equal([("Spear Goblins", "Character")], _catalog.GetCorrectedProxyUnitTypes());
    }

    [Fact]
    public void MergeFaction_CorrectsEveryKitOfTheOldName_AndKeepsTheirOtherEdits()
    {
        Describe("Tin soldiers", "goblin warband", "Infantry", "", []);
        _catalog.SaveAnswerEdits(Id("Spear goblins"), AnswerEdits.None with { Description = "Mine." });

        int merged = _catalog.MergeFaction("Goblin Warband", "Clockwork Legion");

        Assert.Equal(2, merged);
        Assert.Equal(("Clockwork Legion", "Mine."), (_catalog.GetAnswerEdits(Id("Spear goblins")).Faction, _catalog.GetAnswerEdits(Id("Spear goblins")).Description));
        Assert.Equal("Clockwork Legion", Summary("Tin soldiers").Faction);
        Assert.Equal(0, Count(_catalog.GetTagCounts(new KitQuery()), TagKind.Faction, "Goblin Warband"));
    }

    [Fact]
    public void DescribingAgain_KeepsTheEdits()
    {
        _catalog.SaveAnswerEdits(Id("Spear goblins"), AnswerEdits.None with { Faction = "Clockwork Legion", HiddenTags = ["spear"] });

        Describe("Spear goblins", "Free Cities", "Character", "", ["spear", "brass"]);

        KitSummary kit = Summary("Spear goblins");
        Assert.Equal(("Clockwork Legion", "Character"), (kit.Faction, kit.UnitType));
        Assert.Equal(["brass"], kit.AiTags);
    }

    [Fact]
    public void AHiddenAiTag_IsGoneFromCardsAndFilters_ButTheAnswerKeepsIt()
    {
        _catalog.SaveAnswerEdits(Id("Spear goblins"), AnswerEdits.None with { HiddenTags = ["Spear"] });

        Assert.Equal(["moon"], Summary("Spear goblins").AiTags);
        Assert.Equal(0, Count(_catalog.GetTagCounts(new KitQuery()), TagKind.AiTag, "spear"));
        Assert.Equal(["moon", "spear"], _catalog.GetEnrichment(Id("Spear goblins"))!.Enrichment.Tags);
        Assert.Equal(["spear"], _catalog.GetAnswerEdits(Id("Spear goblins")).HiddenTags);
    }

    [Fact]
    public void AKitTheAiNeverSaw_CanGetAFactionToo()
    {
        _catalog.SaveAnswerEdits(Id("Tin soldiers"), AnswerEdits.None with { Faction = "Clockwork Legion", UnitType = "Infantry" });

        KitSummary kit = Summary("Tin soldiers");
        Assert.Equal(("Clockwork Legion", "Infantry"), (kit.Faction, kit.UnitType));
        Assert.False(kit.IsDescribed);
        Assert.Equal(1, Count(_catalog.GetTagCounts(new KitQuery()), TagKind.Status, KitTags.NotDescribed));
    }

    [Fact]
    public void AnEmptyText_ClearsTheAnswer_NullKeepsIt()
    {
        // "No proxy" is an answer of its own, so it must survive the next description.
        _catalog.SaveAnswerEdits(Id("Spear goblins"), AnswerEdits.None with { ProxyFor = "", Description = " Five goblins. " });

        AnswerEdits edits = _catalog.GetAnswerEdits(Id("Spear goblins"));

        Assert.Equal(("", "Five goblins.", null, null), (edits.ProxyFor, edits.Description, edits.Faction, edits.UnitType));
        Assert.Equal("Goblin Warband", Summary("Spear goblins").Faction);
    }

    [Fact]
    public void NoEdits_GoBackToTheAnswer()
    {
        long kitId = Id("Spear goblins");
        _catalog.SaveAnswerEdits(kitId, AnswerEdits.None with { Faction = "Clockwork Legion", HiddenTags = ["spear"] });

        _catalog.SaveAnswerEdits(kitId, AnswerEdits.None);

        Assert.True(_catalog.GetAnswerEdits(kitId).IsEmpty);
        Assert.Equal("Goblin Warband", Summary("Spear goblins").Faction);
        Assert.Equal(["moon", "spear"], Summary("Spear goblins").AiTags);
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
                ALTER TABLE kit_enrichments DROP COLUMN prompt_version; ALTER TABLE kit_enrichments DROP COLUMN question;
                ALTER TABLE kit_enrichments DROP COLUMN answer_text;
                DROP TABLE mesh_turns; PRAGMA user_version = 5;
                """;
            command.ExecuteNonQuery();
        }

        _catalog = new CatalogDatabase(_path);
        _catalog.SaveAnswerEdits(Id("Spear goblins"), AnswerEdits.None with { UnitType = "Character" });

        Assert.Equal("Character", Summary("Spear goblins").UnitType);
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
        var answer = new KitEnrichment(faction, unitType, proxyFor, "Goblins.", tags, IsNsfw: false, 0.5, []);
        _catalog.SaveEnrichment(Id(title), "test", "model", answer, s_scannedAt);
    }

    private static Kit Kit(string title)
    {
        var file = new LibraryFile($"fantasy/{title}/body.stl", 1000, DateTime.UnixEpoch, FileKind.BinaryStl, 12, $"fp-{title}");
        return new Kit($"fantasy/{title}", "fantasy", title, IsLooseFile: false, new SourceInfo(), null, [new KitFile(file)]);
    }
}
