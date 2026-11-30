using System.Net;
using System.Text;
using System.Text.Json;
using SprueGoblin.Core.Enrichment;
using SprueGoblin.Core.Scanning;
using SprueGoblin.Enrichment;

namespace SprueGoblin.Tests.Enrichment;

/// <summary>
/// Against Ollama the enricher uses its own API: its OpenAI API can't set the context length, and on an 11 GB card
/// Ollama's default of 4,096 tokens cut most kits' prompts without a word.
/// </summary>
public sealed class OllamaEnrichmentTests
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

    private static readonly OpenAiCompatibleOptions s_options = new(new Uri("http://laptop:11434/v1/"), "gemma4:12b", ApiKey: null);

    [Fact]
    public async Task Ollama_IsAskedThroughItsOwnApi_WithTheContextSet()
    {
        var handler = new OllamaHandler(Chat(GoodContent, promptTokens: 3000, answerTokens: 500));
        var enricher = new OpenAiCompatibleEnricher(new HttpClient(handler), s_options);

        KitEnrichment enrichment = await enricher.EnrichAsync(s_request, TestContext.Current.CancellationToken);

        Assert.Equal("Dusk Guard", enrichment.Faction);
        Assert.Equal("http://laptop:11434/api/chat", handler.ChatRequest!.RequestUri!.ToString());
        using var body = JsonDocument.Parse(handler.ChatBody!);
        JsonElement root = body.RootElement;
        Assert.Equal("gemma4:12b", root.GetProperty("model").GetString());
        Assert.False(root.GetProperty("stream").GetBoolean());
        Assert.False(root.GetProperty("think").GetBoolean());
        Assert.Equal(OpenAiCompatibleOptions.DefaultContextLength, root.GetProperty("options").GetProperty("num_ctx").GetInt32());
        Assert.Equal("object", root.GetProperty("format").GetProperty("type").GetString());
        JsonElement message = root.GetProperty("messages")[0];
        Assert.Contains("Title: Squad", message.GetProperty("content").GetString(), StringComparison.Ordinal);
        Assert.Equal("AQID", message.GetProperty("images")[0].GetString());
    }

    [Fact]
    public async Task AKitNearTheContextLimit_IsAFailure_NotATruncatedAnswer()
    {
        var handler = new OllamaHandler(Chat(GoodContent, promptTokens: 15_000, answerTokens: 900));
        var enricher = new OpenAiCompatibleEnricher(new HttpClient(handler), s_options);

        EnrichmentException error = await Assert.ThrowsAsync<EnrichmentException>(() => enricher.EnrichAsync(s_request, TestContext.Current.CancellationToken));

        Assert.Contains("15,900", error.Message.Replace('.', ','), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnAnswerCutOff_IsAFailure()
    {
        var handler = new OllamaHandler(Chat("{\"faction\":", promptTokens: 3000, answerTokens: 8000, doneReason: "length"));
        var enricher = new OpenAiCompatibleEnricher(new HttpClient(handler), s_options);

        await Assert.ThrowsAsync<EnrichmentException>(() => enricher.EnrichAsync(s_request, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Ollama_IsAskedOnce_WhetherItIsOllama()
    {
        var handler = new OllamaHandler(Chat(GoodContent, promptTokens: 1000, answerTokens: 100));
        var enricher = new OpenAiCompatibleEnricher(new HttpClient(handler), s_options);

        await enricher.EnrichAsync(s_request, TestContext.Current.CancellationToken);
        await enricher.EnrichAsync(s_request, TestContext.Current.CancellationToken);

        Assert.Equal(1, handler.VersionRequests);
    }

    private static string Chat(string content, int promptTokens, int answerTokens, string doneReason = "stop")
    {
        return "{\"model\":\"gemma4:12b\",\"message\":{\"role\":\"assistant\",\"content\":" + JsonSerializer.Serialize(content)
            + "},\"done\":true,\"done_reason\":\"" + doneReason + "\",\"prompt_eval_count\":" + promptTokens + ",\"eval_count\":" + answerTokens + "}";
    }

    /// <summary>Answers like Ollama: a version for /api/version, the given reply for /api/chat.</summary>
    private sealed class OllamaHandler(string chatReply) : HttpMessageHandler
    {
        public int VersionRequests { get; private set; }

        public HttpRequestMessage? ChatRequest { get; private set; }

        public string? ChatBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string path = request.RequestUri!.AbsolutePath;
            if (path == "/api/version")
            {
                VersionRequests++;
                return Json("{\"version\":\"0.40.19\"}");
            }

            if (path == "/api/chat")
            {
                ChatRequest = request;
                ChatBody = await request.Content!.ReadAsStringAsync(cancellationToken);
                return Json(chatReply);
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        private static HttpResponseMessage Json(string body)
        {
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }
}
