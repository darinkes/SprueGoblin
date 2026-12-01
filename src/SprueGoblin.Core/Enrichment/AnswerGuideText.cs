using System.Text;

namespace SprueGoblin.Core.Enrichment;

/// <summary>
/// The answer guide as a plain text file, easy to edit, keep and share:
/// <code>
/// [Factions]
/// Goblin Warband | GW, Gobbos
/// [Unit types]
/// Infantry
/// [Stands in for]
/// Brass Behemoth = Monster
/// *Walker = Vehicle
/// [Notes for the AI]
/// Free text, added to the question as it is.
/// </code>
/// Lines starting with "#" are comments, except in the notes. Without a [Unit types] section the default unit types
/// apply.
/// </summary>
public static class AnswerGuideText
{
    private const string FactionsSection = "[Factions]";
    private const string UnitTypesSection = "[Unit types]";
    private const string StandsInForSection = "[Stands in for]";
    private const string NotesSection = "[Notes for the AI]";

    public static AnswerGuide Parse(string text)
    {
        List<FactionEntry> factions = [];
        List<string>? unitTypes = null;
        Dictionary<string, string> proxyUnitTypes = new(StringComparer.OrdinalIgnoreCase);
        List<string> notes = [];
        string section = "";
        foreach (string rawLine in text.ReplaceLineEndings("\n").Split('\n'))
        {
            string line = rawLine.Trim();
            if (IsSectionHeader(line))
            {
                section = line;
                if (section.Equals(UnitTypesSection, StringComparison.OrdinalIgnoreCase))
                {
                    unitTypes ??= [];
                }

                continue;
            }

            if (section.Equals(NotesSection, StringComparison.OrdinalIgnoreCase))
            {
                notes.Add(rawLine.TrimEnd());
                continue;
            }

            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            if (section.Equals(FactionsSection, StringComparison.OrdinalIgnoreCase))
            {
                factions.Add(ReadFaction(line));
            }
            else if (section.Equals(UnitTypesSection, StringComparison.OrdinalIgnoreCase))
            {
                unitTypes!.Add(line);
            }
            else if (section.Equals(StandsInForSection, StringComparison.OrdinalIgnoreCase))
            {
                AddUnit(proxyUnitTypes, line);
            }
        }

        return new AnswerGuide(factions, unitTypes ?? [.. AnswerGuide.DefaultUnitTypes], proxyUnitTypes, string.Join('\n', notes).Trim('\n'));
    }

    public static string Format(AnswerGuide guide)
    {
        var text = new StringBuilder();
        text.Append("""
            # What SprueGoblin's AI chooses from and knows about your games. Lines starting with # are comments.
            # Factions: one per line, short names players write for it after a bar: Goblin Warband | GW, Gobbos
            # Stands in for: a unit and its unit type; * stands for any text: *Walker = Vehicle

            """);
        text.Append('\n').Append(FactionsSection).Append('\n');
        foreach (FactionEntry faction in guide.FactionEntries)
        {
            text.Append(faction.Name);
            if (faction.ShortNames.Count > 0)
            {
                text.Append(" | ").Append(string.Join(", ", faction.ShortNames));
            }

            text.Append('\n');
        }

        text.Append('\n').Append(UnitTypesSection).Append('\n');
        foreach (string unitType in guide.UnitTypes)
        {
            text.Append(unitType).Append('\n');
        }

        text.Append('\n').Append(StandsInForSection).Append('\n');
        foreach ((string unit, string unitType) in guide.ProxyUnitTypes)
        {
            text.Append(unit).Append(" = ").Append(unitType).Append('\n');
        }

        text.Append('\n').Append(NotesSection).Append('\n');
        if (guide.Notes.Length > 0)
        {
            text.Append(guide.Notes).Append('\n');
        }

        return text.ToString();
    }

    /// <summary>The user's guide; a guide without factions when there is no file yet.</summary>
    public static AnswerGuide Load(string path)
    {
        return File.Exists(path) ? Parse(File.ReadAllText(path)) : AnswerGuide.Empty;
    }

    /// <summary>Written to a temporary file first, so a crash never leaves half a guide.</summary>
    public static void Save(string path, AnswerGuide guide)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = path + ".tmp";
        File.WriteAllText(temporary, Format(guide));
        File.Move(temporary, path, overwrite: true);
    }

    private static bool IsSectionHeader(string line)
    {
        return line is [_, _, ..] && line[0] == '[' && line[^1] == ']';
    }

    private static FactionEntry ReadFaction(string line)
    {
        int bar = line.IndexOf('|', StringComparison.Ordinal);
        if (bar < 0)
        {
            return new FactionEntry(line, []);
        }

        string[] shortNames = line[(bar + 1)..].Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        return new FactionEntry(line[..bar].Trim(), shortNames);
    }

    private static void AddUnit(Dictionary<string, string> units, string line)
    {
        int equals = line.LastIndexOf('=');
        if (equals <= 0)
        {
            return;
        }

        string unit = line[..equals].Trim();
        string unitType = line[(equals + 1)..].Trim();
        if (unit.Length > 0 && unitType.Length > 0)
        {
            units[unit] = unitType;
        }
    }
}
