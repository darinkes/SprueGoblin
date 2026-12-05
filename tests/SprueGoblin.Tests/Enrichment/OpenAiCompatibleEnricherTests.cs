using System.Net;
using System.Text;
using System.Text.Json;
using SprueGoblin.Core.Diagnostics;
using SprueGoblin.Core.Enrichment;
using SprueGoblin.Core.Scanning;
using SprueGoblin.Enrichment;

namespace SprueGoblin.Tests.Enrichment;

public sealed class OpenAiCompatibleEnricherTests
{
    private const string GoodContent = """{"faction":"Dusk Guard","unit_type":"Infantry","proxy_for":"Pike Goblins","description":"Soldiers.","tags":["nettle"],"nsfw":false,"confidence":0.7,"parts":[{"number":1,"role":"model","description":"A soldier."}]}""";

    private static readonly EnrichmentRequest s_request = new(
        KitId: 1,
        Title: "Squad",
        Collection: "dusk_guard",
        Creator: null,
        Site: null,
        License: null,
        SourceDescription: null,
        Parts: [new EnrichmentPart("soldier.stl", PartRole.Unknown, SupportStatus.Unknown, null)],
        Pictures: [new EnrichmentPicture([1, 2, 3], "image/webp", "Part 1, soldier.stl, from four sides")]);

    private static readonly OpenAiCompatibleOptions s_options = new(new Uri("http://laptop:11434/v1/"), "qwen3.5:35b-a3b", ApiKey: null);

    [Fact]
    public async Task Request_AsksForTheSchemaWithThePictures()
    {
        var handler = new FakeHandler(Reply(GoodContent));
        OpenAiCompatibleEnricher enricher = Create(handler, s_options);

        await enricher.EnrichAsync(s_request, CancellationToken.None);

        Assert.Equal("http://laptop:11434/v1/chat/completions", handler.Request!.RequestUri!.ToString());
        Assert.Null(handler.Request.Headers.Authorization);
        using var body = JsonDocument.Parse(handler.Body!);
        JsonElement root = body.RootElement;
        Assert.Equal("qwen3.5:35b-a3b", root.GetProperty("model").GetString());
        Assert.Equal("none", root.GetProperty("reasoning_effort").GetString());
        Assert.Equal(0, root.GetProperty("temperature").GetDouble());
        Assert.True(root.GetProperty("max_tokens").GetInt32() > 0);
        JsonElement format = root.GetProperty("response_format");
        Assert.Equal("json_schema", format.GetProperty("type").GetString());
        Assert.Equal("object", format.GetProperty("json_schema").GetProperty("schema").GetProperty("type").GetString());
        JsonElement content = root.GetProperty("messages")[0].GetProperty("content");
        Assert.Contains("Title: Squad", content[0].GetProperty("text").GetString(), StringComparison.Ordinal);
        Assert.Equal("data:image/webp;base64,AQID", content[1].GetProperty("image_url").GetProperty("url").GetString());
    }

