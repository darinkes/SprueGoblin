using System.Net;
using System.Text;
using SprueGoblin.Core.Enrichment;
using SprueGoblin.Enrichment;

namespace SprueGoblin.Tests.Enrichment;

public sealed class AiServerProbeTests
{
    private const string OllamaTags = """
        {"models":[{"name":"gemma4:12b","details":{"family":"gemma4"}},{"name":"qwen3:8b","details":{"family":"qwen3"}}]}
        """;

    [Fact]
    public async Task Ollama_NamesItsVersion_AndWhichModelsSeePictures()
    {
        var handler = new RoutingHandler
        {
            ["http://localhost:11434/api/version"] = """{"version":"0.12.3"}""",
            ["http://localhost:11434/api/tags"] = OllamaTags,
            ["http://localhost:11434/api/show gemma4:12b"] = """{"capabilities":["completion","vision"]}""",
            ["http://localhost:11434/api/show qwen3:8b"] = """{"capabilities":["completion","tools","thinking"]}""",
        };

        AiServerInfo server = await Probe(handler).ProbeAsync(new Uri("http://localhost:11434/v1/"), apiKey: null, CancellationToken.None);

        Assert.Equal((AiServerKind.Ollama, "0.12.3"), (server.Kind, server.Version));
        Assert.Equal([new AiModelInfo("gemma4:12b", CanSeePictures: true), new AiModelInfo("qwen3:8b", CanSeePictures: false)], server.Models);
    }

    [Fact]
    public async Task AnotherServer_ListsItsModels_WithoutKnowingWhatTheySee()
    {
        var handler = new RoutingHandler
        {
            ["http://localhost:1234/v1/models"] = """{"object":"list","data":[{"id":"google/gemma-3-12b"},{"id":"text-embedding-nomic"}]}""",
        };

        AiServerInfo server = await Probe(handler).ProbeAsync(new Uri("http://localhost:1234/v1/"), apiKey: null, CancellationToken.None);

        Assert.Equal(AiServerKind.OpenAiCompatible, server.Kind);
        Assert.Equal(["google/gemma-3-12b", "text-embedding-nomic"], server.Models.Select(model => model.Name));
        Assert.All(server.Models, model => Assert.Null(model.CanSeePictures));
    }

    [Fact]
    public async Task ACloudService_GetsTheKey_AndSaysWhatEachModelSeesAndCosts()
    {
        var handler = new RoutingHandler
        {
            ["https://router.example.com/api/v1/models"] = """
                {"data":[
                  {"id":"vendor/seer-12b","architecture":{"input_modalities":["text","image"]},"pricing":{"prompt":"0.0000001","completion":"0.0000004"}},
                  {"id":"vendor/talker:free","architecture":{"input_modalities":["text"]},"pricing":{"prompt":"0","completion":"0"}},
                  {"id":"router/auto","pricing":{"prompt":"-1","completion":"-1"}}
                ]}
                """,
        };

        AiServerInfo server = await Probe(handler).ProbeAsync(new Uri("https://router.example.com/api/v1/"), "sk-test", CancellationToken.None);

        Assert.Equal("Bearer sk-test", handler.Authorization["https://router.example.com/api/v1/models"]);
        Assert.Equal(
            [
                new AiModelInfo("vendor/seer-12b", CanSeePictures: true, new AiModelPrice(0.1m, 0.4m)),
                new AiModelInfo("vendor/talker:free", CanSeePictures: false, new AiModelPrice(0, 0)),
                new AiModelInfo("router/auto", CanSeePictures: null, Price: null),
            ],
            server.Models);
        Assert.True(server.Models[1].Price!.IsFree);
    }

    [Fact]
    public async Task NoServer_IsAnError_SayingWhy()
    {
        EnrichmentException error = await Assert.ThrowsAsync<EnrichmentException>(
            () => Probe(new RoutingHandler()).ProbeAsync(new Uri("http://localhost:1234/v1/"), apiKey: null, CancellationToken.None));

        Assert.Contains("refused", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FindLocal_ReturnsTheServersThatAnswer()
    {
        var handler = new RoutingHandler
        {
            ["http://localhost:11434/api/version"] = """{"version":"0.12.3"}""",
            ["http://localhost:11434/api/tags"] = """{"models":[]}""",
        };

        IReadOnlyList<AiServerInfo> found = await Probe(handler).FindLocalAsync(CancellationToken.None);

        AiServerInfo server = Assert.Single(found);
        Assert.Equal(new Uri("http://localhost:11434/v1/"), server.Endpoint);
        Assert.Empty(server.Models);
    }

    private static AiServerProbe Probe(RoutingHandler handler)
    {
        return new AiServerProbe(new HttpClient(handler));
    }

    /// <summary>Answers the addresses it knows; "/api/show" by the model asked about. Everything else is refused.</summary>
    private sealed class RoutingHandler : HttpMessageHandler
    {
        private readonly Dictionary<string, string> _answers = [];

        public string this[string address]
        {
            set => _answers[address] = value;
        }

        /// <summary>The Authorization header each address was asked with.</summary>
        public Dictionary<string, string?> Authorization { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string address = request.RequestUri!.GetLeftPart(UriPartial.Path);
            Authorization[address] = request.Headers.Authorization?.ToString();
            if (request.RequestUri.AbsolutePath == "/api/show")
            {
                string body = await request.Content!.ReadAsStringAsync(cancellationToken);
                using var json = System.Text.Json.JsonDocument.Parse(body);
                address += " " + json.RootElement.GetProperty("model").GetString();
            }

            return _answers.TryGetValue(address, out string? answer)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(answer, Encoding.UTF8, "application/json") }
                : throw new HttpRequestException("Connection refused (localhost:1234)");
        }
    }
}
