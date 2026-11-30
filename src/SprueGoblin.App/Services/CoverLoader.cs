using Avalonia.Media.Imaging;
using SprueGoblin.App.ViewModels;
using SprueGoblin.Core.Scanning;
using SprueGoblin.Meshes;

namespace SprueGoblin.App.Services;

/// <summary>Fills in the covers of kit cards in the background.</summary>
public interface ICoverLoader
{
    /// <summary>Loads the covers the cards don't have yet; a new call replaces the previous one.</summary>
    void Load(IReadOnlyList<KitCardViewModel> cards);

    /// <summary>Loads one card's cover, e.g. when its render was just finished, without stopping other loads.</summary>
    void LoadOne(KitCardViewModel card);
}

/// <summary>
/// Decodes covers off the UI thread, a few at a time, at the width the cards need: a kit's own picture first,
/// else the rendered preview of its main part. Pictures from downloads can be several megapixels; decoding them
/// to card width keeps a library of hundreds of kits at a few dozen megabytes.
/// </summary>
public sealed class CoverLoader(PreviewStore previews, IUiDispatcher dispatcher) : ICoverLoader
{
    // Sharp on 220 px cards up to 150 % display scaling.
    private const int DecodeWidth = 340;
    private const int Parallelism = 3;

    private CancellationTokenSource? _cancellation;

    public void Load(IReadOnlyList<KitCardViewModel> cards)
    {
        _cancellation?.Cancel();
        var cancellation = new CancellationTokenSource();
        _cancellation = cancellation;
        KitCardViewModel[] pending = [.. cards.Where(card => card.Cover is null)];
        _ = Task.Run(() => LoadAllAsync(pending, cancellation.Token));
    }

    public void LoadOne(KitCardViewModel card)
    {
        _ = Task.Run(() => LoadCover(card));
    }

    private async Task LoadAllAsync(KitCardViewModel[] cards, CancellationToken cancellationToken)
    {
        var options = new ParallelOptions { MaxDegreeOfParallelism = Parallelism, CancellationToken = cancellationToken };
        try
        {
            await Parallel.ForEachAsync(cards, options, (card, _) =>
            {
                LoadCover(card);
                return ValueTask.CompletedTask;
            });
        }
        catch (OperationCanceledException)
        {
            // A newer list of cards took over; it loads what is still missing.
        }
    }

    private void LoadCover(KitCardViewModel card)
    {
        if (Decode(card) is ({ } cover, bool isPhoto))
        {
            dispatcher.Post(() =>
            {
                // Two loads may have raced for the same card; the first cover wins.
                if (card.Cover is null)
                {
                    card.Cover = cover;
                    card.IsCoverPhoto = isPhoto;
                }
            });
        }
    }

    private (Bitmap Cover, bool IsPhoto)? Decode(KitCardViewModel card)
    {
        if (card.Summary.CoverPicturePath is { } picture && TryDecode(picture) is { } photo)
        {
            return (photo, true);
        }

        if (card.Summary.CoverFingerprint is { } fingerprint && TryDecode(previews.MainPath(fingerprint)) is { } render)
        {
            return (render, false);
        }

        return null;
    }

    private static Bitmap? TryDecode(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            using FileStream stream = LibraryFiles.OpenRead(path);
            return Bitmap.DecodeToWidth(stream, DecodeWidth, BitmapInterpolationMode.HighQuality);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or NotSupportedException)
        {
            // A broken or unreadable picture just leaves the card without it.
            return null;
        }
    }
}
