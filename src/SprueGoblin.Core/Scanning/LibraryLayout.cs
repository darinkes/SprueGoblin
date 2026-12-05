namespace SprueGoblin.Core.Scanning;

/// <summary>Where a kit lies and which files belong to it.</summary>
/// <param name="Files">Relative paths with "/", sorted; the model file comes first in a loose kit.</param>
public sealed record KitLocation(string Collection, string RelativePath, bool IsLooseFile, IReadOnlyList<string> Files);

/// <param name="LooseFiles">Files lying directly in a collection or the root; which of them make kits depends on what they are.</param>
/// <param name="UnreadableFolders">
/// Folders that could not be listed, relative to the root. What the catalog knows below them must be kept: not
/// being able to look is no proof that the files are gone.
/// </param>
/// <param name="JunkFiles">Files in junk folders such as __MACOSX, which are skipped as a whole.</param>
public sealed record LibraryContents(
    IReadOnlyList<KitLocation> KitFolders,
    IReadOnlyList<string> LooseFiles,
    IReadOnlyList<string> UnreadableFolders,
    int JunkFiles);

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

        foreach (string collectionPath in walk.Subfolders(root))
        {
            ReadCollection(walk, root, collectionPath, kitFolders, looseFiles);
        }

        return Sorted(kitFolders, looseFiles, walk);
    }

    /// <summary>
    /// Lists what a scan root holds: a whole library, or only the kits, collections and files chosen in its
    /// directory. Kits and files chosen on their own belong to no collection.
    /// </summary>
    public static LibraryContents Read(ScanRoot scanRoot)
    {
        if (scanRoot.Selection is null)
        {
            return Read(scanRoot.Directory);
        }

        string root = scanRoot.Directory;
        var walk = new Walk(root);
        List<string> looseFiles = [];
        List<KitLocation> kitFolders = [];
        foreach (SourceSelection selection in scanRoot.Selection)
        {
            string path = Path.Combine(root, selection.Name);
            switch (selection.Shape)
            {
                case SourceShape.File:
                    if (File.Exists(path))
                    {
                        looseFiles.Add(RelativePath(root, path));
                    }

                    break;
                case SourceShape.Kit:
                    List<string> files = [];
                    walk.CollectFiles(path, files);
                    files.Sort(StringComparer.Ordinal);
                    kitFolders.Add(new KitLocation("", RelativePath(root, path), IsLooseFile: false, files));
                    break;
                default:
                    ReadCollection(walk, root, path, kitFolders, looseFiles);
                    break;
            }
        }

        return Sorted(kitFolders, looseFiles, walk);
    }

    /// <summary>A collection's subfolders are kits; model files lying in it are listed as loose files.</summary>
    private static void ReadCollection(Walk walk, string root, string collectionPath, List<KitLocation> kitFolders, List<string> looseFiles)
    {
        string collection = Path.GetFileName(collectionPath);
        walk.TryList(collectionPath, folder =>
        {
            looseFiles.AddRange(Directory.EnumerateFiles(folder, "*", s_oneLevel).Select(path => RelativePath(root, path)));
            foreach (string kitPath in walk.Subfolders(folder))
            {
                List<string> files = [];
                walk.CollectFiles(kitPath, files);
                files.Sort(StringComparer.Ordinal);
                kitFolders.Add(new KitLocation(collection, RelativePath(root, kitPath), IsLooseFile: false, files));
            }
        });
    }

    private static LibraryContents Sorted(List<KitLocation> kitFolders, List<string> looseFiles, Walk walk)
    {
        kitFolders.Sort((first, second) => string.CompareOrdinal(first.RelativePath, second.RelativePath));
        looseFiles.Sort(StringComparer.Ordinal);
        return new LibraryContents(kitFolders, looseFiles, walk.UnreadableFolders, walk.JunkFiles);
    }

    /// <summary>
    /// Every loose model file becomes a kit; loose files with the same name and another extension (a picture,
    /// a slicer project) join it, the first such kit only, since a file belongs to one kit. A loose ZIP archive
    /// with models in it is a kit too, holding everything listed from it. Other loose files belong to no kit.
    /// </summary>
    public static IReadOnlyList<KitLocation> LooseKits(IReadOnlyList<LibraryFile> looseFiles)
    {
        List<KitLocation> kits = [];
        Dictionary<string, List<string>> archiveKits = ArchiveKits(looseFiles);
        foreach ((string archive, List<string> entries) in archiveKits)
        {
            kits.Add(new KitLocation(FolderOf(archive), archive, IsLooseFile: true, [archive, .. entries]));
        }

        // What an archive kit holds is not a loose file of its own any more.
        LibraryFile[] plainFiles = [.. looseFiles.Where(file =>
            !LibraryArchives.TrySplit(file.RelativePath, out _, out _) && !archiveKits.ContainsKey(file.RelativePath))];

        ILookup<(string Folder, string Stem), string> companionsByName = plainFiles
            .Where(file => !file.Kind.IsMesh() && file.Kind != FileKind.Junk)
            .ToLookup(file => NameKey(file.RelativePath), file => file.RelativePath);
        HashSet<(string Folder, string Stem)> taken = [];

        foreach (LibraryFile mesh in plainFiles.Where(file => file.Kind.IsMesh()))
        {
            (string Folder, string Stem) key = NameKey(mesh.RelativePath);
            string[] companions = taken.Add(key) ? [.. companionsByName[key]] : [];
            kits.Add(new KitLocation(key.Folder, mesh.RelativePath, IsLooseFile: true, [mesh.RelativePath, .. companions]));
        }

        return kits;
    }

    /// <summary>The loose archives with at least one model in them, each with the entries listed from it, sorted.</summary>
    private static Dictionary<string, List<string>> ArchiveKits(IReadOnlyList<LibraryFile> looseFiles)
    {
        Dictionary<string, List<string>> entriesByArchive = new(StringComparer.Ordinal);
        foreach (LibraryFile file in looseFiles)
        {
            if (LibraryArchives.TrySplit(file.RelativePath, out string archive, out _))
            {
                if (!entriesByArchive.TryGetValue(archive, out List<string>? entries))
                {
                    entries = [];
                    entriesByArchive.Add(archive, entries);
                }

                entries.Add(file.RelativePath);
            }
        }

        HashSet<string> withModels = [.. looseFiles
            .Where(file => file.Kind.IsMesh() && LibraryArchives.TrySplit(file.RelativePath, out _, out _))
            .Select(file => LibraryArchives.TrySplit(file.RelativePath, out string archive, out _) ? archive : "")];
        return entriesByArchive
            .Where(pair => withModels.Contains(pair.Key))
            .OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .ToDictionary(pair => pair.Key, pair => pair.Value.Order(StringComparer.Ordinal).ToList(), StringComparer.Ordinal);
    }

    private static (string Folder, string Stem) NameKey(string relativePath)
    {
        return (FolderOf(relativePath), Path.GetFileNameWithoutExtension(relativePath).ToUpperInvariant());
    }

    /// <summary>
    /// The system's path of a file the catalog stores relative to <paramref name="root"/> with "/". On Linux
    /// nothing changes ("\" stays part of a name); on Windows "/" becomes "\", which programs such as Explorer's
    /// "/select" need.
    /// </summary>
    public static string FullPath(string root, string relativePath)
    {
        string systemPath = Path.DirectorySeparatorChar == '/' ? relativePath : relativePath.Replace('/', Path.DirectorySeparatorChar);
        return Path.Combine(root, systemPath);
    }

    /// <summary>
    /// The relative path with "/" whatever the system uses, as the catalog stores it. Only the system's own
    /// separator is replaced: on Linux "\" is an ordinary character, as in "files\body.stl" from a Windows zip.
    /// </summary>
    public static string RelativePath(string root, string path)
    {
        string relativePath = Path.GetRelativePath(root, path);
        return Path.DirectorySeparatorChar == '/' ? relativePath : relativePath.Replace(Path.DirectorySeparatorChar, '/');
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

        public int JunkFiles { get; private set; }

        /// <summary>The subfolders that may hold models; junk folders are skipped and their files counted.</summary>
        public List<string> Subfolders(string folder)
        {
            List<string> subfolders = [];
            foreach (string subfolder in Directory.EnumerateDirectories(folder, "*", s_oneLevel))
            {
                if (FileClassifier.IsJunkFolder(Path.GetFileName(subfolder)))
                {
                    JunkFiles += CountFiles(subfolder);
                }
                else
                {
                    subfolders.Add(subfolder);
                }
            }

            return subfolders;
        }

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
                foreach (string subfolder in Subfolders(current))
                {
                    CollectFiles(subfolder, files);
                }
            });
        }

        private static int CountFiles(string folder)
        {
            var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.None };
            try
            {
                return Directory.EnumerateFiles(folder, "*", options).Count();
            }
            catch (Exception e) when (e is UnauthorizedAccessException or IOException)
            {
                // Only a statistic; a junk folder that can't be counted is skipped all the same.
                return 0;
            }
        }
    }
}
