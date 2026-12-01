using System.Globalization;
using SprueGoblin.Core.Catalog;

namespace SprueGoblin.Core.Enrichment;

/// <summary>Where a suggested faction comes from.</summary>
public enum FactionSource
{
    /// <summary>A folder of the library: people sort their downloads by army.</summary>
    Folder,

    /// <summary>The AI named it while no list held it to one.</summary>
    Ai,
}

/// <param name="KitCount">How many kits are in that folder or have that answer.</param>
public sealed record FactionSuggestion(string Name, int KitCount, FactionSource Source);

/// <summary>Factions for the user's answer guide, so a list starts with a few ticks instead of typing.</summary>
public static class AnswerGuideSuggestions
{
    /// <summary>
    /// The library's collections and the factions the AI gave, without those the guide already lists, the ones
    /// with the most kits first. A name both sources give comes once, from the AI, which spells it as players do.
    /// </summary>
    public static IReadOnlyList<FactionSuggestion> Factions(
        IEnumerable<CollectionCount> collections,
        IEnumerable<TagCount> answeredFactions,
        AnswerGuide guide)
    {
        Dictionary<string, FactionSuggestion> suggestions = new(StringComparer.OrdinalIgnoreCase);
        foreach (CollectionCount collection in collections)
        {
            string name = FolderName(collection.Name);
            if (name.Length > 0)
            {
                suggestions[name] = new FactionSuggestion(name, collection.Count, FactionSource.Folder);
            }
        }

        foreach (TagCount faction in answeredFactions.Where(tag => tag.Kind == TagKind.Faction && tag.Name.Length > 0))
        {
            suggestions[faction.Name] = new FactionSuggestion(faction.Name, faction.Count, FactionSource.Ai);
        }

        return [.. suggestions.Values
            .Where(suggestion => !guide.IsFaction(suggestion.Name))
            .OrderByDescending(suggestion => suggestion.KitCount)
            .ThenBy(suggestion => suggestion.Name, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>A folder name as a faction would be written: "clockwork_legion" is "Clockwork Legion".</summary>
    public static string FolderName(string folder)
    {
        string[] words = folder.Split([' ', '_', '-'], StringSplitOptions.RemoveEmptyEntries);
        if (IsWrittenAsName(folder))
        {
            return string.Join(' ', words);
        }

        return string.Join(' ', words.Select(Capitalised));
    }

    /// <summary>
    /// Whether the user already wrote the folder name as a name, with spaces and capitals: "Heroes of the Vale"
    /// keeps its small "of" and "the" then.
    /// </summary>
    private static bool IsWrittenAsName(string folder)
    {
        return folder.Contains(' ') && folder.Any(char.IsUpper);
    }

    /// <summary>Lower-case words get a capital; "XL" or "McKay" are left as written.</summary>
    private static string Capitalised(string word)
    {
        bool isLowerCase = word.All(character => !char.IsUpper(character));
        return isLowerCase ? char.ToUpper(word[0], CultureInfo.InvariantCulture) + word[1..] : word;
    }
}
