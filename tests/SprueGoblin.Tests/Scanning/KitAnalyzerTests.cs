using SprueGoblin.Core.Scanning;

namespace SprueGoblin.Tests.Scanning;

public sealed class KitAnalyzerTests
{
    [Fact]
    public void ThingiverseKit_GetsTitleSourceAndPictures()
    {
        using TestLibrary library = new TestLibrary()
            .Text("cinder/Rusty+Robot+Bodies/README.txt", "Rusty Robot Bodies by MakerMoss on Thingiverse: https://www.thingiverse.com/thing:1000002")
            .Text("cinder/Rusty+Robot+Bodies/LICENSE.txt", "This thing was created by Thingiverse user MakerMoss, and is licensed under cc-nc-sa.")
            .Mesh("cinder/Rusty+Robot+Bodies/files/Body_1.stl")
            .Mesh("cinder/Rusty+Robot+Bodies/files/Head_1.stl")
            .Png("cinder/Rusty+Robot+Bodies/images/large_preview_Body_1.stl")
            .Png("cinder/Rusty+Robot+Bodies/images/tiny_preview_Body_1.stl")
            .Png("cinder/Rusty+Robot+Bodies/images/0123456789abcdef0123456789abcdef_preview_featured.jpg");

        Kit kit = Analyze(library, "cinder/Rusty+Robot+Bodies");

        Assert.Equal("Rusty Robot Bodies", kit.Title);
        Assert.Equal("cinder", kit.Collection);
        Assert.Equal("Thingiverse", kit.Source.Site);
        Assert.Equal("MakerMoss", kit.Source.Creator);
        Assert.Equal("CC BY-NC-SA", kit.Source.License);
        Assert.Equal(["Body_1.stl", "Head_1.stl"], kit.Parts.Select(part => Path.GetFileName(part.File.RelativePath)));
        Assert.Equal(PartRole.Torso, kit.Parts[0].Role);
        Assert.Equal(PartRole.Head, kit.Parts[1].Role);

        KitFile large = PictureNamed(kit, "large_preview_Body_1.stl");
        KitFile tiny = PictureNamed(kit, "tiny_preview_Body_1.stl");
        KitFile featured = PictureNamed(kit, "0123456789abcdef0123456789abcdef_preview_featured.jpg");
        Assert.Equal("cinder/Rusty+Robot+Bodies/files/Body_1.stl", large.PictureOf);
        Assert.True(large.IsBestPicture);
        Assert.False(tiny.IsBestPicture);
        Assert.Null(featured.PictureOf);
        Assert.True(featured.IsBestPicture);
    }

    [Fact]
    public void ReadmeOneFolderDown_IsFound()
    {
        using TestLibrary library = new TestLibrary()
            .Text("cinder/cinder assault soldiers/10000001/README.txt", "Creator: {Brass true} {Soldier true}")
            .Mesh("cinder/cinder assault soldiers/10000001/files/MK2_axe_assault_1.stl");

        Kit kit = Analyze(library, "cinder/cinder assault soldiers");

        Assert.Equal("Brass Soldier", kit.Source.Creator);
    }

    [Fact]
    public void ThingiverseLayout_WithoutUrl_IsStillThingiverse()
    {
        using TestLibrary library = new TestLibrary()
            .Text("devils/All+Is+Dust/README.txt", "Creator: {Brass true} {Soldier true}")
            .Text("devils/All+Is+Dust/LICENSE.txt", "Liscened to {Brass true} {Soldier true} \n License: cc-nc-sa")
            .Mesh("devils/All+Is+Dust/files/wing.stl");

        Kit kit = Analyze(library, "devils/All+Is+Dust");

        Assert.Equal("Thingiverse", kit.Source.Site);
        Assert.Null(kit.Source.Url);
    }

    [Fact]
    public void ReadmeWithoutFilesFolder_SaysNothingAboutTheSite()
    {
        using TestLibrary library = new TestLibrary()
            .Text("devils/Kit/README.txt", "Print at 0.05 mm.")
            .Text("devils/Kit/LICENSE.txt", "Personal use only.")
            .Mesh("devils/Kit/body.stl");

        Kit kit = Analyze(library, "devils/Kit");

        Assert.Null(kit.Source.Site);
    }

