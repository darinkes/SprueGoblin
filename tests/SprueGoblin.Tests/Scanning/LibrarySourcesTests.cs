using SprueGoblin.Core.Scanning;

namespace SprueGoblin.Tests.Scanning;

public sealed class LibrarySourcesTests : IDisposable
{
    private readonly TestLibrary _library = new();

    public void Dispose()
    {
        _library.Dispose();
    }

    [Fact]
    public void AFolderOfCollections_IsALibrary()
    {
        // A collection of a single kit would look like a kit in a wrapper folder; real ones hold several.
        _library
            .Mesh("library/dusk_guard/Pike goblins/files/body.stl")
            .Mesh("library/dusk_guard/Peat Walkers/files/walker.stl")
            .Mesh("library/devils/Brass Behemoth/Unsupported/BB1_Body.stl")
            .Mesh("library/devils/Lord of Storms/SD1_Body.stl")
            .Mesh("library/devils/Mutant.stl");

        Assert.Equal(SourceShape.Library, LibrarySources.Detect(_library.FullPath("library")));
    }

    [Fact]
    public void AFolderOfCollections_IsALibrary_EvenWithALooseModelOnTop()
    {
        // A loose model made the folder look like a kit, because none of the collections is a kit itself.
        _library
            .Mesh("library/Fortress Terrain/Watchtower/tower.stl")
            .Mesh("library/Fortress Terrain/Curtain Wall/wall.stl")
            .Mesh("library/Village Scenery/Timber House/house.stl")
            .Mesh("library/Village Scenery/Harbour Dock/dock.stl")
            .Mesh("library/Lone Banner.stl");

        Assert.Equal(SourceShape.Library, LibrarySources.Detect(_library.FullPath("library")));
    }

    [Fact]
    public void AKitWithLooseModelsAndVariantFolders_StaysAKit()
    {
        // Variant folders hold kit-like folders of their own, but they sort one kit's parts.
        _library
            .Mesh("Gear Walker/hull.stl")
            .Mesh("Gear Walker/Variants/Short legs/legs.stl")
            .Mesh("Gear Walker/Variants/Long legs/legs.stl");

        Assert.Equal(SourceShape.Kit, LibrarySources.Detect(_library.FullPath("Gear Walker")));
    }

    [Fact]
    public void AFolderOfKits_IsACollection_EvenWithLooseModels()
    {
        _library
            .Mesh("devils/Brass Behemoth/Unsupported/BB1_Body.stl")
            .Mesh("devils/Lord of Storms/SD1_Body.stl")
            .Mesh("devils/Mutant.stl");

        Assert.Equal(SourceShape.Collection, LibrarySources.Detect(_library.FullPath("devils")));
    }

    [Theory]
    [InlineData("Brass Behemoth/Supported/BB1/BB1_Body (Supported).stl")]
    [InlineData("Brass Behemoth/files/body.stl")]
    [InlineData("Brass Behemoth/body.stl")]
    [InlineData("Brass Behemoth/README.txt")]
    public void AFolderWithModelsOrKitFolders_IsAKit(string file)
    {
        if (file.EndsWith(".txt", StringComparison.Ordinal))
        {
            _library.Text(file, "Brass Behemoth by Someone on Thingiverse").Mesh("Brass Behemoth/files/body.stl");
        }
        else
        {
            _library.Mesh(file);
        }

        Assert.Equal(SourceShape.Kit, LibrarySources.Detect(_library.FullPath("Brass Behemoth")));
    }

    [Fact]
    public void AWrapperFolderAroundAKit_IsAKit()
    {
        // Cults downloads wrap the kit in folders named after it and the creator.
        _library.Mesh("pike-captain-2024-abc123/Sculptor/pike-captain/files/captain.stl");

        Assert.Equal(SourceShape.Kit, LibrarySources.Detect(_library.FullPath("pike-captain-2024-abc123")));
    }