    [Fact]
    public async Task ADetailedLog_GetsTheQuestionAndTheReply_WithoutThePicturesData()
    {
        var log = new RecordingLog { IsDetailed = true };
        var enricher = new OpenAiCompatibleEnricher(new HttpClient(new FakeHandler(Reply(GoodContent))), s_options, log);

        await enricher.EnrichAsync(s_request, CancellationToken.None);

        Assert.All(log.Entries, entry => Assert.Equal((LogLevel.Debug, "AI"), (entry.Level, entry.Area)));
        Assert.Equal(2, log.Entries.Count);
        string question = log.Entries[0].Message;
        Assert.StartsWith("""Kit 1 "Squad": question to qwen3.5:35b-a3b at http://laptop:11434/v1/chat/completions""", question, StringComparison.Ordinal);
        Assert.Contains("Title: Squad", question, StringComparison.Ordinal);
        Assert.Contains("- Part 1, soldier.stl, from four sides (image/webp, 3 bytes)", question, StringComparison.Ordinal);
        Assert.Contains("Answer schema:", question, StringComparison.Ordinal);
        Assert.DoesNotContain("AQID", question, StringComparison.Ordinal);
        string reply = log.Entries[1].Message;
        Assert.Matches("""^Kit 1 "Squad": reply after \d+\.\d s, HTTP 200""", reply);

        // The answer on its own, laid out, so it reads without the escapes it has inside the reply.
        Assert.Contains("The model's answer:\n{\n  \"faction\": \"Dusk Guard\",", reply, StringComparison.Ordinal);
        Assert.Contains("The server's reply:\n{\n  \"choices\"", reply, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ADetailedLog_GetsTheWholeReply_WhenTheServerSaysNo()
    {
        var log = new RecordingLog { IsDetailed = true };
        string refusal = "{\"error\":\"" + new string('x', 400) + " the end\"}";
        var response = new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = new StringContent(refusal) };
        var enricher = new OpenAiCompatibleEnricher(new HttpClient(new FakeHandler(response)), s_options, log);

        await Assert.ThrowsAsync<EnrichmentException>(() => enricher.EnrichAsync(s_request, CancellationToken.None));

        Assert.Contains("HTTP 400", log.Entries[^1].Message, StringComparison.Ordinal);
        Assert.Contains("the end", log.Entries[^1].Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ANormalLog_GetsNoneOfIt()
    {
        var log = new RecordingLog();
        var enricher = new OpenAiCompatibleEnricher(new HttpClient(new FakeHandler(Reply(GoodContent))), s_options, log);

        await enricher.EnrichAsync(s_request, CancellationToken.None);

        Assert.Empty(log.Entries);
    }

    [Fact]
    public async Task Answer_IsRead()
    {
        OpenAiCompatibleEnricher enricher = Create(new FakeHandler(Reply(GoodContent)), s_options);

        KitEnrichment enrichment = await enricher.EnrichAsync(s_request, CancellationToken.None);

        Assert.Equal("Dusk Guard", enrichment.Faction);
        Assert.Equal(PartRole.Model, Assert.Single(enrichment.Parts).Role);
        Assert.Equal(GoodContent, enrichment.AnswerText);
    }

    [Fact]
    public async Task Key_IsSentAsBearer_AndReasoningCanBeLeftOut()
    {
        var handler = new FakeHandler(Reply(GoodContent));
        OpenAiCompatibleEnricher enricher = Create(handler, s_options with { ApiKey = "secret", ReasoningEffort = null });

        await enricher.EnrichAsync(s_request, CancellationToken.None);

        Assert.Equal("Bearer secret", handler.Request!.Headers.Authorization!.ToString());
        using var body = JsonDocument.Parse(handler.Body!);
        Assert.False(body.RootElement.TryGetProperty("reasoning_effort", out _));
    }

    [Fact]
    public async Task ARefusedParameter_IsLeftOut_AndStaysOutForTheNextKit()
    {
        var refusal = new HttpResponseMessage(HttpStatusCode.BadRequest)
        {
            Content = new StringContent("""{"error":{"message":"Unsupported value: 'temperature' does not support 0 with this model.","type":"invalid_request_error","param":"temperature","code":"unsupported_value"}}"""),
        };
        var handler = new FakeHandler(refusal, Reply(GoodContent), Reply(GoodContent));
        var log = new RecordingLog();
        var enricher = new OpenAiCompatibleEnricher(new HttpClient(handler), s_options, log);

        KitEnrichment first = await enricher.EnrichAsync(s_request, CancellationToken.None);
        await enricher.EnrichAsync(s_request, CancellationToken.None);

        Assert.Equal("Dusk Guard", first.Faction);
        Assert.Equal(3, handler.Bodies.Count);
        Assert.Contains("\"temperature\"", handler.Bodies[0], StringComparison.Ordinal);
        Assert.DoesNotContain("\"temperature\"", handler.Bodies[1], StringComparison.Ordinal);
        Assert.DoesNotContain("\"temperature\"", handler.Bodies[2], StringComparison.Ordinal);
        Assert.Contains("refused \"temperature\"", Assert.Single(log.Entries).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task KitsAskedAtOnce_AreAllAskedAgain_WhenTheyAreRefusedForTheSameParameter()
    {
        // Seen with four workers on a model that must think: every question in flight carried "none" and was
        // refused, but only the first refusal used to count; the others failed their kits.
        var handler = new RefusesReasoningHandler(questionsAtOnce: 3);
        var enricher = new OpenAiCompatibleEnricher(new HttpClient(handler), s_options with { Endpoint = new Uri("https://router.example.com/api/v1/") });

        KitEnrichment[] answers = await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => enricher.EnrichAsync(s_request, CancellationToken.None)));

        Assert.All(answers, answer => Assert.Equal("Dusk Guard", answer.Faction));
        Assert.Equal(3, handler.Refused);
    }

    [Fact]
    public async Task ABusyService_IsAskedAgain_AfterTheWaitItAsksFor()
    {
        var handler = new FakeHandler(Busy(), Busy(), Reply(GoodContent));
        var log = new RecordingLog();
        var enricher = new OpenAiCompatibleEnricher(new HttpClient(handler), s_options, log);

        KitEnrichment answer = await enricher.EnrichAsync(s_request, CancellationToken.None);

        Assert.Equal("Dusk Guard", answer.Faction);
        Assert.Equal(3, handler.Bodies.Count);
        Assert.Contains(log.Entries, entry => entry.Message.Contains("busy (HTTP 429)", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WhileItWaitsForTheLimit_TheEnricherSaysSo()
    {
        var busy = new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Content = new StringContent("""{"error":{"code":429,"message":"Rate limit exceeded"}}""") };
        busy.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(1));
        var enricher = new OpenAiCompatibleEnricher(new HttpClient(new FakeHandler(busy, Reply(GoodContent))), s_options);
        List<bool> waiting = [];
        enricher.WaitingChanged += () => waiting.Add(enricher.IsWaitingForLimit);

        await enricher.EnrichAsync(s_request, CancellationToken.None);

        Assert.Equal([true, false], waiting);
        Assert.False(enricher.IsWaitingForLimit);
    }

    [Fact]
    public async Task AServiceThatStaysBusy_FailsTheKit_AfterTenWaits()
    {
        var handler = new FakeHandler([.. Enumerable.Range(0, 12).Select(_ => Busy())]);

        EnrichmentException error = await Assert.ThrowsAsync<EnrichmentException>(() => Create(handler, s_options).EnrichAsync(s_request, CancellationToken.None));

        Assert.Equal(11, handler.Bodies.Count);
        Assert.Contains("429", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AskedWait_ReadsOpenRoutersResetFromTheErrorBody()
    {
        // As OpenRouter answered a new account's 21st request in a minute, the reset in milliseconds since 1970.
        var now = new DateTimeOffset(2026, 12, 5, 14, 0, 0, TimeSpan.Zero);
        long reset = now.AddSeconds(40).ToUnixTimeMilliseconds();
        string body = "{\"error\":{\"message\":\"Rate limit exceeded: new-account-rpm/vendor/seer-12b. Rate limit reached: new accounts are limited to 20 requests per minute for this model.\","
            + "\"code\":429,\"metadata\":{\"headers\":{\"X-RateLimit-Limit\":\"20\",\"X-RateLimit-Remaining\":\"0\",\"X-RateLimit-Reset\":\"" + reset + "\"}}}}";

        Assert.Equal(TimeSpan.FromSeconds(40.5), OpenAiCompatibleEnricher.AskedWait(null, null, body, now));
    }

    [Theory]
    [InlineData(null, "1764943240", 40.5)]
    [InlineData(null, "12", 12.5)]
    [InlineData(7.0, "1764943240", 7.0)]
    [InlineData(null, null, null)]
    public void AskedWait_PrefersRetryAfter_ThenTheResetHeader(double? retryAfterSeconds, string? resetHeader, double? expectedSeconds)
    {
        // 1764943240 is 40 seconds after "now" below, in seconds since 1970.
        var now = DateTimeOffset.FromUnixTimeSeconds(1764943200);
        TimeSpan? retryAfter = retryAfterSeconds is { } seconds ? TimeSpan.FromSeconds(seconds) : null;

        TimeSpan? wait = OpenAiCompatibleEnricher.AskedWait(retryAfter, resetHeader, "Too Many Requests", now);

        Assert.Equal(expectedSeconds, wait?.TotalSeconds);
    }

    [Theory]
    [InlineData("http://localhost:11434/v1/", 1)]
    [InlineData("http://laptop:11434/v1/", 1)]
    [InlineData("https://router.example.com/api/v1/", 4)]
    public void ParallelRequests_AreOneNearby_AndSeveralOnTheInternet(string address, int expected)
    {
        Assert.Equal(expected, OpenAiCompatibleOptions.ParallelRequests(new Uri(address)));
    }

    [Fact]
    public async Task ARefusedTokenCap_IsAskedForUnderItsNewName()
    {
        var refusal = new HttpResponseMessage(HttpStatusCode.BadRequest)
        {
            Content = new StringContent("""{"error":{"message":"Unsupported parameter: 'max_tokens' is not supported with this model. Use 'max_completion_tokens' instead.","param":"max_tokens"}}"""),
        };
        var handler = new FakeHandler(refusal, Reply(GoodContent));

        await Create(handler, s_options).EnrichAsync(s_request, CancellationToken.None);

        using var body = JsonDocument.Parse(handler.Bodies[1]);
        Assert.False(body.RootElement.TryGetProperty("max_tokens", out _));
        Assert.Equal(s_options.MaximumAnswerTokens, body.RootElement.GetProperty("max_completion_tokens").GetInt32());
    }

    [Fact]
    public async Task ARefusalOfSomethingElse_IsAnError_AskedOnlyOnce()
    {
        var refusal = new HttpResponseMessage(HttpStatusCode.BadRequest)
        {
            Content = new StringContent("""{"error":"the request exceeds the available context size"}"""),
        };
        var handler = new FakeHandler(refusal, Reply(GoodContent));

        EnrichmentException error = await Assert.ThrowsAsync<EnrichmentException>(() => Create(handler, s_options).EnrichAsync(s_request, CancellationToken.None));

        Assert.Single(handler.Bodies);
        Assert.Contains("context size", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{"error":{"message":"x","param":"temperature"}}""", "temperature")]
    [InlineData("""{"error":{"message":"Reasoning is mandatory for this endpoint and cannot be disabled.","code":400}}""", "reasoning_effort")]
    [InlineData("""{"error":"Invalid value for reasoning_effort"}""", "reasoning_effort")]
    [InlineData("""{"error":{"message":"'max_tokens' is not supported. Use 'max_completion_tokens' instead."}}""", "max_tokens")]
    [InlineData("""{"error":{"message":"Model not found"}}""", null)]
    [InlineData("Bad Request", null)]
    public void RefusedParameter_IsReadFromTheError(string body, string? expected)
    {
        Assert.Equal(expected, OpenAiCompatibleEnricher.RefusedParameter(body));
    }

    [Fact]
    public async Task AnswerCutOff_IsAnError()
    {
        // A model that thinks without end stops at the token cap; half an answer is no answer.
        OpenAiCompatibleEnricher enricher = Create(new FakeHandler(Reply("{\"faction\":", finishReason: "length")), s_options);

        EnrichmentException error = await Assert.ThrowsAsync<EnrichmentException>(() => enricher.EnrichAsync(s_request, CancellationToken.None));

        Assert.Contains("cut off", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ServerError_IsAnError_WithWhatTheServerSaid()
    {
        var response = new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("""{"error":{"message":"model 'qwen' not found"}}""") };
        OpenAiCompatibleEnricher enricher = Create(new FakeHandler(response), s_options);

        EnrichmentException error = await Assert.ThrowsAsync<EnrichmentException>(() => enricher.EnrichAsync(s_request, CancellationToken.None));

        Assert.Contains("404", error.Message, StringComparison.Ordinal);
        Assert.Contains("model 'qwen' not found", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UnreachableServer_IsAnError()
    {
        OpenAiCompatibleEnricher enricher = Create(new FakeHandler(new HttpRequestException("No route to host")), s_options);

        await Assert.ThrowsAsync<EnrichmentException>(() => enricher.EnrichAsync(s_request, CancellationToken.None));
    }

    [Fact]
    public async Task Cancelling_IsNoError()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        OpenAiCompatibleEnricher enricher = Create(new FakeHandler(Reply(GoodContent)), s_options);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => enricher.EnrichAsync(s_request, cancellation.Token));
    }

    [Theory]
    [InlineData("http://localhost:11434/v1", "http://localhost:11434/v1/")]
    [InlineData(" http://localhost:11434/v1/ ", "http://localhost:11434/v1/")]
    [InlineData("https://api.example.com/v1", "https://api.example.com/v1/")]
    [InlineData("localhost:11434/v1", null)]
    [InlineData("ftp://laptop/v1", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Endpoint_IsReadFromWhatTheUserTyped(string? text, string? expected)
    {
        Uri? endpoint = OpenAiCompatibleOptions.ParseEndpoint(text);

        Assert.Equal(expected, endpoint?.ToString());
    }

    [Theory]
    [InlineData("http://localhost:11434/v1/", true)]
    [InlineData("http://127.0.0.1:8080/v1/", true)]
    [InlineData("http://[::1]:8080/v1/", true)]
    [InlineData("http://192.168.1.20:11434/v1/", true)]
    [InlineData("http://10.0.0.5:11434/v1/", true)]
    [InlineData("http://172.20.0.5:11434/v1/", true)]
    [InlineData("http://laptop:11434/v1/", true)]
    [InlineData("http://laptop.local:11434/v1/", true)]
    [InlineData("http://172.32.0.5:11434/v1/", false)]
    [InlineData("http://8.8.8.8/v1/", false)]
    [InlineData("https://router.example.com/api/v1/", false)]
    public void IsNearby_TellsTheHomeNetworkFromTheInternet(string address, bool expected)
    {
        Assert.Equal(expected, OpenAiCompatibleOptions.IsNearby(new Uri(address)));
    }

    [Fact]
    public void KeyName_IsOnePerServer()
    {
        Assert.Equal("ai-key:router.example.com", OpenAiCompatibleOptions.KeyName(new Uri("https://Router.Example.com/api/v1/")));
        Assert.Equal("ai-key:localhost:1234", OpenAiCompatibleOptions.KeyName(new Uri("http://localhost:1234/v1/")));
    }

    [Fact]
    public void HttpClient_LeavesTheTimeoutToTheEnricher()
    {
        // HttpClient gives up after 100 seconds by default; a big local model needs longer for a large kit.
        using HttpClient http = OpenAiCompatibleEnricher.CreateHttpClient();

        Assert.Equal(Timeout.InfiniteTimeSpan, http.Timeout);
    }

    private static OpenAiCompatibleEnricher Create(FakeHandler handler, OpenAiCompatibleOptions options)
    {
        return new OpenAiCompatibleEnricher(new HttpClient(handler), options);
    }

    /// <summary>"Too many requests", asking to wait no time at all, so the test needn't wait.</summary>
    private static HttpResponseMessage Busy()
    {
        var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Content = new StringContent("""{"error":{"code":429,"message":"Rate limit exceeded"}}""") };
        response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.Zero);
        return response;
    }

    private static HttpResponseMessage Reply(string content, string finishReason = "stop")
    {
        string body = "{\"choices\":[{\"index\":0,\"finish_reason\":\"" + finishReason
            + "\",\"message\":{\"role\":\"assistant\",\"content\":" + JsonSerializer.Serialize(content) + "}}]}";
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    }

    /// <summary>
    /// A model that must think: refuses every question with "reasoning_effort", but only once the given number of
    /// them are in flight, so all are refused before the first refusal is read.
    /// </summary>
    private sealed class RefusesReasoningHandler(int questionsAtOnce) : HttpMessageHandler
    {
        private readonly TaskCompletionSource _allInFlight = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _withReasoning;
        private int _refused;

        public int Refused => _refused;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri!.AbsolutePath.EndsWith("/version", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }

            string body = await request.Content!.ReadAsStringAsync(cancellationToken);
            if (!body.Contains("\"reasoning_effort\"", StringComparison.Ordinal))
            {
                return Reply(GoodContent);
            }

            if (Interlocked.Increment(ref _withReasoning) == questionsAtOnce)
            {
                _allInFlight.SetResult();
            }

            await _allInFlight.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
            Interlocked.Increment(ref _refused);
            return new HttpResponseMessage(HttpStatusCode.BadRequest)
            {
                Content = new StringContent("""{"error":{"message":"Reasoning is mandatory for this endpoint and cannot be disabled.","code":400,"metadata":{"provider_name":null}}}"""),
            };
        }
    }

    /// <summary>Gives its responses in turn, the last one again once they run out.</summary>
    private sealed class FakeHandler : HttpMessageHandler
    {
        private readonly Queue<HttpResponseMessage> _responses = [];
        private readonly Exception? _failure;

        public FakeHandler(params HttpResponseMessage[] responses)
        {
            foreach (HttpResponseMessage response in responses)
            {
                _responses.Enqueue(response);
            }
        }

        public FakeHandler(Exception failure)
        {
            _failure = failure;
        }

        public HttpRequestMessage? Request { get; private set; }

        public string? Body { get; private set; }

        /// <summary>Every chat request's body, in order.</summary>
        public List<string> Bodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // Not Ollama: the enricher's question for Ollama's version finds nothing.
            if (request.RequestUri!.AbsolutePath == "/api/version" && _failure is null)
            {
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }

            Request = request;
            Body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            if (Body is not null)
            {
                Bodies.Add(Body);
            }

            if (_failure is not null)
            {
                throw _failure;
            }

            return _responses.Count > 1 ? _responses.Dequeue() : _responses.Peek();
        }
    }
}
