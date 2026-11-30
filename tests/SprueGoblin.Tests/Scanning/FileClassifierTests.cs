using System.IO.Compression;
using System.Text;
using SprueGoblin.Core.Scanning;

namespace SprueGoblin.Tests.Scanning;

public sealed class FileClassifierTests
{
    [Fact]
    public void BinaryStl_IsRecognisedWithItsTriangleCount()
    {
        byte[] content = TestFiles.BinaryStl(triangles: 3);

        FileClassification result = Classify(content, "body.stl");

        Assert.Equal(FileKind.BinaryStl, result.Kind);
        Assert.Equal(3, result.TriangleCount);
    }

    [Fact]
    public void BinaryStl_WhoseHeaderStartsWithSolid_IsStillBinary()
    {
        // Many exporters write "solid <name>" into the binary header, so the length decides.
        byte[] content = TestFiles.BinaryStl(triangles: 2, header: "solid exported by some tool");

        FileClassification result = Classify(content, "arm.stl");

        Assert.Equal(FileKind.BinaryStl, result.Kind);
    }

    [Fact]
    public void AsciiStl_IsRecognised()
    {
        byte[] content = TestFiles.AsciiStl();

        FileClassification result = Classify(content, "head.STL");

        Assert.Equal(FileKind.AsciiStl, result.Kind);
        Assert.Null(result.TriangleCount);
    }

    [Fact]
    public void AsciiStl_WithByteOrderMark_IsRecognised()
    {
        byte[] content = [0xEF, 0xBB, 0xBF, .. TestFiles.AsciiStl()];

        FileClassification result = Classify(content, "head.stl");

        Assert.Equal(FileKind.AsciiStl, result.Kind);
    }

    [Fact]
    public void BinaryStl_WithPaddingAtTheEnd_IsStillBinary()
    {
        byte[] content = [.. TestFiles.BinaryStl(triangles: 3), 0, 0];

        FileClassification result = Classify(content, "body.stl");

        Assert.Equal(FileKind.BinaryStl, result.Kind);
        Assert.Equal(3, result.TriangleCount);
    }

    [Fact]
    public void BinaryStl_WithoutTriangleCount_IsCountedByItsLength()
    {
        // Some exporters leave the count at 0.
        byte[] content = TestFiles.BinaryStl(triangles: 4);
        BitConverter.GetBytes(0u).CopyTo(content, 80);

        FileClassification result = Classify(content, "body.stl");

        Assert.Equal(FileKind.BinaryStl, result.Kind);
        Assert.Equal(4, result.TriangleCount);
    }

    [Fact]
    public void WebPageSavedAsStl_IsAnAttachment()
    {
        // 134 bytes is 84 + 50: the length alone would pass for one triangle.
        string page = "<!DOCTYPE html><html><body>Download failed</body></html>".PadRight(134, ' ');

        FileClassification result = Classify(Encoding.ASCII.GetBytes(page), "body.stl");

        Assert.Equal(FileKind.Attachment, result.Kind);
    }

    [Fact]
    public void PngNamedStl_IsAnImage()
    {
        FileClassification result = Classify(TestFiles.Png(), "card_preview_body.stl");

        Assert.Equal(FileKind.Image, result.Kind);
    }

    [Theory]
    [InlineData("photo.jpg")]
    [InlineData("photo.png")]
    [InlineData("photo.stl")]
    public void Jpeg_IsAnImageWhateverItsName(string fileName)
    {
        FileClassification result = Classify(TestFiles.Jpeg(), fileName);

        Assert.Equal(FileKind.Image, result.Kind);
    }

    [Fact]
    public void Gif_IsAnImage()
    {
        FileClassification result = Classify(Encoding.ASCII.GetBytes("GIF89a......"), "spin.gif");

        Assert.Equal(FileKind.Image, result.Kind);
    }

    [Fact]
    public void WebP_IsAnImage()
    {
        byte[] content = [.. "RIFF"u8, 0, 0, 0, 0, .. "WEBPVP8 "u8];

        FileClassification result = Classify(content, "render.webp");

        Assert.Equal(FileKind.Image, result.Kind);
    }

    [Fact]
    public void ThreeMf_IsAZipWithAModel()
    {
        FileClassification result = Classify(TestFiles.Zip("3D/3dmodel.model"), "claw.3mf");

        Assert.Equal(FileKind.ThreeMf, result.Kind);
    }

    [Fact]
    public void ZipWithoutAModel_IsAnAttachment()
    {
        FileClassification result = Classify(TestFiles.Zip("parts/body.stl"), "parts.zip");

        Assert.Equal(FileKind.Attachment, result.Kind);
    }