    [Fact]
    public void ReadmeOfAnotherKitPart_DoesNotWinOverTheTopOne()
    {
        using TestLibrary library = new TestLibrary()
            .Text("cinder/Kit/README.txt", "Kit by Top on Thingiverse: https://www.thingiverse.com/thing:1")
            .Text("cinder/Kit/remix/README.txt", "Remix by Deep on Thingiverse: https://www.thingiverse.com/thing:2")
            .Mesh("cinder/Kit/files/body.stl");

        Kit kit = Analyze(library, "cinder/Kit");

        Assert.Equal("Top", kit.Source.Creator);
    }

    [Fact]
    public void CultsKit_GetsCreatorAndDownloadDateFromItsFolders()
    {
        using TestLibrary library = new TestLibrary()
            .Mesh("cinder/cinder-troop-soldier20240227-59-abcd1e/makerfab/cinder-troop-soldier/Templar blade 1.stl");

        Kit kit = Analyze(library, "cinder/cinder-troop-soldier20240227-59-abcd1e");

        Assert.Equal("cinder troop soldier", kit.Title);
        Assert.Equal("Cults", kit.Source.Site);
        Assert.Equal("makerfab", kit.Source.Creator);
        Assert.Equal(new DateOnly(2024, 2, 27), kit.DownloadedOn);
    }

    [Fact]
    public void RenamedCultsKit_IsStillRecognised()
    {
        using TestLibrary library = new TestLibrary()
            .Mesh("devils/bloody-lesser-imp_bladeling/maker92/bloody-lesser-imp/HEAD1.stl");

        Kit kit = Analyze(library, "devils/bloody-lesser-imp_bladeling");

        Assert.Equal("Cults", kit.Source.Site);
        Assert.Equal("maker92", kit.Source.Creator);
        Assert.Null(kit.DownloadedOn);
    }

    [Fact]
    public void EmptyCultsKit_StillKnowsItsCreator()
    {
        using TestLibrary library = new TestLibrary()
            .Folder("devils/devil-prince-on-steroids20210509-9074-1abcdef/MakerSky/devil-prince-on-steroids");

        Kit kit = Analyze(library, "devils/devil-prince-on-steroids20210509-9074-1abcdef");

        Assert.Equal("MakerSky", kit.Source.Creator);
        Assert.Empty(kit.Files);
    }

    [Fact]
    public void CultsKit_OpenedOnAMac_IsStillRecognised()
    {
        // Finder leaves .DS_Store in every folder it shows, and unzipping a Mac archive adds __MACOSX.
        using TestLibrary library = new TestLibrary()
            .Text("cinder/pike-lords20211005-2015188-9k7qkn/.DS_Store", "junk")
            .Text("cinder/pike-lords20211005-2015188-9k7qkn/__MACOSX/._maker_b", "junk")
            .Text("cinder/pike-lords20211005-2015188-9k7qkn/maker_b/.DS_Store", "junk")
            .Mesh("cinder/pike-lords20211005-2015188-9k7qkn/maker_b/pike-lords/lord.stl");

        Kit kit = Analyze(library, "cinder/pike-lords20211005-2015188-9k7qkn");

        Assert.Equal("maker_b", kit.Source.Creator);
    }

    [Fact]
    public void FolderInsideAFolder_IsNoCultsKit()
    {
        using TestLibrary library = new TestLibrary()
            .Mesh("devils/Dawn_Servant/Dawn_Servant/ServantOfDawnBody.stl");

        Kit kit = Analyze(library, "devils/Dawn_Servant");

        Assert.Null(kit.Source.Site);
        Assert.Null(kit.Source.Creator);
    }

    [Fact]
    public void SupportStatus_ComesFromThePathInsideTheKit()
    {
        // The kit folder name itself says "Unsupported" for every file; only the folders inside it count.
        using TestLibrary library = new TestLibrary()
            .Mesh("devils/Lord of Storms (Unsupported)/Supported/body.stl")
            .Mesh("devils/Lord of Storms (Unsupported)/Unsupported/body.stl");

        Kit kit = Analyze(library, "devils/Lord of Storms (Unsupported)");

        Assert.Equal([SupportStatus.Supported, SupportStatus.Unsupported], kit.Parts.Select(part => part.Support));
    }

