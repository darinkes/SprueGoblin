namespace SprueGoblin.Core.Enrichment;

/// <summary>A faction as the user lists it, with the short names players write for it ("GOB" for "Goblin Warband").</summary>
public sealed record FactionEntry(string Name, IReadOnlyList<string> ShortNames);

/// <summary>
/// What the AI is told about the user's games: the factions and unit types to choose from, the unit type of units
/// a kit may stand in for, and notes added to the question. It is the user's own, kept in the app data folder
/// (<see cref="AnswerGuideText"/>), because the names belong to the games' publishers and the app ships none.
/// </summary>
public sealed class AnswerGuide
{
    // A model may answer with a sentence; a filter value that long helps nobody.
    private const int MaximumFreeAnswer = 60;

    private readonly Dictionary<string, string> _proxyUnitTypes;

    public AnswerGuide(IReadOnlyList<FactionEntry> factions, IReadOnlyList<string> unitTypes, IReadOnlyDictionary<string, string> proxyUnitTypes, string notes)
    {
        FactionEntries = factions;
        UnitTypes = unitTypes;
        _proxyUnitTypes = new Dictionary<string, string>(proxyUnitTypes, StringComparer.OrdinalIgnoreCase);
        Notes = notes;
    }

    /// <summary>What a kit is, as the library's filters show it; generic words, so the app can ship them.</summary>
    public static IReadOnlyList<string> DefaultUnitTypes { get; } = ["Infantry", "Character", "Monster", "Vehicle", "Terrain", "Bits"];

    /// <summary>No factions, the default unit types, no units and no notes: what a new user starts with.</summary>
    public static AnswerGuide Empty { get; } = new([], DefaultUnitTypes, new Dictionary<string, string>(), "");

    public IReadOnlyList<FactionEntry> FactionEntries { get; }

    public IReadOnlyList<string> Factions => [.. FactionEntries.Select(entry => entry.Name)];

    /// <summary>Free text gave "Goblins", "Night Goblins" and "Goblin Warband" for one kind of kit; a list keeps a filter to one value.</summary>
    public bool HasFactionList => FactionEntries.Count > 0;

    public IReadOnlyList<string> UnitTypes { get; }

    /// <summary>Unit names, some with "*" for any text, and the unit type each of them is.</summary>
    public IReadOnlyDictionary<string, string> ProxyUnitTypes => _proxyUnitTypes;

    /// <summary>Added to the question as it is, e.g. which units belong to which faction.</summary>
    public string Notes { get; }

    /// <summary>
    /// The faction as written in the list, empty when the answer names none of them; without a list, the model's
    /// own word.
    /// </summary>
    public string Faction(string? answer)
    {
        return HasFactionList ? FromList(Factions, answer) : FreeAnswer(answer);
    }

    /// <summary>The unit type as written in the list; empty when the answer names none of them.</summary>
    public string UnitType(string? answer)
    {
        return UnitTypes.Count > 0 ? FromList(UnitTypes, answer) : FreeAnswer(answer);
    }

