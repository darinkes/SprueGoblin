using System.Buffers.Binary;
using System.Globalization;
using System.Numerics;
using SprueGoblin.Core.Scanning;

namespace SprueGoblin.Meshes;

/// <summary>Binary STL: an 80-byte header, the triangle count, then 50 bytes per triangle.</summary>
internal static class BinaryStlReader
{
    private const int HeaderLength = 84;
    private const int TriangleLength = 50;
    private const int TrianglesPerRead = 16 * 1024;

    public static IEnumerable<Triangle> Read(string path)
    {
        using Stream stream = OpenSequential(path);
        byte[] buffer = new byte[TriangleLength * TrianglesPerRead];

        // Read past the header rather than seek: a file inside an archive can only be read front to back.
        stream.ReadAtLeast(buffer.AsSpan(0, HeaderLength), HeaderLength, throwOnEndOfStream: false);
        while (true)
        {
            int read = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
            int triangles = read / TriangleLength;
            for (int index = 0; index < triangles; index++)
            {
                // Each record starts with a normal, which is skipped: the renderer computes its own.
                ReadOnlySpan<byte> record = buffer.AsSpan(index * TriangleLength, TriangleLength);
                yield return new Triangle(ReadVector(record[12..]), ReadVector(record[24..]), ReadVector(record[36..]));
            }

            if (read < buffer.Length)
            {
                yield break;
            }
        }
    }

    /// <summary>A mesh file on disk, or one inside a ZIP archive in the library, read front to back.</summary>
    internal static Stream OpenSequential(string path)
    {
        return LibraryFiles.OpenSequential(path);
    }

    private static Vector3 ReadVector(ReadOnlySpan<byte> bytes)
    {
        return new Vector3(
            BinaryPrimitives.ReadSingleLittleEndian(bytes),
            BinaryPrimitives.ReadSingleLittleEndian(bytes[4..]),
            BinaryPrimitives.ReadSingleLittleEndian(bytes[8..]));
    }
}

/// <summary>ASCII STL: "vertex x y z" lines grouped in loops. A loop with more than three vertices becomes a fan.</summary>
internal static class AsciiStlReader
{
    public static IEnumerable<Triangle> Read(string path)
    {
        using var reader = new StreamReader(BinaryStlReader.OpenSequential(path));
        List<Vector3> loop = [];
        while (reader.ReadLine() is { } line)
        {
            ReadOnlySpan<char> text = line.AsSpan().Trim();
            if (text.StartsWith("vertex", StringComparison.OrdinalIgnoreCase))
            {
                if (TextNumbers.TryParseVector(text["vertex".Length..], out Vector3 vertex))
                {
                    loop.Add(vertex);
                }
            }
            else if (text.StartsWith("endloop", StringComparison.OrdinalIgnoreCase))
            {
                foreach (Triangle triangle in Fan.Triangulate(loop))
                {
                    yield return triangle;
                }

                loop.Clear();
            }
        }
    }
}

/// <summary>Splits a convex polygon into triangles around its first corner.</summary>
internal static class Fan
{
    public static IEnumerable<Triangle> Triangulate(IReadOnlyList<Vector3> corners)
    {
        for (int index = 2; index < corners.Count; index++)
        {
            yield return new Triangle(corners[0], corners[index - 1], corners[index]);
        }
    }
}

internal static class TextNumbers
{
    /// <summary>Reads the first three numbers separated by spaces or tabs.</summary>
    public static bool TryParseVector(ReadOnlySpan<char> text, out Vector3 vector)
    {
        Span<float> values = stackalloc float[3];
        int count = 0;
        foreach (Range range in text.SplitAny(" \t"))
        {
            ReadOnlySpan<char> part = text[range];
            if (part.IsEmpty)
            {
                continue;
            }

            if (!float.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out values[count]))
            {
                break;
            }

            count++;
            if (count == 3)
            {
                vector = new Vector3(values[0], values[1], values[2]);
                return true;
            }
        }

        vector = default;
        return false;
    }
}
