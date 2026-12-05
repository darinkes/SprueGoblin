using System.IO.Compression;
using SprueGoblin.Core.Catalog;
using SprueGoblin.Core.Scanning;
using SprueGoblin.Meshes;

namespace SprueGoblin.Tests.Scanning;

/// <summary>Model files inside ZIP archives: listed as parts, read in place, extracted only into the app's own cache.</summary>
public sealed class ArchiveTests : IDisposable
{
    private readonly TemporaryFolder _data = new();
    private readonly CatalogDatabase _catalog;
    private readonly LibraryScanner _scanner;

    public ArchiveTests()
    {
        _catalog = new CatalogDatabase(_data.Combine("catalog.db"));
        _scanner = new LibraryScanner(_catalog);
    }

    public void Dispose()
    {
        _catalog.Dispose();
        _data.Dispose();
    }

    [Fact]
    public async Task ZipInAKitFolder_AddsItsMeshesAndPicturesToTheKit()
    {
        using TestLibrary library = new TestLibrary().Add("devils/Brass Behemoth/files/parts.zip", Zip(
            ("Body.stl", TestFiles.BinaryStl(triangles: 3)),
            ("Arms/Arm.stl", TestFiles.BinaryStl(triangles: 2)),
            ("preview.png", TestFiles.Png()),
            ("readme.txt", "Print at 0.12 mm"u8.ToArray()),
            ("__MACOSX/._Body.stl", [0, 5, 22, 7]),
            ("Arms/._Arm.stl", [0, 5, 22, 7])));

        ScanReport report = await _scanner.ScanAsync(library.Root, progress: null, CancellationToken.None);

        CatalogFile[] files = [.. _catalog.GetFiles(_catalog.Search("brass behemoth").Single().Id)];
        Assert.Equal(
            [
                ("devils/Brass Behemoth/files/parts.zip", FileKind.Attachment),
                ("devils/Brass Behemoth/files/parts.zip!/Arms/Arm.stl", FileKind.BinaryStl),
                ("devils/Brass Behemoth/files/parts.zip!/Body.stl", FileKind.BinaryStl),
                ("devils/Brass Behemoth/files/parts.zip!/preview.png", FileKind.Image),
            ],
            files.Select(file => (file.RelativePath, file.Kind)).Order());
        Assert.Equal(3, files.Single(file => file.Name == "Body").TriangleCount);
        Assert.Equal(2, report.Meshes);
        Assert.Equal(2, report.JunkFiles);
    }

    [Fact]
    public async Task KitOfOnlyZips_GetsPreviewCandidates()
    {
        using TestLibrary library = new TestLibrary().Add("devils/Gear Walker/Gear Walker.zip", Zip(("Hull.stl", TestFiles.BinaryStl(triangles: 1))));

        await _scanner.ScanAsync(library.Root, progress: null, CancellationToken.None);

        PreviewCandidate candidate = Assert.Single(_catalog.GetPreviewCandidates());
        Assert.Equal(library.FullPath("devils/Gear Walker/Gear Walker.zip!/Hull.stl"), candidate.Path);
    }

    [Theory]
    [InlineData(1_000)]
    [InlineData(100_000)]
    [InlineData(300_000)]
    public void EntryFingerprint_IsThatOfTheSameFile(int length)
    {
        byte[] content = new byte[length];
        new Random(length).NextBytes(content);
        using TestLibrary library = new TestLibrary().Add("loose.stl", content).Add("packed.zip", Zip(("loose.stl", content)));

        using Stream entry = LibraryFiles.OpenSequential(library.FullPath("packed.zip!/loose.stl"));

        Assert.Equal(FileFingerprint.Compute(library.FullPath("loose.stl")), FileFingerprint.Compute(entry, length));
    }

