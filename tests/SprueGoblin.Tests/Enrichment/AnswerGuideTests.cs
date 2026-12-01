using SprueGoblin.Core.Enrichment;

namespace SprueGoblin.Tests.Enrichment;

public sealed class AnswerGuideTests
{
    private const string GuideText = """
        # Lines starting with # are comments.
        [Factions]
        Goblin Warband | GOB, Gobbos
        Clockwork Legion
        Free Cities | FC

        [Unit types]
        Infantry
        Monster
        Vehicle
        Bits

        [Stands in for]
        Brass Behemoth = Monster
        *Walker = Vehicle
        Mire Hag* = Monster

        [Notes for the AI]
        Goblins of the moon tribes belong to the Goblin Warband.
        # Kept: inside the notes a hash is text.
        """;

    [Fact]
    public void Parse_ReadsEverySection()
    {
        AnswerGuide guide = AnswerGuideText.Parse(GuideText);

        Assert.Equal(["Goblin Warband", "Clockwork Legion", "Free Cities"], guide.Factions);
        Assert.Equal(["GOB", "Gobbos"], guide.FactionEntries[0].ShortNames);
        Assert.Equal(["Infantry", "Monster", "Vehicle", "Bits"], guide.UnitTypes);
        Assert.Equal("Monster", guide.ProxyUnitTypes["Brass Behemoth"]);
        Assert.Equal("Goblins of the moon tribes belong to the Goblin Warband.\n# Kept: inside the notes a hash is text.", guide.Notes);
    }

    [Fact]
    public void Format_ThenParse_GivesTheSameGuide()
    {
        AnswerGuide guide = AnswerGuideText.Parse(GuideText);

        AnswerGuide again = AnswerGuideText.Parse(AnswerGuideText.Format(guide));

        Assert.Equal(guide.Factions, again.Factions);
        Assert.Equal(guide.FactionEntries[0].ShortNames, again.FactionEntries[0].ShortNames);
        Assert.Equal(guide.UnitTypes, again.UnitTypes);
        Assert.Equal(guide.ProxyUnitTypes, again.ProxyUnitTypes);
        Assert.Equal(guide.Notes, again.Notes);
    }

    [Fact]
    public void Split_GivesEachSectionsLines_AndJoinPutsThemBack()
    {
        // The settings page edits one section at a time; the user's comments stay where they wrote them.
        AnswerGuideSections sections = AnswerGuideText.Split(GuideText);

        Assert.Equal("Goblin Warband | GOB, Gobbos\nClockwork Legion\nFree Cities | FC", sections.Factions);
        Assert.Equal("Infantry\nMonster\nVehicle\nBits", sections.UnitTypes);
        Assert.Equal("Brass Behemoth = Monster\n*Walker = Vehicle\nMire Hag* = Monster", sections.Units);
        Assert.StartsWith("Goblins of the moon tribes", sections.Notes, StringComparison.Ordinal);

        AnswerGuide again = AnswerGuideText.Parse(AnswerGuideText.Join(sections with { Factions = sections.Factions + "\n# A comment\nLizard Kings" }));

        Assert.Equal(["Goblin Warband", "Clockwork Legion", "Free Cities", "Lizard Kings"], again.Factions);
        Assert.Equal(["Infantry", "Monster", "Vehicle", "Bits"], again.UnitTypes);
        Assert.Equal(3, again.ProxyUnitTypes.Count);
    }

    [Fact]
    public void AnEmptyUnitTypeSection_MeansTheDefaultOnes()
    {
        Assert.Equal(AnswerGuide.DefaultUnitTypes, AnswerGuideText.Parse("[Unit types]\n\n[Factions]\nGoblin Warband").UnitTypes);
    }

    [Fact]
    public void AnEmptyFile_HasNoFactions_AndTheDefaultUnitTypes()
    {
        AnswerGuide guide = AnswerGuideText.Parse("");

        Assert.Empty(guide.Factions);
        Assert.Equal(AnswerGuide.DefaultUnitTypes, guide.UnitTypes);
        Assert.Empty(guide.ProxyUnitTypes);
        Assert.Equal("", guide.Notes);
    }

    [Theory]
    [InlineData("clockwork legion", "Clockwork Legion")]
    [InlineData("  Free Cities ", "Free Cities")]
    [InlineData("Lizard Kings", "")]
    public void Faction_WithAList_IsOneOfIt(string answer, string expected)
    {
        Assert.Equal(expected, AnswerGuideText.Parse(GuideText).Faction(answer));
    }

    [Fact]
    public void Faction_WithoutAList_IsTheModelsOwnWord()
    {
        // Without a list the filter still works, with the model's names.
        Assert.Equal("Lizard Kings", AnswerGuide.Empty.Faction(" Lizard Kings "));
    }

    [Theory]
    [InlineData("Clockwork Legion", true)]
    [InlineData("Clockwork Legions", true)]
    [InlineData("Brass Behemoth", false)]
    [InlineData("", false)]
    public void IsFaction_AlsoInTheSingular(string text, bool expected)
    {
        Assert.Equal(expected, AnswerGuideText.Parse(GuideText).IsFaction(text));
    }

    [Theory]
    [InlineData("Brass Behemoth", "Monster")]
    [InlineData("brass behemoths", "Monster")]
    [InlineData("Steam Walker", "Vehicle")]
    [InlineData("Mire Hag on Toad", "Monster")]
    [InlineData("Goblin Archers", null)]
    [InlineData("", null)]
    public void UnitTypeOfProxy_KnowsTheListedUnits(string proxy, string? expected)
    {
        Assert.Equal(expected, AnswerGuideText.Parse(GuideText).UnitTypeOfProxy(proxy));
    }

    [Fact]
    public void ShortNamesIn_FindsWholeWords_AndTwoLettersOnlyInCapitals()
    {
        AnswerGuide guide = AnswerGuideText.Parse(GuideText);

        Assert.Equal([("FC", "Free Cities")], guide.ShortNamesIn(["FC_Spearmen", "gobbos"]).Where(entry => entry.ShortName == "FC"));
        Assert.Contains(("Gobbos", "Goblin Warband"), guide.ShortNamesIn(["gobbos raiders"]));
        Assert.Empty(guide.ShortNamesIn(["fc spearmen", "gwen"]));
    }

    [Fact]
    public void WithCorrections_AddsTheUsersFactions_AndTheirUnitTypes()
    {
        AnswerGuide guide = AnswerGuideText.Parse(GuideText);

        AnswerGuide learned = guide.WithCorrections(
            factions: ["Lizard Kings", "clockwork legion"],
            proxyUnitTypes: [("Iron Golem", "Monster"), ("Brass Behemoth", "Vehicle")]);

        Assert.Equal(["Goblin Warband", "Clockwork Legion", "Free Cities", "Lizard Kings"], learned.Factions);
        Assert.Equal("Monster", learned.UnitTypeOfProxy("Iron Golem"));
        // What the user wrote into the guide wins over a single correction.
        Assert.Equal("Monster", learned.UnitTypeOfProxy("Brass Behemoth"));
    }

    [Fact]
    public void WithCorrections_WithoutAFactionList_StartsNone()
    {
        // A list of the two factions the user happened to correct would hold the model to those two.
        AnswerGuide learned = AnswerGuide.Empty.WithCorrections(factions: ["Lizard Kings"], proxyUnitTypes: []);

        Assert.Empty(learned.Factions);
    }
}
