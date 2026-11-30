using System.Numerics;
using SprueGoblin.Meshes;

namespace SprueGoblin.Tests.Meshes;

public sealed class PreviewRendererTests
{
    private const int MainSize = 128;
    private const int SheetCellSize = 96;

    [Fact]
    public void Facts_OfACube()
    {
        Preview preview = PreviewRenderer.Render(Shapes.Cube(10), MainSize, SheetCellSize);

        Assert.Equal(12, preview.Facts.TriangleCount);
        Assert.Equal(new Vector3(0, 0, 0), preview.Facts.Minimum);
        Assert.Equal(new Vector3(10, 10, 10), preview.Facts.Maximum);
        Assert.Equal(new Vector3(10, 10, 10), preview.Facts.Size);
        Assert.Equal(1000, preview.Facts.Volume, precision: 3);
    }

    [Fact]
    public void Volume_DoesNotDependOnWhichWayTheTrianglesTurn()
    {
        Triangle[] inward = [.. Shapes.Cube(10).Triangles().Select(triangle => new Triangle(triangle.A, triangle.C, triangle.B))];

        Preview preview = PreviewRenderer.Render(new Shapes.Fixed(inward), MainSize, SheetCellSize);

        Assert.Equal(1000, preview.Facts.Volume, precision: 3);
    }

    [Fact]
    public void EmptyMesh_HasNoPictures()
    {
        Preview preview = PreviewRenderer.Render(new Shapes.Fixed([]), MainSize, SheetCellSize);

        Assert.Equal(0, preview.Facts.TriangleCount);
        Assert.Null(preview.Main);
        Assert.Null(preview.Sheet);
    }

    [Fact]
    public void FlatMesh_IsDrawnWithoutDividingByZero()
    {
        Triangle flat = new(new(0, 0, 0), new(10, 0, 0), new(0, 10, 0));

        Preview preview = PreviewRenderer.Render(new Shapes.Fixed([flat]), MainSize, SheetCellSize);

        Assert.NotNull(preview.Main);
        Assert.True(OpaquePixels(preview.Main) > 0);
    }

    [Fact]
    public void Pictures_HaveTheAskedSizes()
    {
        Preview preview = PreviewRenderer.Render(Shapes.Cube(10), MainSize, SheetCellSize);

        Assert.Equal((MainSize, MainSize), (preview.Main!.Width, preview.Main.Height));
        Assert.Equal((2 * SheetCellSize, 2 * SheetCellSize), (preview.Sheet!.Width, preview.Sheet.Height));
    }

    [Fact]
    public void Cube_FillsTheMiddleOfAClearPicture()
    {
        Preview preview = PreviewRenderer.Render(Shapes.Cube(10), MainSize, SheetCellSize);
        RgbaImage main = preview.Main!;

        Assert.Equal(0, main.Alpha(0, 0));
        Assert.Equal(0, main.Alpha(MainSize - 1, MainSize - 1));
        Assert.Equal(255, main.Alpha(MainSize / 2, MainSize / 2));
        (int left, int top, int right, int bottom) = OpaqueBounds(main);
        Assert.InRange((left + right) / 2.0, (MainSize / 2.0) - 2, (MainSize / 2.0) + 2);
        Assert.InRange((top + bottom) / 2.0, (MainSize / 2.0) - 2, (MainSize / 2.0) + 2);
        Assert.True(Math.Max(right - left, bottom - top) > MainSize * 0.8, "The cube should fill most of the picture.");
    }

    [Fact]
    public void Cube_FromAbove_ShowsThreeFacesInDifferentLight()
    {
        // The three-quarter view sees the top, the front and the right side; each faces the light differently.
        Preview preview = PreviewRenderer.Render(Shapes.Cube(10), MainSize, SheetCellSize);
        RgbaImage main = preview.Main!;
        (int left, int top, int right, int bottom) = OpaqueBounds(main);
        int middleX = (left + right) / 2;
        int topFace = top + ((bottom - top) / 6);
        int lowerHalf = top + ((bottom - top) * 3 / 4);

        int topBrightness = main.Brightness(middleX, topFace);
        int frontBrightness = main.Brightness(left + ((middleX - left) / 2), lowerHalf);
        int sideBrightness = main.Brightness(middleX + ((right - middleX) / 2), lowerHalf);

        Assert.Equal(3, new[] { topBrightness, frontBrightness, sideBrightness }.Distinct().Count());
    }

