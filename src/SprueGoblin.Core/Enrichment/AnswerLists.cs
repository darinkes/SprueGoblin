namespace SprueGoblin.Core.Enrichment;

/// <summary>
/// The names a model may give as faction and unit type. Free text gave "Kiln", "Cinder" and "Cinder Devils (Kiln)"
/// for the same kind of kit, which splits a filter three ways; a fixed list keeps it to one.
/// </summary>
public static class AnswerLists
{
    /// <summary>
    /// The armies of fantasy and sci-fi wargames, as named on the data sheets. Devils are listed per god,
    /// because a devil army of one god is how players collect and look for them.
    /// </summary>
    public static IReadOnlyList<string> Factions { get; } =
    [
        // a sci-fi wargame: Imperium.
        "Star Knights",
        "Crimson Wings",
        "Grim Wings",
        "Frost Hounds",
        "Iron Pilgrims",
        "Night Watch",
        "Silver Wardens",
        "Golden Guard",
        "Sisters of the Flame",
        "Cog Priests",
        "Line Regiments",
        "Crown Walkers",
        "Crown Agents",

        // a sci-fi wargame: Cinder.
        "Cinder Legion",
        "Dusk Guard",
        "Tower Sons",
        "Blood Reavers",
        "Silk Revelers",
        "Cinder Devils",
        "Cinder Devils (Kiln)",
        "Cinder Devils (Nettle)",
        "Cinder Devils (Tempest)",
        "Cinder Devils (Silk)",
        "Cinder Walkers",

        // a sci-fi wargame: Xenos.
        "Starborn",
        "Shadowborn",
        "Tomb Legions",
        "Orcs",
        "Tide Empire",
        "Hive Swarm",
        "Hidden Brood",
        "Deep Leagues",

        // a fantasy wargame: Order.
        "Storm Guard",
        "Cities of the Sun",
        "Lightborn Lords",
        "Deep Tides",
        "Daughters of the Blade",
        "Wildwood",
        "Sky Merchants",
        "Fire Delvers",
        "Star Lizards",

        // a fantasy wargame: Cinder. Devils belong to the Cinder Devils above.
        "Dark Thralls",
        "Blades of Kiln",
        "Grubkin of Nettle",
        "Disciples of Tempest",
        "Revelers of Silk",
        "Ratfolk",
        "Beasts of Cinder",

        // a fantasy wargame: Death.
        "Grave Lords",
        "Night Wraiths",
        "Bone Legions",
        "Ghoul Courts",

        // a fantasy wargame: Destruction.
        "Orc Clans",
        "Gloom Goblins",
        "Sons of the Giant",
        "Ogre Tribes",
    ];

    /// <summary>What a kit is, as the library's filters show it.</summary>
    public static IReadOnlyList<string> UnitTypes { get; } = ["Infantry", "Character", "Monster", "Vehicle", "Terrain", "Bits"];

    /// <summary>The faction as written in the list; empty when the answer names none of them.</summary>
    public static string Faction(string? answer)
    {
        return FromList(Factions, answer);
    }

    /// <summary>The unit type as written in the list; empty when the answer names none of them.</summary>
    public static string UnitType(string? answer)
    {
        return FromList(UnitTypes, answer);
    }

    /// <summary>Whether a text names one of the factions, also in the singular ("Cinder Legionnaire").</summary>
    public static bool IsFaction(string text)
    {
        string name = Singular(text);
        return name.Length > 0 && Factions.Any(faction => string.Equals(Singular(faction), name, StringComparison.OrdinalIgnoreCase));
    }

    private static string Singular(string text)
    {
        string trimmed = text.Trim();
        return trimmed.EndsWith('s') ? trimmed[..^1] : trimmed;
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
