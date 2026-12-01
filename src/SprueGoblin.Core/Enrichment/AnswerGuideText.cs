using System.Text;

namespace SprueGoblin.Core.Enrichment;

/// <summary>The lines of each section of an answer guide file, as the user wrote them, comments included.</summary>
public sealed record AnswerGuideSections(string Factions, string UnitTypes, string Units, string Notes);

/// <summary>
/// The answer guide as a plain text file, easy to edit, keep and share:
/// <code>
/// [Factions]
/// Goblin Warband | GOB, Gobbos
/// [Unit types]
/// Infantry
/// [Stands in for]
/// Brass Behemoth = Monster
/// *Walker = Vehicle
/// [Notes for the AI]
/// Free text, added to the question as it is.
/// </code>
/// Lines starting with "#" are comments, except in the notes. Without unit types the default ones apply.
/// </summary>
public static class AnswerGuideText
{
    private const string FactionsSection = "[Factions]";
    private const string UnitTypesSection = "[Unit types]";
    private const string StandsInForSection = "[Stands in for]";
    private const string NotesSection = "[Notes for the AI]";

    private const string Header = """
        # What SprueGoblin's AI chooses from and knows about your games. Lines starting with # are comments.
        # Factions: one per line, short names players write for it after a bar: Goblin Warband | GOB, Gobbos
        # Stands in for: a unit and its unit type; * stands for any text: *Walker = Vehicle
        """;

    public static AnswerGuide Parse(string text)
    {
        AnswerGuideSections sections = Split(text);
        List<FactionEntry> factions = [.. Entries(sections.Factions).Select(ReadFaction)];
        List<string> unitTypes = [.. Entries(sections.UnitTypes)];
        Dictionary<string, string> proxyUnitTypes = new(StringComparer.OrdinalIgnoreCase);
        foreach (string line in Entries(sections.Units))
        {
            AddUnit(proxyUnitTypes, line);
        }

        IReadOnlyList<string> types = unitTypes.Count > 0 ? unitTypes : AnswerGuide.DefaultUnitTypes;
        return new AnswerGuide(factions, types, proxyUnitTypes, sections.Notes);
    }

    /// <summary>Each section's lines; what stands before the first section and in unknown ones is left out.</summary>
    public static AnswerGuideSections Split(string text)
    {
        Dictionary<string, List<string>> lines = new(StringComparer.OrdinalIgnoreCase)
        {
            [FactionsSection] = [],
            [UnitTypesSection] = [],
            [StandsInForSection] = [],
            [NotesSection] = [],
        };
        List<string>? current = null;
        foreach (string rawLine in text.ReplaceLineEndings("\n").Split('\n'))
        {
            string line = rawLine.Trim();
            if (IsSectionHeader(line))
            {
                current = lines.GetValueOrDefault(line);
                continue;
            }

            current?.Add(rawLine.TrimEnd());
        }

        return new AnswerGuideSections(
            Section(lines[FactionsSection]),
            Section(lines[UnitTypesSection]),
            Section(lines[StandsInForSection]),
            Section(lines[NotesSection]));
    }

    /// <summary>The whole file from its sections, with a few lines at the top that explain it.</summary>
    public static string Join(AnswerGuideSections sections)
    {
        var text = new StringBuilder();
        text.Append(Header).Append("\n\n");
        AppendSection(text, FactionsSection, sections.Factions);
        AppendSection(text, UnitTypesSection, sections.UnitTypes);
        AppendSection(text, StandsInForSection, sections.Units);
        AppendSection(text, NotesSection, sections.Notes);
        return text.ToString();
    }

