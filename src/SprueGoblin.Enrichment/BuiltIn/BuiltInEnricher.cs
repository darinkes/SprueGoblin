using SprueGoblin.Core.Diagnostics;
using SprueGoblin.Core.Enrichment;

namespace SprueGoblin.Enrichment.BuiltIn;

/// <summary>
/// The built-in AI: starts llama.cpp's server when a kit is to be described and asks it like any server with
/// OpenAI's API, so prompt, schema and answers are the same as with Ollama.
/// </summary>
public sealed class BuiltInEnricher(LlamaServerHost host, HttpClient http, IAppLog? log = null) : IKitEnricher
{
    private OpenAiCompatibleEnricher? _enricher;
    private Uri? _endpoint;
    private string? _apiKey;

    public string ModelName => BuiltInDownloads.ModelName;

    /// <summary>The server runs; otherwise the next kit starts it first, which can take minutes.</summary>
    public bool IsReady => host.IsRunning;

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

    /// <summary>A restarted server has a new port and key; the enricher asked once whether it is Ollama, so it goes with them.</summary>
    private OpenAiCompatibleEnricher EnricherFor(Uri endpoint)
    {
        if (_enricher is null || _endpoint != endpoint || _apiKey != host.ApiKey)
        {
            _endpoint = endpoint;
            _apiKey = host.ApiKey;
            _enricher = new OpenAiCompatibleEnricher(http, new OpenAiCompatibleOptions(endpoint, ModelName, host.ApiKey), log);
        }

        return _enricher;
    }
}
