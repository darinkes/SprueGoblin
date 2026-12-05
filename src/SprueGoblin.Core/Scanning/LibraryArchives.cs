using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace SprueGoblin.Core.Scanning;

/// <summary>One file inside a ZIP archive, as its directory lists it.</summary>
/// <param name="Name">The path inside the archive, with "/" whatever the archive used.</param>
/// <param name="Length">The size once unpacked.</param>
public sealed record ArchiveEntry(string Name, long Length);

/// <summary>
/// Files inside ZIP archives in a model library. Such a file is named by the archive's path, "!" and the path inside
/// it, as Java names files in its archives: "kit/files/parts.zip!/arms/arm.stl". Nothing is ever unpacked next to
/// the archive; the library stays as it was.
/// </summary>
public static class LibraryArchives
{
    /// <summary>What separates the archive from the path inside it.</summary>
    public const string Separator = "!/";

    private const string ZipExtension = ".zip";

    /// <summary>The library path of an entry: "kit/parts.zip" and "arms/arm.stl" give "kit/parts.zip!/arms/arm.stl".</summary>
    public static string EntryPath(string archivePath, string entryName)
    {
        return archivePath + Separator + entryName;
    }

    /// <summary>True for a ".zip" file name; whether it really is one, its first bytes tell.</summary>
    public static bool IsArchiveName(string path)
    {
        return path.EndsWith(ZipExtension, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Splits a path into the archive and the entry inside it. Works on relative paths with "/" and on full paths
    /// with the system's separator; the entry always comes back with "/". False for a path outside any archive.
    /// </summary>
    public static bool TrySplit(string path, out string archivePath, out string entryName)
    {
        int start = 0;
        while (true)
        {
            int marker = path.IndexOf(ZipExtension + "!", start, StringComparison.OrdinalIgnoreCase);
            if (marker < 0)
            {
                archivePath = "";
                entryName = "";
                return false;
            }

            int separator = marker + ZipExtension.Length + 1;
            if (separator < path.Length && path[separator] is '/' or '\\')
            {
                archivePath = path[..(marker + ZipExtension.Length)];
                entryName = path[(separator + 1)..].Replace('\\', '/');
                return true;
            }

            start = separator;
        }
    }

    /// <summary>
    /// The files an archive holds, folders left out. Throws <see cref="InvalidDataException"/> for a damaged
    /// archive and <see cref="IOException"/> when it can't be opened.
    /// </summary>
    public static IReadOnlyList<ArchiveEntry> List(string archiveFullPath)
    {
        using FileStream file = LibraryFiles.OpenRead(archiveFullPath);
        using var archive = new ZipArchive(file, ZipArchiveMode.Read);
        return [.. archive.Entries
            .Where(entry => entry.Name.Length > 0)
            .Select(entry => new ArchiveEntry(entry.FullName.Replace('\\', '/'), entry.Length))];
    }

    /// <summary>
    /// Opens an entry for reading front to back. The stream can't seek; disposing it closes the archive too.
    /// Throws <see cref="FileNotFoundException"/> when the archive has no such entry any more.
    /// </summary>
    public static Stream OpenEntry(string archiveFullPath, string entryName)
    {
        FileStream file = LibraryFiles.OpenRead(archiveFullPath);
        bool handedOver = false;
        try
        {
            var archive = new ZipArchive(file, ZipArchiveMode.Read);
            ZipArchiveEntry entry = Find(archive, entryName)
                ?? throw new FileNotFoundException($"\"{entryName}\" is not in {archiveFullPath}.", entryName);
            var stream = new EntryStream(entry.Open(), archive, entry.Length);
            handedOver = true;
            return stream;
        }
        finally
        {
            // Once the entry stream exists it owns the file; before that nothing else would close it.
            if (!handedOver)
            {
                file.Dispose();
            }
        }
    }

    /// <summary>
    /// A real file for an entry, for programs that need one (the slicer): unpacked into <paramref name="cacheFolder"/>
    /// under its own name, once; a later call finds it there while the archive is unchanged.
    /// </summary>
    public static string Extract(string archiveFullPath, string entryName, string cacheFolder)
    {
        var archive = new FileInfo(archiveFullPath);
        string key = $"{Path.GetFullPath(archiveFullPath)}|{archive.Length}|{archive.LastWriteTimeUtc.Ticks}|{entryName}";
        string folder = Path.Combine(cacheFolder, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key)).AsSpan(0, 8)));
        string target = Path.Combine(folder, Path.GetFileName(entryName));
        if (File.Exists(target))
        {
            return target;
        }

        Directory.CreateDirectory(folder);
        string partial = target + ".part";
        using (Stream entry = OpenEntry(archiveFullPath, entryName))
        using (FileStream copy = File.Create(partial))
        {
            entry.CopyTo(copy);
        }

        // Only a complete copy gets the real name, so a crash never leaves a half file for the slicer.
        File.Move(partial, target, overwrite: true);
        return target;
    }

    private static ZipArchiveEntry? Find(ZipArchive archive, string entryName)
    {
        return archive.GetEntry(entryName)
            ?? archive.Entries.FirstOrDefault(entry => entry.FullName.Replace('\\', '/') == entryName);
    }

    /// <summary>An entry's stream that also closes its archive, and knows its unpacked length.</summary>
    private sealed class EntryStream(Stream inner, ZipArchive archive, long length) : Stream
    {
        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => length;

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            return inner.Read(buffer, offset, count);
        }

        public override int Read(Span<byte> buffer)
        {
            return inner.Read(buffer);
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            throw new NotSupportedException();
        }

        public override void SetLength(long value)
        {
            throw new NotSupportedException();
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            throw new NotSupportedException();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                inner.Dispose();
                archive.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
