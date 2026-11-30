using SprueGoblin.Core.Scanning;

namespace SprueGoblin.Core.Catalog;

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
