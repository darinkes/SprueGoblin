using System.Text.RegularExpressions;

namespace SprueGoblin.Core.Scanning;

/// <summary>What a part of a kit is, as far as its file name tells. The Claude enrichment can refine it.</summary>
public enum PartRole
{
    Unknown,
    Head,
    Torso,
    Arm,
    Leg,
    Backpack,
    Shoulder,
    Wing,
    Shield,
    Weapon,
    Base,

    /// <summary>A complete miniature in one file; only the enrichment tells, names rarely do.</summary>
    Model,
}

public static partial class PartRoles
{
    // Checked in this order. Weapons come late, because an arm holding an autocannon is still an arm, and the
    // base comes last, because "Lord_with_axe_on_base" is more than a base.
    private static readonly (PartRole Role, string[] Words)[] s_vocabulary =
    [
        (PartRole.Head, ["head", "helmet", "helm", "face"]),
        (PartRole.Torso, ["torso", "body", "chest"]),
        (PartRole.Arm, ["arm", "hand", "fist"]),
        (PartRole.Leg, ["leg", "foot", "feet", "hoof", "hooves"]),
        (PartRole.Backpack, ["backpack", "jetpack", "jumppack"]),
        (PartRole.Shoulder, ["shoulder", "shoulderpad", "pauldron"]),
        (PartRole.Wing, ["wing"]),
        (PartRole.Shield, ["shield"]),
        (PartRole.Weapon,
        [
            "weapon", "gun", "sword", "axe", "axe", "saw sword", "chainblade", "blade", "pistol", "blade",
            "boltgun", "rifle", "flamer", "cannon", "autocannon", "lascannon", "plasma", "heat", "spear", "hammer",
            "mace", "whip", "staff", "glaive", "halberd", "scythe", "launcher",
        ]),
        (PartRole.Base, ["base"]),
    ];

    public static PartRole Guess(string fileName)
    {
        HashSet<string> words = Words(Path.GetFileNameWithoutExtension(fileName));
        foreach ((PartRole role, string[] vocabulary) in s_vocabulary)
        {
            if (vocabulary.Any(words.Contains))
            {
                return role;
            }
        }

        return PartRole.Unknown;
    }

    /// <summary>
    /// Splits "A1_L_ARM - By Zed" or "BoltPistol" into lower-case words without digits and drops a plural "s",
    /// so "arms", "Arm" and "ARM2" all give "arm".
    /// </summary>
    private static HashSet<string> Words(string name)
    {
        HashSet<string> words = [];
        foreach (Match match in Word().Matches(name))
        {
            string word = match.Value.ToLowerInvariant();
            words.Add(word);
            if (word.Length > 3 && word.EndsWith('s'))
            {
                words.Add(word[..^1]);
            }
        }

        return words;
    }

    // An upper-case run not followed by lower case ("ARM", "BT"), or a word that may start upper case ("Bolt").
    [GeneratedRegex(@"[A-Z]+(?![a-z])|[A-Z]?[a-z]+")]
    private static partial Regex Word();
}
