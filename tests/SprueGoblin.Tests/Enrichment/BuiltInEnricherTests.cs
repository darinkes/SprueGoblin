using System.Net;
using System.Text;
using System.Text.Json;
using SprueGoblin.Core.Enrichment;
using SprueGoblin.Core.Scanning;
using SprueGoblin.Enrichment.BuiltIn;

namespace SprueGoblin.Tests.Enrichment;

public sealed class BuiltInEnricherTests
{
    private static readonly EnrichmentRequest s_request = new(1, "Squad", "dusk_guard", null, null, null, null,
        [new EnrichmentPart("soldier.stl", PartRole.Unknown, SupportStatus.Unknown, null)], []);

    [Fact]
    public async Task Describing_StartsTheServer_AndAsksItLikeAnyOther()
    {
        var server = new LlamaServer();
        var process = new RunningProcess();
        var http = new HttpClient(server);
        await using var host = new LlamaServerHost(new LlamaServerFiles("llama-server.exe", "model.gguf", "mmproj.gguf"), http, _ => process, TimeSpan.FromMilliseconds(1));
        var enricher = new BuiltInEnricher(host, http);
        Assert.False(enricher.IsReady);

        KitEnrichment answer = await enricher.EnrichAsync(s_request, CancellationToken.None);

        Assert.Equal("Dusk Guard", answer.Faction);
        Assert.Equal("gemma-4-12B-it-Q4_0", enricher.ModelName);
        Assert.True(host.IsRunning);
        Assert.True(enricher.IsReady);
        Assert.Contains("/v1/chat/completions", server.Asked);
        Assert.Equal($"Bearer {host.ApiKey}", server.Authorization);
        Assert.Equal(32, host.ApiKey!.Length);
    }

    /// <summary>Healthy at once, not Ollama, and answers every question with Dusk Guard.</summary>
    private sealed class LlamaServer : HttpMessageHandler
    {
        public List<string> Asked { get; } = [];

        public string? Authorization { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string path = request.RequestUri!.AbsolutePath;
            Asked.Add(path);
            if (path == "/v1/chat/completions")
            {
                Authorization = request.Headers.Authorization?.ToString();
            }

            return Task.FromResult(path switch
            {
                "/health" => new HttpResponseMessage(HttpStatusCode.OK),
                "/v1/chat/completions" => Reply(),
                _ => new HttpResponseMessage(HttpStatusCode.NotFound),
            });
        }

        private static HttpResponseMessage Reply()
        {
            const string Content = """{"faction":"Dusk Guard","unit_type":"Infantry","proxy_for":"","description":"","tags":[],"nsfw":false,"confidence":0.5,"parts":[]}""";
            string body = "{\"choices\":[{\"index\":0,\"finish_reason\":\"stop\",\"message\":{\"role\":\"assistant\",\"content\":"
                + JsonSerializer.Serialize(Content) + "}}]}";
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }

    private sealed class RunningProcess : IServerProcess
    {
        public bool HasExited { get; private set; }

        public string RecentOutput => "";

        public void Kill()
        {
            HasExited = true;
        }

        public void Dispose()
        {
        }
    }
}
