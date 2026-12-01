using SprueGoblin.Core.Catalog;
using SprueGoblin.Core.Enrichment;

namespace SprueGoblin.Tests.Enrichment;

public sealed class AnswerGuideSuggestionsTests
{
    [Fact]
    public void Factions_ComeFromFolderNames_AndTheAisOwnAnswers_MostKitsFirst()
    {
        AnswerGuide guide = AnswerGuideText.Parse("[Factions]\nGoblin Warband\n");

        IReadOnlyList<FactionSuggestion> suggestions = AnswerGuideSuggestions.Factions(
            collections: [new CollectionCount("clockwork_legion", 12), new CollectionCount("goblin-warband", 30), new CollectionCount("Free Cities", 3)],
            answeredFactions: [new TagCount(TagKind.Faction, "Lizard Kings", 7), new TagCount(TagKind.Faction, "Goblin Warband", 30)],
            guide);

        Assert.Equal(
            [("Clockwork Legion", 12, FactionSource.Folder), ("Lizard Kings", 7, FactionSource.Ai), ("Free Cities", 3, FactionSource.Folder)],
            suggestions.Select(suggestion => (suggestion.Name, suggestion.KitCount, suggestion.Source)));
    }

    [Fact]
    public void Factions_NameEachOnlyOnce()
    {
        IReadOnlyList<FactionSuggestion> suggestions = AnswerGuideSuggestions.Factions(
            collections: [new CollectionCount("lizard_kings", 4)],
            answeredFactions: [new TagCount(TagKind.Faction, "Lizard Kings", 7)],
            AnswerGuide.Empty);

        Assert.Equal(("Lizard Kings", 7), (Assert.Single(suggestions).Name, suggestions[0].KitCount));
    }

    [Theory]
    [InlineData("clockwork_legion", "Clockwork Legion")]
    [InlineData("goblin-warband", "Goblin Warband")]
    [InlineData("Free  Cities", "Free Cities")]
    [InlineData("the_XL_bits", "The XL Bits")]
    [InlineData("Heroes of the Vale", "Heroes of the Vale")]
    [InlineData("Treasure and Trinkets", "Treasure and Trinkets")]
    [InlineData("heroes of the vale", "Heroes Of The Vale")]
    public void FolderName_ReadsLikeAName(string folder, string expected)
    {
        Assert.Equal(expected, AnswerGuideSuggestions.FolderName(folder));
    }
}
