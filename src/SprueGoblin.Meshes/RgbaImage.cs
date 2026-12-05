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
    /// A picture from the library as JPEG for a model, at most <paramref name="maximumSide"/> pixels wide or high:
    /// downloads ship photos of several megapixels, which cost a model time and tokens without telling it more. JPEG
    /// because every server reads it; llama.cpp's server rejects WebP. Null when the file is no picture SkiaSharp can
    /// read.
    /// </summary>
    public static byte[]? ShrinkToJpeg(string path, int maximumSide, int quality = 90)
    {
        try
        {
            using Stream stream = Core.Scanning.LibraryFiles.OpenSeekable(path);
            using var original = SKBitmap.Decode(stream);
            if (original is null)
            {
                return null;
            }

            double scale = Math.Min(1, maximumSide / (double)Math.Max(original.Width, original.Height));
            var size = new SKImageInfo(Math.Max(1, (int)Math.Round(original.Width * scale)), Math.Max(1, (int)Math.Round(original.Height * scale)));
            using SKBitmap resized = scale < 1 ? original.Resize(size, new SKSamplingOptions(SKCubicResampler.Mitchell)) : original.Copy();
            return OnWhiteAsJpeg(resized, quality);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// A stored picture, such as a WebP contact sheet, as JPEG for a model. A sheet's clear background becomes white:
    /// JPEG has no transparency, and left alone it would turn black around dark grey models.
    /// </summary>
    public static byte[] ToJpeg(byte[] encoded, int quality = 90)
    {
        using SKBitmap original = SKBitmap.Decode(encoded) ?? throw new InvalidDataException("Not a picture SkiaSharp can read.");
        return OnWhiteAsJpeg(original, quality);
    }

    private static byte[] OnWhiteAsJpeg(SKBitmap bitmap, int quality)
    {
        using var surface = SKSurface.Create(new SKImageInfo(bitmap.Width, bitmap.Height, SKColorType.Rgba8888, SKAlphaType.Premul));
        surface.Canvas.Clear(SKColors.White);
        surface.Canvas.DrawBitmap(bitmap, 0, 0);
        using SKImage image = surface.Snapshot();
        using SKData data = image.Encode(SKEncodedImageFormat.Jpeg, quality);
        return data.ToArray();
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
