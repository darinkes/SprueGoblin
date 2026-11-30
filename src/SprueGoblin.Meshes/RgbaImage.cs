using SkiaSharp;

namespace SprueGoblin.Meshes;

/// <summary>A picture as four bytes per pixel, red, green, blue and alpha, not premultiplied, row by row.</summary>
public sealed class RgbaImage(int width, int height, byte[] pixels)
{
    public RgbaImage(int width, int height)
        : this(width, height, new byte[width * height * 4])
    {
    }

    public int Width { get; } = width;

    public int Height { get; } = height;

    public byte[] Pixels { get; } = pixels;

    public byte Alpha(int x, int y)
    {
        return Pixels[(((y * Width) + x) * 4) + 3];
    }

    /// <summary>The mean of red, green and blue.</summary>
    public int Brightness(int x, int y)
    {
        int index = ((y * Width) + x) * 4;
        return (Pixels[index] + Pixels[index + 1] + Pixels[index + 2]) / 3;
    }
}

/// <summary>Encodes and decodes pictures with SkiaSharp, which Avalonia already ships.</summary>
public static class ImageCodec
{
    /// <summary>WebP with transparency: about a tenth of a PNG for the same render.</summary>
    public static byte[] EncodeWebP(RgbaImage image, int quality = 85)
    {
        return Encode(image, SKEncodedImageFormat.Webp, quality);
    }

    /// <summary>PNG: lossless, for pictures that are compared pixel by pixel.</summary>
    public static byte[] EncodePng(RgbaImage image)
    {
        return Encode(image, SKEncodedImageFormat.Png, quality: 100);
    }

    /// <summary>
    /// A picture from the library as WebP, at most <paramref name="maximumSide"/> pixels wide or high: downloads ship
    /// photos of several megapixels, which cost a model time and tokens without telling it more. Null when the file
    /// is no picture SkiaSharp can read.
    /// </summary>
    public static byte[]? ShrinkToWebP(string path, int maximumSide, int quality = 85)
    {
        try
        {
            using FileStream stream = Core.Scanning.LibraryFiles.OpenRead(path);
            using var original = SKBitmap.Decode(stream);
            if (original is null)
            {
                return null;
            }

            double scale = Math.Min(1, maximumSide / (double)Math.Max(original.Width, original.Height));
            var size = new SKImageInfo(Math.Max(1, (int)Math.Round(original.Width * scale)), Math.Max(1, (int)Math.Round(original.Height * scale)));
            using SKBitmap resized = scale < 1 ? original.Resize(size, new SKSamplingOptions(SKCubicResampler.Mitchell)) : original.Copy();
            using var image = SKImage.FromBitmap(resized);
            using SKData data = image.Encode(SKEncodedImageFormat.Webp, quality);
            return data.ToArray();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static RgbaImage Decode(byte[] encoded)
    {
        using var stream = new SKMemoryStream(encoded);
        using SKCodec codec = SKCodec.Create(stream) ?? throw new InvalidDataException("Not a picture SkiaSharp can read.");
        var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        SKCodecResult result = codec.GetPixels(info, out byte[] pixels);
        if (result is not (SKCodecResult.Success or SKCodecResult.IncompleteInput))
        {
            throw new InvalidDataException($"The picture could not be decoded: {result}.");
        }

        return new RgbaImage(info.Width, info.Height, pixels);
    }

    private static byte[] Encode(RgbaImage image, SKEncodedImageFormat format, int quality)
    {
        var info = new SKImageInfo(image.Width, image.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        using var skiaImage = SKImage.FromPixelCopy(info, image.Pixels);
        using SKData data = skiaImage.Encode(format, quality);
        return data.ToArray();
    }
}
