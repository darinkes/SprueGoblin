namespace SprueGoblin.Core.Scanning;

/// <summary>Where a kit lies and which files belong to it.</summary>
/// <param name="Files">Relative paths with "/", sorted; the model file comes first in a loose kit.</param>
public sealed record KitLocation(string Collection, string RelativePath, bool IsLooseFile, IReadOnlyList<string> Files);

/// <param name="LooseFiles">Files lying directly in a collection or the root; which of them make kits depends on what they are.</param>
public sealed record LibraryContents(IReadOnlyList<KitLocation> KitFolders, IReadOnlyList<string> LooseFiles);

/// <summary>
/// The shape of a library: first-level folders are collections, second-level folders are kits, and a model file
/// lying loose in a collection is a kit of its own. This fits the downloads seen so far; a library laid out
/// differently should get a depth setting rather than more guessing.
/// </summary>
public static class LibraryLayout
{
    // Junk such as ._ files is filtered by name later, so hidden and system files are listed like any other.
    private static readonly EnumerationOptions s_allFiles = new()
    {
        RecurseSubdirectories = true,
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.None,
    };

    private static readonly EnumerationOptions s_oneLevel = new()
    {
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.None,
    };

    public static LibraryContents Read(string root)
    {
        List<KitLocation> kitFolders = [];
        List<string> looseFiles = [.. Directory.EnumerateFiles(root, "*", s_oneLevel).Select(path => RelativePath(root, path))];

        foreach (string collectionPath in Directory.EnumerateDirectories(root, "*", s_oneLevel))
        {
            string collection = Path.GetFileName(collectionPath);
            looseFiles.AddRange(Directory.EnumerateFiles(collectionPath, "*", s_oneLevel).Select(path => RelativePath(root, path)));
            foreach (string kitPath in Directory.EnumerateDirectories(collectionPath, "*", s_oneLevel))
            {
                List<string> files = [.. Directory.EnumerateFiles(kitPath, "*", s_allFiles).Select(path => RelativePath(root, path))];
                files.Sort(StringComparer.Ordinal);
                kitFolders.Add(new KitLocation(collection, RelativePath(root, kitPath), IsLooseFile: false, files));
            }
        }

        kitFolders.Sort((first, second) => string.CompareOrdinal(first.RelativePath, second.RelativePath));
        looseFiles.Sort(StringComparer.Ordinal);
        return new LibraryContents(kitFolders, looseFiles);
    }

    /// <summary>
    /// Every loose model file becomes a kit; loose files with the same name and another extension (a picture,
    /// a slicer project) join it. Other loose files belong to no kit.
    /// </summary>
    public static IReadOnlyList<KitLocation> LooseKits(IReadOnlyList<LibraryFile> looseFiles)
    {
        List<KitLocation> kits = [];
        foreach (LibraryFile mesh in looseFiles.Where(file => file.Kind.IsMesh()))
        {
            string folder = FolderOf(mesh.RelativePath);
            string stem = Path.GetFileNameWithoutExtension(mesh.RelativePath);
            IEnumerable<string> companions = looseFiles
                .Where(file => !file.Kind.IsMesh() && file.Kind != FileKind.Junk)
                .Where(file => FolderOf(file.RelativePath) == folder)
                .Where(file => Path.GetFileNameWithoutExtension(file.RelativePath).Equals(stem, StringComparison.OrdinalIgnoreCase))
                .Select(file => file.RelativePath);

            kits.Add(new KitLocation(folder, mesh.RelativePath, IsLooseFile: true, [mesh.RelativePath, .. companions]));
        }

        return kits;
    }

    /// <summary>The relative path with "/" whatever the system uses, as the catalog stores it.</summary>
    public static string RelativePath(string root, string path)
    {
        return Path.GetRelativePath(root, path).Replace('\\', '/');
    }

    private static string FolderOf(string relativePath)
    {
        int slash = relativePath.LastIndexOf('/');
        return slash < 0 ? "" : relativePath[..slash];
    }
}
