using System.Globalization;
using SprueGoblin.Core.Catalog;
using SprueGoblin.Core.Scanning;

namespace SprueGoblin.Core.Enrichment;

/// <summary>Puts together what a model is told about one kit, from the catalog and the previews.</summary>
public static class EnrichmentRequestBuilder
{
    /// <summary>Contact sheets of the main parts: enough to see what the kit is, few enough to stay quick and cheap.</summary>
    public const int MaximumContactSheets = 4;

    /// <summary>Pictures that came with the kit, often the creator's own photos of the painted model.</summary>
    public const int MaximumKitPictures = 2;

    // Every server reads JPEG; llama.cpp's server rejects WebP with "Failed to load image".
    private const string Jpeg = "image/jpeg";

    /// <param name="contactSheet">The 2×2 preview of a part by fingerprint, as JPEG; null when there is none.</param>
    /// <param name="kitPicture">A picture of the kit by full path, made small enough to send, as JPEG; null if unreadable.</param>
    /// <param name="answerLanguage">See <see cref="EnrichmentRequest.AnswerLanguage"/>.</param>
    public static EnrichmentRequest Build(
        CatalogDatabase catalog,
        long kitId,
        Func<string, byte[]?> contactSheet,
        Func<string, byte[]?> kitPicture,
        string answerLanguage = "English")
    {
        CatalogKit kit = catalog.GetKit(kitId) ?? throw new ArgumentException($"There is no kit {kitId}.", nameof(kitId));
        IReadOnlyList<CatalogFile> files = catalog.GetFiles(kitId);
        IReadOnlyDictionary<string, MeshFacts> facts = catalog.GetMeshFactsForKit(kitId);
        CatalogFile[] meshes = [.. files.Where(file => file.Kind.IsMesh())];

        EnrichmentPart[] parts = [.. meshes.Select(mesh => new EnrichmentPart(
            PathInKit(kit, mesh.RelativePath),
            mesh.Role,
            mesh.Support,
            facts.TryGetValue(mesh.Fingerprint, out MeshFacts? fact) ? SizeText(fact) : null))];

        List<EnrichmentPicture> pictures = [.. ContactSheets(kit, meshes, contactSheet), .. KitPictures(kit, files, kitPicture)];

        return new EnrichmentRequest(
            kit.Id,
            kit.DisplayTitle,
            kit.Collection,
            kit.Source.Creator,
            kit.Source.Site,
            kit.Source.License,
            kit.Source.Description,
            parts,
            pictures)
        {
            AnswerLanguage = answerLanguage,
            Folder = Folder(kit),
        };
    }

    /// <summary>A loose file's kit path is the file itself; its folder is what lies above it.</summary>
    private static string Folder(CatalogKit kit)
    {
        if (!kit.IsLooseFile)
        {
            return kit.RelativePath;
        }

        int lastSlash = kit.RelativePath.LastIndexOf('/');
        return lastSlash < 0 ? "" : kit.RelativePath[..lastSlash];
    }

    /// <summary>
    /// The largest parts, unsupported before supported (resin supports hide the model), each content once.
    /// The caption gives the part's number in the list, so the model can tie picture and part together.
    /// </summary>
    private static IEnumerable<EnrichmentPicture> ContactSheets(CatalogKit kit, CatalogFile[] meshes, Func<string, byte[]?> contactSheet)
    {
        IEnumerable<(CatalogFile Mesh, int Number)> candidates = meshes
            .Select((mesh, index) => (Mesh: mesh, Number: index + 1))
            .OrderBy(candidate => candidate.Mesh.Support is SupportStatus.Supported or SupportStatus.Presupported)
            .ThenByDescending(candidate => candidate.Mesh.Size)
            .ThenBy(candidate => candidate.Number)
            .DistinctBy(candidate => candidate.Mesh.Fingerprint);

        int count = 0;
        foreach ((CatalogFile mesh, int number) in candidates)
        {
            if (count == MaximumContactSheets)
            {
                yield break;
            }

            if (contactSheet(mesh.Fingerprint) is { } content)
            {
                count++;
                yield return new EnrichmentPicture(content, Jpeg, $"Part {number}, {PathInKit(kit, mesh.RelativePath)}, from four sides");
            }
        }
    }

    /// <summary>The largest of the best pictures of the whole kit; pictures of single parts add little to the sheets.</summary>
    private static IEnumerable<EnrichmentPicture> KitPictures(CatalogKit kit, IReadOnlyList<CatalogFile> files, Func<string, byte[]?> kitPicture)
    {
        IEnumerable<CatalogFile> candidates = files
            .Where(file => file.Kind == FileKind.Image && file.IsBestPicture && file.PictureOf is null)
            .OrderByDescending(file => file.Size);

        int count = 0;
        foreach (CatalogFile file in candidates)
        {
            if (count == MaximumKitPictures)
            {
                yield break;
            }

            if (kitPicture(LibraryLayout.FullPath(kit.RootPath, file.RelativePath)) is { } content)
            {
                count++;
                yield return new EnrichmentPicture(content, Jpeg, "A picture that came with the kit");
            }
        }
    }

    private static string PathInKit(CatalogKit kit, string relativePath)
    {
        return kit.IsLooseFile ? Path.GetFileName(relativePath) : relativePath[(kit.RelativePath.Length + 1)..];
    }

    private static string SizeText(MeshFacts facts)
    {
        return string.Create(CultureInfo.InvariantCulture, $"{facts.Size.X:0} × {facts.Size.Y:0} × {facts.Size.Z:0} mm");
    }
}