    [Fact]
    public void Obj_IsRecognisedByItsVertexLines()
    {
        byte[] content = Encoding.ASCII.GetBytes("# Blender\nmtllib drone.mtl\no Drone\nv 1.0 2.0 3.0\nv 1 2 4\nv 2 2 3\nf 1 2 3\n");

        FileClassification result = Classify(content, "drone.obj");

        Assert.Equal(FileKind.Obj, result.Kind);
    }

    [Fact]
    public void ObjWithoutVertices_IsAnAttachment()
    {
        FileClassification result = Classify(Encoding.ASCII.GetBytes("<html>Not found</html>"), "drone.obj");

        Assert.Equal(FileKind.Attachment, result.Kind);
    }

    [Fact]
    public void StlThatIsNeitherBinaryNorAscii_IsAnAttachment()
    {
        // A download that broke off: too short for its triangle count, and no "solid".
        byte[] content = TestFiles.BinaryStl(triangles: 10)[..300];

        FileClassification result = Classify(content, "broken.stl");

        Assert.Equal(FileKind.Attachment, result.Kind);
    }

    [Fact]
    public void BinaryFileWithoutStlExtension_IsAnAttachment()
    {
        // The STL check only runs for .stl files: a .lys whose length happens to fit is no mesh.
        byte[] content = TestFiles.BinaryStl(triangles: 4);

        FileClassification result = Classify(content, "body.lys");

        Assert.Equal(FileKind.Attachment, result.Kind);
    }

    [Fact]
    public void EmptyFile_IsAnAttachment()
    {
        FileClassification result = Classify([], "empty.stl");

        Assert.Equal(FileKind.Attachment, result.Kind);
    }

    [Theory]
    [InlineData("kit/files/__MACOSX/._body.stl")]
    [InlineData("kit/__MACOSX/body.stl")]
    [InlineData("kit/files/._body.stl")]
    [InlineData("kit/.DS_Store")]
    [InlineData("kit/images/Thumbs.db")]
    [InlineData("kit/desktop.ini")]
    public void MacAndWindowsLeftovers_AreJunk(string relativePath)
    {
        Assert.True(FileClassifier.IsJunk(relativePath));
    }

    [Theory]
    [InlineData("__MACOSX")]
    [InlineData("__macosx")]
    [InlineData(".git")]
    [InlineData(".Trashes")]
    [InlineData(".Trash-1000")]
    [InlineData("$RECYCLE.BIN")]
    [InlineData("System Volume Information")]
    [InlineData("@eaDir")]
    [InlineData("#recycle")]
    public void SystemFolders_AreJunk(string name)
    {
        Assert.True(FileClassifier.IsJunkFolder(name));
    }

    [Theory]
    [InlineData("files")]
    [InlineData("MACOSX")]
    [InlineData("Supported")]
    [InlineData(".blend")]
    public void OrdinaryFolders_AreNotJunk(string name)
    {
        Assert.False(FileClassifier.IsJunkFolder(name));
    }

    [Theory]
    [InlineData("kit/files/body.stl")]
    [InlineData("kit/MACOSX notes.txt")]
    [InlineData("kit/files/_body.stl")]
    public void OrdinaryFiles_AreNotJunk(string relativePath)
    {
        Assert.False(FileClassifier.IsJunk(relativePath));
    }

    private static FileClassification Classify(byte[] content, string fileName)
    {
        using var stream = new MemoryStream(content);
        return FileClassifier.Classify(stream, fileName);
    }
}

/// <summary>Builds the bytes of small model and picture files for tests.</summary>
internal static class TestFiles
{
    public static byte[] BinaryStl(int triangles, string header = "binary stl")
    {
        byte[] content = new byte[84 + (50 * triangles)];
        Encoding.ASCII.GetBytes(header).CopyTo(content, 0);
        BitConverter.GetBytes((uint)triangles).CopyTo(content, 80);
        return content;
    }

    public static byte[] AsciiStl()
    {
        return Encoding.ASCII.GetBytes("""
            solid head
              facet normal 0 0 1
                outer loop
                  vertex 0 0 0
                  vertex 1 0 0
                  vertex 0 1 0
                endloop
              endfacet
            endsolid head
            """);
    }

    public static byte[] Png()
    {
        return [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0x0D];
    }

    public static byte[] Jpeg()
    {
        return [0xFF, 0xD8, 0xFF, 0xE0, 0, 0x10, (byte)'J', (byte)'F', (byte)'I', (byte)'F'];
    }

    public static byte[] Zip(string entryName)
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            ZipArchiveEntry entry = archive.CreateEntry(entryName);
            using Stream entryStream = entry.Open();
            entryStream.Write("<model/>"u8);
        }

        return stream.ToArray();
    }
}
