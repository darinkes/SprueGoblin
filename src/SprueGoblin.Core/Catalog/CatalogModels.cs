using SprueGoblin.Core.Scanning;

namespace SprueGoblin.Core.Catalog;

public enum ModelFileType
{
    Stl,
    Obj,
    ThreeMf,
}

public enum SupportFilter
{
    Any,

    /// <summary>
    /// Kits with at least one part not marked as supported: what a filament printer can use. Most downloads mark
    /// nothing, and an unmarked part almost always has no supports.
    /// </summary>
    WithUnsupported,

    /// <summary>Kits with at least one supported or pre-supported part, for resin printers.</summary>
    WithSupported,
}

public enum KitSort
{
    /// <summary>Best match while searching, else by title.</summary>
    BestMatch,
    Title,

    /// <summary>The kits that came into the catalog last first.</summary>
    Newest,
    MostParts,
}

/// <summary>
/// What to show in the library: search text and filters, each null or Any for "all". A kit must have every one of
/// <paramref name="Tags"/>.
/// </summary>
public sealed record KitQuery(
    string? Text = null,
    string? Collection = null,
    string? Creator = null,
    string? Site = null,
    ModelFileType? FileType = null,
    SupportFilter Supports = SupportFilter.Any,
    PartRole? Role = null,
    KitSort Sort = KitSort.BestMatch,
    string? Faction = null,
    IReadOnlyList<KitTag>? Tags = null);

/// <summary>The values the library's filters can offer, as found in the catalog, sorted.</summary>
/// <param name="Factions">The factions the AI named for the kits it described.</param>
public sealed record FilterOptions(
    IReadOnlyList<string> Collections,
    IReadOnlyList<string> Creators,
    IReadOnlyList<string> Sites,
    IReadOnlyList<string> Factions);

/// <summary>One kit in a list of search results.</summary>
/// <param name="Title">The user's title if they gave one, else the scanned one.</param>
/// <param name="CoverPicturePath">
/// The full path of the best picture that came with the kit, preferring one of the whole kit; null when none did.
/// </param>
/// <param name="CoverFingerprint">
/// The largest part, unsupported if there is a choice, whose rendered preview can stand in for a picture.
/// </param>
public sealed record KitSummary(
    long Id,
    string Title,
    string Collection,
    string? Creator,
    string? Site,
    int PartCount,
    string? CoverPicturePath = null,
    string? CoverFingerprint = null);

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
public sealed record StoredEnrichment(string Provider, string Model, DateTimeOffset CreatedAt, Enrichment.KitEnrichment Enrichment);

/// <summary>Source-generated JSON for what the catalog stores as text.</summary>
[System.Text.Json.Serialization.JsonSerializable(typeof(List<Enrichment.PartEnrichment>))]
internal sealed partial class CatalogJsonContext : System.Text.Json.Serialization.JsonSerializerContext;
