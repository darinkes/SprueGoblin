using System.IO.Compression;
using System.Text;

namespace SprueGoblin.Core.Scanning;

/// <summary>What a file in a model library really is, whatever its extension claims.</summary>
public enum FileKind
{
    /// <summary>macOS and Windows leftovers (__MACOSX, ._*, .DS_Store, Thumbs.db). Never listed.</summary>
    Junk,
    BinaryStl,
    AsciiStl,
    Obj,
    ThreeMf,
    /// <summary>PNG, JPEG, GIF or WebP; also the previews Thingiverse downloads name ".stl".</summary>
    Image,
    /// <summary>Anything else: archives, slicer projects, texts, broken downloads.</summary>
    Attachment,
}

public static class FileKindExtensions
{
    public static bool IsMesh(this FileKind kind)
    {
        return kind is FileKind.BinaryStl or FileKind.AsciiStl or FileKind.Obj or FileKind.ThreeMf;
    }
}

/// <param name="TriangleCount">Known without reading the mesh only for binary STL, from its header.</param>
public sealed record FileClassification(FileKind Kind, long? TriangleCount = null);

/// <summary>
/// Classifies library files by their first bytes. Real libraries lie: a quarter of the ".stl" files in the
/// maintainer's library were PNG previews. Images and ZIP-based 3MF have magic bytes and are recognised whatever
/// they are called. STL and OBJ have none, so the extension picks which check runs and the content confirms it.
/// </summary>
public static class FileClassifier
{
    private const int BinaryStlHeaderLength = 84;
    private const int BinaryStlTriangleLength = 50;

    // An OBJ file starts with comments, object and material lines; its first vertex comes early.
    private const int ObjProbeLength = 64 * 1024;

    private static readonly string[] s_junkFileNames = [".DS_Store", "Thumbs.db", "desktop.ini"];

    // macOS archive leftovers and volume folders, recycle bins of Windows, Synology and Linux desktops, Windows'
    // own volume folder, version control. Not every folder starting with a dot: the maintainer's library keeps
    // a 188 MB Blender rig in one called ".blend".
    private static readonly string[] s_junkFolderNames =
    [
        "__MACOSX", ".Spotlight-V100", ".fseventsd", ".TemporaryItems", ".DocumentRevisions-V100", ".Trashes",
        "$RECYCLE.BIN", "System Volume Information", "@eaDir", "#recycle", ".git", ".svn", ".hg",
    ];

    /// <summary>
    /// True for files that only exist because an archive was packed on a Mac or a folder was opened on Windows, and
    /// for anything inside a junk folder. The path uses "/" only: on Linux "\" is part of a file name.
    /// </summary>
    public static bool IsJunk(string relativePath)
    {
        string[] segments = relativePath.Split('/');
        string fileName = segments[^1];
        if (fileName.StartsWith("._", StringComparison.Ordinal))
        {
            return true;
        }

        if (s_junkFileNames.Contains(fileName, StringComparer.OrdinalIgnoreCase))
        {
            return true;
        }

        return segments[..^1].Any(IsJunkFolder);
    }

    /// <summary>Folders that are never part of a download: system, recycle-bin and version-control folders.</summary>
    public static bool IsJunkFolder(string name)
    {
        // Linux desktops name their recycle bins ".Trash" or ".Trash-<user id>".
        bool isTrash = name.StartsWith(".Trash", StringComparison.OrdinalIgnoreCase);
        return isTrash || s_junkFolderNames.Contains(name, StringComparer.OrdinalIgnoreCase);
    }

    public static FileClassification Classify(string path)
    {
        using FileStream stream = LibraryFiles.OpenRead(path);
        return Classify(stream, Path.GetFileName(path));
    }

    /// <summary>How many first bytes <see cref="ClassifyStart"/> needs to tell every kind it can tell.</summary>
    public const int StartLength = ObjProbeLength;

    /// <summary>
    /// Classifies a file from its first bytes and its length, for files that can only be read front to back, as
    /// those inside a ZIP archive. A 3MF needs its whole archive, so inside an archive it counts as an attachment.
    /// </summary>
    public static FileClassification ClassifyStart(byte[] start, long length, string fileName)
    {
        using var stream = new StartOfFile(start, length);
        return Classify(stream, fileName);
    }

    /// <summary>Classifies the content of a seekable stream; <paramref name="fileName"/> only chooses the STL and OBJ checks.</summary>
    public static FileClassification Classify(Stream stream, string fileName)
    {
        long length = stream.Length;
        byte[] header = new byte[BinaryStlHeaderLength];
        int headerLength = stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false);
        ReadOnlySpan<byte> start = header.AsSpan(0, headerLength);

        if (IsImage(start))
        {
            return new FileClassification(FileKind.Image);
        }

        if (start.StartsWith("PK\x03\x04"u8))
        {
            return new FileClassification(IsThreeMf(stream) ? FileKind.ThreeMf : FileKind.Attachment);
        }

