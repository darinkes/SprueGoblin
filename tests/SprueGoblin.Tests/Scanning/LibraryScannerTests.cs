using SprueGoblin.Core.Catalog;
using SprueGoblin.Core.Scanning;

namespace SprueGoblin.Tests.Scanning;

public sealed class LibraryScannerTests : IDisposable
{
    private readonly TemporaryFolder _data = new();
    private readonly CatalogDatabase _catalog;
    private readonly LibraryScanner _scanner;

    public LibraryScannerTests()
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
    public async Task Scan_FillsTheCatalog()
    {
        using TestLibrary library = SmallLibrary();

        ScanReport report = await _scanner.ScanAsync(library.Root, progress: null, CancellationToken.None);

        Assert.Equal(3, report.Kits);
        Assert.Equal(4, report.Meshes);
        Assert.Equal(1, report.Pictures);
        Assert.Equal(1, report.Attachments);
        Assert.Equal(1, report.JunkFiles);
        Assert.Equal(["Brass Behemoth", "Mutant", "Pike goblins"], _catalog.Search("").Select(kit => kit.Title));
        Assert.Equal(["Pike goblins"], _catalog.Search("MakerMoss").Select(kit => kit.Title));
    }

    [Fact]
    public async Task SecondScan_ReadsNoUnchangedFile()
    {
        using TestLibrary library = SmallLibrary();
        ScanReport first = await _scanner.ScanAsync(library.Root, progress: null, CancellationToken.None);

        ScanReport second = await _scanner.ScanAsync(library.Root, progress: null, CancellationToken.None);

        Assert.Equal(6, first.FilesRead);
        Assert.Equal(0, second.FilesRead);
        Assert.Equal(first.Kits, second.Kits);
        Assert.Equal(first.Meshes, second.Meshes);
    }

    [Fact]
    public async Task ChangedFile_IsReadAgain()
    {
        using TestLibrary library = SmallLibrary();
        await _scanner.ScanAsync(library.Root, progress: null, CancellationToken.None);

        library.Add("devils/Brass Behemoth/Unsupported/BB1_Body.stl", TestFiles.BinaryStl(triangles: 7));
        ScanReport report = await _scanner.ScanAsync(library.Root, progress: null, CancellationToken.None);

        Assert.Equal(1, report.FilesRead);
        long kitId = _catalog.Search("brass behemoth").Single().Id;
        Assert.Equal(7, _catalog.GetFiles(kitId).Single(file => file.Name == "BB1 Body").TriangleCount);
    }

    [Fact]
    public async Task RemovedKit_LeavesTheCatalog()
    {
        using TestLibrary library = SmallLibrary();
        await _scanner.ScanAsync(library.Root, progress: null, CancellationToken.None);

        Directory.Delete(library.FullPath("devils/Brass Behemoth"), recursive: true);
        ScanReport report = await _scanner.ScanAsync(library.Root, progress: null, CancellationToken.None);

        Assert.Equal(2, report.Kits);
        Assert.Empty(_catalog.Search("brass behemoth"));
    }

    [Fact]
    public async Task UnreadableCollection_KeepsItsKitsAndTheUsersEdits()
    {
        using TestLibrary library = SmallLibrary();
        await _scanner.ScanAsync(library.Root, progress: null, CancellationToken.None);
        long kitId = _catalog.Search("pike").Single().Id;
        _catalog.SetUserTitle(kitId, "My soldiers");

        library.DenyAccess("dusk_guard");
        ScanReport report = await _scanner.ScanAsync(library.Root, progress: null, CancellationToken.None);

        Assert.Equal(1, report.UnreadableFolders);
        Assert.Equal("My soldiers", _catalog.GetKit(kitId)?.DisplayTitle);
        Assert.Equal(3, _catalog.GetFiles(kitId).Count);
    }

    [Fact]
    public async Task UnreadableKitFolder_DoesNotStopTheScan()
    {
        using TestLibrary library = SmallLibrary();
        await _scanner.ScanAsync(library.Root, progress: null, CancellationToken.None);

        library.DenyAccess("devils/Brass Behemoth");
        ScanReport report = await _scanner.ScanAsync(library.Root, progress: null, CancellationToken.None);

        Assert.Equal(1, report.UnreadableFolders);
        long kitId = _catalog.Search("brass behemoth").Single().Id;
        Assert.Equal(2, _catalog.GetFiles(kitId).Count);
    }

