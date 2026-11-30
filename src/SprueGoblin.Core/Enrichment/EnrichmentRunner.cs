using System.Diagnostics;
using SprueGoblin.Core.Catalog;

namespace SprueGoblin.Core.Enrichment;

/// <param name="Done">Kits finished, whether answered or failed.</param>
/// <param name="CurrentTitle">The kit being asked about; null once the run is over.</param>
/// <param name="TimeLeft">At the pace so far; null until the first kit is done.</param>
public sealed record EnrichmentProgress(int Done, int Total, int Failed, string? CurrentTitle, TimeSpan? TimeLeft);

/// <param name="StoppedBecause">Why the run gave up before the end, e.g. the server could not be reached; null if it did not.</param>
public sealed record EnrichmentRunResult(int Enriched, int Failed, string? StoppedBecause);

/// <summary>
/// Asks a model about kits one after the other and saves each answer as it comes, so a cancelled or failed run
/// keeps what it got.
/// </summary>
/// <param name="provider">Stored with each answer, e.g. "ollama".</param>
/// <param name="buildRequest">What the model is told about a kit; see <see cref="EnrichmentRequestBuilder"/>.</param>
public sealed class EnrichmentRunner(
    CatalogDatabase catalog,
    IKitEnricher enricher,
    string provider,
    Func<long, EnrichmentRequest> buildRequest)
{
    /// <summary>A server that is down fails every kit; after this many failures in a row the run stops.</summary>
    public const int FailuresInARowToStop = 3;

    public async Task<EnrichmentRunResult> RunAsync(
        IReadOnlyList<long> kitIds,
        IProgress<EnrichmentProgress>? progress,
        CancellationToken cancellationToken)
    {
        var clock = Stopwatch.StartNew();
        int done = 0;
        int enriched = 0;
        int failed = 0;
        int failedInARow = 0;
        foreach (long kitId in kitIds)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // A rescan may have removed the kit since the list was made.
            if (catalog.GetKit(kitId) is not { } kit)
            {
                done++;
                continue;
            }

            progress?.Report(new EnrichmentProgress(done, kitIds.Count, failed, kit.DisplayTitle, TimeLeft(done, kitIds.Count, clock.Elapsed)));
            try
            {
                await EnrichOneAsync(kitId, cancellationToken);
                enriched++;
                failedInARow = 0;
            }
            catch (EnrichmentException e)
            {
                failed++;
                failedInARow++;
                if (failedInARow == FailuresInARowToStop)
                {
                    return new EnrichmentRunResult(enriched, failed, e.Message);
                }
            }

            done++;
        }

        progress?.Report(new EnrichmentProgress(done, kitIds.Count, failed, null, TimeSpan.Zero));
        return new EnrichmentRunResult(enriched, failed, null);
    }

    /// <summary>The model's name, shown while it works.</summary>
    public string ModelName => enricher.ModelName;

    /// <summary>Asks about one kit and saves the answer.</summary>
    /// <exception cref="EnrichmentException">The model could not be reached or gave no usable answer.</exception>
    public async Task EnrichOneAsync(long kitId, CancellationToken cancellationToken)
    {
        // Reading previews and shrinking pictures takes a moment; keep it off the caller's thread.
        EnrichmentRequest request = await Task.Run(() => buildRequest(kitId), cancellationToken);
        KitEnrichment answer = await enricher.EnrichAsync(request, cancellationToken);
        catalog.SaveEnrichment(kitId, provider, enricher.ModelName, answer, DateTimeOffset.UtcNow);
    }

    /// <summary>The kits left at the average pace of those done; null before the first one is done.</summary>
    public static TimeSpan? TimeLeft(int done, int total, TimeSpan elapsed)
    {
        return done == 0 ? null : elapsed / done * (total - done);
    }
}
