using SprueGoblin.Core.Enrichment;

namespace SprueGoblin.Enrichment.BuiltIn;

/// <summary>
/// The built-in AI: starts llama.cpp's server when a kit is to be described and asks it like any server with
/// OpenAI's API, so prompt, schema and answers are the same as with Ollama.
/// </summary>
public sealed class BuiltInEnricher(LlamaServerHost host, HttpClient http) : IKitEnricher
{
    private OpenAiCompatibleEnricher? _enricher;
    private Uri? _endpoint;

    public string ModelName => BuiltInDownloads.ModelName;

    public async Task<KitEnrichment> EnrichAsync(EnrichmentRequest request, CancellationToken cancellationToken)
    {
        Uri endpoint = await host.EnsureStartedAsync(cancellationToken);
        try
        {
            return await EnricherFor(endpoint).EnrichAsync(request, cancellationToken);
        }
        finally
        {
            host.Used();
        }
    }

    /// <summary>A restarted server has a new port; the enricher asked once whether it is Ollama, so it goes with the port.</summary>
    private OpenAiCompatibleEnricher EnricherFor(Uri endpoint)
    {
        if (_enricher is null || _endpoint != endpoint)
        {
            _endpoint = endpoint;
            _enricher = new OpenAiCompatibleEnricher(http, new OpenAiCompatibleOptions(endpoint, ModelName, ApiKey: null));
        }

        return _enricher;
    }
}