    /// <summary>Whether a text names one of the factions, also in the singular ("Free City").</summary>
    public bool IsFaction(string text)
    {
        string name = Singular(text);
        return name.Length > 0 && Factions.Any(faction => string.Equals(Singular(faction), name, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// The unit type of a unit the guide names, also in the plural ("Brass Behemoths"); null for any other unit,
    /// whose unit type the model's answer decides.
    /// </summary>
    public string? UnitTypeOfProxy(string proxy)
    {
        string name = proxy.Trim();
        if (name.Length == 0)
        {
            return null;
        }

        if (_proxyUnitTypes.TryGetValue(name, out string? unitType) || _proxyUnitTypes.TryGetValue(name + "s", out unitType)
            || (name.EndsWith('s') && _proxyUnitTypes.TryGetValue(name[..^1], out unitType)))
        {
            return unitType;
        }

        foreach ((string pattern, string patternType) in _proxyUnitTypes)
        {
            if (pattern.Contains('*') && Matches(pattern, name))
            {
                return patternType;
            }
        }

        return null;
    }

    /// <summary>
    /// The factions' short names a kit's names use, as whole words: "GOB" in "GOB_Archers". Named in the question for
    /// that kit only; a list of all of them made models see one faction everywhere. Two letters are matched in
    /// capitals only, since they are also ordinary words and bits of file names.
    /// </summary>
    public IReadOnlyList<(string ShortName, string Faction)> ShortNamesIn(IEnumerable<string?> texts)
    {
        HashSet<string> words = new(StringComparer.Ordinal);
        foreach (string text in texts.OfType<string>())
        {
            foreach (string word in text.Split(WordSeparators, StringSplitOptions.RemoveEmptyEntries))
            {
                words.Add(word);
            }
        }

        return [.. FactionEntries
            .SelectMany(entry => entry.ShortNames.Select(shortName => (ShortName: shortName, Faction: entry.Name)))
            .Where(entry => words.Any(word => IsShortName(word, entry.ShortName)))];
    }

    /// <summary>
    /// The guide with what the user's corrections taught: factions typed in by hand join a faction list (but start
    /// none), and a unit's corrected type counts where the guide names no type for that unit.
    /// </summary>
    public AnswerGuide WithCorrections(IEnumerable<string> factions, IEnumerable<(string Proxy, string UnitType)> proxyUnitTypes)
    {
        List<FactionEntry> entries = [.. FactionEntries];
        if (HasFactionList)
        {
            foreach (string faction in factions.Select(name => name.Trim()).Where(name => name.Length > 0))
            {
                if (!entries.Any(entry => string.Equals(entry.Name, faction, StringComparison.OrdinalIgnoreCase)))
                {
                    entries.Add(new FactionEntry(faction, []));
                }
            }
        }

        Dictionary<string, string> units = new(_proxyUnitTypes, StringComparer.OrdinalIgnoreCase);
        foreach ((string proxy, string unitType) in proxyUnitTypes)
        {
            units.TryAdd(proxy.Trim(), unitType);
        }

        return new AnswerGuide(entries, UnitTypes, units, Notes);
    }

    // Everything but letters splits words: "GOB_Archer01.stl" holds "GOB".
    private static char[] WordSeparators { get; } = [.. Enumerable.Range(0, 128).Select(code => (char)code).Where(character => !char.IsAsciiLetter(character))];

    private static bool IsShortName(string word, string shortName)
    {
        StringComparison comparison = shortName.Length <= 2 ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        return string.Equals(word, shortName, comparison);
    }

    /// <summary>"*" stands for any text, also none: "*Walker" matches "Steam Walker".</summary>
    private static bool Matches(string pattern, string name)
    {
        string[] pieces = pattern.Split('*');
        if (!name.StartsWith(pieces[0], StringComparison.OrdinalIgnoreCase) || !name.EndsWith(pieces[^1], StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        int position = pieces[0].Length;
        for (int index = 1; index < pieces.Length - 1; index++)
        {
            int found = name.IndexOf(pieces[index], position, StringComparison.OrdinalIgnoreCase);
            if (found < 0)
            {
                return false;
            }

            position = found + pieces[index].Length;
        }

        return position <= name.Length - pieces[^1].Length;
    }

    private static string Singular(string text)
    {
        string trimmed = text.Trim();
        return trimmed.EndsWith('s') ? trimmed[..^1] : trimmed;
    }

    private static string FreeAnswer(string? answer)
    {
        string trimmed = answer?.Trim() ?? "";
        return trimmed.Length <= MaximumFreeAnswer ? trimmed : "";
    }

    /// <summary>
    /// A server that ignores the schema may change the case or add spaces; anything else is no answer, because an
    /// odd name would only add a filter with one kit in it.
    /// </summary>
    private static string FromList(IReadOnlyList<string> list, string? answer)
    {
        string trimmed = answer?.Trim() ?? "";
        return list.FirstOrDefault(name => string.Equals(name, trimmed, StringComparison.OrdinalIgnoreCase)) ?? "";
    }
}
