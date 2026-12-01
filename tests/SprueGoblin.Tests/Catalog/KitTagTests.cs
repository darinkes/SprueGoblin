using Microsoft.Data.Sqlite;
using SprueGoblin.Core.Catalog;
using SprueGoblin.Core.Enrichment;
using SprueGoblin.Core.Scanning;

namespace SprueGoblin.Tests.Catalog;

public sealed class KitTagTests : IDisposable
{
    private static readonly DateTimeOffset s_scannedAt = new(2026, 11, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly TemporaryFolder _folder = new();
    private readonly string _path;
    private CatalogDatabase _catalog;

    public KitTagTests()
    {
        _path = _folder.Combine("catalog.db");
        _catalog = new CatalogDatabase(_path);
        _catalog.SaveScan(_folder.Combine("library"),
        [
            Kit("cinder/Pike goblins", new SourceInfo("Thingiverse", Creator: "MakerMoss"),
                Mesh("files/Body.stl", PartRole.Torso), Mesh("files/Head.stl", PartRole.Head)),
            Kit("cinder/Brass Behemoth", new SourceInfo("Cults3D"),
                Mesh("Supported/BB1_Body (Supported).stl", PartRole.Torso, SupportStatus.Supported), Mesh("Unsupported/BB1_Body.obj", PartRole.Torso, SupportStatus.Unsupported)),
            Kit("cinder/Cutthroats", new SourceInfo(),
                Mesh("cutthroat.3mf")),
        ], s_scannedAt);
        Describe("Pike goblins", "Dusk Guard", "Infantry", ["Nettle", "blade"]);
        Describe("Brass Behemoth", "Cinder Devils (Kiln)", "Monster", ["wings", "nettle"]);
        _catalog.SetUserTags(Id("Cutthroats"), ["to paint"]);
    }

    public void Dispose()
    {
        _catalog.Dispose();
        _folder.Dispose();
    }

    [Fact]
    public void Counts_CoverEveryKind()
    {
        IReadOnlyList<TagCount> counts = _catalog.GetTagCounts(new KitQuery());

        Assert.Equal(2, Count(counts, TagKind.Status, KitTags.Described));
        Assert.Equal(1, Count(counts, TagKind.Status, KitTags.NotDescribed));
        Assert.Equal(1, Count(counts, TagKind.Faction, "Dusk Guard"));
        Assert.Equal(1, Count(counts, TagKind.UnitType, "Monster"));
        Assert.Equal(1, Count(counts, TagKind.UserTag, "to paint"));
        Assert.Equal(2, Count(counts, TagKind.FileType, KitTags.Stl));
        Assert.Equal(1, Count(counts, TagKind.FileType, KitTags.Obj));
        Assert.Equal(1, Count(counts, TagKind.FileType, KitTags.ThreeMf));
        Assert.Equal(1, Count(counts, TagKind.Support, KitTags.Supported));
        Assert.Equal(3, Count(counts, TagKind.Support, KitTags.Unsupported));
        Assert.Equal(2, Count(counts, TagKind.Part, nameof(PartRole.Torso)));
        Assert.Equal(1, Count(counts, TagKind.Creator, "MakerMoss"));
        Assert.Equal(1, Count(counts, TagKind.Source, "Cults3D"));
    }

    [Fact]
    public void AiTags_AreKeptInLowerCase_AndCountedTogether()
    {
        IReadOnlyList<TagCount> counts = _catalog.GetTagCounts(new KitQuery());

        Assert.Equal(2, Count(counts, TagKind.AiTag, "nettle"));
        Assert.DoesNotContain(counts, count => count.Name == "Nettle");
    }

    [Fact]
    public void Counts_FollowTheView()
    {
        // With "Described" active, only the two described kits count: the cutthroats' 3MF is gone.
        KitQuery query = new(Tags: [new KitTag(TagKind.Status, KitTags.Described)]);

        IReadOnlyList<TagCount> counts = _catalog.GetTagCounts(query);

        Assert.Equal(0, Count(counts, TagKind.FileType, KitTags.ThreeMf));
        Assert.Equal(2, Count(counts, TagKind.FileType, KitTags.Stl));
    }

    [Fact]
    public void Counts_ComeMostUsedFirst()
    {
        IReadOnlyList<TagCount> aiTags = [.. _catalog.GetTagCounts(new KitQuery()).Where(count => count.Kind == TagKind.AiTag)];

        Assert.Equal(["nettle", "blade", "wings"], aiTags.Select(count => count.Name));
    }

    [Fact]
    public void SeveralTags_MustAllMatch()
    {
        KitQuery query = new(Tags: [new KitTag(TagKind.AiTag, "nettle"), new KitTag(TagKind.FileType, KitTags.Obj)]);

        Assert.Equal(["Brass Behemoth"], _catalog.Search(query).Select(kit => kit.Title));
    }

    [Fact]
    public void TagsOfOneKind_Widen()
    {
        KitQuery query = new(Tags: [new KitTag(TagKind.Faction, "Dusk Guard"), new KitTag(TagKind.Faction, "Cinder Devils (Kiln)")]);

        Assert.Equal(["Brass Behemoth", "Pike goblins"], _catalog.Search(query).Select(kit => kit.Title));
    }

    [Fact]
    public void CountsOfAKind_IgnoreItsOwnActiveTags()
    {
        // With Dusk Guard chosen, the other factions still show, to add them; other kinds count Dusk Guard only.
        KitQuery query = new(Tags: [new KitTag(TagKind.Faction, "Dusk Guard")]);

        IReadOnlyList<TagCount> counts = _catalog.GetTagCounts(query);

        Assert.Equal(1, Count(counts, TagKind.Faction, "Cinder Devils (Kiln)"));
        Assert.Equal(1, Count(counts, TagKind.Faction, "Dusk Guard"));
        Assert.Equal(0, Count(counts, TagKind.FileType, KitTags.Obj));
        Assert.Equal(1, Count(counts, TagKind.FileType, KitTags.Stl));
    }

    [Fact]
    public void Tags_WorkTogetherWithSearchText()
    {
        KitQuery query = new(Text: "pike", Tags: [new KitTag(TagKind.Status, KitTags.Described)]);

        Assert.Equal(["Pike goblins"], _catalog.Search(query).Select(kit => kit.Title));
    }

    [Fact]
    public void Summaries_CarryTheAiAnswerAndTags()
    {
        KitSummary soldiers = _catalog.Search("").Single(kit => kit.Title == "Pike goblins");
        KitSummary cutthroats = _catalog.Search("").Single(kit => kit.Title == "Cutthroats");

        Assert.Equal(("Dusk Guard", "Infantry", true), (soldiers.Faction, soldiers.UnitType, soldiers.IsDescribed));
        Assert.Equal(["blade", "nettle"], soldiers.AiTags);
        Assert.Equal((null, false), (cutthroats.Faction, cutthroats.IsDescribed));
        Assert.Equal(["to paint"], cutthroats.UserTags);
    }

    [Theory]
    [InlineData(KitSort.Faction, false, new[] { "Brass Behemoth", "Pike goblins", "Cutthroats" })]
    [InlineData(KitSort.Faction, true, new[] { "Pike goblins", "Brass Behemoth", "Cutthroats" })]
    [InlineData(KitSort.Title, true, new[] { "Pike goblins", "Cutthroats", "Brass Behemoth" })]
    [InlineData(KitSort.AiState, false, new[] { "Brass Behemoth", "Pike goblins", "Cutthroats" })]
    [InlineData(KitSort.AiState, true, new[] { "Cutthroats", "Brass Behemoth", "Pike goblins" })]
    public void Sorts_CanTurnRound(KitSort sort, bool descending, string[] expected)
    {
        Assert.Equal(expected, _catalog.Search(new KitQuery(Sort: sort, Descending: descending)).Select(kit => kit.Title));
    }

    [Fact]
    public void QueuedKits_CarryTheQueuedTag()
    {
        _catalog.AddToQueue([Id("Cutthroats")]);

        IReadOnlyList<TagCount> counts = _catalog.GetTagCounts(new KitQuery());

        Assert.Equal(1, Count(counts, TagKind.Status, KitTags.Queued));
    }

    [Fact]
    public void OlderCatalog_GetsItsAiTagsOnUpgrade()
    {
        // Back to schema 3, as an older SprueGoblin left it: no tag table, no queue.
        _catalog.Dispose();
        using (var connection = new SqliteConnection($"Data Source={_path};Pooling=False"))
        {
            connection.Open();
            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = """
                DROP VIEW kit_answers; DROP VIEW kit_answer_tags; DROP TABLE kit_answer_edits; DROP TABLE kit_hidden_ai_tags;
                ALTER TABLE kit_enrichments DROP COLUMN prompt_version; ALTER TABLE kit_enrichments DROP COLUMN question;
                ALTER TABLE kit_enrichments DROP COLUMN answer_text;
                DROP TABLE kit_enrichment_tags; DROP TABLE enrichment_queue; DROP TABLE user_tag_tones; DROP TABLE mesh_turns; PRAGMA user_version = 3;
                """;
            command.ExecuteNonQuery();
        }

        _catalog = new CatalogDatabase(_path);

        Assert.Equal(2, Count(_catalog.GetTagCounts(new KitQuery()), TagKind.AiTag, "nettle"));
    }

    private static int Count(IReadOnlyList<TagCount> counts, TagKind kind, string name)
    {
        return counts.SingleOrDefault(count => count.Kind == kind && count.Name == name)?.Count ?? 0;
    }

    private long Id(string title)
    {
        return _catalog.Search("").Single(kit => kit.Title == title).Id;
    }

    private void Describe(string title, string faction, string unitType, IReadOnlyList<string> tags)
    {
        var answer = new KitEnrichment(faction, unitType, "", "", tags, IsNsfw: false, 0.5, []);
        _catalog.SaveEnrichment(Id(title), "test", "model", answer, s_scannedAt);
    }

    private static Kit Kit(string path, SourceInfo source, params KitFile[] files)
    {
        KitFile[] inKit = [.. files.Select(file => file with { File = file.File with { RelativePath = $"{path}/{file.File.RelativePath}" } })];
        return new Kit(path, "cinder", Path.GetFileName(path), IsLooseFile: false, source, null, inKit);
    }

    private static KitFile Mesh(string pathInKit, PartRole role = PartRole.Unknown, SupportStatus support = SupportStatus.Unknown)
    {
        FileKind kind = Path.GetExtension(pathInKit) switch
        {
            ".obj" => FileKind.Obj,
            ".3mf" => FileKind.ThreeMf,
            _ => FileKind.BinaryStl,
        };
        return new KitFile(new LibraryFile(pathInKit, 1000, DateTime.UnixEpoch, kind, 12, $"fp-{pathInKit}"), role, support);
    }
}