    [Fact]
    public void CreatorInMostPartNames_IsTheKitsCreator()
    {
        using TestLibrary library = new TestLibrary()
            .Mesh("cinder/nether_files/A1_LEGS - By Zed.stl")
            .Mesh("cinder/nether_files/A1_L_ARM - By Zed (1).stl")
            .Mesh("cinder/nether_files/65MM_high.stl");

        Kit kit = Analyze(library, "cinder/nether_files");

        Assert.Equal("Zed", kit.Source.Creator);
    }

    [Fact]
    public void CreatorInTheFolderName_IsTheKitsCreator()
    {
        using TestLibrary library = new TestLibrary()
            .Mesh("dusk_guard/Lord of some rust by @makerScans/inner/Lord of Rust.stl");

        Kit kit = Analyze(library, "dusk_guard/Lord of some rust by @makerScans");

        Assert.Equal("makerScans", kit.Source.Creator);
    }

    [Fact]
    public void PictureNamedLikeAPart_BelongsToIt()
    {
        using TestLibrary library = new TestLibrary()
            .Mesh("cinder/Kit/files/Captain_Body_fixed.stl")
            .Png("cinder/Kit/images/Captain_Body_fixed.png")
            .Png("cinder/Kit/images/Bildschirmfoto_2020-05-05.png");

        Kit kit = Analyze(library, "cinder/Kit");

        Assert.Equal("cinder/Kit/files/Captain_Body_fixed.stl", PictureNamed(kit, "Captain_Body_fixed.png").PictureOf);
        Assert.Null(PictureNamed(kit, "Bildschirmfoto_2020-05-05.png").PictureOf);
    }

    [Fact]
    public void PicturesWithTheSameNameInDifferentFolders_AreDifferentPictures()
    {
        using TestLibrary library = new TestLibrary()
            .Mesh("cinder/Kit/body.stl")
            .Png("cinder/Kit/pose 1/1.jpg")
            .Png("cinder/Kit/pose 2/1.jpg");

        Kit kit = Analyze(library, "cinder/Kit");

        Assert.All(kit.Pictures, picture => Assert.True(picture.IsBestPicture));
    }

    [Fact]
    public void OtherFiles_AreAttachments()
    {
        using TestLibrary library = new TestLibrary()
            .Mesh("devils/Brass Behemoth/Supported/BB2 Body (Supported).stl")
            .Text("devils/Brass Behemoth/Supported/BB2 Body (Supported).lys", "lychee");

        Kit kit = Analyze(library, "devils/Brass Behemoth");

        KitFile attachment = Assert.Single(kit.Attachments);
        Assert.EndsWith(".lys", attachment.File.RelativePath, StringComparison.Ordinal);
    }

    [Fact]
    public void LooseKit_IsTitledAfterItsFile()
    {
        using TestLibrary library = new TestLibrary()
            .Mesh("cinder/fantasy_hero_eldric.STL")
            .Png("cinder/fantasy_hero_eldric.png");
        KitLocation location = Assert.Single(LibraryLayout.LooseKits(
            [library.Describe("cinder/fantasy_hero_eldric.STL"), library.Describe("cinder/fantasy_hero_eldric.png")]));

        Kit kit = KitAnalyzer.Analyze(library.Root, location, library.FilesOf(location));

        Assert.Equal("fantasy hero eldric", kit.Title);
        Assert.True(kit.IsLooseFile);
        Assert.Single(kit.Parts);
        Assert.Equal("cinder/fantasy_hero_eldric.STL", Assert.Single(kit.Pictures).PictureOf);
    }

    private static Kit Analyze(TestLibrary library, string kitPath)
    {
        KitLocation location = LibraryLayout.Read(library.Root).KitFolders.Single(kit => kit.RelativePath == kitPath);
        return KitAnalyzer.Analyze(library.Root, location, library.FilesOf(location));
    }

    private static KitFile PictureNamed(Kit kit, string fileName)
    {
        return kit.Pictures.Single(picture => Path.GetFileName(picture.File.RelativePath) == fileName);
    }
}