    [Fact]
    public void AKitSortedIntoPartFolders_IsAKit()
    {
        _library
            .Mesh("TINKERS/TINKERS/arms/arm 1.stl")
            .Mesh("TINKERS/TINKERS/BODIES/TINKER 1.stl")
            .Mesh("TINKERS/TINKERS/HANDS/hand 1.stl")
            .Mesh("stinky squad/shroud squad/shroud legs/shrlegs 1.stl")
            .Mesh("stinky squad/shroud squad/empty arms for posing/arm.stl")
            .Mesh("stinky squad/shroud squad/helm/helm.stl");

        Assert.Equal(SourceShape.Kit, LibrarySources.Detect(_library.FullPath("TINKERS")));
        Assert.Equal(SourceShape.Kit, LibrarySources.Detect(_library.FullPath("stinky squad")));
    }

    [Fact]
    public void ADownloadOfArchives_IsAKit()
    {
        _library.Add("cinder-blade-boys-123/Creator/cinder-blade-boys/CL Finished.zip", [1, 2, 3]);

        Assert.Equal(SourceShape.Kit, LibrarySources.Detect(_library.FullPath("cinder-blade-boys-123")));
    }

    [Fact]
    public void ACultsDownload_IsAKit_WhateverIsInside()
    {
        // Cults names the folder "<slug><date>-<n>-<hash>"; inside, variants can look like kits of their own.
        _library
            .Mesh("raptor-lord20210104-15522-13j6u77/bullfrog/raptor-lord/with wings/lord.stl")
            .Mesh("raptor-lord20210104-15522-13j6u77/bullfrog/raptor-lord/with jump pack/lord.stl")
            .Folder("empty-prince20210509-9074-1c8iiew/Sculptor/empty-prince");

        Assert.Equal(SourceShape.Kit, LibrarySources.Detect(_library.FullPath("raptor-lord20210104-15522-13j6u77")));
        Assert.Equal(SourceShape.Kit, LibrarySources.Detect(_library.FullPath("empty-prince20210509-9074-1c8iiew")));
    }

    [Fact]
    public void AKitWithArmouredInItsName_IsStillAKitOfTheCollection()
    {
        // Only whole words name a part folder: "Armoured Captain" is a kit, not a folder of arms.
        _library
            .Mesh("captains/Armoured Captain/files/captain.stl")
            .Mesh("captains/Pike Captain/files/captain.stl");

        Assert.Equal(SourceShape.Collection, LibrarySources.Detect(_library.FullPath("captains")));
    }

    [Fact]
    public void AModelFile_IsAFile()
    {
        _library.Mesh("downloads/mutant.stl");

        Assert.Equal(SourceShape.File, LibrarySources.Detect(_library.FullPath("downloads/mutant.stl")));
    }

    [Theory]
    [InlineData("a.stl", true)]
    [InlineData("A.OBJ", true)]
    [InlineData("a.3mf", true)]
    [InlineData("a.png", false)]
    [InlineData("a.zip", false)]
    public void CanAdd_TakesFoldersAndModelFiles(string name, bool expected)
    {
        _library.Add(name, [1, 2, 3]).Folder("some folder");

        Assert.Equal(expected, LibrarySources.CanAdd(_library.FullPath(name)));
        Assert.True(LibrarySources.CanAdd(_library.FullPath("some folder")));
        Assert.False(LibrarySources.CanAdd(_library.FullPath("missing")));
    }

    [Fact]
    public void Plan_ScansALibraryAsItsOwnRoot_AndGroupsTheRestByFolder()
    {
        _library
            .Mesh("library/dusk_guard/Pike goblins/files/body.stl")
            .Mesh("library/dusk_guard/Peat Walkers/files/walker.stl")
            .Mesh("library/devils/Brass Behemoth/body.stl")
            .Mesh("library/devils/Lord of Storms/body.stl")
            .Mesh("downloads/Lord of Storms/SD1_Body.stl")
            .Mesh("downloads/mutant.stl")
            .Mesh("downloads/drone.obj");

        IReadOnlyList<ScanRoot> roots = LibrarySources.Plan(
        [
            _library.FullPath("library"),
            _library.FullPath("downloads/Lord of Storms"),
            _library.FullPath("downloads/mutant.stl"),
            _library.FullPath("downloads/drone.obj"),
        ]);

        Assert.Equal(2, roots.Count);
        Assert.Equal(_library.FullPath("library"), roots[0].Directory);
        Assert.Null(roots[0].Selection);
        Assert.Equal(_library.FullPath("downloads"), roots[1].Directory);
        Assert.Equal(
            [new SourceSelection("Lord of Storms", SourceShape.Kit), new SourceSelection("drone.obj", SourceShape.File), new SourceSelection("mutant.stl", SourceShape.File)],
            roots[1].Selection);
    }

