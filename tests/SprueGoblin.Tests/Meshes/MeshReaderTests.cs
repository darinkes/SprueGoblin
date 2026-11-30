using System.IO.Compression;
using System.Numerics;
using System.Text;
using SprueGoblin.Core.Scanning;
using SprueGoblin.Meshes;
using SprueGoblin.Tests.Scanning;

namespace SprueGoblin.Tests.Meshes;

public sealed class MeshReaderTests : IDisposable
{
    private static readonly Triangle s_first = new(new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(0, 1, 0));
    private static readonly Triangle s_second = new(new Vector3(0, 0, 1), new Vector3(1, 0, 1), new Vector3(0, 1, 2.5f));

    private readonly TemporaryFolder _folder = new();

    public void Dispose()
    {
        _folder.Dispose();
    }

    [Fact]
    public void BinaryStl_GivesItsTriangles()
    {
        string path = Write("part.stl", MeshFiles.BinaryStl(s_first, s_second));

        Assert.Equal([s_first, s_second], Read(path, FileKind.BinaryStl));
    }

    [Fact]
    public void BinaryStl_CanBeReadTwice()
    {
        // The renderer goes over a mesh twice: once for its size, once to draw it.
        string path = Write("part.stl", MeshFiles.BinaryStl(s_first, s_second));
        ITriangleSource mesh = MeshFile.Open(path, FileKind.BinaryStl);

        Assert.Equal(mesh.Triangles().ToArray(), mesh.Triangles().ToArray());
    }

    [Fact]
    public void BinaryStl_CutShort_GivesTheCompleteTriangles()
    {
        byte[] content = MeshFiles.BinaryStl(s_first, s_second);
        string path = Write("part.stl", content[..^10]);

        Assert.Equal([s_first], Read(path, FileKind.BinaryStl));
    }

    [Fact]
    public void AsciiStl_GivesItsTriangles()
    {
        string text = """
            solid part
              facet normal 0 0 1
                outer loop
                  vertex 0 0 0
                  vertex 1.0e+00 0 0
                  vertex 0 1 0
                endloop
              endfacet
              FACET NORMAL 0 0 1
                OUTER LOOP
                  VERTEX 0 0 1
                  VERTEX 1 0 1
                  VERTEX 0 1 2.5
                ENDLOOP
              ENDFACET
            endsolid part
            """.Replace("\n", "\r\n", StringComparison.Ordinal);
        string path = Write("part.stl", Encoding.ASCII.GetBytes(text));

        Assert.Equal([s_first, s_second], Read(path, FileKind.AsciiStl));
    }

    [Fact]
    public void Obj_SplitsPolygonsIntoTriangles()
    {
        string text = """
            # A square and a triangle
            mtllib part.mtl
            o Part
            v 0 0 0
            v 1 0 0
            v 1 1 0
            v 0 1 0 1.0
            vt 0 0
            vn 0 0 1
            usemtl Grey
            f 1/1/1 2/1/1 3/1/1 4/1/1
            f -4//1 -3//1 -1//1
            """;
        string path = Write("part.obj", Encoding.ASCII.GetBytes(text));

        Triangle[] triangles = Read(path, FileKind.Obj);

        Assert.Equal(
            [
                new Triangle(new(0, 0, 0), new(1, 0, 0), new(1, 1, 0)),
                new Triangle(new(0, 0, 0), new(1, 1, 0), new(0, 1, 0)),
                new Triangle(new(0, 0, 0), new(1, 0, 0), new(0, 1, 0)),
            ],
            triangles);
    }

    [Fact]
    public void Obj_FaceWithAMissingVertex_IsSkipped()
    {
        string path = Write("part.obj", Encoding.ASCII.GetBytes("v 0 0 0\nv 1 0 0\nv 0 1 0\nf 1 2 9\nf 1 2 3\n"));

        Assert.Equal([s_first], Read(path, FileKind.Obj));
    }

    [Fact]
    public void ThreeMf_GivesTheBuildItemsTriangles()
    {
        string model = ThreeMfModel(
            unit: "millimeter",
            resources: $"""<object id="1" type="model">{MeshXml}</object><object id="9" type="model">{MeshXml}</object>""",
            build: """<item objectid="1" transform="1 0 0 0 1 0 0 0 1 10 20 30" />""");
        string path = Write("part.3mf", MeshFiles.Zip(("3D/3dmodel.model", model)));

        Triangle[] triangles = Read(path, FileKind.ThreeMf);

        // Object 9 is not in the build, so it is not printed and not drawn.
        Triangle moved = Assert.Single(triangles);
        Assert.Equal(new Triangle(new(10, 20, 30), new(11, 20, 30), new(10, 21, 30)), moved);
    }

