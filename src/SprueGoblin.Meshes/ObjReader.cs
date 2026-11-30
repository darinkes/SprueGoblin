using System.Globalization;
using System.Numerics;

namespace SprueGoblin.Meshes;

/// <summary>
/// Wavefront OBJ: "v" lines and "f" lines that refer to them, 1-based or counted back from the end when negative.
/// Texture and normal indices ("1/2/3") and materials are ignored; polygons become fans.
/// </summary>
internal static class ObjReader
{
    public static IEnumerable<Triangle> Read(string path)
    {
        using var reader = new StreamReader(BinaryStlReader.OpenSequential(path));
        List<Vector3> vertices = [];
        List<Vector3> face = [];
        while (reader.ReadLine() is { } line)
        {
            if (line.StartsWith("v ", StringComparison.Ordinal) || line.StartsWith("v\t", StringComparison.Ordinal))
            {
                if (TextNumbers.TryParseVector(line.AsSpan(2), out Vector3 vertex))
                {
                    vertices.Add(vertex);
                }
            }
            else if (line.StartsWith("f ", StringComparison.Ordinal) || line.StartsWith("f\t", StringComparison.Ordinal))
            {
                if (TryReadFace(line.AsSpan(2), vertices, face))
                {
                    foreach (Triangle triangle in Fan.Triangulate(face))
                    {
                        yield return triangle;
                    }
                }
            }
        }
    }

    /// <summary>False when a corner refers to a vertex that does not exist; such a face is skipped.</summary>
    private static bool TryReadFace(ReadOnlySpan<char> text, List<Vector3> vertices, List<Vector3> face)
    {
        face.Clear();
        foreach (Range range in text.SplitAny(" \t"))
        {
            ReadOnlySpan<char> corner = text[range];
            if (corner.IsEmpty)
            {
                continue;
            }

            int slash = corner.IndexOf('/');
            ReadOnlySpan<char> vertexIndex = slash < 0 ? corner : corner[..slash];
            if (!int.TryParse(vertexIndex, NumberStyles.Integer, CultureInfo.InvariantCulture, out int index))
            {
                return false;
            }

            int position = index < 0 ? vertices.Count + index : index - 1;
            if (position < 0 || position >= vertices.Count)
            {
                return false;
            }

            face.Add(vertices[position]);
        }

        return face.Count >= 3;
    }
}
