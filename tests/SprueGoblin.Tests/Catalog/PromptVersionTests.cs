using Microsoft.Data.Sqlite;
using SprueGoblin.Core.Catalog;
using SprueGoblin.Core.Enrichment;
using SprueGoblin.Core.Scanning;

namespace SprueGoblin.Tests.Catalog;

public sealed class PromptVersionTests : IDisposable
{
    private static readonly DateTimeOffset s_scannedAt = new(2026, 11, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly KitEnrichment s_answer = new("Dusk Guard", "Infantry", "", "Soldiers.", ["nettle"], IsNsfw: false, 0.5, []);

    private readonly TemporaryFolder _folder = new();
    private readonly string _path;
    private CatalogDatabase _catalog;

    public PromptVersionTests()
    {
        _path = _folder.Combine("catalog.db");
        _catalog = new CatalogDatabase(_path);
        _catalog.SaveScan(_folder.Combine("library"), [Kit("Pike goblins"), Kit("Cutthroats")], s_scannedAt);
    }

    public void Dispose()
    {
        _catalog.Dispose();
        _folder.Dispose();
    }

    [Fact]
    public void AnAnswerToAnOlderPrompt_IsMarked()
    {
        _catalog.SaveEnrichment(Id("Pike goblins"), "test", "model", s_answer, s_scannedAt, promptVersion: EnrichmentPrompt.Version - 1);
        _catalog.SaveEnrichment(Id("Cutthroats"), "test", "model", s_answer, s_scannedAt);

        IReadOnlyList<TagCount> counts = _catalog.GetTagCounts(new KitQuery());

        Assert.Equal(1, counts.Single(count => count.Kind == TagKind.Status && count.Name == KitTags.Outdated).Count);
        Assert.True(_catalog.GetEnrichment(Id("Pike goblins"))!.IsFromOlderPrompt);
        Assert.False(_catalog.GetEnrichment(Id("Cutthroats"))!.IsFromOlderPrompt);
        Assert.Equal(EnrichmentPrompt.Version, _catalog.GetEnrichment(Id("Cutthroats"))!.PromptVersion);
    }

    [Fact]
    public void AnswersFromBeforeTheVersions_AreOlder()
    {
        _catalog.SaveEnrichment(Id("Pike goblins"), "test", "model", s_answer, s_scannedAt);
        _catalog.Dispose();
        using (var connection = new SqliteConnection($"Data Source={_path};Pooling=False"))
        {
            connection.Open();
            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = """
                ALTER TABLE kit_enrichments DROP COLUMN prompt_version;
                ALTER TABLE kit_enrichments DROP COLUMN question;
                ALTER TABLE kit_enrichments DROP COLUMN answer_text;
                DROP TABLE mesh_turns;
                PRAGMA user_version = 6;
                """;
            command.ExecuteNonQuery();
        }

        _catalog = new CatalogDatabase(_path);

        Assert.Equal(0, _catalog.GetEnrichment(Id("Pike goblins"))!.PromptVersion);
        Assert.True(_catalog.GetEnrichment(Id("Pike goblins"))!.IsFromOlderPrompt);
    }

    private long Id(string title)
    {
        return _catalog.Search("").Single(kit => kit.Title == title).Id;
    }

    private static Kit Kit(string title)
    {
        var file = new LibraryFile($"cinder/{title}/body.stl", 1000, DateTime.UnixEpoch, FileKind.BinaryStl, 12, $"fp-{title}");
        return new Kit($"cinder/{title}", "cinder", title, IsLooseFile: false, new SourceInfo(), null, [new KitFile(file)]);
    }
}
