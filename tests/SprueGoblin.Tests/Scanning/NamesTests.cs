using SprueGoblin.Core.Scanning;

namespace SprueGoblin.Tests.Scanning;

public sealed class NamesTests
{
    [Theory]
    [InlineData("Cinder+Lord+Party+&+his+sweet+ride", "Cinder Lord Party & his sweet ride")]
    [InlineData("Abyssal+Cinder+Spawn_stls", "Abyssal Cinder Spawn")]
    [InlineData("Cinder_Arch_Lord_Party_Content", "Cinder Arch Lord Party Content")]
    [InlineData("cinder-troop-soldier20240227-59-abcd1e", "cinder troop soldier")]
    [InlineData("pike-lords20211005-2015188-9k7qkn", "pike lords")]
    [InlineData("bloody-lesser-imp_bladeling", "bloody lesser imp bladeling")]
    [InlineData("Pike+Brothers+-+Pistol+and+Energy+Fist", "Pike Brothers - Pistol and Energy Fist")]
    [InlineData("Kiln_s+Skull+Hunting+Squad+(Exploded)", "Kiln's Skull Hunting Squad (Exploded)")]
    [InlineData("Rusty_robot_warrior_can_t_afford_a_battery", "Rusty robot warrior can't afford a battery")]
    [InlineData("Grimy+resilient+Hauler_scale to 80", "Grimy resilient Hauler scale to 80")]
    [InlineData("  Blue Imps  of Tempest ", "Blue Imps of Tempest")]
    [InlineData("fantasy_hero_eldric", "fantasy hero eldric")]
    [InlineData("Siege Engine Set - 9990123", "Siege Engine Set")]
    [InlineData("Siege_Engine_Set_-_9990123", "Siege Engine Set")]
    [InlineData("Watchtower - 2024", "Watchtower - 2024")]
    public void CleanTitle_MakesFolderNamesReadable(string name, string expected)
    {
        Assert.Equal(expected, KitNames.CleanTitle(name));
    }

    [Fact]
    public void CleanTitle_OfNothingButSeparators_KeepsTheName()
    {
        Assert.Equal("___", KitNames.CleanTitle("___"));
    }

    [Fact]
    public void CultsFolder_GivesSlugAndDownloadDate()
    {
        CultsFolderName? cults = KitNames.ParseCultsFolder("cinder-troop-soldier20240227-59-abcd1e");

        Assert.NotNull(cults);
        Assert.Equal("cinder-troop-soldier", cults.Slug);
        Assert.Equal(new DateOnly(2024, 2, 27), cults.DownloadedOn);
    }

    [Theory]
    [InlineData("Brass Behemoth")]
    [InlineData("cinder assault soldiers")]
    [InlineData("pike-lords20219999-1-abc")]
    public void CultsFolder_IsNotRecognisedInOtherNames(string name)
    {
        Assert.Null(KitNames.ParseCultsFolder(name));
    }

    [Theory]
    [InlineData("Lord of some rust by @makerScans", "makerScans")]
    [InlineData("A1_LEGS - By Zed", "Zed")]
    [InlineData("A1_L_ARM - By Zed (1)", "Zed")]
    [InlineData("Brass Behemoth", null)]
    [InlineData("Stand by me", null)]
    public void CreatorFromName_FindsBySuffixes(string name, string? expected)
    {
        Assert.Equal(expected, KitNames.CreatorFromName(name));
    }

    [Theory]
    [InlineData("Supported/BB1/BB1_Left Hoof Stand (Supported).stl", SupportStatus.Supported)]
    [InlineData("Unsupported/BB1_Body.stl", SupportStatus.Unsupported)]
    [InlineData("files/Big_Storm_Supported.zip", SupportStatus.Supported)]
    [InlineData("PreSupported/body.stl", SupportStatus.Presupported)]
    [InlineData("Pre-Supported/body.stl", SupportStatus.Presupported)]
    [InlineData("files/presupported_body.stl", SupportStatus.Presupported)]
    [InlineData("Supported/extras unsupported/body.stl", SupportStatus.Unsupported)]
    [InlineData("files/body_no_supports.stl", SupportStatus.Unsupported)]
    [InlineData("files/body with supports.stl", SupportStatus.Supported)]
    [InlineData("B_wing_sup.stl", SupportStatus.Unknown)]
    [InlineData("files/body.stl", SupportStatus.Unknown)]
    public void SupportStatus_ComesFromThePath(string pathInKit, SupportStatus expected)
    {
        Assert.Equal(expected, SupportStatuses.FromPath(pathInKit));
    }