    [Fact]
    public async Task UnreadableKitFolder_OnTheFirstScan_IsListedEmpty()
    {
        using TestLibrary library = SmallLibrary().DenyAccess("devils/Brass Behemoth");

        ScanReport report = await _scanner.ScanAsync(library.Root, progress: null, CancellationToken.None);

        Assert.Equal(3, report.Kits);
        Assert.Equal(1, report.UnreadableFolders);
    }

    [Fact]
    public async Task EmptiedLibrary_LeavesTheCatalogAsItWas()
    {
        // An unmounted drive on Linux leaves an empty mount point; that is no reason to forget every kit.
        using TestLibrary library = SmallLibrary();
        await _scanner.ScanAsync(library.Root, progress: null, CancellationToken.None);

        foreach (string folder in Directory.GetDirectories(library.Root))
        {
            Directory.Delete(folder, recursive: true);
        }

        ScanReport report = await _scanner.ScanAsync(library.Root, progress: null, CancellationToken.None);

        Assert.True(report.LibraryLooksEmpty);
        Assert.Equal(3, _catalog.Search("").Count);
    }

    [Fact]
    public async Task ChangedFileThatIsLocked_KeepsWhatTheCatalogKnew()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows enforces file locks.");
        using TestLibrary library = SmallLibrary();
        await _scanner.ScanAsync(library.Root, progress: null, CancellationToken.None);

        library.Add("devils/Mutant.stl", TestFiles.BinaryStl(triangles: 9));
        ScanReport report;
        using (new FileStream(library.FullPath("devils/Mutant.stl"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            report = await _scanner.ScanAsync(library.Root, progress: null, CancellationToken.None);
        }

        Assert.Equal(1, report.UnreadableFiles);
        Assert.Single(_catalog.Search("mutant"));
    }

    [Fact]
    public async Task FileOpenForWritingElsewhere_IsStillRead()
    {
        // A slicer or an unzip tool may hold a file open for writing; the scan must not get in its way or fail.
        using TestLibrary library = SmallLibrary();
        using var writer = new FileStream(library.FullPath("devils/Mutant.stl"), FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);

        ScanReport report = await _scanner.ScanAsync(library.Root, progress: null, CancellationToken.None);

        Assert.Equal(0, report.UnreadableFiles);
        Assert.Single(_catalog.Search("mutant"));
    }

    [Fact]
    public async Task CancelledScan_LeavesTheCatalogAsItWas()
    {
        using TestLibrary library = SmallLibrary();
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _scanner.ScanAsync(library.Root, progress: null, cancellation.Token));

        Assert.Empty(_catalog.Search(""));
    }

    [Fact]
    public async Task Scan_ReportsProgressUpToTheLastFile()
    {
        using TestLibrary library = SmallLibrary();
        List<ScanProgress> reports = [];
        var progress = new SynchronousProgress<ScanProgress>(reports.Add);

        await _scanner.ScanAsync(library.Root, progress, CancellationToken.None);

        ScanProgress last = reports.Last(report => report.Phase == ScanPhase.Reading);
        Assert.Equal(last.FilesTotal, last.FilesDone);
        Assert.Equal(6, last.FilesTotal);

        // Saving comes after reading: on a first scan it took longer than the reading itself.
        Assert.Equal(ScanPhase.Saving, reports[reports.IndexOf(last) + 1].Phase);
    }

    [Fact]
    public async Task Scan_NeverWritesIntoTheLibrary()
    {
        using TestLibrary library = SmallLibrary();
        string[] before = Snapshot(library.Root);

        await _scanner.ScanAsync(library.Root, progress: null, CancellationToken.None);

        Assert.Equal(before, Snapshot(library.Root));
    }