    /// <summary>
    /// Adds an imported guide to the user's: its lines go after the user's own, and an entry the user has already
    /// (the same name before "|" or "=") keeps the user's line. Returns how many entries were new; comments come
    /// along without counting.
    /// </summary>
    public static (AnswerGuideSections Merged, int Added) Merge(AnswerGuideSections current, AnswerGuideSections imported)
    {
        int added = 0;
        string factions = MergeSection(current.Factions, imported.Factions, EntryName, ref added);
        string unitTypes = MergeSection(current.UnitTypes, imported.UnitTypes, EntryName, ref added);
        string units = MergeSection(current.Units, imported.Units, EntryName, ref added);
        string notes = MergeSection(current.Notes, imported.Notes, line => line, ref added);

        // Comments alone are no reason to touch the user's guide.
        if (added == 0)
        {
            return (current, 0);
        }

        return (new AnswerGuideSections(factions, unitTypes, units, notes), added);
    }

    public static string Format(AnswerGuide guide)
    {
        IEnumerable<string> factions = guide.FactionEntries.Select(faction =>
            faction.ShortNames.Count > 0 ? $"{faction.Name} | {string.Join(", ", faction.ShortNames)}" : faction.Name);
        IEnumerable<string> units = guide.ProxyUnitTypes.Select(unit => $"{unit.Key} = {unit.Value}");
        return Join(new AnswerGuideSections(
            string.Join('\n', factions),
            string.Join('\n', guide.UnitTypes),
            string.Join('\n', units),
            guide.Notes));
    }

    /// <summary>The user's guide; a guide without factions when there is no file yet.</summary>
    public static AnswerGuide Load(string path)
    {
        return File.Exists(path) ? Parse(File.ReadAllText(path)) : AnswerGuide.Empty;
    }

    public static void Save(string path, AnswerGuide guide)
    {
        Save(path, Format(guide));
    }

    /// <summary>Written to a temporary file first, so a crash never leaves half a guide.</summary>
    public static void Save(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = path + ".tmp";
        File.WriteAllText(temporary, text);
        File.Move(temporary, path, overwrite: true);
    }

    /// <summary>The user's text as they wrote it, blank lines and all, with the imported lines that are new after it.</summary>
    private static string MergeSection(string current, string imported, Func<string, string> keyOf, ref int added)
    {
        HashSet<string> keys = new(NonBlankLines(current).Select(keyOf), StringComparer.OrdinalIgnoreCase);
        List<string> newLines = [];
        foreach (string line in NonBlankLines(imported))
        {
            if (!keys.Add(keyOf(line)))
            {
                continue;
            }

            newLines.Add(line);
            if (!line.StartsWith('#'))
            {
                added++;
            }
        }

        if (newLines.Count == 0)
        {
            return current;
        }

        string kept = current.TrimEnd();
        string appended = string.Join('\n', newLines);
        return kept.Length == 0 ? appended : $"{kept}\n{appended}";
    }

    private static IEnumerable<string> NonBlankLines(string section)
    {
        return section.Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0);
    }

    /// <summary>What names an entry: "Clockwork Legion" in "Clockwork Legion | CL", "Steam Walker" in "Steam Walker = Vehicle".</summary>
    private static string EntryName(string line)
    {
        if (line.StartsWith('#'))
        {
            return line;
        }

        int end = line.IndexOfAny(['|', '=']);
        return (end < 0 ? line : line[..end]).Trim();
    }

    private static bool IsSectionHeader(string line)
    {
        return line is [_, _, ..] && line[0] == '[' && line[^1] == ']';
    }

    /// <summary>A section's text without the blank lines around it.</summary>
    private static string Section(List<string> lines)
    {
        return string.Join('\n', lines).Trim('\n');
    }

    /// <summary>The section's entries: its lines without blank ones and comments.</summary>
    private static IEnumerable<string> Entries(string section)
    {
        return section.Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0 && !line.StartsWith('#'));
    }

    private static void AppendSection(StringBuilder text, string header, string lines)
    {
        text.Append(header).Append('\n');
        if (lines.Trim().Length > 0)
        {
            text.Append(lines.Trim('\n')).Append('\n');
        }

        text.Append('\n');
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
