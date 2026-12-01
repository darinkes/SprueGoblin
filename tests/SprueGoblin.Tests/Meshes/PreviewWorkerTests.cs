using System.Numerics;
using SprueGoblin.Core.Catalog;
using SprueGoblin.Core.Scanning;
using SprueGoblin.Meshes;
using SprueGoblin.Tests.Scanning;

namespace SprueGoblin.Tests.Meshes;

public sealed class PreviewWorkerTests : IDisposable
{
    private readonly TemporaryFolder _data = new();
    private readonly TestLibrary _library = new();
    private readonly CatalogDatabase _catalog;
    private readonly PreviewStore _store;
    private readonly PreviewWorker _worker;

    public PreviewWorkerTests()
    {
        _catalog = new CatalogDatabase(_data.Combine("catalog.db"));
        _store = new PreviewStore(_data.Combine("thumbnails"));
        _worker = new PreviewWorker(_catalog, _store, mainSize: 64, sheetCellSize: 48);
    }

    public void Dispose()
    {
        _catalog.Dispose();
        _library.Dispose();
        _data.Dispose();
    }

    [Fact]
    public async Task Run_RendersEachMeshOnce()
    {
        // Two identical files share a fingerprint and so a preview.
        byte[] cube = MeshFiles.BinaryStl([.. Shapes.Cube(10).Triangles()]);
        _library.Add("cinder/Kit A/cube.stl", cube).Add("cinder/Kit B/cube copy.stl", cube).Add("cinder/Kit B/pyramid.stl", MeshFiles.BinaryStl([.. Shapes.Pyramid(10).Triangles()]));
        await Scan();

        PreviewRunReport report = await _worker.RunAsync(progress: null, CancellationToken.None);

        Assert.Equal(2, report.Rendered);
        Assert.Equal(0, report.Failed);
        string fingerprint = FingerprintOf("cinder/Kit A/cube.stl");
        Assert.True(File.Exists(_store.MainPath(fingerprint)));
        Assert.True(File.Exists(_store.SheetPath(fingerprint)));
        MeshFacts facts = _catalog.GetMeshFacts(fingerprint)!;
        Assert.Equal(12, facts.TriangleCount);
        Assert.Equal(1000, facts.Volume, precision: 3);
    }

    [Fact]
    public async Task FactsOfAKit_AreReadInOneGo()
    {
        _library.Add("cinder/Kit/cube.stl", MeshFiles.BinaryStl([.. Shapes.Cube(10).Triangles()]))
            .Add("cinder/Kit/pyramid.stl", MeshFiles.BinaryStl([.. Shapes.Pyramid(10).Triangles()]))
            .Add("cinder/Other/cube.stl", MeshFiles.BinaryStl([.. Shapes.Cube(20).Triangles()]));
        await Scan();
        await _worker.RunAsync(progress: null, CancellationToken.None);
        long kitId = _catalog.Search("kit").Single(kit => kit.Title == "Kit").Id;

        IReadOnlyDictionary<string, MeshFacts> facts = _catalog.GetMeshFactsForKit(kitId);

        Assert.Equal(2, facts.Count);
        Assert.Equal(12, facts[FingerprintOf("cinder/Kit/cube.stl")].TriangleCount);
    }

    [Fact]
    public async Task SecondRun_RendersNothing()
    {
        _library.Add("cinder/Kit/cube.stl", MeshFiles.BinaryStl([.. Shapes.Cube(10).Triangles()]));
        await Scan();
        await _worker.RunAsync(progress: null, CancellationToken.None);

        PreviewRunReport report = await _worker.RunAsync(progress: null, CancellationToken.None);

        Assert.Equal(0, report.Rendered);
    }

    [Fact]
    public async Task ATurnedMesh_IsRenderedAgain_AndMeasuredTurned()
    {
        // OBJ files have no agreed up axis: one exported Y-up lies on its back until the user turns it.
        _library.Add("wild/Kit/plank.stl", MeshFiles.BinaryStl(Plank()));
        await Scan();
        await _worker.RunAsync(progress: null, CancellationToken.None);
        string plank = FingerprintOf("wild/Kit/plank.stl");

        _catalog.SetMeshTurns(plank, 1);
        PreviewRunReport report = await _worker.RunAsync(progress: null, CancellationToken.None);

        Assert.Equal(1, report.Rendered);
        Assert.Equal(new Vector3(10, 30, 20), _catalog.GetMeshFacts(plank)!.Size);
        Assert.Equal(1, _catalog.GetMeshTurns()[plank]);
    }

