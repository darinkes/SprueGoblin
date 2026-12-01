using SprueGoblin.Core.Diagnostics;
using SprueGoblin.Core.Enrichment;
using SprueGoblin.Core.Platform;
using SprueGoblin.Enrichment.BuiltIn;

namespace SprueGoblin.App.Services;

/// <summary>
/// The built-in AI for the whole app: its download, which goes on when the settings page closes, and the server,
/// started for describing and stopped when the app ends. <see cref="Changed"/> comes on the thread that made the
/// service, the UI thread.
/// </summary>
public sealed class BuiltInAiService : IAsyncDisposable
{
    /// <summary>gemma 4 12B in Q4_0 with 16k context fitted in 11 GB; with less, part of it runs on the processor.</summary>
    public const int RecommendedVideoMemoryGigabytes = 10;

    /// <summary>The draft heads that double the answer speed peaked at 10.1 GB with the desktop; below 11 GB they stay off.</summary>
    public const int DraftVideoMemoryGigabytes = 11;

    private readonly BuiltInAiInstaller _installer;
    private readonly HttpClient _http;
    private readonly IAppLog _log;
    private readonly SynchronizationContext? _context = SynchronizationContext.Current;
    private CancellationTokenSource? _installing;
    private LlamaServerHost? _host;

    /// <param name="installer">Null where no build is pinned for this system or card.</param>
    /// <param name="log">Gets how each download ended.</param>
    public BuiltInAiService(BuiltInAiInstaller? installer, VideoCard? card, HttpClient http, IAppLog? log = null)
    {
        _installer = installer ?? new BuiltInAiInstaller(new FileDownloader(http), "", [], []);
        IsAvailable = installer is not null;
        Card = card;
        _http = http;
        _log = log ?? NullAppLog.Instance;
    }

    /// <summary>Something below changed: installing went on, ended, failed, or the AI was removed.</summary>
    public event Action? Changed;

    /// <summary>The graphics card the AI would run on; null when none was found.</summary>
    public VideoCard? Card { get; }

    /// <summary>A pinned build exists for this system and card.</summary>
    public bool IsAvailable { get; }

    public long DownloadSize => _installer.TotalBytes;

    public bool IsInstalled => IsAvailable && _installer.InstalledFiles() is not null;

    public bool IsInstalling => _installing is not null;

    public BuiltInAiProgress? Progress { get; private set; }

    /// <summary>Why the last download failed; null when it did not.</summary>
    public string? Problem { get; private set; }

    /// <summary>Made for the files on disk; the built-in AI app-wide.</summary>
    public static BuiltInAiService Create(string directory, HttpClient http, IAppLog? log = null)
    {
        VideoCard? card = VideoCards.Best(VideoCards.Find());
        IReadOnlyList<DownloadFile> server = BuiltInDownloads.ServerFor(card?.Vendor ?? GpuVendor.Other, OperatingSystem.IsWindows());
        BuiltInAiInstaller? installer = server.Count == 0
            ? null
            : new BuiltInAiInstaller(new FileDownloader(http), directory, server, BuiltInDownloads.Model);
        return new BuiltInAiService(installer, card, http, log);
    }

    /// <summary>Starts the download in the background, unless it runs or is done.</summary>
    public void StartInstalling()
    {
        if (!IsAvailable || IsInstalling || IsInstalled)
        {
            return;
        }

        _installing = new CancellationTokenSource();
        Problem = null;
        _ = InstallAsync(_installing.Token);
        Notify();
    }

    public void CancelInstalling()
    {
        _installing?.Cancel();
    }

    /// <summary>Stops the server and deletes the downloaded files.</summary>
    public async Task RemoveAsync()
    {
        CancelInstalling();
        await StopServerAsync();
        _installer.Remove();
        Progress = null;
        Notify();
    }

    /// <summary>The enricher for the queue; null until installed.</summary>
    public IKitEnricher? CreateEnricher()
    {
        if (!IsInstalled || _installer.InstalledFiles() is not { } files)
        {
            return null;
        }

        // The draft heads take 0.4 GB more; a 10 GB card is full without them.
        LlamaServerFiles chosen = Card is { MemoryGigabytes: >= DraftVideoMemoryGigabytes } ? files : files with { Draft = null };
        _host ??= new LlamaServerHost(chosen, _http, log: _log);
        return new BuiltInEnricher(_host, _http, _log);
    }

    public async ValueTask DisposeAsync()
    {
        CancelInstalling();
        await StopServerAsync();
    }

    private async Task InstallAsync(CancellationToken cancellationToken)
    {
        var progress = new SyncProgress(report =>
        {
            Progress = report;
            Notify();
        });
        _log.Info("AI", $"Built-in AI: download started ({DownloadSize / (1024 * 1024)} MB in all)");
        try
        {
            await Task.Run(() => _installer.InstallAsync(progress, cancellationToken), cancellationToken);
            _log.Info("AI", "Built-in AI: download finished");
        }
        catch (OperationCanceledException)
        {
            // Stopped by the user; what arrived stays for the next try.
            _log.Info("AI", "Built-in AI: download stopped");
        }
        catch (Exception e) when (e is EnrichmentException or IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Problem = e.Message;
            _log.Warning("AI", "Built-in AI: download failed", e);
        }
        finally
        {
            _installing?.Dispose();
            _installing = null;
            Notify();
        }
    }

    private async Task StopServerAsync()
    {
        if (_host is { } host)
        {
            _host = null;
            await host.DisposeAsync();
        }
    }

    /// <summary>On the UI thread when the service was made there; downloads report from other threads.</summary>
    private void Notify()
    {
        if (_context is null || SynchronizationContext.Current == _context)
        {
            Changed?.Invoke();
        }
        else
        {
            _context.Post(_ => Changed?.Invoke(), null);
        }
    }

    private sealed class SyncProgress(Action<BuiltInAiProgress> report) : IProgress<BuiltInAiProgress>
    {
        public void Report(BuiltInAiProgress value)
        {
            report(value);
        }
    }
}
