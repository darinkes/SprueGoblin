namespace SprueGoblin.Core.Catalog;

/// <summary>Where a tag comes from; the library lists and colours tags by kind.</summary>
public enum TagKind
{
    /// <summary>Whether the AI has described the kit, or has it in its queue: <see cref="KitTags.Described"/> and others.</summary>
    Status,
    Faction,
    UnitType,

    /// <summary>A search word the AI gave the kit, in lower case.</summary>
    AiTag,

    /// <summary>A tag the user gave the kit.</summary>
    UserTag,

    /// <summary><see cref="KitTags.Stl"/>, <see cref="KitTags.Obj"/> or <see cref="KitTags.ThreeMf"/>.</summary>
    FileType,

    /// <summary><see cref="KitTags.Supported"/> or <see cref="KitTags.Unsupported"/>; a kit can have both.</summary>
    Support,

    /// <summary>A <see cref="Scanning.PartRole"/> by name that a part's file name gives.</summary>
    Part,
    Creator,
    Source,
}

/// <summary>One tag: a kind and a name. Names of the fixed kinds are the constants in <see cref="KitTags"/>.</summary>
public sealed record KitTag(TagKind Kind, string Name);

/// <summary>A tag the user gives kits, for the settings' list of tags.</summary>
/// <param name="KitCount">How many kits have it.</param>
/// <param name="Tone">The colour the user chose for it, by name; null for the default look.</param>
public sealed record UserTag(string Name, int KitCount, string? Tone);

/// <param name="Name">The top folder's name; "" for kits lying at the top of the model folder.</param>
public sealed record CollectionCount(string Name, int Count);

/// <summary>A kit waiting for the AI.</summary>
/// <param name="Problem">Why the last try failed; null if it was not tried yet.</param>
public sealed record QueueEntry(long KitId, string? Problem);

/// <param name="Count">How many kits in the view have the tag.</param>
public sealed record TagCount(TagKind Kind, string Name, int Count);

/// <summary>The names of the tags the catalog makes itself; the UI shows them in the user's language.</summary>
public static class KitTags
{
    public const string Described = "Described";
    public const string NotDescribed = "NotDescribed";
    public const string Queued = "Queued";

    /// <summary>Described with an older prompt; describing it again gives a better answer.</summary>
    public const string Outdated = "Outdated";

    public const string Stl = "Stl";
    public const string Obj = "Obj";
    public const string ThreeMf = "ThreeMf";

    /// <summary>At least one part has resin supports.</summary>
    public const string Supported = "Supported";

    /// <summary>At least one part has none, or is not marked: what a filament printer can use.</summary>
    public const string Unsupported = "Unsupported";
}
