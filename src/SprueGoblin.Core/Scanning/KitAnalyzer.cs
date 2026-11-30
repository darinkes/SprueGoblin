namespace SprueGoblin.Core.Scanning;

/// <summary>Turns a kit's files into a <see cref="Kit"/>: title, source, part roles and which picture shows what.</summary>
public static class KitAnalyzer
{
    public const string CultsSiteName = "Cults";

    // README and LICENSE files are a few kilobytes; anything far larger is not one of them.
    private const long MaximumTextLength = 1024 * 1024;

    public static Kit Analyze(string root, KitLocation location, IReadOnlyList<LibraryFile> files)
    {
        string name = location.IsLooseFile
            ? Path.GetFileNameWithoutExtension(location.RelativePath)
            : Path.GetFileName(location.RelativePath);

        SourceInfo source = ReadThingiverseFiles(root, files);
        if (!location.IsLooseFile && FindCultsCreator(root, location.RelativePath, name) is { } cultsCreator)
        {
            source = source with
            {
                Site = source.Site ?? CultsSiteName,
                Creator = source.Creator ?? cultsCreator,
            };
        }

        source = source with { Creator = source.Creator ?? CreatorFromNames(name, files) };

        return new Kit(
            location.RelativePath,
            location.Collection,
            KitNames.CleanTitle(name),
            location.IsLooseFile,
            source,
            KitNames.ParseCultsFolder(name)?.DownloadedOn,
            DescribeFiles(location, files));
    }

    private static SourceInfo ReadThingiverseFiles(string root, IReadOnlyList<LibraryFile> files)
    {
        string? readme = ReadTopmost(root, files, "README.txt");
        string? license = ReadTopmost(root, files, "LICENSE.txt");
        SourceInfo source = ThingiverseFiles.Read(readme, license, ReadTopmost(root, files, "attribution_card.html"));

        // Some download tools leave the URL out, but README, LICENSE and a files folder are Thingiverse's layout.
        bool hasFilesFolder = files.Any(file => file.RelativePath.Contains("/files/", StringComparison.OrdinalIgnoreCase));
        bool isThingiverseLayout = readme is not null && license is not null && hasFilesFolder;
        return isThingiverseLayout ? source with { Site = source.Site ?? ThingiverseFiles.SiteName } : source;
    }

    /// <summary>A kit may hold remixed parts with their own README; the one closest to the kit folder describes the kit.</summary>
    private static string? ReadTopmost(string root, IReadOnlyList<LibraryFile> files, string fileName)
    {
        LibraryFile? file = files
            .Where(candidate => candidate.Kind == FileKind.Attachment && candidate.Size <= MaximumTextLength)
            .Where(candidate => Path.GetFileName(candidate.RelativePath).Equals(fileName, StringComparison.OrdinalIgnoreCase))
            .OrderBy(candidate => candidate.RelativePath.Count(character => character == '/'))
            .ThenBy(candidate => candidate.RelativePath, StringComparer.Ordinal)
            .FirstOrDefault();
        if (file is null)
        {
            return null;
        }

        try
        {
            return File.ReadAllText(LibraryLayout.FullPath(root, file.RelativePath));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // A README that can't be read only costs some metadata.
            return null;
        }
    }

    /// <summary>
    /// Cults puts a download in "&lt;slug&gt;&lt;date&gt;-&lt;n&gt;-&lt;hash&gt;/&lt;creator&gt;/&lt;slug&gt;/". The folder
    /// shape is what counts, since users rename the outer folder; the inner slug must still start its name.
    /// </summary>
    private static string? FindCultsCreator(string root, string kitPath, string kitName)
    {
        try
        {
            return FindCultsCreatorInFolders(LibraryLayout.FullPath(root, kitPath), kitName);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // A kit folder that can't be read, or vanished during the scan, is simply no Cults kit.
            return null;
        }
    }