    [Fact]
    public async Task FourQuarterTurns_AreNoTurn()
    {
        _library.Add("wild/Kit/plank.stl", MeshFiles.BinaryStl(Plank()));
        await Scan();
        string plank = FingerprintOf("wild/Kit/plank.stl");

        _catalog.SetMeshTurns(plank, 1);
        _catalog.SetMeshTurns(plank, 4);

        Assert.False(_catalog.GetMeshTurns().ContainsKey(plank));
    }

    [Fact]
    public async Task RenderOne_DrawsAMeshAtOnce()
    {
        // The kit page turns a part and shows it again without waiting for a whole run.
        _library.Add("wild/Kit/plank.stl", MeshFiles.BinaryStl(Plank()));
        await Scan();
        PreviewCandidate candidate = _catalog.GetPreviewCandidates().Single() with { QuarterTurns = 3 };

        MeshFacts? facts = _worker.RenderOne(candidate, CancellationToken.None);

        Assert.Equal(new Vector3(10, 30, 20), facts?.Size);
        Assert.True(_store.Has(candidate.Fingerprint));
    }

    [Fact]
    public async Task DeletedPreview_IsRenderedAgain()
    {
        _library.Add("cinder/Kit/cube.stl", MeshFiles.BinaryStl([.. Shapes.Cube(10).Triangles()]));
        await Scan();
        await _worker.RunAsync(progress: null, CancellationToken.None);

        File.Delete(_store.MainPath(FingerprintOf("cinder/Kit/cube.stl")));
        PreviewRunReport report = await _worker.RunAsync(progress: null, CancellationToken.None);

        Assert.Equal(1, report.Rendered);
    }

    [Fact]
    public async Task BrokenMesh_IsRecordedAndNotTriedAgain()
    {
        byte[] brokenModel = MeshFiles.Zip(("3D/3dmodel.model", "<model><resources><object id=\"1\"><mesh><vertices><vertex x=\"0\""));
        _library.Add("cinder/Kit/broken.3mf", brokenModel).Add("cinder/Kit/cube.stl", MeshFiles.BinaryStl([.. Shapes.Cube(10).Triangles()]));
        await Scan();

        PreviewRunReport first = await _worker.RunAsync(progress: null, CancellationToken.None);
        PreviewRunReport second = await _worker.RunAsync(progress: null, CancellationToken.None);

        Assert.Equal((1, 1), (first.Rendered, first.Failed));
        Assert.Equal((0, 0), (second.Rendered, second.Failed));
        Assert.Null(_catalog.GetMeshFacts(FingerprintOf("cinder/Kit/broken.3mf")));
    }

    [Fact]
    public async Task EmptyMesh_GetsFactsButNoPictures()
    {
        _library.Add("cinder/Kit/empty.stl", MeshFiles.BinaryStl());
        await Scan();

        PreviewRunReport report = await _worker.RunAsync(progress: null, CancellationToken.None);

        string fingerprint = FingerprintOf("cinder/Kit/empty.stl");
        Assert.Equal(1, report.Rendered);
        Assert.Equal(0, _catalog.GetMeshFacts(fingerprint)!.TriangleCount);
        Assert.False(File.Exists(_store.MainPath(fingerprint)));
    }

    [Fact]
    public async Task CancelledRun_StopsAndCanBeResumed()
    {
        _library.Add("cinder/Kit/cube.stl", MeshFiles.BinaryStl([.. Shapes.Cube(10).Triangles()]));
        await Scan();
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _worker.RunAsync(progress: null, cancellation.Token));
        PreviewRunReport resumed = await _worker.RunAsync(progress: null, CancellationToken.None);

