using SprueGoblin.Core.Scanning;

namespace SprueGoblin.Tests.Scanning;

public sealed class LibraryLayoutTests
{
    [Fact]
    public void KitFolders_AreTheSecondLevel()
    {
        using TestLibrary library = new TestLibrary()
            .Mesh("dusk_guard/Pike goblins/files/body.stl")
            .Mesh("dusk_guard/Pike goblins/files/head.stl")
            .Mesh("devils_cults/Brass Behemoth/Unsupported/BB1_Body.stl");

        LibraryContents contents = LibraryLayout.Read(library.Root);

        Assert.Collection(
            contents.KitFolders,
            kit =>
            {
                Assert.Equal("devils_cults", kit.Collection);
                Assert.Equal("devils_cults/Brass Behemoth", kit.RelativePath);
                Assert.False(kit.IsLooseFile);
                Assert.Equal(["devils_cults/Brass Behemoth/Unsupported/BB1_Body.stl"], kit.Files);
            },
            kit =>
            {
                Assert.Equal("dusk_guard/Pike goblins", kit.RelativePath);
                Assert.Equal(["dusk_guard/Pike goblins/files/body.stl", "dusk_guard/Pike goblins/files/head.stl"], kit.Files);
            });
    }

    [Fact]
    public void EmptyKitFolder_IsStillAKit()
    {
        // Cults sometimes leaves an empty folder when a download failed; the kit should show up so it can be fetched again.
        using TestLibrary library = new TestLibrary().Folder("devils_cults/devil-prince20210509-9074-1c8iiew/MakerSky");

        LibraryContents contents = LibraryLayout.Read(library.Root);

        KitLocation kit = Assert.Single(contents.KitFolders);
        Assert.Empty(kit.Files);
    }

    [Fact]
    public void LooseFiles_InCollectionsAndTheRoot_AreListedApart()
    {
        using TestLibrary library = new TestLibrary()
            .Mesh("devils_cults/Great_bloated.stl")
            .Mesh("lonely.stl");

        LibraryContents contents = LibraryLayout.Read(library.Root);

        Assert.Empty(contents.KitFolders);
        Assert.Equal(["devils_cults/Great_bloated.stl", "lonely.stl"], contents.LooseFiles);
    }

    [Fact]
    public void LooseMesh_BecomesAKitWithItsPicture()
    {
        using TestLibrary library = new TestLibrary()
            .Mesh("devils_cults/Mutant.stl")
            .Png("devils_cults/Mutant.png")
            .Png("devils_cults/cover.png")
            .Text("devils_cults/notes.txt", "hello");
        LibraryContents contents = LibraryLayout.Read(library.Root);
        LibraryFile[] looseFiles = [.. contents.LooseFiles.Select(library.Describe)];

        IReadOnlyList<KitLocation> kits = LibraryLayout.LooseKits(looseFiles);

        KitLocation kit = Assert.Single(kits);
        Assert.Equal("devils_cults", kit.Collection);
        Assert.Equal("devils_cults/Mutant.stl", kit.RelativePath);
        Assert.True(kit.IsLooseFile);
        Assert.Equal(["devils_cults/Mutant.stl", "devils_cults/Mutant.png"], kit.Files);
    }

    [Fact]
    public void LooseFileInTheRoot_HasNoCollection()
    {
        using TestLibrary library = new TestLibrary().Mesh("lonely.stl");

        IReadOnlyList<KitLocation> kits = LibraryLayout.LooseKits([library.Describe("lonely.stl")]);

        Assert.Equal("", Assert.Single(kits).Collection);
    }
}
