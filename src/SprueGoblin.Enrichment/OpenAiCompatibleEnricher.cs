using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using SprueGoblin.Core.Enrichment;
using SprueGoblin.Enrichment.Resources;

namespace SprueGoblin.Enrichment;

/// <param name="Endpoint">The API's base address ending in "/v1/", e.g. "http://localhost:11434/v1/" for Ollama.</param>
/// <param name="ApiKey">Sent as a bearer token; local servers need none.</param>
/// <param name="ReasoningEffort">
/// Sent as "reasoning_effort" unless null. "none" keeps thinking models from thinking: Qwen 3.5 in Ollama otherwise
/// wrote 32,000 tokens of thoughts over nine minutes and no answer. OpenAI's models want their own values.
/// </param>
/// <param name="MaximumAnswerTokens">A cap, so a model that rambles stops instead of blocking the GPU for minutes.</param>
/// <param name="Timeout">
/// Seconds to wait for an answer. gemma4:31b on a laptop needed over five minutes for kits of 30 parts and more.
/// </param>
public sealed record OpenAiCompatibleOptions(
    Uri Endpoint,
    string Model,
    string? ApiKey,
    string? ReasoningEffort = "none",
    int MaximumAnswerTokens = 4000,
    double Timeout = 600)
{
    /// <summary>
    /// The base address from what the user typed, with the closing slash that relative paths need; null unless it
    /// is an http or https address.
    /// </summary>
    public static Uri? ParseEndpoint(string? text)
    {
        string trimmed = text?.Trim() ?? "";
        if (trimmed.Length == 0)
        {
            return null;
        }

        string withSlash = trimmed.EndsWith('/') ? trimmed : trimmed + "/";
        bool isWebAddress = Uri.TryCreate(withSlash, UriKind.Absolute, out Uri? endpoint)
            && (endpoint.Scheme == Uri.UriSchemeHttp || endpoint.Scheme == Uri.UriSchemeHttps);
        return isWebAddress ? endpoint : null;
    }
}

/// <summary>
/// Asks any server that speaks OpenAI's chat completions API: Ollama, LM Studio, vLLM, llama.cpp's server or OpenAI
/// itself. Pictures go in as data URLs, the answer is held to <see cref="EnrichmentPrompt.AnswerSchema"/>.
/// </summary>
/// <param name="http">A client without a timeout of its own, see <see cref="CreateHttpClient"/>.</param>
public sealed class OpenAiCompatibleEnricher(HttpClient http, OpenAiCompatibleOptions options) : IKitEnricher
{
    public string ModelName => options.Model;

    /// <summary>
    /// A client that waits as long as <see cref="OpenAiCompatibleOptions.Timeout"/> says. HttpClient's own default
    /// of 100 seconds cut off gemma4:31b on big kits and was reported as the wrong timeout.
    /// </summary>
    public static HttpClient CreateHttpClient()
    {
        return new HttpClient { Timeout = System.Threading.Timeout.InfiniteTimeSpan };
    }

    public async Task<KitEnrichment> EnrichAsync(EnrichmentRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var message = new HttpRequestMessage(HttpMethod.Post, new Uri(options.Endpoint, "chat/completions"))
        {
            Content = new ByteArrayContent(RequestBody(request)) { Headers = { ContentType = new MediaTypeHeaderValue("application/json") } },
        };
        if (!string.IsNullOrEmpty(options.ApiKey))
        {
            message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", options.ApiKey);
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(options.Timeout));
        string body;
        try
        {
            using HttpResponseMessage response = await http.SendAsync(message, timeout.Token);
            body = await response.Content.ReadAsStringAsync(timeout.Token);
            if (!response.IsSuccessStatusCode)
            {
                throw new EnrichmentException(Format(EnrichmentStrings.ServerAnswered, (int)response.StatusCode, Shorten(body)));
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new EnrichmentException(Format(EnrichmentStrings.NoAnswerInTime, options.Timeout));
        }
        catch (HttpRequestException e)
        {
            throw new EnrichmentException(Format(EnrichmentStrings.ServerUnreachable, e.Message), e);
        }

        return EnrichmentPrompt.ReadAnswer(ReadContent(body), request);
    }

    /// <summary>Written by hand: the request is small and fixed, and the schema goes in as it is.</summary>
    private byte[] RequestBody(EnrichmentRequest request)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteString("model", options.Model);
            writer.WriteNumber("temperature", 0);
            writer.WriteNumber("max_tokens", options.MaximumAnswerTokens);
            if (options.ReasoningEffort is { } effort)
            {
                writer.WriteString("reasoning_effort", effort);
            }

            writer.WriteStartObject("response_format");
            writer.WriteString("type", "json_schema");
            writer.WriteStartObject("json_schema");
            writer.WriteString("name", "kit");
            writer.WriteBoolean("strict", true);
            writer.WritePropertyName("schema");
            writer.WriteRawValue(EnrichmentPrompt.AnswerSchema);
            writer.WriteEndObject();
            writer.WriteEndObject();

            writer.WriteStartArray("messages");
            writer.WriteStartObject();
            writer.WriteString("role", "user");
            writer.WriteStartArray("content");
            writer.WriteStartObject();
            writer.WriteString("type", "text");
            writer.WriteString("text", EnrichmentPrompt.Build(request));
            writer.WriteEndObject();
            foreach (EnrichmentPicture picture in request.Pictures)
            {
                writer.WriteStartObject();
                writer.WriteString("type", "image_url");
                writer.WriteStartObject("image_url");
                writer.WriteString("url", $"data:{picture.MediaType};base64,{Convert.ToBase64String(picture.Content)}");
                writer.WriteEndObject();
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return stream.ToArray();
    }

    /// <summary>The answer's text; an answer cut off at the token cap is no answer.</summary>
    private static string ReadContent(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            JsonElement choice = document.RootElement.GetProperty("choices")[0];
            if (choice.TryGetProperty("finish_reason", out JsonElement reason) && reason.GetString() == "length")
            {
                throw new EnrichmentException(EnrichmentStrings.AnswerCutOff);
            }

            return choice.GetProperty("message").GetProperty("content").GetString() ?? "";
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or IndexOutOfRangeException or InvalidOperationException)
        {
            throw new EnrichmentException(Format(EnrichmentStrings.NotAChatCompletion, Shorten(body)), e);
        }
    }

    /// <summary>Fills in a text from EnrichmentStrings, with numbers formatted for the user's region.</summary>
    private static string Format(string text, params object?[] values)
    {
        return string.Format(CultureInfo.CurrentCulture, text, values);
    }

    private static string Shorten(string text)
    {
        return text.Length > 300 ? text[..300] + "…" : text;
    }
}