    [Fact]
    public void ThreeMf_InCentimetres_IsConvertedToMillimetres()
    {
        string model = ThreeMfModel(
            unit: "centimeter",
            resources: $"""<object id="1" type="model">{MeshXml}</object>""",
            build: """<item objectid="1" />""");
        string path = Write("part.3mf", MeshFiles.Zip(("3D/3dmodel.model", model)));

        Triangle triangle = Assert.Single(Read(path, FileKind.ThreeMf));

        Assert.Equal(new Vector3(10, 0, 0), triangle.B);
    }

    [Fact]
    public void ThreeMf_FromBambuStudio_FollowsComponentsIntoOtherModelFiles()
    {
        string root = ThreeMfModel(
            unit: "millimeter",
            resources: """
                <object id="6" type="model">
                  <components>
                    <component p:path="/3D/Objects/object_1.model" objectid="1" transform="1 0 0 0 1 0 0 0 1 5 0 0" />
                    <component p:path="/3D/Objects/object_1.model" objectid="2" />
                  </components>
                </object>
                """,
            build: """<item objectid="6" transform="1 0 0 0 1 0 0 0 1 0 0 100" />""");
        string objects = ThreeMfModel(
            unit: "millimeter",
            resources: $"""<object id="1" type="model">{MeshXml}</object><object id="2" type="model">{MeshXml}</object>""",
            build: "");
        string path = Write("part.3mf", MeshFiles.Zip(("3D/3dmodel.model", root), ("3D/Objects/object_1.model", objects)));

        Triangle[] triangles = Read(path, FileKind.ThreeMf);

        Assert.Equal(
            [
                new Triangle(new(5, 0, 100), new(6, 0, 100), new(5, 1, 100)),
                new Triangle(new(0, 0, 100), new(1, 0, 100), new(0, 1, 100)),
            ],
            triangles);
    }

    [Fact]
    public void ThreeMf_EmbeddedThumbnail_IsFound()
    {
        byte[] picture = TestFiles.Png();
        string path = Write("part.3mf", MeshFiles.Zip(("3D/3dmodel.model", "<model />"u8.ToArray()), ("Metadata/thumbnail.png", picture)));

        Assert.Equal(picture, ThreeMfThumbnail.Read(path));
    }

    [Fact]
    public void ThreeMf_BambuPlatePicture_IsFound()
    {
        byte[] picture = TestFiles.Png();
        string path = Write("part.3mf", MeshFiles.Zip(("3D/3dmodel.model", "<model />"u8.ToArray()), ("Metadata/plate_1.png", picture), ("Metadata/plate_1_small.png", [1, 2])));

        Assert.Equal(picture, ThreeMfThumbnail.Read(path));
    }

    [Fact]
    public void ThreeMf_WithoutThumbnail_GivesNull()
    {
        string path = Write("part.3mf", MeshFiles.Zip(("3D/3dmodel.model", "<model />")));

        Assert.Null(ThreeMfThumbnail.Read(path));
    }

    private const string MeshXml = """
        <mesh>
          <vertices><vertex x="0" y="0" z="0" /><vertex x="1" y="0" z="0" /><vertex x="0" y="1" z="0" /></vertices>
          <triangles><triangle v1="0" v2="1" v3="2" /></triangles>
        </mesh>
        """;

    private static string ThreeMfModel(string unit, string resources, string build)
    {
        return $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <model unit="{unit}" xmlns="http://schemas.microsoft.com/3dmanufacturing/core/2015/02"
                   xmlns:p="http://schemas.microsoft.com/3dmanufacturing/production/2015/06">
              <resources>{resources}</resources>
              <build>{build}</build>
            </model>
            """;
    }

    private static Triangle[] Read(string path, FileKind kind)
    {
        return [.. MeshFile.Open(path, kind).Triangles()];
    }

    private string Write(string name, byte[] content)
    {
        string path = _folder.Combine(name);
        File.WriteAllBytes(path, content);
        return path;
    }
}

/// <summary>Builds mesh files for tests.</summary>
internal static class MeshFiles
{
    public static byte[] BinaryStl(params Triangle[] triangles)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(new byte[80]);
        writer.Write((uint)triangles.Length);
        foreach (Triangle triangle in triangles)
        {
            var normal = Vector3.Normalize(Vector3.Cross(triangle.B - triangle.A, triangle.C - triangle.A));
            foreach (Vector3 vector in new[] { normal, triangle.A, triangle.B, triangle.C })
            {
                writer.Write(vector.X);
                writer.Write(vector.Y);
                writer.Write(vector.Z);
            }

            writer.Write((ushort)0);
        }

        writer.Flush();
        return stream.ToArray();
    }

    public static byte[] Zip(params (string Name, string Text)[] entries)
    {
        return Zip([.. entries.Select(entry => (entry.Name, Encoding.UTF8.GetBytes(entry.Text)))]);
    }

    public static byte[] Zip(params (string Name, byte[] Content)[] entries)
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach ((string name, byte[] content) in entries)
            {
                using Stream entryStream = archive.CreateEntry(name).Open();
                entryStream.Write(content);
            }
        }

        return stream.ToArray();
    }
}
