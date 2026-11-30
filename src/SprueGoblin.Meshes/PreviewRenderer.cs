using System.Numerics;
using SprueGoblin.Core.Catalog;

namespace SprueGoblin.Meshes;

/// <summary>The renders of one mesh: a main view and a 2×2 sheet; null for a mesh without triangles.</summary>
public sealed record Preview(MeshFacts Facts, RgbaImage? Main, RgbaImage? Sheet);

/// <summary>
/// Draws previews of a mesh in software: no GPU, so it runs anywhere, headless, and looks the same on every
/// system. Orthographic views with Z up, flat shading with a key and a fill light, a depth cue and outlines,
/// two samples per pixel in each direction. The mesh is read twice: once to measure it, once to draw every view
/// at the same time, so memory stays flat even for a 440 MB file.
/// </summary>
public static class PreviewRenderer
{
    private const int Supersampling = 2;

    // Main view: from the front right, a little above, like a miniature on the table in front of you.
    private static readonly ViewAngle s_main = new(30, 25);

    // The sheet, row by row: front, front left, front right, back.
    private static readonly ViewAngle[] s_sheet = [new(0, 10), new(-45, 20), new(45, 20), new(180, 10)];

    public static Preview Render(ITriangleSource mesh, int mainSize = 512, int sheetCellSize = 384, CancellationToken cancellationToken = default)
    {
        Camera[] cameras = [new Camera(s_main), .. s_sheet.Select(angle => new Camera(angle))];
        MeasureResult measure = Measure(mesh, cameras, cancellationToken);
        if (measure.Facts.TriangleCount == 0)
        {
            return new Preview(measure.Facts, null, null);
        }

        var canvases = new Canvas[cameras.Length];
        for (int index = 0; index < cameras.Length; index++)
        {
            int size = (index == 0 ? mainSize : sheetCellSize) * Supersampling;
            canvases[index] = new Canvas(size, cameras[index], measure.Extents[index], measure.Facts.Size.Length());
        }

        long drawn = 0;
        foreach (Triangle triangle in mesh.Triangles())
        {
            ThrowIfCancelledNow(++drawn, cancellationToken);
            var normal = Vector3.Cross(triangle.B - triangle.A, triangle.C - triangle.A);
            float length = normal.Length();
            Vector3 unitNormal = length > 1e-12f ? normal / length : Vector3.Zero;
            foreach (Canvas canvas in canvases)
            {
                canvas.Draw(triangle, unitNormal);
            }
        }

        RgbaImage main = canvases[0].Finish(Supersampling);
        RgbaImage sheet = Tile([.. canvases.Skip(1).Select(canvas => canvas.Finish(Supersampling))], sheetCellSize);
        return new Preview(measure.Facts, main, sheet);
    }

    private sealed record MeasureResult(MeshFacts Facts, ViewExtent[] Extents);

    /// <summary>Checks for cancellation every 65,536 triangles: often enough to stop within a moment, rarely enough to cost nothing.</summary>
    private static void ThrowIfCancelledNow(long triangle, CancellationToken cancellationToken)
    {
        if ((triangle & 0xFFFF) == 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
        }
    }

    private static MeasureResult Measure(ITriangleSource mesh, Camera[] cameras, CancellationToken cancellationToken)
    {
        long count = 0;
        double signedVolume = 0;
        var minimum = new Vector3(float.MaxValue);
        var maximum = new Vector3(float.MinValue);
        ViewExtent[] extents = [.. cameras.Select(_ => new ViewExtent())];

        foreach (Triangle triangle in mesh.Triangles())
        {
            count++;
            ThrowIfCancelledNow(count, cancellationToken);

            // The signed volumes of the tetrahedra from the origin to each triangle add up to the mesh's volume.
            signedVolume += Vector3.Dot(triangle.A, Vector3.Cross(triangle.B, triangle.C)) / 6.0;
            foreach (Vector3 corner in (ReadOnlySpan<Vector3>)[triangle.A, triangle.B, triangle.C])
            {
                minimum = Vector3.Min(minimum, corner);
                maximum = Vector3.Max(maximum, corner);
                for (int index = 0; index < cameras.Length; index++)
                {
                    extents[index].Include(cameras[index].ToView(corner));
                }
            }
        }

        if (count == 0)
        {
            minimum = Vector3.Zero;
            maximum = Vector3.Zero;
        }

        // Inward-facing triangles give a negative sum; the size is the same.
        return new MeasureResult(new MeshFacts(count, minimum, maximum, Math.Abs(signedVolume)), extents);
    }

    private static RgbaImage Tile(RgbaImage[] cells, int cellSize)
    {
        var sheet = new RgbaImage(2 * cellSize, 2 * cellSize);
        for (int index = 0; index < cells.Length; index++)
        {
            int left = index % 2 * cellSize;
            int top = index / 2 * cellSize;
            for (int y = 0; y < cellSize; y++)
            {
                Array.Copy(cells[index].Pixels, y * cellSize * 4, sheet.Pixels, (((top + y) * sheet.Width) + left) * 4, cellSize * 4);
            }
        }

        return sheet;
    }
}

/// <param name="Azimuth">Degrees around the Z axis; 0 looks at the front (from -Y), positive turns to the right.</param>
/// <param name="Elevation">Degrees above the horizon.</param>
internal readonly record struct ViewAngle(float Azimuth, float Elevation);

/// <summary>An orthographic camera: view x goes right, y up and z toward the viewer.</summary>
internal readonly struct Camera
{
    public Camera(ViewAngle angle)
    {
        float azimuth = float.DegreesToRadians(angle.Azimuth);
        float elevation = float.DegreesToRadians(angle.Elevation);
        Toward = new Vector3(MathF.Sin(azimuth) * MathF.Cos(elevation), -MathF.Cos(azimuth) * MathF.Cos(elevation), MathF.Sin(elevation));
        Right = Vector3.Normalize(Vector3.Cross(Vector3.UnitZ, Toward));
        Up = Vector3.Cross(Toward, Right);
    }

    public Vector3 Right { get; }

    public Vector3 Up { get; }

    public Vector3 Toward { get; }

    public Vector3 ToView(Vector3 point)
    {
        return new Vector3(Vector3.Dot(point, Right), Vector3.Dot(point, Up), Vector3.Dot(point, Toward));
    }
}

/// <summary>The range a mesh covers in one view, so the picture can be fitted to it.</summary>
internal sealed class ViewExtent
{
    public Vector3 Minimum { get; private set; } = new(float.MaxValue);

    public Vector3 Maximum { get; private set; } = new(float.MinValue);

    public void Include(Vector3 point)
    {
        Minimum = Vector3.Min(Minimum, point);
        Maximum = Vector3.Max(Maximum, point);
    }
}
