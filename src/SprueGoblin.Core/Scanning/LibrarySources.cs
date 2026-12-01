using System.Text.RegularExpressions;

namespace SprueGoblin.Core.Scanning;

/// <summary>What a folder or file the user added is, which decides where its kits are.</summary>
public enum SourceShape
{
    /// <summary>Collections of kits, as a whole model library: first-level folders are collections.</summary>
    Library,

    /// <summary>A folder of kits; the folder's name is the collection.</summary>
    Collection,

    /// <summary>One kit, whatever folders it has inside.</summary>
    Kit,

    /// <summary>A single model file, a kit of its own.</summary>
    File,
}

/// <summary>A folder or file in a <see cref="ScanRoot"/>'s directory, scanned as what it is.</summary>
/// <param name="Name">The name inside the root's directory.</param>
public sealed record SourceSelection(string Name, SourceShape Shape);

/// <summary>
/// One directory the scanner reads and the catalog keeps kits for. A library is scanned as a whole
/// (<paramref name="Selection"/> null); kits, collections and files the user added are grouped by the folder they
/// lie in, and only they are read there.
/// </summary>
public sealed record ScanRoot(string Directory, IReadOnlyList<SourceSelection>? Selection = null);

/// <summary>
/// The folders and files the user added to the library: what each one is, and how they are scanned. Only names
/// and the presence of model files are looked at, never the files' contents.
/// </summary>
public static partial class LibrarySources
{
    /// <summary>
    /// Folders that belong to a kit rather than being kits themselves: how Thingiverse, Cults and creators split
    /// a download.
    /// </summary>
    private static readonly HashSet<string> s_kitInnerFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "files", "images", "stl", "stls", "obj", "3mf", "supported", "unsupported", "presupported", "pre-supported",
        "pre supported", "lychee", "chitubox",
    };

    /// <summary>
    /// Words that name parts: a folder called "arms", "BODIES" or "shroud legs" sorts one kit's parts. Whole
    /// words only, so "Armoured Captain" stays a kit of its own.
    /// </summary>
    private static readonly HashSet<string> s_partWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "arm", "arms", "hand", "hands", "head", "heads", "helm", "helms", "helmet", "helmets", "body", "bodies",
        "torso", "torsos", "leg", "legs", "weapon", "weapons", "shoulder", "shoulders", "pad", "pads", "backpack",
        "backpacks", "bit", "bits", "base", "bases", "wing", "wings", "part", "parts", "accessories", "options",
        "variants", "pose", "poses",
    };

    private static readonly HashSet<string> s_modelExtensions = new(StringComparer.OrdinalIgnoreCase) { ".stl", ".obj", ".3mf" };

    /// <summary>What makes a folder a kit: model files, or archives of them, as Cults downloads often are.</summary>
    private static readonly HashSet<string> s_kitContentExtensions = new(StringComparer.OrdinalIgnoreCase) { ".stl", ".obj", ".3mf", ".zip", ".7z", ".rar" };

    private static readonly EnumerationOptions s_oneLevel = new() { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.None };

    /// <summary>
    /// Whether something dragged in could be added: an existing folder, or a model file by its extension. Cheap
    /// enough to call while dragging; lone pictures are refused, they make no kit.
    /// </summary>
    public static bool CanAdd(string path)
    {
        return Directory.Exists(path) || (System.IO.File.Exists(path) && s_modelExtensions.Contains(Path.GetExtension(path)));
    }

    /// <summary>What a folder or file is; see <see cref="SourceShape"/>.</summary>
    public static SourceShape Detect(string path)
    {
        if (System.IO.File.Exists(path))
        {
            return SourceShape.File;
        }

        if (IsKit(path, depth: 0))
        {
            return SourceShape.Kit;
        }

        // Most subfolders being kits makes a collection; a library's collection of a single kit looks like a kit
        // wrapped in a folder, so one kit alone decides nothing.
        string[] others = [.. OtherFolders(path)];
        int kits = others.Count(folder => IsKit(folder, depth: 0));
        return kits * 2 > others.Length ? SourceShape.Collection : SourceShape.Library;
    }

    /// <summary>
    /// How to scan the added sources: each library as a root of its own, everything else grouped by the folder it
    /// lies in. A source inside another one adds nothing and is left out; so are sources that no longer exist.
    /// </summary>
    public static IReadOnlyList<ScanRoot> Plan(IReadOnlyList<string> sources)
    {
        string[] existing = [.. sources.Select(Path.GetFullPath).Where(path => Directory.Exists(path) || System.IO.File.Exists(path)).Distinct()];
        string[] outermost = [.. existing.Where(path => !existing.Any(other => other != path && IsInside(path, other)))];

        List<ScanRoot> roots = [];
        Dictionary<string, List<SourceSelection>> byFolder = new(StringComparer.Ordinal);
        foreach (string path in outermost.Order(StringComparer.Ordinal))
        {
            SourceShape shape = Detect(path);
            if (shape == SourceShape.Library)
            {
                roots.Add(new ScanRoot(path));
                continue;
            }

            string folder = Path.GetDirectoryName(path) ?? path;
            if (!byFolder.TryGetValue(folder, out List<SourceSelection>? selections))
            {
                selections = [];
                byFolder[folder] = selections;
            }

            selections.Add(new SourceSelection(Path.GetFileName(path), shape));
        }

        roots.AddRange(byFolder.Select(group => new ScanRoot(group.Key, [.. group.Value.OrderBy(selection => selection.Name, StringComparer.Ordinal)])));
        return roots;
    }

    /// <summary>
    /// The catalog's roots that no source needs any more: a root is needed by a source that is the root itself, lies
    /// directly in it (a kit, collection or file grouped there) or holds it. Paths only, no disk access, so a source
    /// on a drive that is away keeps its kits and the user's edits to them.
    /// </summary>
    public static IReadOnlyList<string> RootsNotNeeded(IReadOnlyList<string> roots, IReadOnlyList<string> sources)
    {
        return [.. roots.Where(root => !sources.Any(source =>
            SamePath(source, root) || SamePath(Path.GetDirectoryName(source) ?? source, root) || IsInside(root, source)))];
    }

    /// <summary>Whether two paths name the same folder or file; case counts only where the file system cares.</summary>
    public static bool SamePath(string first, string second)
    {
        StringComparison comparison = OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        return string.Equals(Path.TrimEndingDirectorySeparator(first), Path.TrimEndingDirectorySeparator(second), comparison);
    }

    /// <summary>Whether <paramref name="path"/> is <paramref name="folder"/> itself or lies below it.</summary>
    public static bool IsInside(string path, string folder)
    {
        string relative = Path.GetRelativePath(folder, path);
        return relative == "." || (!relative.StartsWith("..", StringComparison.Ordinal) && !Path.IsPathRooted(relative));
    }

    /// <summary>
    /// A folder is a kit when it holds model files, kit folders such as "files" or "Supported", or a README, and
    /// none of its other subfolders is a kit of its own: a folder of kits with a loose model beside them is a
    /// collection. A folder holding nothing but a single folder wraps that one (Cults downloads do).
    /// </summary>
    private static bool IsKit(string folder, int depth)
    {
        const int MaximumWrapperDepth = 3;

        // Cults names a download's folder unmistakably; inside, variants can look like kits of their own.
        if (KitNames.ParseCultsFolder(Path.GetFileName(folder)) is not null)
        {
            return true;
        }

        string[] files = Files(folder);
        string[] subfolders = Subfolders(folder);
        string[] others = [.. subfolders.Where(subfolder => !IsInnerFolder(subfolder))];

        bool hasModels = files.Any(file => s_kitContentExtensions.Contains(Path.GetExtension(file)));
        bool hasKitFolders = others.Length < subfolders.Length;
        bool hasReadme = files.Any(file => Path.GetFileName(file).StartsWith("README", StringComparison.OrdinalIgnoreCase));
        if (hasModels || hasKitFolders || hasReadme)
        {
            // A subfolder that is a kit, or holds kits like a collection, makes this folder a collection or a
            // library with a few loose models. A kit's variant folders count as part folders, not as kits.
            return !others.Any(other => IsKit(other, MaximumWrapperDepth) || OtherFolders(other).Any(inner => IsKit(inner, MaximumWrapperDepth)));
        }

        return depth < MaximumWrapperDepth && others.Length == 1 && IsKit(others[0], depth + 1);
    }

    private static IEnumerable<string> OtherFolders(string folder)
    {
        return Subfolders(folder).Where(subfolder => !IsInnerFolder(subfolder));
    }

    /// <summary>A folder inside a kit: one of the usual kit folders, or one named after parts.</summary>
    private static bool IsInnerFolder(string folder)
    {
        string name = Path.GetFileName(folder);
        return s_kitInnerFolders.Contains(name) || PartWord().Split(name).Any(word => s_partWords.Contains(word));
    }

    [GeneratedRegex(@"[^\p{L}]+")]
    private static partial Regex PartWord();

    private static string[] Files(string folder)
    {
        try
        {
            return Directory.GetFiles(folder, "*", s_oneLevel);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static string[] Subfolders(string folder)
    {
        try
        {
            return [.. Directory.GetDirectories(folder, "*", s_oneLevel).Where(subfolder => !FileClassifier.IsJunkFolder(Path.GetFileName(subfolder)))];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}
