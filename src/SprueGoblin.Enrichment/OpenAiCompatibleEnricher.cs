using System.Diagnostics;
using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using SprueGoblin.Core.Diagnostics;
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
    int MaximumAnswerTokens = 8000,
    double Timeout = 600,
    int ContextLength = OpenAiCompatibleOptions.DefaultContextLength)
{
    /// <summary>
    /// Tokens of prompt and answer together. The largest sample kit needed about 8,600 with Gemma (a Qwen model
    /// about 11,000); 16k leaves room for an answer of up to 8,000 tokens.
    /// </summary>
    public const int DefaultContextLength = 16384;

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
/// <param name="log">A detailed log gets each question (without the pictures' data) and the server's whole reply.</param>
public sealed class OpenAiCompatibleEnricher(HttpClient http, OpenAiCompatibleOptions options, IAppLog? log = null) : IKitEnricher
{
    private readonly IAppLog _log = log ?? NullAppLog.Instance;

    public string ModelName => options.Model;

    /// <summary>
    /// A client that waits as long as <see cref="OpenAiCompatibleOptions.Timeout"/> says. HttpClient's own default
    /// of 100 seconds cut off gemma4:31b on big kits and was reported as the wrong timeout.
    /// </summary>
    public static HttpClient CreateHttpClient()
    {
        return new HttpClient { Timeout = System.Threading.Timeout.InfiniteTimeSpan };
    }

    // Whether the server is Ollama, asked once; null until it answered.
    private bool? _isOllama;

    public async Task<KitEnrichment> EnrichAsync(EnrichmentRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (await IsOllamaAsync(cancellationToken))
        {
            string ollamaAnswer = await PostAsync(new Uri(ServerRoot, "api/chat"), OllamaRequestBody(request), request, cancellationToken);
            return EnrichmentPrompt.ReadAnswer(ReadOllamaContent(ollamaAnswer), request);
        }

        string body = await PostAsync(new Uri(options.Endpoint, "chat/completions"), RequestBody(request), request, cancellationToken);
        return EnrichmentPrompt.ReadAnswer(ReadContent(body), request);
    }

    private static string KitName(EnrichmentRequest request)
    {
        return $"Kit {request.KitId} \"{request.Title}\"";
    }

    /// <summary>What the model is asked, as text: the pictures by caption and size, since their data is no use in a log.</summary>
    private void LogQuestion(Uri url, EnrichmentRequest request)
    {
        var question = new StringBuilder();
        question.Append(CultureInfo.InvariantCulture, $"{KitName(request)}: question to {options.Model} at {url}\n");
        question.Append(EnrichmentPrompt.Build(request).TrimEnd()).Append("\n\nPictures:\n");
        foreach (EnrichmentPicture picture in request.Pictures)
        {
            question.Append(CultureInfo.InvariantCulture, $"- {picture.Caption} ({picture.MediaType}, {picture.Content.Length} bytes)\n");
        }

        question.Append("\nAnswer schema:\n").Append(Indented(EnrichmentPrompt.AnswerSchema(request.Guide)));
        _log.Debug("AI", question.ToString());
    }

    /// <summary>The model's answer laid out to read, then the server's whole reply with its token counts and times.</summary>
    private void LogReply(EnrichmentRequest request, TimeSpan elapsed, int status, string body)
    {
        string seconds = elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture);
        var reply = new StringBuilder();
        reply.Append(CultureInfo.InvariantCulture, $"{KitName(request)}: reply after {seconds} s, HTTP {status}\n");
        if (AnswerIn(body) is { } answer)
        {
            reply.Append("The model's answer:\n").Append(Indented(answer)).Append("\n\nThe server's reply:\n");
        }

        reply.Append(Indented(body));
        _log.Debug("AI", reply.ToString());
    }

    /// <summary>The answer's text in an OpenAI or Ollama reply; null in anything else, such as an error.</summary>
    private static string? AnswerIn(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            if (root.TryGetProperty("choices", out JsonElement choices) && choices.ValueKind == JsonValueKind.Array && choices.GetArrayLength() > 0)
            {
                root = choices[0];
            }

            return root.TryGetProperty("message", out JsonElement message)
                && message.ValueKind == JsonValueKind.Object
                && message.TryGetProperty("content", out JsonElement content)
                && content.ValueKind == JsonValueKind.String
                ? content.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>JSON laid out to read, letters like "ä" as they are; anything else as it came.</summary>
    private static string Indented(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true, NewLine = "\n", Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
            {
                document.WriteTo(writer);
            }

            return Encoding.UTF8.GetString(stream.ToArray());
        }
        catch (JsonException)
        {
            return json;
        }
    }

    /// <summary>The server's address without "/v1/", where Ollama's own API lives.</summary>
    private Uri ServerRoot => new(options.Endpoint, "../");

    /// <summary>
    /// Whether the server is Ollama, which answers /api/version. Its OpenAI API can't set the context length, and
    /// its default on an 11 GB card is 4,096 tokens: most kits' prompts were cut without a word. An unreachable
    /// server is asked again next time.
    /// </summary>
    private async Task<bool> IsOllamaAsync(CancellationToken cancellationToken)
    {
        if (_isOllama is { } known)
        {
            return known;
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        try
        {
            using HttpResponseMessage response = await http.GetAsync(new Uri(ServerRoot, "api/version"), timeout.Token);
            string body = await response.Content.ReadAsStringAsync(timeout.Token);
            _isOllama = response.IsSuccessStatusCode && HasVersion(body);
            return _isOllama.Value;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return false;
        }
        catch (HttpRequestException)
        {
            return false;
        }
    }

    private static bool HasVersion(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            return document.RootElement.ValueKind == JsonValueKind.Object && document.RootElement.TryGetProperty("version", out _);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>Sends a request and returns the answer's body; failures become <see cref="EnrichmentException"/>.</summary>
    private async Task<string> PostAsync(Uri url, byte[] requestBody, EnrichmentRequest request, CancellationToken cancellationToken)
    {
        if (_log.IsDetailed)
        {
            LogQuestion(url, request);
        }

        using var message = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new ByteArrayContent(requestBody) { Headers = { ContentType = new MediaTypeHeaderValue("application/json") } },
        };
        if (!string.IsNullOrEmpty(options.ApiKey))
        {
            message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", options.ApiKey);
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(options.Timeout));
        string body;
        var asked = Stopwatch.StartNew();
        try
        {
            using HttpResponseMessage response = await http.SendAsync(message, timeout.Token);
            body = await response.Content.ReadAsStringAsync(timeout.Token);
            if (_log.IsDetailed)
            {
                LogReply(request, asked.Elapsed, (int)response.StatusCode, body);
            }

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

        return body;
    }

    /// <summary>Ollama's own chat request: context length, answer cap and "no thinking" can be set here.</summary>
    private byte[] OllamaRequestBody(EnrichmentRequest request)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteString("model", options.Model);
            writer.WriteBoolean("stream", false);
            writer.WriteBoolean("think", false);
            writer.WritePropertyName("format");
            writer.WriteRawValue(EnrichmentPrompt.AnswerSchema(request.Guide));
            writer.WriteStartObject("options");
            writer.WriteNumber("temperature", 0);
            writer.WriteNumber("num_ctx", options.ContextLength);
            writer.WriteNumber("num_predict", options.MaximumAnswerTokens);
            writer.WriteEndObject();

            writer.WriteStartArray("messages");
            writer.WriteStartObject();
            writer.WriteString("role", "user");
            writer.WriteString("content", EnrichmentPrompt.Build(request));
            writer.WriteStartArray("images");
            foreach (EnrichmentPicture picture in request.Pictures)
            {
                writer.WriteStringValue(Convert.ToBase64String(picture.Content));
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return stream.ToArray();
    }

    /// <summary>
    /// The answer's text from Ollama. An answer cut off at the cap, or a kit that came close to the context length,
    /// is no answer: Ollama drops what does not fit without saying so.
    /// </summary>
    private string ReadOllamaContent(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            JsonElement root = document.RootElement;
            if (root.TryGetProperty("done_reason", out JsonElement reason) && reason.GetString() == "length")
            {
                throw new EnrichmentException(EnrichmentStrings.AnswerCutOff);
            }

            int used = Count(root, "prompt_eval_count") + Count(root, "eval_count");
            if (used >= options.ContextLength * 0.95)
            {
                throw new EnrichmentException(Format(EnrichmentStrings.ContextFull, used, options.ContextLength));
            }

            return root.GetProperty("message").GetProperty("content").GetString() ?? "";
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            throw new EnrichmentException(Format(EnrichmentStrings.NotAChatCompletion, Shorten(body)), e);
        }
    }

    private static int Count(JsonElement root, string name)
    {
        return root.TryGetProperty(name, out JsonElement count) && count.TryGetInt32(out int value) ? value : 0;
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
            writer.WriteRawValue(EnrichmentPrompt.AnswerSchema(request.Guide));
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
