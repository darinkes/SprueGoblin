using SprueGoblin.Core.Catalog;

namespace SprueGoblin.Core.Enrichment;

/// <summary>Asks a model about one kit and saves the answer; <see cref="EnrichmentQueue"/> calls it kit by kit.</summary>
/// <param name="provider">Stored with each answer, e.g. "openai-compatible".</param>
/// <param name="buildRequest">What the model is told about a kit; see <see cref="EnrichmentRequestBuilder"/>.</param>
public sealed class EnrichmentRunner(
    CatalogDatabase catalog,
    IKitEnricher enricher,
    string provider,
    Func<long, EnrichmentRequest> buildRequest)
{
    /// <summary>A server that is down fails every kit; after this many failures in a row the queue pauses.</summary>
    public const int FailuresInARowToStop = 3;

    /// <summary>The model's name, shown while it works.</summary>
    public string ModelName => enricher.ModelName;

    /// <summary>See <see cref="IKitEnricher.IsReady"/>.</summary>
    public bool IsReady => enricher.IsReady;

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