    [Fact]
    public void Plan_LeavesOutWhatAnotherSourceAlreadyHolds()
    {
        _library
            .Mesh("library/devils/Brass Behemoth/body.stl")
            .Mesh("library/devils/Lord of Storms/body.stl")
            .Mesh("library/dusk_guard/Pike goblins/body.stl")
            .Mesh("library/dusk_guard/Peat Walkers/body.stl");

        IReadOnlyList<ScanRoot> roots = LibrarySources.Plan(
        [
            _library.FullPath("library/devils/Brass Behemoth"),
            _library.FullPath("library"),
            _library.FullPath("library/devils/Brass Behemoth/body.stl"),
        ]);

        ScanRoot root = Assert.Single(roots);
        Assert.Equal(_library.FullPath("library"), root.Directory);
    }

    [Fact]
    public void RootsNoSourceNeedsAnyMore_AreToldByThePathsAlone()
    {
        // No disk access: a source on an unplugged drive still keeps its root.
        string library = Path.Combine("X:", "models", "war");
        string downloads = Path.Combine("X:", "downloads");
        string other = Path.Combine("X:", "other");
        IReadOnlyList<string> roots = [library, downloads, other];

        IReadOnlyList<string> orphans = LibrarySources.RootsNotNeeded(roots, [library, Path.Combine(downloads, "mutant.stl")]);

        Assert.Equal([other], orphans);
    }

    [Fact]
    public async Task ScanningASelection_PutsItsKitsInTheCatalog()
    {
        _library
            .Mesh("downloads/Lord of Storms/SD1_Body.stl")
            .Mesh("downloads/mutant.stl")
            .Mesh("downloads/not chosen.stl");
        using var data = new TemporaryFolder();
        using var catalog = new Core.Catalog.CatalogDatabase(data.Combine("catalog.db"));
        ScanRoot root = Assert.Single(LibrarySources.Plan([_library.FullPath("downloads/Lord of Storms"), _library.FullPath("downloads/mutant.stl")]));

        await new LibraryScanner(catalog).ScanAsync(root, progress: null, TestContext.Current.CancellationToken);

        Assert.Equal([("Lord of Storms", ""), ("mutant", "")], catalog.Search("").Select(kit => (kit.Title, kit.Collection)));
    }

    [Fact]
    public void ReadingASelection_FindsItsKitsAndLooseFiles()
    {
        _library
            .Mesh("downloads/Lord of Storms/SD1_Body.stl")
            .Mesh("downloads/Lord of Storms/Wings/SD1_Wing.stl")
            .Mesh("downloads/devils/Brass Behemoth/body.stl")
            .Mesh("downloads/devils/Mutant.stl")
            .Mesh("downloads/drone.obj")
            .Mesh("downloads/not chosen.stl");

        LibraryContents contents = LibraryLayout.Read(new ScanRoot(_library.FullPath("downloads"),
        [
            new SourceSelection("Lord of Storms", SourceShape.Kit),
            new SourceSelection("devils", SourceShape.Collection),
            new SourceSelection("drone.obj", SourceShape.File),
        ]));

        Assert.Equal(
            [("", "Lord of Storms"), ("devils", "devils/Brass Behemoth")],
            contents.KitFolders.Select(kit => (kit.Collection, kit.RelativePath)));
        Assert.Equal(["Lord of Storms/SD1_Body.stl", "Lord of Storms/Wings/SD1_Wing.stl"], contents.KitFolders[0].Files);
        Assert.Equal(["devils/Mutant.stl", "drone.obj"], contents.LooseFiles);
    }
}
