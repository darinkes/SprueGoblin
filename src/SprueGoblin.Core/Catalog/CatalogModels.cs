using SprueGoblin.Core.Enrichment;
using SprueGoblin.Core.Scanning;

namespace SprueGoblin.Core.Catalog;

public enum KitSort
{
    /// <summary>Best match while searching, else by title.</summary>
    BestMatch,
    Title,

    /// <summary>The kits that came into the catalog last first.</summary>
    Newest,
    MostParts,
    Collection,

    /// <summary>By the AI's faction; kits without one come last.</summary>
    Faction,

    /// <summary>By the AI's unit type; kits without one come last.</summary>
    UnitType,

    /// <summary>Described kits first, then queued ones, then the rest.</summary>
    AiState,
}

/// <summary>
/// What to show in the library: search text, a collection and tags, each null for "all". Tags of one kind widen the
/// view, tags of different kinds narrow it. <paramref name="Descending"/> turns the order of
/// <paramref name="Sort"/> round.
/// </summary>
public sealed record KitQuery(
    string? Text = null,
    string? Collection = null,
    KitSort Sort = KitSort.BestMatch,
    IReadOnlyList<KitTag>? Tags = null,
    bool Descending = false,
    IReadOnlyCollection<long>? KitIds = null);

/// <summary>One kit in a list of search results.</summary>
/// <param name="Title">The user's title if they gave one, else the scanned one.</param>
/// <param name="CoverPicturePath">
/// The full path of the best picture that came with the kit, preferring one of the whole kit; null when none did.
/// </param>
/// <param name="CoverFingerprint">
/// The largest part, unsupported if there is a choice, whose rendered preview can stand in for a picture.
/// </param>
/// <param name="Faction">The AI's answer, null while the kit is not described or the AI named none.</param>
/// <param name="UserTags">The user's tags, sorted.</param>
/// <param name="AiTags">The AI's tags, sorted.</param>
public sealed record KitSummary(
    long Id,
    string Title,
    string Collection,
    string? Creator,
    string? Site,
    int PartCount,
    string? CoverPicturePath = null,
    string? CoverFingerprint = null,
    string? Faction = null,
    string? UnitType = null,
    bool IsDescribed = false,
    IReadOnlyList<string>? UserTags = null,
    IReadOnlyList<string>? AiTags = null);

/// <summary>A kit as stored in the catalog.</summary>
/// <param name="Title">The title the scan made from the folder name.</param>
/// <param name="UserTitle">The title the user gave it; a rescan never changes it.</param>
public sealed record CatalogKit(
    long Id,
    string RootPath,
    string RelativePath,
    string Collection,
    string Title,
    string? UserTitle,
    bool IsLooseFile,
    SourceInfo Source,
    DateOnly? DownloadedOn,
    DateTimeOffset FirstSeenAt)
{
    public string DisplayTitle => UserTitle ?? Title;
}

/// <summary>One of a set of identical files.</summary>
public sealed record DuplicateFile(long FileId, long KitId, string RootPath, string RelativePath, long Size);

/// <summary>A file of a kit as stored in the catalog.</summary>
/// <param name="Name">A readable name made from the file name, e.g. "Captain Arm L fixed".</param>
/// <param name="PictureOf">For a picture: the relative path of the part it shows.</param>
public sealed record CatalogFile(
    long Id,
    long KitId,
    string RelativePath,
    string Name,
    FileKind Kind,
    long Size,
    long? TriangleCount,
    string Fingerprint,
    PartRole Role,
    SupportStatus Support,
    string? PictureOf,
    bool IsBestPicture);

/// <summary>A model's answer as stored: who gave it and when.</summary>
/// <param name="Provider">"ollama", "openai", "claude": the kind of service that answered.</param>
/// <param name="PromptVersion">The <see cref="EnrichmentPrompt.Version"/> the answer was given to; 0 from before.</param>
/// <param name="Question">
/// What the model was asked, see <see cref="EnrichmentPrompt.Describe"/>; null where none was kept, as for answers
/// from before SprueGoblin 0.3.
/// </param>
public sealed record StoredEnrichment(
    string Provider,
    string Model,
    DateTimeOffset CreatedAt,
    KitEnrichment Enrichment,
    int PromptVersion = EnrichmentPrompt.Version,
    string? Question = null)
{
    /// <summary>The question has been improved since; describing the kit again gives a better answer.</summary>
    public bool IsFromOlderPrompt => PromptVersion < EnrichmentPrompt.Version;
}

/// <summary>
/// What the user corrected in the AI's answer about a kit. They win over every answer, also the next one, and need
/// no answer at all: the user may know a kit's faction before the AI is asked.
/// </summary>
/// <param name="Faction">Null keeps the AI's faction; an empty text says there is none.</param>
/// <param name="HiddenTags">The AI's tags the user removed, in lower case like the AI's tags.</param>
public sealed record AnswerEdits(string? Faction, string? UnitType, string? ProxyFor, string? Description, IReadOnlyList<string> HiddenTags)
{
    public static AnswerEdits None { get; } = new(null, null, null, null, []);

    public bool HasTextEdits => Faction is not null || UnitType is not null || ProxyFor is not null || Description is not null;

    public bool IsEmpty => !HasTextEdits && HiddenTags.Count == 0;
}

/// <summary>Source-generated JSON for what the catalog stores as text.</summary>
[System.Text.Json.Serialization.JsonSerializable(typeof(List<PartEnrichment>))]
internal sealed partial class CatalogJsonContext : System.Text.Json.Serialization.JsonSerializerContext;
