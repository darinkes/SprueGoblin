namespace SprueGoblin.Core.Scanning;

/// <summary>Where a kit lies and which files belong to it.</summary>
/// <param name="Files">Relative paths with "/", sorted; the model file comes first in a loose kit.</param>
public sealed record KitLocation(string Collection, string RelativePath, bool IsLooseFile, IReadOnlyList<string> Files);

/// <param name="LooseFiles">Files lying directly in a collection or the root; which of them make kits depends on what they are.</param>
/// <param name="UnreadableFolders">
/// Folders that could not be listed, relative to the root. What the catalog knows below them must be kept: not
/// being able to look is no proof that the files are gone.
/// </param>
public sealed record LibraryContents(
    IReadOnlyList<KitLocation> KitFolders,
    IReadOnlyList<string> LooseFiles,
    IReadOnlyList<string> UnreadableFolders);

/// <summary>
/// The shape of a library: first-level folders are collections, second-level folders are kits, and a model file
/// lying loose in a collection is a kit of its own. This fits the downloads seen so far; a library laid out
/// differently should get a depth setting rather than more guessing.
/// </summary>
public static class LibraryLayout
{
    // Junk such as ._ files is filtered by name later, so hidden and system files are listed like any other.
    // Access problems are not ignored but caught per folder, so the scan knows what it could not see.
    private static readonly EnumerationOptions s_oneLevel = new()
    {
        IgnoreInaccessible = false,
        AttributesToSkip = FileAttributes.None,
    };

    /// <summary>Lists the library. Throws when the root itself can't be read: then nothing is known at all.</summary>
    public static LibraryContents Read(string root)
    {
        var walk = new Walk(root);
        List<string> looseFiles = [.. Directory.EnumerateFiles(root, "*", s_oneLevel).Select(path => RelativePath(root, path))];
        List<KitLocation> kitFolders = [];

        foreach (string collectionPath in Directory.EnumerateDirectories(root, "*", s_oneLevel))
        {
            string collection = Path.GetFileName(collectionPath);
            walk.TryList(collectionPath, folder =>
            {
                looseFiles.AddRange(Directory.EnumerateFiles(folder, "*", s_oneLevel).Select(path => RelativePath(root, path)));
                foreach (string kitPath in Directory.EnumerateDirectories(folder, "*", s_oneLevel))
                {
                    List<string> files = [];
                    walk.CollectFiles(kitPath, files);
                    files.Sort(StringComparer.Ordinal);
                    kitFolders.Add(new KitLocation(collection, RelativePath(root, kitPath), IsLooseFile: false, files));
                }
            });
        }

        kitFolders.Sort((first, second) => string.CompareOrdinal(first.RelativePath, second.RelativePath));
        looseFiles.Sort(StringComparer.Ordinal);
        return new LibraryContents(kitFolders, looseFiles, walk.UnreadableFolders);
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

    /// <summary>Lists folders one by one and remembers those it was not allowed to read or that vanished meanwhile.</summary>
    private sealed class Walk(string root)
    {
        public List<string> UnreadableFolders { get; } = [];

        public void TryList(string folder, Action<string> list)
        {
            try
            {
                list(folder);
            }
            catch (Exception e) when (e is UnauthorizedAccessException or IOException)
            {
                UnreadableFolders.Add(RelativePath(root, folder));
            }
        }

        public void CollectFiles(string folder, List<string> files)
        {
            TryList(folder, current =>
            {
                files.AddRange(Directory.EnumerateFiles(current, "*", s_oneLevel).Select(path => RelativePath(root, path)));
                foreach (string subfolder in Directory.EnumerateDirectories(current, "*", s_oneLevel))
                {
                    CollectFiles(subfolder, files);
                }
            });
        }
    }
}
