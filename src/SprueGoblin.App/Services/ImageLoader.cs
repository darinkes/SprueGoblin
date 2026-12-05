using Avalonia.Media.Imaging;
using SprueGoblin.Core.Scanning;

namespace SprueGoblin.App.Services;

/// <summary>Decodes pictures for the UI off its thread.</summary>
public interface IImageLoader
{
    /// <summary>The picture at <paramref name="path"/> decoded to <paramref name="width"/> pixels; null if it can't be read.</summary>
    Task<Bitmap?> LoadAsync(string path, int width, CancellationToken cancellationToken);
}

/// <summary>
/// Decodes a few pictures at a time on the thread pool, at the width they are shown at: a kit can have hundreds
/// of parts, and pictures from downloads several megapixels.
/// </summary>
public sealed class ImageLoader : IImageLoader
{
    private readonly SemaphoreSlim _slots = new(3);

    public async Task<Bitmap?> LoadAsync(string path, int width, CancellationToken cancellationToken)
    {
        await _slots.WaitAsync(cancellationToken);
        try
        {
            return await Task.Run(() => Decode(path, width), cancellationToken);
        }
        finally
        {
            _slots.Release();
        }
    }

    public static Bitmap? Decode(string path, int width)
    {
        if (!LibraryFiles.Exists(path))
        {
            return null;
        }

        try
        {
            using Stream stream = LibraryFiles.OpenSeekable(path);
            return Bitmap.DecodeToWidth(stream, width, BitmapInterpolationMode.HighQuality);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or NotSupportedException)
        {
            // A broken or unreadable picture is simply not shown.
            return null;
        }
    }
}