        Assert.Equal(1, resumed.Rendered);
    }

    [Fact]
    public async Task Run_ReportsProgress()
    {
        _library.Add("cinder/Kit/cube.stl", MeshFiles.BinaryStl([.. Shapes.Cube(10).Triangles()]))
            .Add("cinder/Kit/pyramid.stl", MeshFiles.BinaryStl([.. Shapes.Pyramid(10).Triangles()]));
        await Scan();
        List<PreviewProgress> reports = [];

        await _worker.RunAsync(new SynchronousProgress<PreviewProgress>(reports.Add), CancellationToken.None);

        PreviewProgress last = reports.MaxBy(report => report.Done)!;
        Assert.Equal((2, 2), (last.Done, last.Total));
        Assert.Equal(1, last.Fraction);
    }

    [Fact]
    public async Task Run_RendersTheGivenMeshesFirst()
    {
        // The library grid wants each kit's cover part first; the other parts can follow.
        _library.Add("cinder/A/cube.stl", MeshFiles.BinaryStl([.. Shapes.Cube(10).Triangles()]))
            .Add("cinder/Z/pyramid.stl", MeshFiles.BinaryStl([.. Shapes.Pyramid(10).Triangles()]));
        await Scan();
        string pyramid = FingerprintOf("cinder/Z/pyramid.stl");
        List<string> order = [];
        var worker = new PreviewWorker(_catalog, _store, mainSize: 64, sheetCellSize: 48, parallelism: 1);

        await worker.RunAsync(progress: null, CancellationToken.None, first: [pyramid], rendered: order.Add);

        Assert.Equal(pyramid, order[0]);
    }

    [Fact]
    public async Task Run_RendersTheBiggestMeshesFirst_AfterTheGivenOnes()
    {
        // A huge mesh started last would keep one core busy while the others wait.
        Triangle[] cube = [.. Shapes.Cube(10).Triangles()];
        _library.Add("cinder/A/cube.stl", MeshFiles.BinaryStl(cube))
            .Add("cinder/B/big.stl", MeshFiles.BinaryStl([.. Enumerable.Repeat(cube, 50).SelectMany(triangles => triangles)]))
            .Add("cinder/C/pyramid.stl", MeshFiles.BinaryStl([.. Shapes.Pyramid(10).Triangles()]));
        await Scan();
        string pyramid = FingerprintOf("cinder/C/pyramid.stl");
        List<string> order = [];
        var worker = new PreviewWorker(_catalog, _store, mainSize: 64, sheetCellSize: 48, parallelism: 1);

        await worker.RunAsync(progress: null, CancellationToken.None, first: [pyramid], rendered: order.Add);

        Assert.Equal([pyramid, FingerprintOf("cinder/B/big.stl"), FingerprintOf("cinder/A/cube.stl")], order);
    }

    [Theory]
    [InlineData(24, 32, 23)]
    [InlineData(8, 16, 7)]
    [InlineData(2, 8, 1)]
    [InlineData(1, 8, 1)]
    [InlineData(32, 2, 3)]
    public void Parallelism_LeavesOneThreadFree_AndFitsTheMemory(int processors, int memoryGigabytes, int expected)
    {
        Assert.Equal(expected, PreviewWorker.DefaultParallelism(processors, memoryGigabytes * 1024L * 1024 * 1024));
    }

    [Fact]
    public void Store_SavesAtomically()
    {
        _store.Save("abc123", ImageCodec.EncodeWebP(new RgbaImage(4, 4)), ImageCodec.EncodeWebP(new RgbaImage(8, 8)));

        Assert.True(_store.Has("abc123"));
        Assert.Empty(Directory.EnumerateFiles(_data.Combine("thumbnails"), "*.tmp", SearchOption.AllDirectories));
    }

    /// <summary>A box of 10 by 20 by 30 mm, so a turn shows in its measurements.</summary>
    private static Triangle[] Plank()
    {
        var scale = new Vector3(10, 20, 30);
        return [.. Shapes.Cube(1).Triangles().Select(triangle => new Triangle(triangle.A * scale, triangle.B * scale, triangle.C * scale))];
    }

    private async Task Scan()
    {
        await new LibraryScanner(_catalog).ScanAsync(_library.Root, progress: null, CancellationToken.None);
    }

    private string FingerprintOf(string relativePath)
    {
        return _catalog.GetKnownFiles(_library.Root)[relativePath].Fingerprint;
    }

    private sealed class SynchronousProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value)
        {
            report(value);
        }
    }
}