    [Fact]
    public async Task UnchangedZip_IsNotReadAgain()
    {
        using TestLibrary library = new TestLibrary().Add("devils/Gear Walker/parts.zip", Zip(("Hull.stl", TestFiles.BinaryStl(triangles: 1))));
        ScanReport first = await _scanner.ScanAsync(library.Root, progress: null, CancellationToken.None);

        ScanReport second = await _scanner.ScanAsync(library.Root, progress: null, CancellationToken.None);

        Assert.Equal(2, first.FilesRead);
        Assert.Equal(0, second.FilesRead);
        Assert.Equal(1, second.Meshes);
    }

    [Fact]
    public async Task ZipKnownWithoutParts_IsReadOnce()
    {
        // Catalogs from before ZIP support know archives as attachments without entries. Simulated with an archive
        // of the same size and time whose one entry was not a model at first.
        byte[] hull = TestFiles.BinaryStl(triangles: 1);
        using TestLibrary library = new TestLibrary().Add("devils/Gear Walker/parts.zip", Zip(("Hull.txt", hull)));
        string path = library.FullPath("devils/Gear Walker/parts.zip");
        await _scanner.ScanAsync(library.Root, progress: null, CancellationToken.None);
        DateTime modified = File.GetLastWriteTimeUtc(path);
        File.WriteAllBytes(path, Zip(("Hull.stl", hull)));
        File.SetLastWriteTimeUtc(path, modified);

        ScanReport report = await _scanner.ScanAsync(library.Root, progress: null, CancellationToken.None);

        Assert.Equal(1, report.Meshes);
    }

    [Fact]
    public async Task ZipThatCanNoLongerBeRead_KeepsItsParts()
    {
        using TestLibrary library = new TestLibrary().Add("devils/Gear Walker/parts.zip", Zip(("Hull.stl", TestFiles.BinaryStl(triangles: 1))));
        await _scanner.ScanAsync(library.Root, progress: null, CancellationToken.None);

        // A ZIP header with garbage behind it, as an interrupted copy leaves it.
        library.Add("devils/Gear Walker/parts.zip", [(byte)'P', (byte)'K', 3, 4, 1, 2, 3, 4, 5, 6, 7, 8]);
        ScanReport report = await _scanner.ScanAsync(library.Root, progress: null, CancellationToken.None);

        Assert.Equal(1, report.UnreadableFiles);
        Assert.Contains(_catalog.GetFiles(_catalog.Search("gear walker").Single().Id), file => file.Name == "Hull");
    }

    [Fact]
    public async Task LooseZipInACollection_IsAKitOfItsOwn()
    {
        using TestLibrary library = new TestLibrary()
            .Add("devils/Gloop pack.zip", Zip(("Gloop.stl", TestFiles.BinaryStl(triangles: 1)), ("Gloop arm.stl", TestFiles.BinaryStl(triangles: 1))))
            .Add("devils/Empty notes.zip", Zip(("notes.txt", "nothing to print"u8.ToArray())));

        ScanReport report = await _scanner.ScanAsync(library.Root, progress: null, CancellationToken.None);

        KitSummary summary = Assert.Single(_catalog.Search(""));
        CatalogKit kit = _catalog.GetKit(summary.Id)!;
        Assert.Equal("Gloop pack", kit.Title);
        Assert.True(kit.IsLooseFile);
        Assert.Equal(2, report.Meshes);
    }

    [Fact]
    public async Task PictureNamedStlInsideAZip_IsAPicture()
    {
        using TestLibrary library = new TestLibrary().Add("devils/Gear Walker/parts.zip", Zip(
            ("Hull.stl", TestFiles.BinaryStl(triangles: 1)),
            ("images/card_preview_Hull.stl", TestFiles.Png())));

        await _scanner.ScanAsync(library.Root, progress: null, CancellationToken.None);

        CatalogFile picture = _catalog.GetFiles(_catalog.Search("gear walker").Single().Id).Single(file => file.RelativePath.EndsWith("card_preview_Hull.stl", StringComparison.Ordinal));
        Assert.Equal(FileKind.Image, picture.Kind);
    }

