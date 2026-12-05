using System.Diagnostics;
using System.Globalization;
using System.Net;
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

    /// <summary>
    /// How many kits to ask about at once. A server nearby runs on one graphics card that answers one question at a
    /// time; more questions would only wait there, or split its memory. A service on the internet answers many at
    /// once, and four keep a library's run short without running into most services' rate limits.
    /// </summary>
    public static int ParallelRequests(Uri endpoint)
    {
        return IsNearby(endpoint) ? 1 : 4;
    }

    /// <summary>The name the server's API key is kept under in the system's password store: one key per server.</summary>
    public static string KeyName(Uri endpoint)
    {
        return "ai-key:" + endpoint.Authority.ToLowerInvariant();
    }

    /// <summary>
    /// Whether the server is on this computer or the home network: "localhost", a private address, a name
    /// without dots ("laptop") or one ending in ".local", ".lan" or ".home.arpa". Anything else is a service on
    /// the internet, where kits leave the house.
    /// </summary>
    public static bool IsNearby(Uri endpoint)
    {
        if (endpoint.IsLoopback)
        {
            return true;
        }

        if (IPAddress.TryParse(endpoint.IdnHost, out IPAddress? address))
        {
            return IsPrivate(address);
        }

        string host = endpoint.IdnHost.ToLowerInvariant();
        string[] homeSuffixes = [".local", ".lan", ".home.arpa", ".internal"];
        return !host.Contains('.') || homeSuffixes.Any(suffix => host.EndsWith(suffix, StringComparison.Ordinal));
    }

    private static bool IsPrivate(IPAddress address)
    {
        if (address.IsIPv6LinkLocal || address.IsIPv6SiteLocal || address.IsIPv6UniqueLocal)
        {
            return true;
        }

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        byte[] bytes = address.GetAddressBytes();
        if (bytes.Length != 4)
        {
            return false;
        }

        // 10/8, 172.16/12, 192.168/16, and 169.254/16 for a link without a router.
        return bytes[0] == 10
            || (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31)
            || (bytes[0] == 192 && bytes[1] == 168)
            || (bytes[0] == 169 && bytes[1] == 254);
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
            return Read(ReadOllamaContent(ollamaAnswer), request);
        }

        string body = await PostChatAsync(request, cancellationToken);
        return Read(ReadContent(body), request);
    }

    // A service asked too often (HTTP 429) is asked again this many times, after waiting as it says (its
    // Retry-After, or when its limit resets) or 1, 2, 4 … 60 seconds; only then is the kit a failure. Rate
    // limits are counted per minute: OpenRouter allows a new account 20 requests a minute for some models, which
    // four workers use up in seconds. So a busy service is to be expected and waited out, not a reason to give
    // up on a kit.
    private const int MaximumWaits = 10;
    private static readonly TimeSpan s_longestWait = TimeSpan.FromSeconds(60);

    // Until when no question goes out, after a service said it is busy: one worker's 429 holds the others
    // back too, instead of each running into the limit again on its own.
    private readonly Lock _paceLock = new();
    private DateTimeOffset _notBefore = DateTimeOffset.MinValue;

    private static TimeSpan BusyWait(int waitsSoFar, TimeSpan? askedFor)
    {
        TimeSpan wait = askedFor ?? TimeSpan.FromSeconds(Math.Pow(2, waitsSoFar));
        return wait > s_longestWait ? s_longestWait : wait;
    }

    /// <summary>Holds every question back until the given wait is over; a later busy answer may lengthen it.</summary>
    private void HoldBack(TimeSpan wait)
    {
        DateTimeOffset until = DateTimeOffset.UtcNow + wait;
        bool longer;
        lock (_paceLock)
        {
            longer = until > _notBefore;
            if (longer)
            {
                _notBefore = until;
            }
        }

        if (longer)
        {
            _log.Info("AI", $"{options.Model} at {options.Endpoint.Authority} is busy (HTTP 429); asking again in {wait.TotalSeconds.ToString("0", CultureInfo.InvariantCulture)} s.");
            WaitingChanged?.Invoke();
        }
    }

    public bool IsWaitingForLimit
    {
        get
        {
            lock (_paceLock)
            {
                return _notBefore > DateTimeOffset.UtcNow;
            }
        }
    }

    public event Action? WaitingChanged;

    /// <summary>
    /// Waits until the service may be asked again. A timer may fire a few milliseconds before the clock says the
    /// wait is over (seen on Linux), and the end is only announced once it is, so the queue doesn't keep saying
    /// it waits.
    /// </summary>
    private async Task WaitForTurnAsync(CancellationToken cancellationToken)
    {
        bool waited = false;
        while (true)
        {
            TimeSpan wait;
            lock (_paceLock)
            {
                wait = _notBefore - DateTimeOffset.UtcNow;
            }

            if (wait <= TimeSpan.Zero)
            {
                break;
            }

            waited = true;
            await Task.Delay(wait, cancellationToken);
        }

        if (waited)
        {
            WaitingChanged?.Invoke();
        }
    }

    /// <summary>
    /// How long a busy service asks to wait: its Retry-After, else when its limit resets. OpenRouter gives the
    /// reset as X-RateLimit-Reset, in milliseconds since 1970, among the reply's headers or inside the error's
    /// "metadata.headers". Null when the reply says neither.
    /// </summary>
    internal static TimeSpan? AskedWait(TimeSpan? retryAfter, string? resetHeader, string body, DateTimeOffset now)
    {
        if (retryAfter is { } asked)
        {
            return asked;
        }

        string? reset = resetHeader ?? ResetInBody(body);
        if (reset is null || !double.TryParse(reset, NumberStyles.Float, CultureInfo.InvariantCulture, out double value))
        {
            return null;
        }

        // Milliseconds or seconds since 1970, or plain seconds to wait; a little more, so the limit is surely over.
        TimeSpan wait = value switch
        {
            > 1e12 => DateTimeOffset.FromUnixTimeMilliseconds((long)value) - now,
            > 1e9 => DateTimeOffset.FromUnixTimeSeconds((long)value) - now,
            _ => TimeSpan.FromSeconds(value),
        };
        return wait > TimeSpan.Zero ? wait + TimeSpan.FromSeconds(0.5) : TimeSpan.Zero;
    }

    private static string? ResetInBody(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("error", out JsonElement error) && error.ValueKind == JsonValueKind.Object
                && error.TryGetProperty("metadata", out JsonElement metadata) && metadata.ValueKind == JsonValueKind.Object
                && metadata.TryGetProperty("headers", out JsonElement headers) && headers.ValueKind == JsonValueKind.Object
                && headers.TryGetProperty("X-RateLimit-Reset", out JsonElement reset)
                ? reset.ToString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Which of the optional parameters a question carries, and under which name the answer's cap goes.</summary>
    private sealed record RequestShape(bool SendsTemperature, bool SendsReasoning, bool CapsCompletionTokens);

    // What the server refused once is left out of every later question. Cloud services differ in what they
    // take: OpenAI's reasoning models want no temperature but 1, a model that must think refuses "none", and
    // newer OpenAI models want "max_completion_tokens" instead of "max_tokens".
    private readonly Lock _shapeLock = new();
    private RequestShape _shape = new(SendsTemperature: true, SendsReasoning: options.ReasoningEffort is not null, CapsCompletionTokens: false);

    /// <summary>
    /// Asks the chat completions API; a question refused because of one of the optional parameters is asked
    /// again without it.
    /// </summary>
    private async Task<string> PostChatAsync(EnrichmentRequest request, CancellationToken cancellationToken)
    {
        var url = new Uri(options.Endpoint, "chat/completions");
        int waits = 0;
        while (true)
        {
            await WaitForTurnAsync(cancellationToken);
            RequestShape sent = CurrentShape();
            (int status, string body, TimeSpan? askedWait) = await SendAsync(url, RequestBody(request, sent), request, cancellationToken);
            if (status == (int)HttpStatusCode.BadRequest && LeaveOutRefused(body, sent))
            {
                continue;
            }

            if (status == (int)HttpStatusCode.TooManyRequests && waits < MaximumWaits)
            {
                HoldBack(BusyWait(waits, askedWait));
                waits++;
                continue;
            }

            return Success(status, body);
        }
    }

    private RequestShape CurrentShape()
    {
        lock (_shapeLock)
        {
            return _shape;
        }
    }

    /// <summary>
    /// Takes back the parameter the server refused, for this question and every later one; false when the
    /// question didn't carry what the server named. Judged by what this question carried, not by what the others
    /// learned meanwhile: with several kits asked at once, all of them may be refused for the same parameter
    /// before the first refusal comes back, and each must be asked again.
    /// </summary>
    private bool LeaveOutRefused(string body, RequestShape sent)
    {
        string? refused = RefusedParameter(body);
        if (refused is null || Without(sent, refused) == sent)
        {
            return false;
        }

        bool learned;
        lock (_shapeLock)
        {
            RequestShape before = _shape;
            _shape = Without(before, refused);
            learned = _shape != before;
        }

        if (learned)
        {
            _log.Info("AI", $"{options.Model} at {options.Endpoint.Authority} refused \"{refused}\"; asking again without it.");
        }

        return true;
    }

    /// <summary>The shape without the refused parameter, or with the cap under its newer name.</summary>
    private static RequestShape Without(RequestShape shape, string refused)
    {
        return refused switch
        {
            "temperature" => shape with { SendsTemperature = false },
            "reasoning_effort" => shape with { SendsReasoning = false },
            "max_tokens" => shape with { CapsCompletionTokens = true },
            _ => shape,
        };
    }

    /// <summary>
    /// The optional parameter an error names: OpenAI says which in "param", others only in the message. Null when
    /// it names none of them.
    /// </summary>
    internal static string? RefusedParameter(string body)
    {
        string? param = null;
        string message = body;
        try
        {
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.ValueKind == JsonValueKind.Object && document.RootElement.TryGetProperty("error", out JsonElement error))
            {
                if (error.ValueKind == JsonValueKind.Object)
                {
                    param = error.TryGetProperty("param", out JsonElement named) && named.ValueKind == JsonValueKind.String ? named.GetString() : null;
                    message = error.TryGetProperty("message", out JsonElement text) && text.ValueKind == JsonValueKind.String ? text.GetString() ?? "" : "";
                }
                else if (error.ValueKind == JsonValueKind.String)
                {
                    message = error.GetString() ?? "";
                }
            }
        }
        catch (JsonException)
        {
            // Not JSON: the body is the message.
        }

        string[] optional = ["temperature", "reasoning_effort", "max_tokens"];
        if (param is not null && optional.Contains(param))
        {
            return param;
        }

        if (message.Contains("temperature", StringComparison.OrdinalIgnoreCase))
        {
            return "temperature";
        }

        if (message.Contains("reasoning", StringComparison.OrdinalIgnoreCase))
        {
            return "reasoning_effort";
        }

        // "max_completion_tokens", which the refusal usually suggests, doesn't contain "max_tokens".
        return message.Contains("max_tokens", StringComparison.OrdinalIgnoreCase) ? "max_tokens" : null;
    }

    /// <summary>The answer, with its text as it came kept for a problem report.</summary>
    private static KitEnrichment Read(string answer, EnrichmentRequest request)
    {
        return EnrichmentPrompt.ReadAnswer(answer, request) with { AnswerText = answer };
    }

    private static string KitName(EnrichmentRequest request)
    {
        return $"Kit {request.KitId} \"{request.Title}\"";
    }

    /// <summary>What the model is asked, as text, with the schema its answer is held to.</summary>
    private void LogQuestion(Uri url, EnrichmentRequest request)
    {
        _log.Debug("AI", $"{KitName(request)}: question to {options.Model} at {url}\n"
            + $"{EnrichmentPrompt.Describe(request)}\n\n"
            + $"Answer schema:\n{Indented(EnrichmentPrompt.AnswerSchema(request.Guide))}");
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
        (int status, string body, _) = await SendAsync(url, requestBody, request, cancellationToken);
        return Success(status, body);
    }

    /// <summary>The server's Retry-After, as seconds or as a date; null when it gives none.</summary>
    private static TimeSpan? RetryAfter(HttpResponseMessage response)
    {
        if (response.Headers.RetryAfter is not { } retryAfter)
        {
            return null;
        }

        if (retryAfter.Delta is { } delta)
        {
            return delta;
        }

        if (retryAfter.Date is { } date)
        {
            TimeSpan untilThen = date - DateTimeOffset.UtcNow;
            return untilThen > TimeSpan.Zero ? untilThen : TimeSpan.Zero;
        }

        return null;
    }

    /// <summary>The body of a successful answer; any other becomes an error with what the server said.</summary>
    private static string Success(int status, string body)
    {
        if (status is < 200 or > 299)
        {
            throw new EnrichmentException(Format(EnrichmentStrings.ServerAnswered, status, Shorten(body)));
        }

        return body;
    }

    /// <summary>
    /// Sends a request and returns the status, the body and how long the server asks to wait before the next one;
    /// no answer in time or at all is an error.
    /// </summary>
    private async Task<(int Status, string Body, TimeSpan? RetryAfter)> SendAsync(Uri url, byte[] requestBody, EnrichmentRequest request, CancellationToken cancellationToken)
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
        var asked = Stopwatch.StartNew();
        try
        {
            using HttpResponseMessage response = await http.SendAsync(message, timeout.Token);
            string body = await response.Content.ReadAsStringAsync(timeout.Token);
            if (_log.IsDetailed)
            {
                LogReply(request, asked.Elapsed, (int)response.StatusCode, body);
            }

            if (response.StatusCode != HttpStatusCode.TooManyRequests)
            {
                return ((int)response.StatusCode, body, null);
            }

            string? reset = response.Headers.TryGetValues("X-RateLimit-Reset", out IEnumerable<string>? values) ? values.FirstOrDefault() : null;
            return ((int)response.StatusCode, body, AskedWait(RetryAfter(response), reset, body, DateTimeOffset.UtcNow));
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new EnrichmentException(Format(EnrichmentStrings.NoAnswerInTime, options.Timeout));
        }
        catch (HttpRequestException e)
        {
            throw new EnrichmentException(Format(EnrichmentStrings.ServerUnreachable, e.Message), e);
        }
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
    private byte[] RequestBody(EnrichmentRequest request, RequestShape shape)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteString("model", options.Model);
            if (shape.SendsTemperature)
            {
                writer.WriteNumber("temperature", 0);
            }

            writer.WriteNumber(shape.CapsCompletionTokens ? "max_completion_tokens" : "max_tokens", options.MaximumAnswerTokens);
            if (options.ReasoningEffort is { } effort && shape.SendsReasoning)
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