    /// <summary>Junk such as .DS_Store, which Finder leaves in every folder it shows, does not count.</summary>
    private static string? FindCultsCreatorInFolders(string kitFolder, string kitName)
    {
        string[] creatorFolders = RealFolders(kitFolder);
        if (creatorFolders.Length != 1 || HasRealFiles(kitFolder))
        {
            return null;
        }

        string[] slugFolders = RealFolders(creatorFolders[0]);
        if (slugFolders.Length != 1)
        {
            return null;
        }

        string slug = Path.GetFileName(slugFolders[0]);
        return kitName.StartsWith(slug, StringComparison.OrdinalIgnoreCase) ? Path.GetFileName(creatorFolders[0]) : null;
    }

    private static string[] RealFolders(string folder)
    {
        return [.. Directory.EnumerateDirectories(folder).Where(path => !FileClassifier.IsJunkFolder(Path.GetFileName(path)))];
    }

    private static bool HasRealFiles(string folder)
    {
        return Directory.EnumerateFiles(folder).Any(path => !FileClassifier.IsJunk(Path.GetFileName(path)));
    }

    /// <summary>"... by @name" in the kit's name, or "- By name" in most of its part names.</summary>
    private static string? CreatorFromNames(string kitName, IReadOnlyList<LibraryFile> files)
    {
        if (KitNames.CreatorFromName(kitName) is { } creator)
        {
            return creator;
        }

        LibraryFile[] parts = [.. files.Where(file => file.Kind.IsMesh())];
        IGrouping<string, string>? mostCommon = parts
            .Select(part => KitNames.CreatorFromName(Path.GetFileNameWithoutExtension(part.RelativePath)))
            .OfType<string>()
            .GroupBy(name => name, StringComparer.OrdinalIgnoreCase)
            .MaxBy(group => group.Count());
        bool isMostParts = mostCommon is not null && mostCommon.Count() * 2 > parts.Length;
        return isMostParts ? mostCommon!.Key : null;
    }

    private static List<KitFile> DescribeFiles(KitLocation location, IReadOnlyList<LibraryFile> files)
    {
        LibraryFile[] parts = [.. files.Where(file => file.Kind.IsMesh())];
        var pictures = files
            .Where(file => file.Kind == FileKind.Image)
            .Select(file => (File: file, Name: PreviewNames.Parse(Path.GetFileName(file.RelativePath))))
            .ToList();
        var namesByFile = pictures.ToDictionary(picture => picture.File, picture => picture.Name);

        // Sizes of one picture lie side by side; "pose 1/1.jpg" and "pose 2/1.jpg" are different pictures.
        HashSet<LibraryFile> bestPictures = [.. pictures
            .GroupBy(picture => (Folder: Path.GetDirectoryName(picture.File.RelativePath), picture.Name.Key))
            .Select(group => group.MaxBy(picture => picture.Name.Rank).File)];

        List<KitFile> described = [];
        foreach (LibraryFile file in files)
        {
            if (file.Kind.IsMesh())
            {
                string pathInKit = location.IsLooseFile ? Path.GetFileName(file.RelativePath) : file.RelativePath[(location.RelativePath.Length + 1)..];
                described.Add(new KitFile(file, PartRoles.Guess(file.RelativePath), SupportStatuses.FromPath(pathInKit)));
            }
            else if (file.Kind == FileKind.Image)
            {
                PreviewName name = namesByFile[file];
                described.Add(new KitFile(file, PictureOf: FindPart(parts, name.PartName), IsBestPicture: bestPictures.Contains(file)));
            }
            else if (file.Kind == FileKind.Attachment)
            {
                described.Add(new KitFile(file));
            }
        }

        return described;
    }

    private static string? FindPart(LibraryFile[] parts, string? partName)
    {
        if (partName is null)
        {
            return null;
        }

        LibraryFile? part = parts.FirstOrDefault(candidate =>
            Path.GetFileNameWithoutExtension(candidate.RelativePath).Equals(partName, StringComparison.OrdinalIgnoreCase));
        return part?.RelativePath;
    }
}
