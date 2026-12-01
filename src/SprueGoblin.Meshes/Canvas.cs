using System.Numerics;

namespace SprueGoblin.Meshes;

/// <summary>One view being drawn: a depth buffer and a colour per sample, at the supersampled size.</summary>
internal sealed class Canvas
{
    // Fraction of the picture left free on each side.
    private const float Margin = 0.06f;

    // A light primer grey with a touch of warmth, as a printed miniature looks before painting.
    private static readonly Vector3 s_baseColour = new(0.80f, 0.78f, 0.74f);
    private static readonly Vector3 s_outlineColour = new(0.16f, 0.16f, 0.17f);

    // In view space (x right, y up, z toward the viewer): the key light comes from the upper left front,
    // a weaker fill from the right, so no side of the model falls into flat black.
    private static readonly Vector3 s_keyLight = Vector3.Normalize(new Vector3(-0.5f, 0.8f, 0.6f));
    private static readonly Vector3 s_fillLight = Vector3.Normalize(new Vector3(0.8f, 0.1f, 0.6f));
    private static readonly Vector3 s_halfway = Vector3.Normalize(s_keyLight + Vector3.UnitZ);

    private readonly int _size;
    private readonly Camera _camera;
    private readonly float[] _depth;
    private readonly Vector3[] _colour;

    // Screen x, y and depth as a dot product with the point plus an offset: the view, the fitting and the
    // depth range folded into one step, worked out once per view.
    private readonly Vector3 _toScreenX;
    private readonly Vector3 _toScreenY;
    private readonly Vector3 _toDepth;
    private readonly Vector3 _screenOffset;

    // Depth steps larger than this between neighbouring samples are drawn as a crease line: 2 % of the
    // model's size, in the 0-to-1 depth the canvas stores.
    private readonly float _creaseThreshold;

    public Canvas(int size, Camera camera, ViewExtent extent, float modelSize)
    {
        _size = size;
        _camera = camera;
        _depth = new float[size * size];
        Array.Fill(_depth, float.NegativeInfinity);
        _colour = new Vector3[size * size];

        Vector3 span = extent.Maximum - extent.Minimum;
        float largestSide = MathF.Max(MathF.Max(span.X, span.Y), 1e-6f);
        float scale = size * (1 - (2 * Margin)) / largestSide;
        Vector3 centre = (extent.Minimum + extent.Maximum) / 2;
        float nearest = extent.Maximum.Z;
        float depthRange = MathF.Max(span.Z, 1e-6f);
        _toScreenX = camera.Right * scale;
        _toScreenY = -camera.Up * scale;
        _toDepth = camera.Toward / depthRange;
        _screenOffset = new Vector3((size / 2f) - (centre.X * scale), (size / 2f) + (centre.Y * scale), 1 - (nearest / depthRange));
        _creaseThreshold = MathF.Max(modelSize, 1e-6f) * 0.02f / depthRange;
    }

    /// <param name="unitNormal">The triangle's normal, worked out once for all views; zero for a degenerate one.</param>
    public void Draw(Triangle triangle, Vector3 unitNormal)
    {
        Vector3 a = ToScreen(triangle.A);
        Vector3 b = ToScreen(triangle.B);
        Vector3 c = ToScreen(triangle.C);

        // Only samples whose centre (x + 0.5) lies within the triangle's extent: most triangles of a detailed mesh
        // are smaller than a sample, and a box rounded outward visited fourteen samples for each one drawn.
        int minimumX = Math.Max(0, (int)MathF.Ceiling(MathF.Min(a.X, MathF.Min(b.X, c.X)) - 0.5f));
        int maximumX = Math.Min(_size - 1, (int)MathF.Floor(MathF.Max(a.X, MathF.Max(b.X, c.X)) - 0.5f));
        int minimumY = Math.Max(0, (int)MathF.Ceiling(MathF.Min(a.Y, MathF.Min(b.Y, c.Y)) - 0.5f));
        int maximumY = Math.Min(_size - 1, (int)MathF.Floor(MathF.Max(a.Y, MathF.Max(b.Y, c.Y)) - 0.5f));
        if (minimumX > maximumX || minimumY > maximumY)
        {
            return;
        }

        float area = Edge(a, b, c);
        if (MathF.Abs(area) < 1e-9f)
        {
            return;
        }

        // The weights change by a fixed step from one sample to the next, so a row needs one full calculation and
        // then additions only. Each row starts afresh, which keeps rounding from adding up.
        float inverseArea = 1 / area;
        float stepA = (b.Y - c.Y) * inverseArea;
        float stepB = (c.Y - a.Y) * inverseArea;
        float stepC = (a.Y - b.Y) * inverseArea;

        // Most triangles of a detailed mesh cover no sample at all, or only hidden ones: shading waits for the first
        // sample the triangle wins.
        Vector3? colour = null;
        for (int y = minimumY; y <= maximumY; y++)
        {
            var start = new Vector3(minimumX + 0.5f, y + 0.5f, 0);
            float weightA = Edge(b, c, start) * inverseArea;
            float weightB = Edge(c, a, start) * inverseArea;
            float weightC = Edge(a, b, start) * inverseArea;
            int index = (y * _size) + minimumX;
            for (int x = minimumX; x <= maximumX; x++, index++, weightA += stepA, weightB += stepB, weightC += stepC)
            {
                if (weightA < 0 || weightB < 0 || weightC < 0)
                {
                    continue;
                }

                float depth = (weightA * a.Z) + (weightB * b.Z) + (weightC * c.Z);
                if (depth > _depth[index])
                {
                    _depth[index] = depth;
                    colour ??= Shade(unitNormal);
                    _colour[index] = colour.Value;
                }
            }
        }
    }