    [Fact]
    public void Pyramid_SeenFromTheFront_IsWideAtTheBottom()
    {
        Preview preview = PreviewRenderer.Render(Shapes.Pyramid(10), MainSize, SheetCellSize);
        RgbaImage sheet = preview.Sheet!;

        // The front view is the sheet's top left cell.
        int bottomWidth = OpaqueRunWidth(sheet, row: SheetCellSize * 85 / 100, SheetCellSize);
        int topWidth = OpaqueRunWidth(sheet, row: SheetCellSize * 25 / 100, SheetCellSize);
        Assert.True(bottomWidth > 2 * topWidth, $"bottom {bottomWidth}, top {topWidth}");
    }

    [Theory]
    [InlineData("cube")]
    [InlineData("pyramid")]
    public void Render_MatchesTheExpectedPictures(string shape)
    {
        ITriangleSource mesh = shape == "cube" ? Shapes.Cube(10) : Shapes.Pyramid(10);

        Preview preview = PreviewRenderer.Render(mesh, MainSize, SheetCellSize);

        ExpectedImages.AssertMatches($"{shape}-main", preview.Main!);
        ExpectedImages.AssertMatches($"{shape}-sheet", preview.Sheet!);
    }

    [Fact]
    public void ShrinkToJpeg_MakesBigPicturesSmallAndLeavesSmallOnesAlone()
    {
        using var folder = new TemporaryFolder();
        string big = folder.Combine("big.png");
        string small = folder.Combine("small.png");
        File.WriteAllBytes(big, ImageCodec.EncodePng(new RgbaImage(2000, 1000)));
        File.WriteAllBytes(small, ImageCodec.EncodePng(new RgbaImage(300, 200)));

        RgbaImage shrunk = ImageCodec.Decode(ImageCodec.ShrinkToJpeg(big, 1024)!);
        RgbaImage kept = ImageCodec.Decode(ImageCodec.ShrinkToJpeg(small, 1024)!);

        Assert.Equal((1024, 512), (shrunk.Width, shrunk.Height));
        Assert.Equal((300, 200), (kept.Width, kept.Height));
    }

    [Fact]
    public void ShrinkToJpeg_OfNoPicture_IsNull()
    {
        using var folder = new TemporaryFolder();
        string path = folder.Combine("not a picture.jpg");
        File.WriteAllText(path, "hello");

        Assert.Null(ImageCodec.ShrinkToJpeg(path, 1024));
    }

    [Fact]
    public void AContactSheet_BecomesAJpegOnWhite()
    {
        // llama.cpp's server reads no WebP; JPEG has no transparency, so the clear background turns white, not black.
        var sheet = new RgbaImage(2, 1);
        sheet.Pixels.AsSpan(4, 3).Fill(128);
        sheet.Pixels[7] = 255;
        byte[] webp = ImageCodec.EncodeWebP(sheet, quality: 100);

        byte[] jpeg = ImageCodec.ToJpeg(webp);

        Assert.Equal([0xFF, 0xD8], jpeg[..2]);
        RgbaImage decoded = ImageCodec.Decode(jpeg);
        Assert.True(decoded.Pixels[0] > 240, "The clear pixel is white.");
        Assert.InRange(decoded.Pixels[4], 100, 160);
    }

    [Fact]
    public void WebP_KeepsTheTransparency()
    {
        Preview preview = PreviewRenderer.Render(Shapes.Cube(10), MainSize, SheetCellSize);

        RgbaImage decoded = ImageCodec.Decode(ImageCodec.EncodeWebP(preview.Main!));

        Assert.Equal(0, decoded.Alpha(0, 0));
        Assert.Equal(255, decoded.Alpha(MainSize / 2, MainSize / 2));
    }

    private static int OpaquePixels(RgbaImage image)
    {
        int count = 0;
        for (int y = 0; y < image.Height; y++)
        {
            for (int x = 0; x < image.Width; x++)
            {
                count += image.Alpha(x, y) > 0 ? 1 : 0;
            }
        }

        return count;
    }