    [Fact]
    public async Task IdenticalMeshes_AreDuplicates()
    {
        byte[] mesh = TestFiles.BinaryStl(triangles: 5);
        using TestLibrary library = new TestLibrary()
            .Add("cinder/Kit A/files/soldier.stl", mesh)
            .Add("cinder/Kit B/soldier copy.stl", mesh)
            .Mesh("cinder/Kit B/other.stl");

        ScanReport report = await _scanner.ScanAsync(library.Root, progress: null, CancellationToken.None);

        Assert.Equal(1, report.DuplicateGroups);
        IReadOnlyList<DuplicateFile> group = Assert.Single(_catalog.GetDuplicateGroups());
        Assert.Equal(["cinder/Kit A/files/soldier.stl", "cinder/Kit B/soldier copy.stl"], group.Select(file => file.RelativePath));
    }

    [Fact]
    public async Task MeshesDifferingOnlyInTheMiddle_AreNoDuplicates()
    {
        // Same size, start and end: the fingerprints agree, only the full hash tells them apart.
        byte[] first = TestFiles.BinaryStl(triangles: 10_000);
        byte[] second = (byte[])first.Clone();
        second[first.Length / 2] = 0xFF;
        using TestLibrary library = new TestLibrary()
            .Add("cinder/Kit A/soldier.stl", first)
            .Add("cinder/Kit B/soldier.stl", second);

        ScanReport report = await _scanner.ScanAsync(library.Root, progress: null, CancellationToken.None);

        Assert.Equal(0, report.DuplicateGroups);
        Assert.Empty(_catalog.GetDuplicateGroups());
    }

    [Fact]
    public void FullHash_CanBeCancelled()
    {
        // A 440 MB mesh takes a while to hash; cancelling must not wait for the end.
        using TestLibrary library = new TestLibrary().Add("a/big.stl", TestFiles.BinaryStl(triangles: 100_000));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() => FileFingerprint.ComputeFullHash(library.FullPath("a/big.stl"), cancellation.Token));
    }

    [Fact]
    public void Fingerprint_IsTheSameForTheSameContent()
    {
        using TestLibrary library = new TestLibrary()
            .Add("a/one.stl", TestFiles.BinaryStl(triangles: 3))
            .Add("b/two.stl", TestFiles.BinaryStl(triangles: 3))
            .Add("c/three.stl", TestFiles.BinaryStl(triangles: 4));

        string one = FileFingerprint.Compute(library.FullPath("a/one.stl"));
        string two = FileFingerprint.Compute(library.FullPath("b/two.stl"));
        string three = FileFingerprint.Compute(library.FullPath("c/three.stl"));

        Assert.Equal(one, two);
        Assert.NotEqual(one, three);
    }

    /// <summary>
    /// Three kits: a Thingiverse one with a picture and a README, a supported/unsupported one with a macOS
    /// leftover, and a loose file: 6 files, plus 1 in a junk folder.
    /// </summary>
    private static TestLibrary SmallLibrary()
    {
        return new TestLibrary()
            .Text("dusk_guard/Pike goblins/README.txt", "Pike goblins by MakerMoss on Thingiverse: https://www.thingiverse.com/thing:1")
            .Mesh("dusk_guard/Pike goblins/files/body.stl")
            .Png("dusk_guard/Pike goblins/images/large_preview_body.stl")
            .Mesh("devils/Brass Behemoth/Supported/BB1_Body (Supported).stl")
            .Add("devils/Brass Behemoth/Unsupported/BB1_Body.stl", TestFiles.BinaryStl(triangles: 2))
            .Mesh("devils/Brass Behemoth/__MACOSX/._BB1_Body.stl")
            .Mesh("devils/Mutant.stl");
    }

    private static string[] Snapshot(string root)
    {
        return [.. Directory.EnumerateFileSystemEntries(root, "*", SearchOption.AllDirectories)
            .Select(path => $"{path}|{File.GetLastWriteTimeUtc(path).Ticks}")
            .Order(StringComparer.Ordinal)];
    }

    /// <summary>Unlike <see cref="Progress{T}"/>, reports on the calling thread, so a test sees every report before the scan returns.</summary>
    private sealed class SynchronousProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value)
        {
            report(value);
        }
    }
}