    /// <summary>Draws the outlines and averages each block of samples into one pixel.</summary>
    public RgbaImage Finish(int supersampling)
    {
        Vector3[] outlined = Outline();
        int size = _size / supersampling;
        var image = new RgbaImage(size, size);
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                Vector3 sum = Vector3.Zero;
                int covered = 0;
                for (int sampleY = 0; sampleY < supersampling; sampleY++)
                {
                    for (int sampleX = 0; sampleX < supersampling; sampleX++)
                    {
                        int index = (((y * supersampling) + sampleY) * _size) + (x * supersampling) + sampleX;
                        if (IsCovered(index))
                        {
                            sum += outlined[index];
                            covered++;
                        }
                    }
                }

                if (covered > 0)
                {
                    Vector3 colour = sum / covered;
                    int pixel = ((y * size) + x) * 4;
                    image.Pixels[pixel] = ToByte(colour.X);
                    image.Pixels[pixel + 1] = ToByte(colour.Y);
                    image.Pixels[pixel + 2] = ToByte(colour.Z);
                    image.Pixels[pixel + 3] = (byte)(covered * 255 / (supersampling * supersampling));
                }
            }
        }

        return image;
    }

    private static float Edge(Vector3 from, Vector3 to, Vector3 point)
    {
        return ((to.X - from.X) * (point.Y - from.Y)) - ((to.Y - from.Y) * (point.X - from.X));
    }

    private static byte ToByte(float value)
    {
        return (byte)Math.Clamp((int)MathF.Round(value * 255), 0, 255);
    }

    /// <summary>Screen x and y in samples (y down), and the depth 0 (farthest) to 1 (nearest) as z.</summary>
    private Vector3 ToScreen(Vector3 point)
    {
        return new Vector3(Vector3.Dot(point, _toScreenX), Vector3.Dot(point, _toScreenY), Vector3.Dot(point, _toDepth)) + _screenOffset;
    }

    /// <summary>
    /// Flat shading from the triangle's own normal, turned toward the viewer, since meshes from the internet
    /// often have some triangles the wrong way round.
    /// </summary>
    private Vector3 Shade(Vector3 unitNormal)
    {
        Vector3 view = _camera.ToView(unitNormal);
        if (view.Z < 0)
        {
            view = -view;
        }

        float key = MathF.Max(0, Vector3.Dot(view, s_keyLight));
        float fill = MathF.Max(0, Vector3.Dot(view, s_fillLight));
        float light = 0.22f + (0.68f * key) + (0.2f * fill);
        return (s_baseColour * light) + new Vector3(0.18f * Highlight(view));
    }

    /// <summary>A narrow highlight: the cosine to the halfway vector to the 32nd power, by squaring five times.</summary>
    private static float Highlight(Vector3 viewNormal)
    {
        float highlight = MathF.Max(0, Vector3.Dot(viewNormal, s_halfway));
        for (int squaring = 0; squaring < 5; squaring++)
        {
            highlight *= highlight;
        }

        return highlight;
    }

    private bool IsCovered(int index)
    {
        return !float.IsNegativeInfinity(_depth[index]);
    }

    /// <summary>
    /// Darkens far parts a little, so overlapping parts separate, and draws dark lines along the silhouette and
    /// where the depth jumps, which keeps small grey parts readable.
    /// </summary>
    private Vector3[] Outline()
    {
        var result = new Vector3[_colour.Length];
        for (int y = 0; y < _size; y++)
        {
            for (int x = 0; x < _size; x++)
            {
                int index = (y * _size) + x;
                if (!IsCovered(index))
                {
                    continue;
                }

                float depthCue = 0.78f + (0.22f * Math.Clamp(_depth[index], 0, 1));
                Vector3 colour = _colour[index] * depthCue;
                result[index] = IsEdge(x, y, index) ? Vector3.Lerp(colour, s_outlineColour, 0.75f) : colour;
            }
        }

        return result;
    }

    /// <summary>
    /// True on the silhouette and on the nearer side of a jump in depth. A jump shows as a depth that lies far
    /// above the mean of the two neighbours on either side; a steep but flat face, seen almost edge-on, changes
    /// depth evenly and is no edge.
    /// </summary>
    private bool IsEdge(int x, int y, int index)
    {
        float depth = _depth[index];
        foreach ((int offsetX, int offsetY) in (ReadOnlySpan<(int, int)>)[(1, 0), (0, 1)])
        {
            int? before = Neighbour(x - offsetX, y - offsetY);
            int? after = Neighbour(x + offsetX, y + offsetY);
            if (before is null || after is null)
            {
                return true;
            }

            float bulge = (2 * depth) - _depth[before.Value] - _depth[after.Value];
            if (bulge > _creaseThreshold)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The index of a covered sample, or null outside the picture or the model.</summary>
    private int? Neighbour(int x, int y)
    {
        bool outside = x < 0 || y < 0 || x >= _size || y >= _size;
        if (outside)
        {
            return null;
        }

        int index = (y * _size) + x;
        return IsCovered(index) ? index : null;
    }
}
