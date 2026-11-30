using System.Numerics;
using SprueGoblin.Core.Catalog;
using SprueGoblin.Core.Enrichment;
using SprueGoblin.Core.Scanning;

namespace SprueGoblin.Tests.Enrichment;

public sealed class EnrichmentRequestBuilderTests : IDisposable
{
    private static readonly DateTimeOffset s_scannedAt = new(2026, 11, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly TemporaryFolder _folder = new();
    private readonly CatalogDatabase _catalog;
    private readonly string _root;

    public EnrichmentRequestBuilderTests()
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
    public void Request_CarriesTheKitsFactsAndParts()
    {
        long kitId = Save(Kit(
            new SourceInfo("Thingiverse", Creator: "MakerMoss", License: "CC BY", Description: "Pike goblins."),
            Mesh("files/Body.stl", 3000, PartRole.Torso),
            Mesh("files/Head.stl", 1000, PartRole.Head)));
        _catalog.SaveMeshFacts("fp-Body.stl", new MeshFacts(12, Vector3.Zero, new Vector3(24, 28, 30.4f), 1000), 1);

        EnrichmentRequest request = Build(kitId);

        Assert.Equal("Pike goblins", request.Title);
        Assert.Equal("dusk_guard", request.Collection);
        Assert.Equal("dusk_guard/Pike goblins", request.Folder);
        Assert.Equal("MakerMoss", request.Creator);
        Assert.Equal("Pike goblins.", request.SourceDescription);
        Assert.Equal(
            [
                new EnrichmentPart("files/Body.stl", PartRole.Torso, SupportStatus.Unknown, "24 × 28 × 30 mm"),
                new EnrichmentPart("files/Head.stl", PartRole.Head, SupportStatus.Unknown, null),
            ],
            request.Parts);
    }

    [Fact]
    public void ContactSheets_ShowTheLargestUnsupportedPartsFirst()
    {
        long kitId = Save(Kit(
            new SourceInfo(),
            Mesh("Supported/Body (Supported).stl", 9000, support: SupportStatus.Supported),
            Mesh("Unsupported/Body.stl", 5000, support: SupportStatus.Unsupported),
            Mesh("Unsupported/Wing.stl", 4000, support: SupportStatus.Unsupported),
            Mesh("Unsupported/Arm.stl", 3000, support: SupportStatus.Unsupported),
            Mesh("Unsupported/Head.stl", 2000, support: SupportStatus.Unsupported),
            Mesh("Unsupported/Bit.stl", 1000, support: SupportStatus.Unsupported)));

        EnrichmentRequest request = Build(kitId);

        Assert.Equal(
            ["Part 4, Unsupported/Body.stl, from four sides", "Part 6, Unsupported/Wing.stl, from four sides", "Part 2, Unsupported/Arm.stl, from four sides", "Part 5, Unsupported/Head.stl, from four sides"],
            request.Pictures.Select(picture => picture.Caption));
        Assert.All(request.Pictures, picture => Assert.Equal("image/jpeg", picture.MediaType));
    }

    [Fact]
    public void CopiesOfAPart_GetOneContactSheet()
    {
        long kitId = Save(Kit(new SourceInfo(), Mesh("a.stl", 5000, fingerprint: "same"), Mesh("a (1).stl", 5000, fingerprint: "same")));

        Assert.Single(Build(kitId).Pictures);
    }

    [Fact]
    public void PartsWithoutPreview_AreLeftOut()
    {
        long kitId = Save(Kit(new SourceInfo(), Mesh("a.stl", 5000)));

        EnrichmentRequest request = EnrichmentRequestBuilder.Build(_catalog, kitId, contactSheet: _ => null, kitPicture: _ => null);

        Assert.Empty(request.Pictures);
    }

    [Fact]
    public void PicturesThatCameWithTheKit_FollowTheSheets()
    {
        long kitId = Save(Kit(
            new SourceInfo(),
            Mesh("files/body.stl", 5000),
            Picture("images/big_preview_featured.jpg", 900_000, best: true),
            Picture("images/small.jpg", 100_000, best: true),
            Picture("images/third.jpg", 50_000, best: true),
            Picture("images/tiny_preview_featured.jpg", 1_000, best: false),
            Picture("images/large_preview_body.png", 800_000, best: true, pictureOf: "dusk_guard/Pike goblins/files/body.stl")));
        List<string> loaded = [];

        EnrichmentRequest request = EnrichmentRequestBuilder.Build(_catalog, kitId, _ => [1], path =>
        {
            loaded.Add(Path.GetFileName(path));
            return [2];
        });

        Assert.Equal(["big_preview_featured.jpg", "small.jpg"], loaded);
        Assert.Equal(["Part 1, files/body.stl, from four sides", "A picture that came with the kit", "A picture that came with the kit"], request.Pictures.Select(picture => picture.Caption));
    }

    private EnrichmentRequest Build(long kitId)
    {
        return EnrichmentRequestBuilder.Build(_catalog, kitId, fingerprint => [1, 2, 3], path => [4, 5, 6]);
    }

    private long Save(Kit kit)
    {
        _catalog.SaveScan(_root, [kit], s_scannedAt);
        return _catalog.Search("").Single().Id;
    }

    private static Kit Kit(SourceInfo source, params KitFile[] files)
    {
        return new Kit("dusk_guard/Pike goblins", "dusk_guard", "Pike goblins", IsLooseFile: false, source, null, files);
    }

    private static KitFile Mesh(string pathInKit, long size, PartRole role = PartRole.Unknown, SupportStatus support = SupportStatus.Unknown, string? fingerprint = null)
    {
        var file = new LibraryFile($"dusk_guard/Pike goblins/{pathInKit}", size, DateTime.UnixEpoch, FileKind.BinaryStl, 12, fingerprint ?? $"fp-{Path.GetFileName(pathInKit)}");
        return new KitFile(file, role, support);
    }

    private static KitFile Picture(string pathInKit, long size, bool best, string? pictureOf = null)
    {
        var file = new LibraryFile($"dusk_guard/Pike goblins/{pathInKit}", size, DateTime.UnixEpoch, FileKind.Image, null, $"fp-{pathInKit}");
        return new KitFile(file, PictureOf: pictureOf, IsBestPicture: best);
    }
}
