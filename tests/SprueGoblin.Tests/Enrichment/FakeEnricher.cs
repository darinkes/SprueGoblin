using SprueGoblin.Core.Enrichment;

namespace SprueGoblin.Tests.Enrichment;

/// <summary>Answers at once, or fails for the kits named in <see cref="FailFor"/>.</summary>
internal sealed class FakeEnricher : IKitEnricher
{
    public string ModelName => "fake-model";

    /// <summary>False makes the queue say the AI is still starting.</summary>
    public bool IsReady { get; set; } = true;

    public string[] FailFor { get; init; } = [];

    public bool IsWaitingForLimit { get; private set; }

    public event Action? WaitingChanged;

    /// <summary>Acts as a service that reached its request limit, or is past it again.</summary>
    public void SetWaiting(bool waiting)
    {
        IsWaitingForLimit = waiting;
        WaitingChanged?.Invoke();
    }

    /// <summary>The answer for a request; by default one that names the kit's title as faction.</summary>
    public Func<EnrichmentRequest, KitEnrichment>? Answer { get; init; }

    public Action? AfterAnswer { get; init; }

    /// <summary>Awaited before answering, to hold a kit "running" while a test looks at the queue.</summary>
    public Func<string, CancellationToken, Task>? BeforeAnswer { get; init; }

    public List<string> Asked { get; } = [];

    public async Task<KitEnrichment> EnrichAsync(EnrichmentRequest request, CancellationToken cancellationToken)
    {
        lock (Asked)
        {
            Asked.Add(request.Title);
        }
        if (BeforeAnswer is not null)
        {
            await BeforeAnswer(request.Title, cancellationToken);
        }

        if (FailFor.Contains(request.Title))
        {
            throw new EnrichmentException($"No answer for {request.Title}.");
        }

        KitEnrichment answer = Answer?.Invoke(request)
            ?? new KitEnrichment($"Faction of {request.Title}", "Infantry", "", "", [], IsNsfw: false, 0.5, []);
        AfterAnswer?.Invoke();
        return answer;
    }
}
