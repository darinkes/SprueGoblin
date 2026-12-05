namespace SprueGoblin.Core.Scanning;

/// <summary>The one way SprueGoblin opens files in a model library.</summary>
public static class LibraryFiles
{
    /// <summary>
    /// Opens a library file for reading only, sharing it fully: a slicer saving to it or a tool deleting it must
    /// not fail because SprueGoblin happens to be looking at it.
    /// </summary>
    public static FileStream OpenRead(string path, int bufferSize = 4096, FileOptions options = FileOptions.None)
    {
        return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, bufferSize, options);
    }

    /// <summary>
    /// Opens a library file for reading front to back: a file on disk, or a file inside a ZIP archive named as
    /// <see cref="LibraryArchives"/> describes. An entry's stream can't seek, but knows its length.
    /// </summary>
    public static Stream OpenSequential(string path)
    {
        if (LibraryArchives.TrySplit(path, out string archive, out string entry))
        {
            return LibraryArchives.OpenEntry(archive, entry);
        }

        return OpenRead(path, bufferSize: 1024 * 1024, FileOptions.SequentialScan);
    }

    /// <summary>
    /// Opens a small library file, a picture, for decoders that need to seek: the file itself, or a file inside an
    /// archive copied into memory. An entry larger than <paramref name="maximumLength"/> throws <see cref="IOException"/>.
    /// </summary>
    public static Stream OpenSeekable(string path, long maximumLength = 64 * 1024 * 1024)
    {
        if (!LibraryArchives.TrySplit(path, out string archive, out string entry))
        {
            return OpenRead(path);
        }

        using Stream stream = LibraryArchives.OpenEntry(archive, entry);
        if (stream.Length > maximumLength)
        {
            throw new IOException($"\"{entry}\" is too large to read into memory.");
        }

        var copy = new MemoryStream((int)stream.Length);
        stream.CopyTo(copy);
        copy.Position = 0;
        return copy;
    }

    /// <summary>Whether a library file is there: the file, or for a file inside an archive, the archive.</summary>
    public static bool Exists(string path)
    {
        return File.Exists(Container(path));
    }

    /// <summary>
    /// A path on disk for a library file, for programs that need a real file: the file itself, or a file inside
    /// an archive unpacked into <paramref name="cacheFolder"/> (never next to the archive).
    /// </summary>
    public static string Materialize(string path, string cacheFolder)
    {
        return LibraryArchives.TrySplit(path, out string archive, out string entry)
            ? LibraryArchives.Extract(archive, entry, cacheFolder)
            : path;
    }

    /// <summary>The file on disk that holds a library file: the archive for an entry, else the file itself.</summary>
    public static string Container(string path)
    {
        return LibraryArchives.TrySplit(path, out string archive, out _) ? archive : path;
    }
}
