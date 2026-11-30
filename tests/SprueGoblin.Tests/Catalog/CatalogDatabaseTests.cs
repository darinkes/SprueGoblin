using SprueGoblin.Core.Catalog;
using SprueGoblin.Core.Scanning;

namespace SprueGoblin.Tests.Catalog;

public sealed class CatalogDatabaseTests : IDisposable
{
    private static readonly DateTimeOffset s_firstScan = new(2026, 11, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset s_secondScan = new(2026, 11, 2, 12, 0, 0, TimeSpan.Zero);

    private readonly TemporaryFolder _folder = new();
    private readonly string _root;
    private readonly CatalogDatabase _catalog;

    public CatalogDatabaseTests()
    {
        _root = _folder.Combine("library");
        _catalog = new CatalogDatabase(_folder.Combine("catalog.db"));
    }

    public void Dispose()
    {
        _catalog.Dispose();
        _folder.Dispose();
    }

    [Fact]
    public void Search_FindsKitsByTitleCreatorCollectionAndPartName()
    {
        _catalog.SaveScan(_root, [BrassBehemoth(), PikeGoblins()], s_firstScan);

        Assert.Equal(["Brass Behemoth"], Titles(_catalog.Search("brass behemoth")));
        Assert.Equal(["Pike goblins"], Titles(_catalog.Search("MakerMoss")));
        Assert.Equal(["Pike goblins"], Titles(_catalog.Search("dusk guard")));
        Assert.Equal(["Brass Behemoth"], Titles(_catalog.Search("wing")));
    }

    [Fact]
    public void Search_MatchesTheStartOfWords()
    {
        _catalog.SaveScan(_root, [BrassBehemoth(), PikeGoblins()], s_firstScan);

        Assert.Equal(["Brass Behemoth"], Titles(_catalog.Search("bras")));
        Assert.Equal(["Pike goblins"], Titles(_catalog.Search("pik gob")));
    }

    [Fact]
    public void Search_WithoutText_ListsEveryKitByTitle()
    {
        _catalog.SaveScan(_root, [PikeGoblins(), BrassBehemoth()], s_firstScan);

        IReadOnlyList<KitSummary> kits = _catalog.Search("");

        Assert.Equal(["Brass Behemoth", "Pike goblins"], Titles(kits));
        Assert.Equal(2, kits[0].PartCount);
    }

    [Fact]
    public void Summary_PrefersAPictureOfTheWholeKitAsCover()
    {
        Kit kit = PikeGoblins() with
        {
            Files =
            [
                .. PikeGoblins().Files,
                new KitFile(File("dusk_guard/Pike goblins/images/0123_preview_featured.jpg", FileKind.Image), IsBestPicture: true),
                new KitFile(File("dusk_guard/Pike goblins/images/0123_preview_tiny.jpg", FileKind.Image)),
            ],
        };
        _catalog.SaveScan(_root, [kit], s_firstScan);

        KitSummary summary = Assert.Single(_catalog.Search(""));

        Assert.Equal(LibraryLayout.FullPath(Path.GetFullPath(_root), "dusk_guard/Pike goblins/images/0123_preview_featured.jpg"), summary.CoverPicturePath);
    }

    [Fact]
    public void Summary_WithoutPictures_NamesTheLargestUnsupportedPartForARender()
    {
        // Supports hide the model, so the unsupported version makes the better cover.
        _catalog.SaveScan(_root, [BrassBehemoth()], s_firstScan);

        KitSummary summary = Assert.Single(_catalog.Search(""));

        Assert.Null(summary.CoverPicturePath);
        Assert.Equal("fp-BB1_Wing_Left.stl", summary.CoverFingerprint);
    }

    [Fact]
    public void Query_FiltersByCollectionCreatorAndSource()
    {
        _catalog.SaveScan(_root, [BrassBehemoth(), PikeGoblins()], s_firstScan);

        Assert.Equal(["Brass Behemoth"], Titles(_catalog.Search(new KitQuery(Collection: "devils"))));
        Assert.Equal(["Pike goblins"], Titles(_catalog.Search(Tagged(TagKind.Creator, "MakerMoss"))));
        Assert.Equal(["Pike goblins"], Titles(_catalog.Search(Tagged(TagKind.Source, "Thingiverse"))));
        Assert.Empty(_catalog.Search(Tagged(TagKind.Source, "Thingiverse") with { Text = "blood" }));
    }

    [Fact]
    public void Query_FiltersByWhatThePartsAre()
    {
        Kit objKit = new("cinder/Drone", "cinder", "Drone", IsLooseFile: false, new SourceInfo(), null,
            [new KitFile(File("cinder/Drone/drone.obj", FileKind.Obj), PartRole.Head)]);
        _catalog.SaveScan(_root, [BrassBehemoth(), PikeGoblins(), objKit], s_firstScan);

        Assert.Equal(["Drone"], Titles(_catalog.Search(Tagged(TagKind.FileType, KitTags.Obj))));
        Assert.Equal(["Brass Behemoth", "Pike goblins"], Titles(_catalog.Search(Tagged(TagKind.FileType, KitTags.Stl))));
        Assert.Equal(["Brass Behemoth"], Titles(_catalog.Search(Tagged(TagKind.Support, KitTags.Supported))));
        Assert.Equal(["Brass Behemoth", "Drone", "Pike goblins"], Titles(_catalog.Search(Tagged(TagKind.Support, KitTags.Unsupported))));
        Assert.Equal(["Brass Behemoth"], Titles(_catalog.Search(Tagged(TagKind.Part, nameof(PartRole.Wing)))));
    }

    [Fact]
    public void Query_SortsByPartsOrNewest()
    {
        Kit single = new("cinder/Single", "cinder", "A single", IsLooseFile: false, new SourceInfo(), null,
            [new KitFile(File("cinder/Single/a.stl"))]);
        _catalog.SaveScan(_root, [single], s_firstScan);
        _catalog.SaveScan(_root, [single, BrassBehemoth()], s_secondScan);

        Assert.Equal(["Brass Behemoth", "A single"], Titles(_catalog.Search(new KitQuery(Sort: KitSort.MostParts))));
        Assert.Equal(["Brass Behemoth", "A single"], Titles(_catalog.Search(new KitQuery(Sort: KitSort.Newest))));
        Assert.Equal(["A single", "Brass Behemoth"], Titles(_catalog.Search(new KitQuery(Sort: KitSort.Title))));
    }

    [Fact]
    public void Collections_AreCounted()
    {
        _catalog.SaveScan(_root, [BrassBehemoth(), PikeGoblins()], s_firstScan);

        Assert.Equal([new CollectionCount("devils", 1), new CollectionCount("dusk_guard", 1)], _catalog.GetCollections());
    }

    [Theory]
    [InlineData("\"")]
    [InlineData("blood*")]
    [InlineData("-wing")]
    [InlineData("AND OR NOT")]
    [InlineData("(")]
    public void Search_WithQuerySyntax_DoesNotFail(string text)
    {
        _catalog.SaveScan(_root, [BrassBehemoth()], s_firstScan);

        _catalog.Search(text);
    }

    [Fact]
    public void Rescan_KeepsIdsAndRemovesWhatIsGone()
    {
        _catalog.SaveScan(_root, [BrassBehemoth(), PikeGoblins()], s_firstScan);
        long id = Assert.Single(_catalog.Search("brass behemoth")).Id;

        _catalog.SaveScan(_root, [BrassBehemoth()], s_secondScan);

        KitSummary kit = Assert.Single(_catalog.Search(""));
        Assert.Equal(id, kit.Id);
        Assert.Equal(s_firstScan, _catalog.GetKit(id)!.FirstSeenAt);
        Assert.Empty(_catalog.Search("MakerMoss"));
    }

    [Fact]
    public void UserTitle_SurvivesRescanAndIsSearchable()
    {
        _catalog.SaveScan(_root, [BrassBehemoth()], s_firstScan);
        long id = Assert.Single(_catalog.Search("")).Id;

        _catalog.SetUserTitle(id, "Big red angry one");
        _catalog.SaveScan(_root, [BrassBehemoth() with { Title = "Brass Behemoth renamed" }], s_secondScan);

        CatalogKit kit = _catalog.GetKit(id)!;
        Assert.Equal("Big red angry one", kit.DisplayTitle);
        Assert.Equal("Brass Behemoth renamed", kit.Title);
        Assert.Equal(["Big red angry one"], Titles(_catalog.Search("angry")));
    }

    [Fact]
    public void UserTags_AreSearchableAndSurviveRescan()
    {
        _catalog.SaveScan(_root, [BrassBehemoth()], s_firstScan);
        long id = Assert.Single(_catalog.Search("")).Id;

        _catalog.SetUserTags(id, ["kiln", "big guy", "kiln"]);
        _catalog.SaveScan(_root, [BrassBehemoth()], s_secondScan);

        Assert.Equal(["big guy", "kiln"], _catalog.GetTags(id));
        Assert.Single(_catalog.Search("kiln"));
    }

    [Fact]
    public void UserTags_CanBeRemoved()
    {
        _catalog.SaveScan(_root, [BrassBehemoth()], s_firstScan);
        long id = Assert.Single(_catalog.Search("")).Id;
        _catalog.SetUserTags(id, ["kiln"]);

        _catalog.SetUserTags(id, []);

        Assert.Empty(_catalog.GetTags(id));
        Assert.Empty(_catalog.Search("kiln"));
    }

    [Fact]
    public void Kit_RoundTrips()
    {
        _catalog.SaveScan(_root, [PikeGoblins()], s_firstScan);
        long id = Assert.Single(_catalog.Search("")).Id;

        CatalogKit kit = _catalog.GetKit(id)!;

        Assert.Equal("dusk_guard/Pike goblins", kit.RelativePath);
        Assert.Equal("dusk_guard", kit.Collection);
        Assert.Equal(Path.GetFullPath(_root), kit.RootPath);
        Assert.False(kit.IsLooseFile);
        Assert.Equal(PikeGoblins().Source, kit.Source);
        Assert.Equal(new DateOnly(2024, 2, 27), kit.DownloadedOn);
    }

    [Fact]
    public void Files_RoundTrip()
    {
        _catalog.SaveScan(_root, [PikeGoblins()], s_firstScan);
        long id = Assert.Single(_catalog.Search("")).Id;

        IReadOnlyList<CatalogFile> files = _catalog.GetFiles(id);

        // Sorted by path, ordinal, as on a case-sensitive file system.
        Assert.Equal(
            ["dusk_guard/Pike goblins/README.txt", "dusk_guard/Pike goblins/files/Body.STL", "dusk_guard/Pike goblins/files/body.stl", "dusk_guard/Pike goblins/images/large_preview_Body.png"],
            files.Select(file => file.RelativePath));
        Assert.Equal(FileKind.Attachment, files[0].Kind);
        CatalogFile body = files[1];
        Assert.Equal(FileKind.BinaryStl, body.Kind);
        Assert.Equal(1234, body.TriangleCount);
        Assert.Equal(PartRole.Torso, body.Role);
        Assert.Equal(SupportStatus.Unsupported, body.Support);
        Assert.Equal("Body", body.Name);
        Assert.Equal("fp-Body.STL", body.Fingerprint);
        CatalogFile picture = files[3];
        Assert.Equal(FileKind.Image, picture.Kind);
        Assert.Equal("dusk_guard/Pike goblins/files/Body.STL", picture.PictureOf);
        Assert.True(picture.IsBestPicture);
    }

    [Fact]
    public void KnownFiles_GiveWhatTheLastScanLearned()
    {
        Kit kit = PikeGoblins();
        _catalog.SaveScan(_root, [kit], s_firstScan);

        IReadOnlyDictionary<string, LibraryFile> known = _catalog.GetKnownFiles(_root);

        LibraryFile original = kit.Files[0].File;
        Assert.Equal(original, known[original.RelativePath]);
        Assert.Equal(4, known.Count);
    }

    [Fact]
    public void Roots_AreIndependent()
    {
        string otherRoot = _folder.Combine("other library");
        _catalog.SaveScan(_root, [BrassBehemoth()], s_firstScan);

        _catalog.SaveScan(otherRoot, [PikeGoblins()], s_firstScan);

        Assert.Equal(["Brass Behemoth", "Pike goblins"], Titles(_catalog.Search("")));
        Assert.Single(_catalog.GetKnownFiles(_root).Values, file => file.RelativePath.Contains("Wing", StringComparison.Ordinal));
    }

    [Fact]
    public void ForgetRoot_RemovesItsKitsFromTheCatalogAndTheSearch()
    {
        string otherRoot = _folder.Combine("other library");
        _catalog.SaveScan(_root, [BrassBehemoth()], s_firstScan);
        _catalog.SaveScan(otherRoot, [PikeGoblins()], s_firstScan);

        _catalog.ForgetRoot(_root);

        Assert.Equal(["Pike goblins"], Titles(_catalog.Search("")));
        Assert.Empty(_catalog.Search("brass behemoth"));
        Assert.Equal([Path.GetFullPath(otherRoot)], _catalog.GetRoots());
    }

    [Fact]
    public void Ids_OfRemovedKits_AreNeverGivenAgain()
    {
        // Thumbnails or a selection remembered by id must never point at another kit.
        _catalog.SaveScan(_root, [BrassBehemoth(), PikeGoblins()], s_firstScan);
        long removedId = _catalog.Search("pike").Single().Id;
        _catalog.SaveScan(_root, [BrassBehemoth()], s_secondScan);

        _catalog.SaveScan(_root, [BrassBehemoth(), PikeGoblins() with { RelativePath = "dusk_guard/Renamed" }], s_secondScan);

        Assert.NotEqual(removedId, _catalog.Search("pike").Single().Id);
    }

    [Fact]
    public void FullHash_IsForgottenWhenTheFileChanges()
    {
        // The fingerprint only covers the start and end; an edit in the middle keeps it, but not size and time.
        Kit kit = PikeGoblins();
        LibraryFile body = kit.Files[0].File;
        Kit twin = kit with { RelativePath = "dusk_guard/Twin", Files = [new KitFile(body with { RelativePath = "dusk_guard/Twin/body.stl" })] };
        _catalog.SaveScan(_root, [kit, twin], s_firstScan);
        foreach ((long fileId, _) in _catalog.GetFilesNeedingFullHash())
        {
            _catalog.SetFullHash(fileId, "same");
        }

        Kit edited = kit with { Files = [kit.Files[0] with { File = body with { ModifiedUtc = body.ModifiedUtc.AddMinutes(1) } }] };
        _catalog.SaveScan(_root, [edited, twin], s_secondScan);

        (long _, string path) = Assert.Single(_catalog.GetFilesNeedingFullHash());
        Assert.EndsWith("Body.STL", path, StringComparison.Ordinal);
    }

    [Fact]
    public void CatalogFromANewerVersion_IsNotOpened()
    {
        // Opening it would run older migrations over a newer schema and lower its version.
        string path = _folder.Combine("newer.db");
        using (var connection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={path};Pooling=False"))
        {
            connection.Open();
            using Microsoft.Data.Sqlite.SqliteCommand command = connection.CreateCommand();
            command.CommandText = "PRAGMA user_version = 999;";
            command.ExecuteNonQuery();
        }

        Assert.Throws<NotSupportedException>(() => new CatalogDatabase(path));
    }

    [Fact]
    public void Catalog_SurvivesReopening()
    {
        string path = _folder.Combine("reopened.db");
        using (var catalog = new CatalogDatabase(path))
        {
            catalog.SaveScan(_root, [BrassBehemoth()], s_firstScan);
        }

        using var reopened = new CatalogDatabase(path);

        Assert.Equal(["Brass Behemoth"], Titles(reopened.Search("")));
    }

    private static string[] Titles(IReadOnlyList<KitSummary> kits)
    {
        return [.. kits.Select(kit => kit.Title)];
    }

    private static Kit BrassBehemoth()
    {
        return new Kit(
            "devils/Brass Behemoth",
            "devils",
            "Brass Behemoth",
            IsLooseFile: false,
            new SourceInfo(),
            DownloadedOn: null,
            [
                new KitFile(File("devils/Brass Behemoth/Unsupported/BB1_Wing_Left.stl"), PartRole.Wing, SupportStatus.Unsupported),
                new KitFile(File("devils/Brass Behemoth/Supported/BB1_Body (Supported).stl"), PartRole.Torso, SupportStatus.Supported),
            ]);
    }

    /// <summary>Two parts differing only in case: Linux file systems allow that, and both must be kept.</summary>
    private static Kit PikeGoblins()
    {
        return new Kit(
            "dusk_guard/Pike goblins",
            "dusk_guard",
            "Pike goblins",
            IsLooseFile: false,
            new SourceInfo("Thingiverse", "https://www.thingiverse.com/thing:1", "Pike Goblins", "MakerMoss", "CC BY", new DateOnly(2019, 5, 2), "Five soldiers."),
            new DateOnly(2024, 2, 27),
            [
                new KitFile(File("dusk_guard/Pike goblins/files/Body.STL", triangles: 1234), PartRole.Torso, SupportStatus.Unsupported),
                new KitFile(File("dusk_guard/Pike goblins/files/body.stl"), PartRole.Torso),
                new KitFile(File("dusk_guard/Pike goblins/images/large_preview_Body.png", FileKind.Image), PictureOf: "dusk_guard/Pike goblins/files/Body.STL", IsBestPicture: true),
                new KitFile(File("dusk_guard/Pike goblins/README.txt", FileKind.Attachment)),
            ]);
    }

    private static LibraryFile File(string relativePath, FileKind kind = FileKind.BinaryStl, long? triangles = null)
    {
        DateTime modified = new(2025, 3, 4, 5, 6, 7, DateTimeKind.Utc);
        return new LibraryFile(relativePath, 1000 + relativePath.Length, modified, kind, triangles, $"fp-{Path.GetFileName(relativePath)}");
    }

    /// <summary>A query for the kits with one tag.</summary>
    private static KitQuery Tagged(TagKind kind, string name)
    {
        return new KitQuery(Tags: [new KitTag(kind, name)]);
    }
}
