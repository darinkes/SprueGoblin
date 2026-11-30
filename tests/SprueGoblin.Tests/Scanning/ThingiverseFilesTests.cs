using SprueGoblin.Core.Scanning;

namespace SprueGoblin.Tests.Scanning;

/// <summary>The samples are the shapes found in the maintainer's library, shortened.</summary>
public sealed class ThingiverseFilesTests
{
    private const string AsciiArtReadme = """
                           .:                     :,
        ,:::::::: ::`      :::                   :::
           ,::    :::::::  ::, :::::::  `:::::::.,:: :::  ::: .::::::  ::::: ::::::  .::::::


        http://www.thingiverse.com/thing:1000004
        Cinder Arch Lord Party Content by maker_j is licensed under the Creative Commons - Attribution - Non-Commercial - Share Alike license.
        http://creativecommons.org/licenses/by-nc-sa/3.0/

        # Summary

        A powerful HQ choice for the Cinder warriors

        Update 5/14/2019: fixed the gaps in the plasma pistol

        # Print Settings

        Rafts: No
        """;

    private const string AsciiArtLicense = """
        Cinder Arch Lord Party Content (http://www.thingiverse.com/thing:1000004) by maker_j is licensed under the Creative Commons - Attribution - Non-Commercial - Share Alike license.
        http://creativecommons.org/licenses/by-nc-sa/3.0/
        """;

    private const string AttributionCard = """
        <div id="tagback"><div class="tag">
                <h1>Bogbloats by maker_n</h1>
                <h2>Published on November 30, 2017</h2>
                <h3>www.thingiverse.com/thing:1000005</h3>
        </div></div>
        """;

    [Fact]
    public void AsciiArtReadme_GivesEverything()
    {
        SourceInfo info = ThingiverseFiles.Read(AsciiArtReadme, AsciiArtLicense, attributionCard: null);

        Assert.Equal("Thingiverse", info.Site);
        Assert.Equal("https://www.thingiverse.com/thing:1000004", info.Url);
        Assert.Equal("Cinder Arch Lord Party Content", info.Title);
        Assert.Equal("maker_j", info.Creator);
        Assert.Equal("CC BY-NC-SA", info.License);
        Assert.Equal("A powerful HQ choice for the Cinder warriors\n\nUpdate 5/14/2019: fixed the gaps in the plasma pistol", info.Description);
    }

    [Fact]
    public void OneLineReadme_GivesTitleCreatorAndUrl()
    {
        string readme = "Rusty Robot Bodies by MakerMoss on Thingiverse: https://www.thingiverse.com/thing:1000002";
        string license = "This thing was created by Thingiverse user MakerMoss, and is licensed under cc-nc-sa.";

        SourceInfo info = ThingiverseFiles.Read(readme, license, attributionCard: null);

        Assert.Equal("Rusty Robot Bodies", info.Title);
        Assert.Equal("MakerMoss", info.Creator);
        Assert.Equal("https://www.thingiverse.com/thing:1000002", info.Url);
        Assert.Equal("CC BY-NC-SA", info.License);
        Assert.Null(info.Description);
    }

    [Fact]
    public void GoFormattingGarbage_IsCleanedUp()
    {
        string readme = "{nettle walker %!s(bool=true)} by {maker_jj %!s(bool=true)} on Thingiverse: https://www.thingiverse.com/thing:1000003";
        string license = "This thing was created by Thingiverse user {maker_jj %!s(bool=true)}, and is licensed under cc.";

        SourceInfo info = ThingiverseFiles.Read(readme, license, attributionCard: null);

        Assert.Equal("nettle walker", info.Title);
        Assert.Equal("maker_jj", info.Creator);
        Assert.Equal("CC BY", info.License);
    }

    [Fact]
    public void CreatorReadme_JoinsTheNameParts()
    {
        string readme = "Creator: {David true} {Ironbolt true}";
        string license = "Liscened to {David true} {Ironbolt true} \n License: cc-sa";

        SourceInfo info = ThingiverseFiles.Read(readme, license, attributionCard: null);

        Assert.Equal("David Ironbolt", info.Creator);
        Assert.Equal("CC BY-SA", info.License);
        Assert.Null(info.Site);
        Assert.Null(info.Url);
    }

    [Fact]
    public void CreatorReadme_WithAnEmptyPart_DropsIt()
    {
        SourceInfo info = ThingiverseFiles.Read("Creator: {Aiden true} { true}", "Liscened to {Aiden true} { true} \n License: cc", attributionCard: null);

        Assert.Equal("Aiden", info.Creator);
    }

    [Fact]
    public void EmptyCreatorReadme_GivesNothing()
    {
        SourceInfo info = ThingiverseFiles.Read("Creator:  ", "Liscened to   \n License: ", attributionCard: null);

        Assert.Null(info.Creator);
        Assert.Null(info.License);
    }

    [Fact]
    public void AttributionCard_GivesThePublishDate()
    {
        SourceInfo info = ThingiverseFiles.Read(readme: null, license: null, AttributionCard);

        Assert.Equal(new DateOnly(2017, 11, 30), info.PublishedOn);
        Assert.Equal("Bogbloats", info.Title);
        Assert.Equal("maker_n", info.Creator);
        Assert.Equal("https://www.thingiverse.com/thing:1000005", info.Url);
    }

    [Theory]
    [InlineData("cc", "CC BY")]
    [InlineData("cc-sa", "CC BY-SA")]
    [InlineData("cc-nd", "CC BY-ND")]
    [InlineData("cc-nc", "CC BY-NC")]
    [InlineData("cc-nc-sa", "CC BY-NC-SA")]
    [InlineData("cc-nc-nd", "CC BY-NC-ND")]
    [InlineData("pd0", "CC0")]
    [InlineData("gpl", "GPL")]
    [InlineData("Creative Commons - Attribution", "CC BY")]
    [InlineData("Creative Commons - Attribution - Share Alike", "CC BY-SA")]
    [InlineData("Creative Commons - Attribution - Non-Commercial - No Derivatives", "CC BY-NC-ND")]
    [InlineData("Creative Commons - Public Domain Dedication", "CC0")]
    [InlineData("Some Custom License", "Some Custom License")]
    public void License_IsShortened(string license, string expected)
    {
        Assert.Equal(expected, ThingiverseFiles.ShortLicense(license));
    }

    [Fact]
    public void NoFiles_GiveNothing()
    {
        SourceInfo info = ThingiverseFiles.Read(null, null, null);

        Assert.Equal(new SourceInfo(), info);
    }
}
