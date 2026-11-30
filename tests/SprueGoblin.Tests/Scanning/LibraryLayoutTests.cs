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

    [Theory]
    [InlineData("__MACOSX")]
    [InlineData(".git")]
    [InlineData(".Trash-1000")]
    [InlineData("$RECYCLE.BIN")]
    [InlineData("System Volume Information")]
    [InlineData("@eaDir")]
    public void JunkFolders_AreNeitherCollectionsNorKits(string junkFolder)
    {
        using TestLibrary library = new TestLibrary()
            .Mesh($"{junkFolder}/kit/body.stl")
            .Mesh($"cinder/{junkFolder}/._body.stl")
            .Mesh("cinder/Kit/body.stl")
            .Mesh($"cinder/Kit/{junkFolder}/._body.stl");

        LibraryContents contents = LibraryLayout.Read(library.Root);

        KitLocation kit = Assert.Single(contents.KitFolders);
        Assert.Equal(["cinder/Kit/body.stl"], kit.Files);
        Assert.Equal(3, contents.JunkFiles);
    }

    [Fact]
    public void BackslashInALinuxFileName_IsKept()
    {
        // Unzipping a Windows-made archive on Linux can give a file named "files\body.stl".
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows does not allow \\ in file names.");
        using TestLibrary library = new TestLibrary().Mesh("cinder/Kit/files\\body.stl");

        LibraryContents contents = LibraryLayout.Read(library.Root);

        Assert.Equal(["cinder/Kit/files\\body.stl"], Assert.Single(contents.KitFolders).Files);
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
    public void LoosePicture_JoinsOnlyOneOfTwoMeshesWithItsName()
    {
        using TestLibrary library = new TestLibrary()
            .Mesh("orcs/orc.stl")
            .Text("orcs/orc.obj", "v 0 0 0\nv 1 0 0\nv 0 1 0\nf 1 2 3\n")
            .Png("orcs/orc.png");
        LibraryFile[] looseFiles = [.. LibraryLayout.Read(library.Root).LooseFiles.Select(library.Describe)];

        IReadOnlyList<KitLocation> kits = LibraryLayout.LooseKits(looseFiles);

        Assert.Equal(2, kits.Count);
        Assert.Single(kits, kit => kit.Files.Contains("orcs/orc.png"));
    }

    [Fact]
    public void LooseFileInTheRoot_HasNoCollection()
    {
        using TestLibrary library = new TestLibrary().Mesh("lonely.stl");

        IReadOnlyList<KitLocation> kits = LibraryLayout.LooseKits([library.Describe("lonely.stl")]);

        Assert.Equal("", Assert.Single(kits).Collection);
    }
}
