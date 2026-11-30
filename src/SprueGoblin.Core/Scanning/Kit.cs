namespace SprueGoblin.Core.Scanning;

/// <summary>A file in a model library and what the scanner learned about it.</summary>
/// <param name="RelativePath">Relative to the library root, with "/" and the case as on disk.</param>
/// <param name="Fingerprint">Size plus a hash of the start and end; recognises moved files and duplicate candidates.</param>
public sealed record LibraryFile(
    string RelativePath,
    long Size,
    DateTime ModifiedUtc,
    FileKind Kind,
    long? TriangleCount,
    string Fingerprint);

/// <summary>One file of a kit with its role in it.</summary>
/// <param name="PictureOf">For a picture: the relative path of the part it shows; null when it shows the kit.</param>
/// <param name="IsBestPicture">
/// For a picture: true for the largest of the sizes a site stored of the same picture, so the kit lists it once.
/// </param>
public sealed record KitFile(
    LibraryFile File,
    PartRole Role = PartRole.Unknown,
    SupportStatus Support = SupportStatus.Unknown,
    string? PictureOf = null,
    bool IsBestPicture = false);

/// <summary>One download: the unit the user searches for.</summary>
/// <param name="RelativePath">The kit folder, or the model file of a kit that is a single loose file.</param>
/// <param name="Collection">The first-level folder it lies in; "" for files directly in the library root.</param>
/// <param name="DownloadedOn">Known for Cults downloads, from the folder name.</param>
public sealed record Kit(
    string RelativePath,
    string Collection,
    string Title,
    bool IsLooseFile,
    SourceInfo Source,
    DateOnly? DownloadedOn,
    IReadOnlyList<KitFile> Files)
{
    public IReadOnlyList<KitFile> Parts => [.. Files.Where(file => file.File.Kind.IsMesh())];

    public IReadOnlyList<KitFile> Pictures => [.. Files.Where(file => file.File.Kind == FileKind.Image)];

    public IReadOnlyList<KitFile> Attachments => [.. Files.Where(file => file.File.Kind == FileKind.Attachment)];
}
