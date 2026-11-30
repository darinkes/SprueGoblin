#:package Svg.Skia@3.0.6
#:property ManagePackageVersionsCentrally=false
#:property PublishAot=false

// Renders the brand art in design/brand into the files the app and the README use:
// the window and executable icon, the README banner and the mascot picture.
// Run it from the repository root after changing an SVG: dotnet run tools/build-brand.cs
// The app itself never reads SVG, so Svg.Skia stays a dependency of this script only.

using SkiaSharp;
using Svg.Skia;

string root = Directory.GetCurrentDirectory();
string brand = Path.Combine(root, "design", "brand");
string assets = Path.Combine(root, "src", "SprueGoblin.App", "Assets");
if (!Directory.Exists(brand) || !Directory.Exists(assets))
{
    Console.Error.WriteLine("Run this from the repository root.");
    return 1;
}

string icon = Path.Combine(brand, "icon.svg");
string smallIcon = Path.Combine(brand, "icon-small.svg");

// Below 48 pixels the full drawing turns to mush, so the small sizes use the simplified art.
List<byte[]> iconImages = [];
foreach (int size in new[] { 16, 24, 32 })
{
    iconImages.Add(Render(smallIcon, size, size));
}
foreach (int size in new[] { 48, 64, 128, 256 })
{
    iconImages.Add(Render(icon, size, size));
}
WriteIco(Path.Combine(assets, "SprueGoblin.ico"), iconImages);
File.WriteAllBytes(Path.Combine(assets, "icon-512.png"), Render(icon, 512, 512));
File.WriteAllBytes(Path.Combine(assets, "mascot-512.png"), Render(Path.Combine(brand, "mascot.svg"), 512, 512));

File.WriteAllBytes(Path.Combine(brand, "icon-1024.png"), Render(icon, 1024, 1024));
File.WriteAllBytes(Path.Combine(brand, "mascot.png"), Render(Path.Combine(brand, "mascot.svg"), 1024, 1024));
// The composed banner is only a step on the way to the PNG, so it lives in a temporary file.
string banner = Path.Combine(Path.GetTempPath(), $"sprue-goblin-banner-{Environment.ProcessId}.svg");
try
{
    ComposeBanner(Path.Combine(brand, "banner.svg"), Path.Combine(brand, "mascot.svg"), banner);
    File.WriteAllBytes(Path.Combine(brand, "banner.png"), Render(banner, 1280, 640));
}
finally
{
    File.Delete(banner);
}

Console.WriteLine("Brand assets written.");
return 0;

static byte[] Render(string svgPath, int width, int height)
{
    using SKSvg svg = new();
    SKPicture picture = svg.Load(svgPath) ?? throw new InvalidDataException($"Cannot read {svgPath}.");
    SKRect bounds = picture.CullRect;
    SKImageInfo info = new(width, height, SKColorType.Rgba8888, SKAlphaType.Premul);
    using var surface = SKSurface.Create(info);
    surface.Canvas.Clear(SKColors.Transparent);
    surface.Canvas.Scale(width / bounds.Width, height / bounds.Height);
    surface.Canvas.DrawPicture(picture);
    using SKImage image = surface.Snapshot();
    using SKData data = image.Encode(SKEncodedImageFormat.Png, 100);
    return data.ToArray();
}

// An ICO file may hold PNG images directly; Windows has read them since Vista.
static void WriteIco(string path, List<byte[]> pngImages)
{
    const int HeaderSize = 6;
    const int EntrySize = 16;
    using FileStream stream = File.Create(path);
    using BinaryWriter writer = new(stream);
    writer.Write((short)0);
    writer.Write((short)1);
    writer.Write((short)pngImages.Count);
    int offset = HeaderSize + EntrySize * pngImages.Count;
    foreach (byte[] png in pngImages)
    {
        using var bitmap = SKBitmap.Decode(png);
        // A size of 256 is written as 0, since the field is one byte.
        writer.Write((byte)(bitmap.Width % 256));
        writer.Write((byte)(bitmap.Height % 256));
        writer.Write((byte)0);
        writer.Write((byte)0);
        writer.Write((short)1);
        writer.Write((short)32);
        writer.Write(png.Length);
        writer.Write(offset);
        offset += png.Length;
    }
    foreach (byte[] png in pngImages)
    {
        writer.Write(png);
    }
}

// The banner embeds the mascot's drawing, so that the mascot exists in one file only.
static void ComposeBanner(string templatePath, string mascotPath, string bannerPath)
{
    const string Placeholder = "<!-- mascot.svg -->";
    string[] mascotLines = File.ReadAllLines(mascotPath);
    string mascotBody = string.Join(Environment.NewLine, mascotLines[1..^1].Select(line => "    " + line));
    string template = File.ReadAllText(templatePath);
    if (!template.Contains(Placeholder, StringComparison.Ordinal))
    {
        throw new InvalidDataException($"{templatePath} has no {Placeholder} line.");
    }
    File.WriteAllText(bannerPath, template.Replace(Placeholder, mascotBody.TrimStart(), StringComparison.Ordinal));
}