    private static (int Left, int Top, int Right, int Bottom) OpaqueBounds(RgbaImage image)
    {
        int left = image.Width;
        int top = image.Height;
        int right = -1;
        int bottom = -1;
        for (int y = 0; y < image.Height; y++)
        {
            for (int x = 0; x < image.Width; x++)
            {
                if (image.Alpha(x, y) > 128)
                {
                    left = Math.Min(left, x);
                    right = Math.Max(right, x);
                    top = Math.Min(top, y);
                    bottom = Math.Max(bottom, y);
                }
            }
        }

        return (left, top, right, bottom);
    }

    private static int OpaqueRunWidth(RgbaImage image, int row, int width)
    {
        int count = 0;
        for (int x = 0; x < width; x++)
        {
            count += image.Alpha(x, row) > 128 ? 1 : 0;
        }

        return count;
    }
}

/// <summary>Simple closed shapes with outward-facing triangles, standing on the XY plane.</summary>
internal static class Shapes
{
    public static ITriangleSource Cube(float size)
    {
        Vector3[] corners =
        [
            new(0, 0, 0), new(size, 0, 0), new(size, size, 0), new(0, size, 0),
            new(0, 0, size), new(size, 0, size), new(size, size, size), new(0, size, size),
        ];
        int[][] faces =
        [
            [0, 3, 2, 1], [4, 5, 6, 7], [0, 1, 5, 4], [1, 2, 6, 5], [2, 3, 7, 6], [3, 0, 4, 7],
        ];
        List<Triangle> triangles = [];
        foreach (int[] face in faces)
        {
            triangles.Add(new Triangle(corners[face[0]], corners[face[1]], corners[face[2]]));
            triangles.Add(new Triangle(corners[face[0]], corners[face[2]], corners[face[3]]));
        }

        return new Fixed([.. triangles]);
    }

    public static ITriangleSource Pyramid(float size)
    {
        Vector3 a = new(0, 0, 0);
        Vector3 b = new(size, 0, 0);
        Vector3 c = new(size, size, 0);
        Vector3 d = new(0, size, 0);
        Vector3 apex = new(size / 2, size / 2, size);
        return new Fixed(
        [
            new Triangle(a, d, c), new Triangle(a, c, b),
            new Triangle(a, b, apex), new Triangle(b, c, apex), new Triangle(c, d, apex), new Triangle(d, a, apex),
        ]);
    }

    public sealed class Fixed(Triangle[] triangles) : ITriangleSource
    {
        public IEnumerable<Triangle> Triangles()
        {
            return triangles;
        }
    }
}

/// <summary>
/// Compares renders with pictures checked by eye and stored in Meshes/Expected. To renew them after a deliberate
/// change, set SPRUEGOBLIN_UPDATE_EXPECTED to that folder, run the tests and look at every picture before committing.
/// </summary>
internal static class ExpectedImages
{
    // Small differences in rounding between systems may move an edge by a pixel.
    private const double MaximumMeanDifference = 2.0;
    private const double MaximumShareOfDifferentPixels = 0.01;

    public static void AssertMatches(string name, RgbaImage actual)
    {
        string? updateFolder = Environment.GetEnvironmentVariable("SPRUEGOBLIN_UPDATE_EXPECTED");
        if (updateFolder is not null)
        {
            File.WriteAllBytes(Path.Combine(updateFolder, name + ".png"), ImageCodec.EncodePng(actual));
            return;
        }

        string path = Path.Combine(AppContext.BaseDirectory, "Meshes", "Expected", name + ".png");
        RgbaImage expected = ImageCodec.Decode(File.ReadAllBytes(path));
        Assert.Equal((expected.Width, expected.Height), (actual.Width, actual.Height));

        long totalDifference = 0;
        int differentPixels = 0;
        for (int index = 0; index < expected.Pixels.Length; index += 4)
        {
            int pixelDifference = 0;
            for (int channel = 0; channel < 4; channel++)
            {
                pixelDifference += Math.Abs(expected.Pixels[index + channel] - actual.Pixels[index + channel]);
            }

            totalDifference += pixelDifference;
            differentPixels += pixelDifference > 24 ? 1 : 0;
        }

        double meanDifference = totalDifference / (double)expected.Pixels.Length;
        double shareDifferent = differentPixels / (expected.Pixels.Length / 4.0);
        Assert.True(meanDifference <= MaximumMeanDifference, $"{name}: mean difference {meanDifference:F2}");
        Assert.True(shareDifferent <= MaximumShareOfDifferentPixels, $"{name}: {shareDifferent:P2} of the pixels differ");
    }
}
