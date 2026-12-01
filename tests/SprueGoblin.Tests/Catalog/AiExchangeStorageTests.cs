using Microsoft.Data.Sqlite;
using SprueGoblin.Core.Catalog;
using SprueGoblin.Core.Enrichment;
using SprueGoblin.Core.Scanning;

namespace SprueGoblin.Tests.Catalog;

/// <summary>The question the AI was asked about a kit and its answer as it came, kept with the answer.</summary>
public sealed class AiExchangeStorageTests : IDisposable
{
    private const string Question = "Title: Pike goblins\n\nPictures:\n- Part 1, body.stl, from four sides (image/jpeg, 1200 bytes)";
    private const string AnswerText = """{"faction":"Dusk Guard","unit_type":"Infantry"}""";

    private static readonly DateTimeOffset s_scannedAt = new(2026, 11, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly KitEnrichment s_answer = new("Dusk Guard", "Infantry", "", "Soldiers.", ["nettle"], IsNsfw: false, 0.5, []);

    private readonly TemporaryFolder _folder = new();
    private readonly string _path;
    private CatalogDatabase _catalog;

    public AiExchangeStorageTests()
    {
        _path = _folder.Combine("catalog.db");
        _catalog = new CatalogDatabase(_path);
        _catalog.SaveScan(_folder.Combine("library"), [Kit("Pike goblins", "fp-pike"), Kit("Pike goblins copy", "fp-pike"), Kit("Cutthroats", "fp-cut")], s_scannedAt);
    }

    public void Dispose()
    {
        _catalog.Dispose();
        _folder.Dispose();
    }

    [Fact]
    public void TheQuestionAndTheAnswerText_AreKeptWithTheAnswer()
    {
        _catalog.SaveEnrichment(Id("Pike goblins"), "built-in", "gemma", s_answer with { AnswerText = AnswerText }, s_scannedAt, question: Question);

        StoredEnrichment stored = _catalog.GetEnrichment(Id("Pike goblins"))!;

        Assert.Equal(Question, stored.Question);
        Assert.Equal(AnswerText, stored.Enrichment.AnswerText);
    }

    [Fact]
    public void ACopyOfTheKit_SharesThem_LikeTheAnswer()
    {
        _catalog.SaveEnrichment(Id("Pike goblins"), "built-in", "gemma", s_answer with { AnswerText = AnswerText }, s_scannedAt, question: Question);

        Assert.Equal(Question, _catalog.GetEnrichment(Id("Pike goblins copy"))!.Question);
        Assert.Null(_catalog.GetEnrichment(Id("Cutthroats")));
    }

    [Fact]
    public void ANewAnswer_ReplacesTheQuestionToo()
    {
        _catalog.SaveEnrichment(Id("Pike goblins"), "built-in", "gemma", s_answer with { AnswerText = AnswerText }, s_scannedAt, question: Question);
        _catalog.SaveEnrichment(Id("Pike goblins"), "test", "model", s_answer, s_scannedAt.AddHours(1));

        StoredEnrichment stored = _catalog.GetEnrichment(Id("Pike goblins"))!;

        Assert.Null(stored.Question);
        Assert.Null(stored.Enrichment.AnswerText);
    }

    [Fact]
    public void AnswersFromBefore_HaveNeither()
    {
        _catalog.SaveEnrichment(Id("Pike goblins"), "test", "model", s_answer, s_scannedAt);
        _catalog.Dispose();
        using (var connection = new SqliteConnection($"Data Source={_path};Pooling=False"))
        {
            connection.Open();
            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = "ALTER TABLE kit_enrichments DROP COLUMN question; ALTER TABLE kit_enrichments DROP COLUMN answer_text; PRAGMA user_version = 8;";
            command.ExecuteNonQuery();
        }

        _catalog = new CatalogDatabase(_path);

        StoredEnrichment stored = _catalog.GetEnrichment(Id("Pike goblins"))!;
        Assert.Null(stored.Question);
        Assert.Null(stored.Enrichment.AnswerText);
        Assert.Equal("Dusk Guard", stored.Enrichment.Faction);
    }

    private long Id(string title)
    {
        return _catalog.Search("").Single(kit => kit.Title == title).Id;
    }

    private static Kit Kit(string title, string fingerprint)
    {
        var file = new LibraryFile($"cinder/{title}/body.stl", 1000, DateTime.UnixEpoch, FileKind.BinaryStl, 12, fingerprint);
        return new Kit($"cinder/{title}", "cinder", title, IsLooseFile: false, new SourceInfo(), null, [new KitFile(file)]);
    }
}