    [Theory]
    [InlineData("Captain_Arm_L_fixed.stl", PartRole.Arm)]
    [InlineData("A1_L_ARM - By Zed (1).stl", PartRole.Arm)]
    [InlineData("Cannon_Arms.stl", PartRole.Arm)]
    [InlineData("A1_LEGS - By Zed.stl", PartRole.Leg)]
    [InlineData("BB1_Left_Hoof_Stand.stl", PartRole.Leg)]
    [InlineData("Captain_Head_fixed.stl", PartRole.Head)]
    [InlineData("helmet3.stl", PartRole.Head)]
    [InlineData("GB1_Body.stl", PartRole.Torso)]
    [InlineData("Torso_02.obj", PartRole.Torso)]
    [InlineData("Cannon_Backpack_fixed.stl", PartRole.Backpack)]
    [InlineData("Retro shoulder pads.stl", PartRole.Shoulder)]
    [InlineData("BB2 Wing Left.stl", PartRole.Wing)]
    [InlineData("BoltPistol.stl", PartRole.Weapon)]
    [InlineData("GB1_Weapon_Bell_1.stl", PartRole.Weapon)]
    [InlineData("tower_shield.3mf", PartRole.Shield)]
    [InlineData("base.stl", PartRole.Base)]
    [InlineData("Lord Moss.stl", PartRole.Unknown)]
    [InlineData("Pikeburst_Crawler_Final_Hull_fixed.stl", PartRole.Unknown)]
    public void PartRole_IsGuessedFromTheFileName(string fileName, PartRole expected)
    {
        Assert.Equal(expected, PartRoles.Guess(fileName));
    }

    [Fact]
    public void PreviewName_WithSizeAndKind_NamesItsPart()
    {
        PreviewName large = PreviewNames.Parse("large_preview_Captain_Arm_L_fixed.stl");
        PreviewName tiny = PreviewNames.Parse("tiny_thumb_Captain_Arm_L_fixed.stl");

        Assert.Equal("Captain_Arm_L_fixed", large.PartName);
        Assert.Equal(large.Key, tiny.Key);
        Assert.True(large.Rank > tiny.Rank);
    }

    [Fact]
    public void PreviewName_WithHash_IsAPictureOfTheWholeKit()
    {
        PreviewName featured = PreviewNames.Parse("0123456789abcdef0123456789abcdef_preview_featured.jpg");
        PreviewName small = PreviewNames.Parse("0123456789abcdef0123456789abcdef_thumb_small.jpg");
        PreviewName other = PreviewNames.Parse("aaaa1111bbbb2222cccc3333dddd4444_preview_featured.jpg");

        Assert.Null(featured.PartName);
        Assert.Equal(featured.Key, small.Key);
        Assert.NotEqual(featured.Key, other.Key);
        Assert.True(featured.Rank > small.Rank);
    }

    [Fact]
    public void PreviewName_Plain_MayBeNamedLikeItsPart()
    {
        PreviewName preview = PreviewNames.Parse("Captain_Body_fixed.png");

        Assert.Equal("Captain_Body_fixed", preview.PartName);
        Assert.Equal(0, preview.Rank);
    }

    [Fact]
    public void PreviewName_Sizes_RankFromSmallToLarge()
    {
        string[] sizes = ["tiny", "tinycard", "small", "card", "medium", "large"];

        int[] ranks = [.. sizes.Select(size => PreviewNames.Parse($"{size}_preview_body.stl").Rank)];

        Assert.Equal(ranks.Order(), ranks);
        Assert.Equal(ranks.Distinct().Count(), ranks.Length);
    }
}
