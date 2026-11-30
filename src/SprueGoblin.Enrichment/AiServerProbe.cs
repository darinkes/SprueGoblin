using System.Globalization;
using System.Text;
using System.Text.Json;
using SprueGoblin.Core.Enrichment;
using SprueGoblin.Enrichment.Resources;

namespace SprueGoblin.Enrichment;

public enum AiServerKind
{
    /// <summary>Ollama, which says which of its models can see pictures.</summary>
    Ollama,

    /// <summary>Any other server with OpenAI's API: LM Studio, llama.cpp's server, vLLM.</summary>
    OpenAiCompatible,
}

/// <param name="CanSeePictures">Whether the model takes pictures; null when the server doesn't say.</param>
public sealed record AiModelInfo(string Name, bool? CanSeePictures);

/// <param name="Endpoint">The address to put in the settings, ending in "/v1/".</param>
/// <param name="Version">The server's version where it gives one.</param>
public sealed record AiServerInfo(AiServerKind Kind, Uri Endpoint, string? Version, IReadOnlyList<AiModelInfo> Models);

/// <summary>Finds AI servers and asks them which models they have.</summary>
public interface IAiServerProbe
{
    /// <summary>The servers that answer at their usual addresses on this computer.</summary>
    Task<IReadOnlyList<AiServerInfo>> FindLocalAsync(CancellationToken cancellationToken);

    /// <exception cref="EnrichmentException">Nothing that speaks OpenAI's API answers there.</exception>
    Task<AiServerInfo> ProbeAsync(Uri endpoint, CancellationToken cancellationToken);
}

/// <summary>
/// Asks a server what it is and which models it has, so the user picks a model instead of typing its name. Only
/// Ollama says which models can see pictures; SprueGoblin needs one that can.
/// </summary>
public sealed class AiServerProbe(HttpClient http) : IAiServerProbe
{
    /// <summary>Where Ollama, LM Studio and llama.cpp's server listen unless told otherwise.</summary>
    public static IReadOnlyList<Uri> LocalAddresses { get; } =
    [
        new("http://localhost:11434/v1/"),
        new("http://localhost:1234/v1/"),
        new("http://localhost:8080/v1/"),
    ];

    // A local server answers at once; one that doesn't is not there.
    private static readonly TimeSpan s_localTimeout = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan s_timeout = TimeSpan.FromSeconds(15);

    public async Task<IReadOnlyList<AiServerInfo>> FindLocalAsync(CancellationToken cancellationToken)
    {
        Task<AiServerInfo?>[] probes = [.. LocalAddresses.Select(address => TryProbeAsync(address, cancellationToken))];
        AiServerInfo?[] found = await Task.WhenAll(probes);
        return [.. found.OfType<AiServerInfo>()];
    }

    public async Task<AiServerInfo> ProbeAsync(Uri endpoint, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(endpoint.IsLoopback ? s_localTimeout : s_timeout);
        try
        {
            Uri root = new(endpoint, "../");
            if (await OllamaVersionAsync(root, timeout.Token) is { } version)
            {
                return new AiServerInfo(AiServerKind.Ollama, endpoint, version, await OllamaModelsAsync(root, timeout.Token));
            }

            string models = await GetAsync(new Uri(endpoint, "models"), timeout.Token);
            return new AiServerInfo(AiServerKind.OpenAiCompatible, endpoint, null, ReadModelList(models));
        }
        catch (OperationCanceledException e) when (!cancellationToken.IsCancellationRequested)
        {
            throw new EnrichmentException(Format(EnrichmentStrings.NoAnswerInTime, (endpoint.IsLoopback ? s_localTimeout : s_timeout).TotalSeconds), e);
        }
        catch (HttpRequestException e)
        {
            throw new EnrichmentException(Format(EnrichmentStrings.ServerUnreachable, e.Message), e);
        }
    }

