using System.Diagnostics;
using System.Globalization;
using SprueGoblin.Core.Catalog;
using SprueGoblin.Core.Diagnostics;

namespace SprueGoblin.Core.Enrichment;

/// <summary>Asks a model about one kit and saves the answer; <see cref="EnrichmentQueue"/> calls it kit by kit.</summary>
/// <param name="provider">Stored with each answer, e.g. "openai-compatible".</param>
/// <param name="buildRequest">What the model is told about a kit; see <see cref="EnrichmentRequestBuilder"/>.</param>
/// <param name="log">Gets one line per kit: how long the model took, or why it gave no answer.</param>
/// <param name="parallelism">How many kits the queue may ask about at once; see <see cref="Parallelism"/>.</param>
public sealed class EnrichmentRunner(
    CatalogDatabase catalog,
    IKitEnricher enricher,
    string provider,
    Func<long, EnrichmentRequest> buildRequest,
    IAppLog? log = null,
    int parallelism = 1)
{
    private readonly IAppLog _log = log ?? NullAppLog.Instance;

    /// <summary>A server that is down fails every kit; after this many failures in a row the queue pauses.</summary>
    public const int FailuresInARowToStop = 3;

    /// <summary>The model's name, shown while it works.</summary>
    public string ModelName => enricher.ModelName;

    /// <summary>
    /// How many kits the queue asks about at once: one for a server nearby, whose one graphics card answers one
    /// question at a time anyway; more for a service on the internet, which answers many.
    /// </summary>
    public int Parallelism { get; } = Math.Max(1, parallelism);

    /// <summary>See <see cref="IKitEnricher.IsReady"/>.</summary>
    public bool IsReady => enricher.IsReady;

    /// <summary>See <see cref="IKitEnricher.IsWaitingForLimit"/>.</summary>
    public bool IsWaitingForLimit => enricher.IsWaitingForLimit;

    /// <summary>See <see cref="IKitEnricher.WaitingChanged"/>.</summary>
    public event Action? WaitingChanged
    {
        add => enricher.WaitingChanged += value;
        remove => enricher.WaitingChanged -= value;
    }

    /// <summary>Asks about one kit and saves the answer.</summary>
    /// <exception cref="EnrichmentException">The model could not be reached or gave no usable answer.</exception>
    public async Task EnrichOneAsync(long kitId, CancellationToken cancellationToken)
    {
        // Reading previews and shrinking pictures takes a moment; keep it off the caller's thread.
        EnrichmentRequest request = await Task.Run(() => buildRequest(kitId), cancellationToken);
        var asked = Stopwatch.StartNew();
        KitEnrichment answer;
        try
        {
            answer = await enricher.EnrichAsync(request, cancellationToken);
        }
        catch (EnrichmentException e)
        {
            _log.Warning("AI", $"{KitName(request)}: no answer from {enricher.ModelName} after {Seconds(asked.Elapsed)}", e);
            throw;
        }

        catalog.SaveEnrichment(kitId, provider, enricher.ModelName, answer, DateTimeOffset.UtcNow, question: EnrichmentPrompt.Describe(request));
        _log.Info("AI", $"{KitName(request)}: answered by {enricher.ModelName} in {Seconds(asked.Elapsed)}, {Pictures(request.Pictures.Count)}");
    }

    private static string KitName(EnrichmentRequest request)
    {
        return $"Kit {request.KitId} \"{request.Title}\"";
    }

    private static string Pictures(int count)
    {
        return count == 1 ? "1 picture" : $"{count} pictures";
    }

    private static string Seconds(TimeSpan elapsed)
    {
        return elapsed.TotalSeconds.ToString("0.0 s", CultureInfo.InvariantCulture);
    }

    /// <summary>The kits left at the average pace of those done; null before the first one is done.</summary>
    public static TimeSpan? TimeLeft(int done, int total, TimeSpan elapsed)
    {
        return done == 0 ? null : elapsed / done * (total - done);
    }
}