    [Fact]
    public async Task ZipInsideAZip_IsLeftOut()
    {
        using TestLibrary library = new TestLibrary().Add("devils/Gear Walker/parts.zip", Zip(
            ("Hull.stl", TestFiles.BinaryStl(triangles: 1)),
            ("more.zip", Zip(("Tracks.stl", TestFiles.BinaryStl(triangles: 1))))));

        ScanReport report = await _scanner.ScanAsync(library.Root, progress: null, CancellationToken.None);

        Assert.Equal(1, report.Meshes);
    }

    [Fact]
    public void MeshInsideAZip_IsReadInPlace()
    {
        using TestLibrary library = new TestLibrary().Add("parts.zip", Zip(("Body.stl", TestFiles.BinaryStl(triangles: 3))));

        ITriangleSource mesh = MeshFile.Open(library.FullPath("parts.zip!/Body.stl"), FileKind.BinaryStl);

        Assert.Equal(3, mesh.Triangles().Count());
    }

    [Fact]
    public void PictureInsideAZip_IsShrunkForTheAi()
    {
        using TestLibrary library = new TestLibrary().Add("devils/Gear Walker/parts.zip", Zip(
            ("photo.png", ImageCodec.EncodePng(new RgbaImage(2000, 1000)))));

        byte[]? jpeg = ImageCodec.ShrinkToJpeg(library.FullPath("devils/Gear Walker/parts.zip!/photo.png"), 1024);

        RgbaImage shrunk = ImageCodec.Decode(jpeg!);
        Assert.Equal((1024, 512), (shrunk.Width, shrunk.Height));
    }

    [Fact]
    public void Materialize_ExtractsIntoTheCache_NeverNextToTheZip()
    {
        byte[] content = TestFiles.BinaryStl(triangles: 2);
        using TestLibrary library = new TestLibrary().Add("devils/parts.zip", Zip(("Arms/Arm.stl", content)));
        string cache = _data.Combine("archive-cache");

        string first = LibraryFiles.Materialize(library.FullPath("devils/parts.zip!/Arms/Arm.stl"), cache);
        DateTime written = File.GetLastWriteTimeUtc(first);
        string second = LibraryFiles.Materialize(library.FullPath("devils/parts.zip!/Arms/Arm.stl"), cache);

        Assert.StartsWith(cache, first, StringComparison.Ordinal);
        Assert.Equal("Arm.stl", Path.GetFileName(first));
        Assert.Equal(content, File.ReadAllBytes(first));
        Assert.Equal(first, second);
        Assert.Equal(written, File.GetLastWriteTimeUtc(second));
        Assert.Equal(["parts.zip"], Directory.GetFileSystemEntries(library.FullPath("devils")).Select(Path.GetFileName));
    }

    [Fact]
    public void Materialize_OfAFileOnDisk_IsTheFileItself()
    {
        using TestLibrary library = new TestLibrary().Mesh("devils/Body.stl");

        Assert.Equal(library.FullPath("devils/Body.stl"), LibraryFiles.Materialize(library.FullPath("devils/Body.stl"), _data.Combine("archive-cache")));
    }

    [Theory]
    [InlineData("kit/parts.zip!/Arms/Arm.stl", "kit/parts.zip", "Arms/Arm.stl")]
    [InlineData(@"C:\lib\kit\Parts.ZIP!\Arms\Arm.stl", @"C:\lib\kit\Parts.ZIP", "Arms/Arm.stl")]
    public void ArchivePaths_SplitIntoArchiveAndEntry(string path, string archive, string entry)
    {
        Assert.True(LibraryArchives.TrySplit(path, out string archivePath, out string entryName));
        Assert.Equal((archive, entry), (archivePath, entryName));
    }

    [Fact]
    public void PlainPaths_AreNoArchivePaths()
    {
        Assert.False(LibraryArchives.TrySplit("kit/Wow!/parts.zip", out _, out _));
    }

    internal static byte[] Zip(params (string Name, byte[] Content)[] entries)
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach ((string name, byte[] content) in entries)
            {
                using Stream entry = archive.CreateEntry(name).Open();
                entry.Write(content);
            }
        }

        return stream.ToArray();
    }
}