        string extension = Path.GetExtension(fileName);
        if (extension.Equals(".stl", StringComparison.OrdinalIgnoreCase))
        {
            return ClassifyStl(stream, start, length);
        }

        if (extension.Equals(".obj", StringComparison.OrdinalIgnoreCase) && HasObjVertices(stream))
        {
            return new FileClassification(FileKind.Obj);
        }

        return new FileClassification(FileKind.Attachment);
    }

    private static bool IsImage(ReadOnlySpan<byte> start)
    {
        bool isPng = start.StartsWith((ReadOnlySpan<byte>)[0x89, (byte)'P', (byte)'N', (byte)'G']);
        bool isJpeg = start.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]);
        bool isGif = start.StartsWith("GIF8"u8);
        bool isWebP = start.Length >= 12 && start.StartsWith("RIFF"u8) && start[8..12].SequenceEqual("WEBP"u8);
        return isPng || isJpeg || isGif || isWebP;
    }

    private static bool IsThreeMf(Stream stream)
    {
        stream.Position = 0;
        try
        {
            using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
            return archive.Entries.Any(entry => entry.FullName.Equals("3D/3dmodel.model", StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception e) when (e is InvalidDataException or IOException)
        {
            // A ZIP header with a broken directory: not a model we can open.
            return false;
        }
    }

    /// <summary>
    /// A binary STL is 84 bytes plus 50 per triangle, its triangle count at offset 80. Many binary files begin
    /// with "solid" too, so the length is checked first and "solid" only counts when it does not fit. Two
    /// exporter habits are tolerated: a few bytes of padding at the end, and a count left at 0, in which case
    /// the length tells. Text such as a web page saved as .stl gives an absurd count and fits neither.
    /// </summary>
    private static FileClassification ClassifyStl(Stream stream, ReadOnlySpan<byte> start, long length)
    {
        if (start.Length == BinaryStlHeaderLength)
        {
            uint triangles = BitConverter.ToUInt32(start[80..84]);
            long bodyLength = length - BinaryStlHeaderLength;
            long padding = bodyLength - ((long)BinaryStlTriangleLength * triangles);
            if (padding >= 0 && padding < BinaryStlTriangleLength && (triangles > 0 || padding == 0))
            {
                return new FileClassification(FileKind.BinaryStl, triangles);
            }

            if (triangles == 0 && bodyLength % BinaryStlTriangleLength == 0)
            {
                return new FileClassification(FileKind.BinaryStl, bodyLength / BinaryStlTriangleLength);
            }
        }

        if (IsAsciiStl(stream))
        {
            return new FileClassification(FileKind.AsciiStl);
        }

        return new FileClassification(FileKind.Attachment);
    }

    private static bool IsAsciiStl(Stream stream)
    {
        // Read as Latin-1, a UTF-8 byte order mark shows up as these three characters.
        const string ByteOrderMark = "ï»¿";
        string text = ReadStartAsText(stream, 1024);
        if (text.StartsWith(ByteOrderMark, StringComparison.Ordinal))
        {
            text = text[ByteOrderMark.Length..];
        }

        bool startsWithSolid = text.TrimStart().StartsWith("solid", StringComparison.OrdinalIgnoreCase);
        bool hasFacetOrEnd = text.Contains("facet", StringComparison.OrdinalIgnoreCase)
            || text.Contains("endsolid", StringComparison.OrdinalIgnoreCase);
        return startsWithSolid && hasFacetOrEnd;
    }

    private static bool HasObjVertices(Stream stream)
    {
        string text = ReadStartAsText(stream, ObjProbeLength);
        foreach (string line in text.Split('\n'))
        {
            if (line.StartsWith("v ", StringComparison.Ordinal) || line.StartsWith("v\t", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static string ReadStartAsText(Stream stream, int maximumLength)
    {
        stream.Position = 0;
        byte[] buffer = new byte[maximumLength];
        int read = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
        return Encoding.Latin1.GetString(buffer, 0, read);
    }

    /// <summary>The first bytes of a file standing in for all of it: it reports the whole length, and ends early.</summary>
    private sealed class StartOfFile(byte[] start, long length) : Stream
    {
        private long _position;

        public override bool CanRead => true;

        public override bool CanSeek => true;

        public override bool CanWrite => false;

        public override long Length => length;

        public override long Position
        {
            get => _position;
            set => _position = value;
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_position >= start.Length)
            {
                return 0;
            }

            int read = (int)Math.Min(count, start.Length - _position);
            Array.Copy(start, _position, buffer, offset, read);
            _position += read;
            return read;
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            _position = origin switch
            {
                SeekOrigin.Begin => offset,
                SeekOrigin.Current => _position + offset,
                _ => length + offset,
            };
            return _position;
        }

        public override void Flush()
        {
        }

        public override void SetLength(long value)
        {
            throw new NotSupportedException();
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            throw new NotSupportedException();
        }
    }
}