    private async Task<AiServerInfo?> TryProbeAsync(Uri endpoint, CancellationToken cancellationToken)
    {
        try
        {
            return await ProbeAsync(endpoint, cancellationToken);
        }
        catch (EnrichmentException)
        {
            return null;
        }
    }

    /// <summary>Ollama's version from its own API; null for any other server.</summary>
    private async Task<string?> OllamaVersionAsync(Uri root, CancellationToken cancellationToken)
    {
        try
        {
            string body = await GetAsync(new Uri(root, "api/version"), cancellationToken);
            using var document = JsonDocument.Parse(body);
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("version", out JsonElement version)
                && version.ValueKind == JsonValueKind.String
                ? version.GetString()
                : null;
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or EnrichmentException)
        {
            // Another server, which has no such address, or nothing there; the model list tells which.
            return null;
        }
    }

    private async Task<IReadOnlyList<AiModelInfo>> OllamaModelsAsync(Uri root, CancellationToken cancellationToken)
    {
        string body = await GetAsync(new Uri(root, "api/tags"), cancellationToken);
        List<string> names = [];
        try
        {
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.TryGetProperty("models", out JsonElement models) && models.ValueKind == JsonValueKind.Array)
            {
                names.AddRange(models.EnumerateArray()
                    .Select(model => model.TryGetProperty("name", out JsonElement name) ? name.GetString() : null)
                    .OfType<string>());
            }
        }
        catch (JsonException e)
        {
            throw new EnrichmentException(Format(EnrichmentStrings.NoModelList, Shorten(body)), e);
        }

        bool?[] canSee = await Task.WhenAll(names.Select(name => OllamaCanSeeAsync(root, name, cancellationToken)));
        return [.. names.Select((name, index) => new AiModelInfo(name, canSee[index]))];
    }

    /// <summary>Ollama lists "vision" among a model's capabilities when it takes pictures.</summary>
    private async Task<bool?> OllamaCanSeeAsync(Uri root, string model, CancellationToken cancellationToken)
    {
        try
        {
            using var content = new StringContent(ShowRequest(model), Encoding.UTF8, "application/json");
            using HttpResponseMessage response = await http.PostAsync(new Uri(root, "api/show"), content, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            if (!document.RootElement.TryGetProperty("capabilities", out JsonElement capabilities) || capabilities.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            return capabilities.EnumerateArray().Any(capability => capability.GetString() == "vision");
        }
        catch (Exception e) when (e is HttpRequestException or JsonException)
        {
            return null;
        }
    }

    private static string ShowRequest(string model)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteString("model", model);
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    /// <summary>OpenAI's model list: {"data": [{"id": "…"}, …]}.</summary>
    private static List<AiModelInfo> ReadModelList(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("data", out JsonElement data)
                && data.ValueKind == JsonValueKind.Array)
            {
                return [.. data.EnumerateArray()
                    .Select(model => model.TryGetProperty("id", out JsonElement id) ? id.GetString() : null)
                    .OfType<string>()
                    .Select(name => new AiModelInfo(name, CanSeePictures: null))];
            }
        }
        catch (JsonException e)
        {
            throw new EnrichmentException(Format(EnrichmentStrings.NoModelList, Shorten(body)), e);
        }

        throw new EnrichmentException(Format(EnrichmentStrings.NoModelList, Shorten(body)));
    }

    private async Task<string> GetAsync(Uri address, CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await http.GetAsync(address, cancellationToken);
        string body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new EnrichmentException(Format(EnrichmentStrings.ServerAnswered, (int)response.StatusCode, Shorten(body)));
        }

        return body;
    }

    private static string Shorten(string text)
    {
        const int MaximumLength = 200;
        return text.Length > MaximumLength ? text[..MaximumLength] + "…" : text;
    }

    private static string Format(string format, params object[] values)
    {
        return string.Format(CultureInfo.CurrentCulture, format, values);
    }
}
