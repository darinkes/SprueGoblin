using System.Numerics;
using SprueGoblin.Core.Scanning;

namespace SprueGoblin.Meshes;

/// <summary>One triangle of a mesh, in millimetres.</summary>
public readonly record struct Triangle(Vector3 A, Vector3 B, Vector3 C);

/// <summary>A mesh whose triangles can be read as often as needed, one at a time.</summary>
public interface ITriangleSource
{
    /// <summary>Reads the triangles from the file again on every call; a 440 MB mesh never sits in memory.</summary>
    IEnumerable<Triangle> Triangles();
}

/// <summary>Opens mesh files of the kinds the scanner recognises.</summary>
public static class MeshFile
{
    public static ITriangleSource Open(string path, FileKind kind)
    {
        return kind switch
        {
            FileKind.BinaryStl => new FileTriangleSource(path, BinaryStlReader.Read),
            FileKind.AsciiStl => new FileTriangleSource(path, AsciiStlReader.Read),
            FileKind.Obj => new FileTriangleSource(path, ObjReader.Read),
            FileKind.ThreeMf => new FileTriangleSource(path, ThreeMfReader.Read),
            _ => throw new ArgumentException($"{kind} is not a mesh.", nameof(kind)),
        };
    }

    private sealed class FileTriangleSource(string path, Func<string, IEnumerable<Triangle>> read) : ITriangleSource
    {
        public IEnumerable<Triangle> Triangles()
        {
            return read(path);
        }
    }
}

/// <summary>A mesh turned a number of quarter turns about its X axis, as the user stood it up.</summary>
public static class TurnedMesh
{
    /// <summary>One turn makes a mesh exported with Y up stand with Z up, as the renderer and slicers expect.</summary>
    public static ITriangleSource Turn(ITriangleSource mesh, int quarterTurns)
    {
        int turns = ((quarterTurns % 4) + 4) % 4;
        return turns == 0 ? mesh : new Turned(mesh, turns);
    }

    private sealed class Turned(ITriangleSource mesh, int turns) : ITriangleSource
    {
        public IEnumerable<Triangle> Triangles()
        {
            foreach (Triangle triangle in mesh.Triangles())
            {
                yield return new Triangle(Turn(triangle.A), Turn(triangle.B), Turn(triangle.C));
            }
        }

        private Vector3 Turn(Vector3 point)
        {
            for (int turn = 0; turn < turns; turn++)
            {
                point = new Vector3(point.X, -point.Z, point.Y);
            }

            return point;
        }
    }
}
