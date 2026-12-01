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

    private static HttpResponseMessage Reply(string content, string finishReason = "stop")
    {
        string body = "{\"choices\":[{\"index\":0,\"finish_reason\":\"" + finishReason
            + "\",\"message\":{\"role\":\"assistant\",\"content\":" + JsonSerializer.Serialize(content) + "}}]}";
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    }

    private sealed class FakeHandler : HttpMessageHandler
    {
        private readonly HttpResponseMessage? _response;
        private readonly Exception? _failure;

        public FakeHandler(HttpResponseMessage response)
        {
            _response = response;
        }

        public FakeHandler(Exception failure)
        {
            _failure = failure;
        }

        public HttpRequestMessage? Request { get; private set; }

        public string? Body { get; private set; }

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
            return _failure is null ? _response! : throw _failure;
        }
    }
}
