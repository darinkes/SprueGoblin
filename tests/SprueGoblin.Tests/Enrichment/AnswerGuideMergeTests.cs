using SprueGoblin.Core.Enrichment;

namespace SprueGoblin.Tests.Enrichment;

public sealed class AnswerGuideMergeTests
{
    [Fact]
    public void ImportedFactions_AreAddedAfterTheUsersOwn()
    {
        var current = new AnswerGuideSections("Goblin Warband | GOB", "Infantry\nMonster", "Steam Walker = Vehicle", "Bases are 32 mm.");
        var imported = new AnswerGuideSections("Clockwork Legion\nFree Cities", "", "", "");

        (AnswerGuideSections merged, int added) = AnswerGuideText.Merge(current, imported);

        Assert.Equal(new AnswerGuideSections(
            "Goblin Warband | GOB\nClockwork Legion\nFree Cities",
            "Infantry\nMonster",
            "Steam Walker = Vehicle",
            "Bases are 32 mm."), merged);
        Assert.Equal(2, added);
    }

    [Fact]
    public void AnEntryTheUserHasAlready_KeepsTheUsersLine()
    {
        var current = new AnswerGuideSections("Goblin Warband | GOB, Gobbos", "Infantry", "Steam Walker = Vehicle", "");
        var imported = new AnswerGuideSections(
            "goblin warband\nClockwork Legion | CL\nClockwork Legion",
            "infantry\nCavalry",
            "Steam Walker = Monster",
            "");

        (AnswerGuideSections merged, int added) = AnswerGuideText.Merge(current, imported);

        Assert.Equal("Goblin Warband | GOB, Gobbos\nClockwork Legion | CL", merged.Factions);
        Assert.Equal("Infantry\nCavalry", merged.UnitTypes);
        Assert.Equal("Steam Walker = Vehicle", merged.Units);
        Assert.Equal(2, added);
    }

    [Fact]
    public void Comments_ComeAlong_ButAreNotCounted_AndBlankLinesAreLeftOut()
    {
        var current = new AnswerGuideSections("", "", "", "");
        var imported = new AnswerGuideSections("Clockwork Legion\n\n# Older armies\nFree Cities", "", "", "");

        (AnswerGuideSections merged, int added) = AnswerGuideText.Merge(current, imported);

        Assert.Equal("Clockwork Legion\n# Older armies\nFree Cities", merged.Factions);
        Assert.Equal(2, added);
    }

    [Fact]
    public void TheUsersOwnLines_StayAsWritten_BlankLinesIncluded()
    {
        var current = new AnswerGuideSections("Goblin Warband", "", "", "Bases are 32 mm.\n\nPaint the moss green.");
        var imported = new AnswerGuideSections("Clockwork Legion", "", "", "Banners count as bits.");

        (AnswerGuideSections merged, _) = AnswerGuideText.Merge(current, imported);

        Assert.Equal("Bases are 32 mm.\n\nPaint the moss green.\nBanners count as bits.", merged.Notes);
    }

    [Fact]
    public void AFileWithNothingNew_ChangesNothing()
    {
        var current = new AnswerGuideSections("Goblin Warband\n\nClockwork Legion", "", "", "Bases are 32 mm.\n\nMore notes.");
        var imported = new AnswerGuideSections("# Older armies\nClockwork Legion", "", "", "");

        (AnswerGuideSections merged, int added) = AnswerGuideText.Merge(current, imported);

        Assert.Equal(current, merged);
        Assert.Equal(0, added);
    }

    [Fact]
    public void Notes_AreComparedAsWholeLines()
    {
        var current = new AnswerGuideSections("", "", "", "Bases are 32 mm.");
        var imported = new AnswerGuideSections("", "", "", "Bases are 32 mm.\nA banner = a command part.");

        (AnswerGuideSections merged, int added) = AnswerGuideText.Merge(current, imported);

        Assert.Equal("Bases are 32 mm.\nA banner = a command part.", merged.Notes);
        Assert.Equal(1, added);
    }
}
