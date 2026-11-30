namespace SprueGoblin.Meshes;

/// <summary>
/// Preview pictures in the app's thumbnail folder, named by fingerprint, so copies and moved files share one
/// and a rescan never invalidates them. A folder per renderer version: a better renderer renders everything
/// again without mixing old and new pictures.
/// </summary>
public sealed class PreviewStore(string thumbnailDirectory)
{
    /// <summary>Raise when the pictures change, so existing ones are rendered again.</summary>
    public const int RendererVersion = 1;

    private string VersionDirectory => Path.Combine(thumbnailDirectory, $"v{RendererVersion}");

    public string MainPath(string fingerprint)
    {
        return Path.Combine(FolderOf(fingerprint), fingerprint + ".webp");
    }

    public string SheetPath(string fingerprint)
    {
        return Path.Combine(FolderOf(fingerprint), fingerprint + "-sheet.webp");
    }

    public bool Has(string fingerprint)
    {
        return File.Exists(MainPath(fingerprint)) && File.Exists(SheetPath(fingerprint));
    }

    /// <summary>Writes both pictures, each to a temporary file first, so a crash never leaves half a picture.</summary>
    public void Save(string fingerprint, byte[] main, byte[] sheet)
    {
        Directory.CreateDirectory(FolderOf(fingerprint));
        WriteAtomically(SheetPath(fingerprint), sheet);
        WriteAtomically(MainPath(fingerprint), main);
    }

    private static void WriteAtomically(string path, byte[] content)
    {
        string temporaryPath = path + ".tmp";
        File.WriteAllBytes(temporaryPath, content);
        File.Move(temporaryPath, path, overwrite: true);
    }

    /// <summary>A subfolder per first two characters keeps folders small; the fingerprint starts with the size in hex.</summary>
    private string FolderOf(string fingerprint)
    {
        string prefix = fingerprint.Length >= 2 ? fingerprint[..2] : "_";
        return Path.Combine(VersionDirectory, prefix);
    }
}
