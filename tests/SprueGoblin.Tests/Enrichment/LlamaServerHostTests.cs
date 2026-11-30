using System.Diagnostics;
using System.Net;
using SprueGoblin.Core.Enrichment;
using SprueGoblin.Enrichment.BuiltIn;

namespace SprueGoblin.Tests.Enrichment;

public sealed class LlamaServerHostTests
{
    private static readonly LlamaServerFiles s_files = new(@"C:\ai\llama\llama-server.exe", @"C:\ai\models\gemma.gguf", @"C:\ai\models\mmproj.gguf");

    [Fact]
    public void CommandLine_LoadsTheModelOnTheGraphicsCard_OnlyForThisComputer()
    {
        ProcessStartInfo start = LlamaServerHost.StartInfo(s_files, port: 50123, apiKey: "secret");

        Assert.Equal(s_files.Server, start.FileName);
        string[] arguments = [.. start.ArgumentList];
        Assert.Equal(s_files.Model, After(arguments, "-m"));
        Assert.Equal(s_files.Projector, After(arguments, "--mmproj"));
        Assert.Equal("127.0.0.1", After(arguments, "--host"));
        Assert.Equal("50123", After(arguments, "--port"));
        Assert.Equal("16384", After(arguments, "-c"));
        Assert.Equal("99", After(arguments, "-ngl"));
        Assert.Equal("1", After(arguments, "-np"));
        Assert.Equal("off", After(arguments, "--reasoning"));
        Assert.Equal("secret", After(arguments, "--api-key"));
        Assert.Equal("localhost", After(arguments, "--cors-origins"));
        Assert.False(start.UseShellExecute);
        Assert.True(start.CreateNoWindow);
    }

    [Fact]
    public void ADraftModel_SpeedsUpAnswers_WhenThereIsOne()
    {
        // gemma 4's own draft heads: 167 s instead of 391 s of generation for 30 kits on an RTX 2080 Ti.
        string[] without = [.. LlamaServerHost.StartInfo(s_files, port: 1, apiKey: "k").ArgumentList];
        string[] with = [.. LlamaServerHost.StartInfo(s_files with { Draft = @"C:\ai\models\mtp.gguf" }, port: 1, apiKey: "k").ArgumentList];

        Assert.DoesNotContain("--spec-type", without);
        Assert.Equal("draft-mtp", After(with, "--spec-type"));
        Assert.Equal("3", After(with, "--spec-draft-n-max"));
        Assert.Contains("--spec-draft-backend-sampling", with);
        Assert.Equal(@"C:\ai\models\mtp.gguf", After(with, "--spec-draft-model"));
    }

    [Fact]
    public async Task Start_WaitsUntilTheModelIsLoaded()
    {
        var health = new HealthServer(loadingAnswers: 3);
        var process = new FakeProcess();
        await using var host = new LlamaServerHost(s_files, new HttpClient(health), _ => process.Start(), pollInterval: TimeSpan.FromMilliseconds(1));

        Uri endpoint = await host.EnsureStartedAsync(CancellationToken.None);

        Assert.Equal("127.0.0.1", endpoint.Host);
        Assert.Equal("/v1/", endpoint.AbsolutePath);
        Assert.Equal(4, health.Asked);
        Assert.Same(endpoint, await host.EnsureStartedAsync(CancellationToken.None));
        Assert.Equal(1, process.Starts);
    }

    [Fact]
    public async Task AServerThatDiesWhileLoading_IsAnError_WithItsLastWords_AndStartsAgainNextTime()
    {
        var process = new FakeProcess { ExitsAtOnce = true };
        await using var host = new LlamaServerHost(s_files, new HttpClient(new HealthServer(loadingAnswers: 2)), _ => process.Start(), pollInterval: TimeSpan.FromMilliseconds(1));

        EnrichmentException error = await Assert.ThrowsAsync<EnrichmentException>(() => host.EnsureStartedAsync(CancellationToken.None));

        Assert.Contains("out of memory", error.Message, StringComparison.Ordinal);
        process.ExitsAtOnce = false;
        await host.EnsureStartedAsync(CancellationToken.None);
        Assert.Equal(2, process.Starts);
    }

    [Fact]
    public async Task AnIdleServer_IsStopped_ToFreeTheGraphicsCard()
    {
        var process = new FakeProcess();
        await using var host = new LlamaServerHost(
            s_files, new HttpClient(new HealthServer(loadingAnswers: 0)), _ => process.Start(), pollInterval: TimeSpan.FromMilliseconds(1), idleTimeout: TimeSpan.FromMilliseconds(50));

        await host.EnsureStartedAsync(CancellationToken.None);
        host.Used();
        await Task.Delay(500);

        Assert.True(process.WasKilled);
        Assert.False(host.IsRunning);
    }

    [Fact]
    public async Task Dispose_StopsTheServer()
    {
        var process = new FakeProcess();
        var host = new LlamaServerHost(s_files, new HttpClient(new HealthServer(loadingAnswers: 0)), _ => process.Start(), pollInterval: TimeSpan.FromMilliseconds(1));
        await host.EnsureStartedAsync(CancellationToken.None);

        await host.DisposeAsync();

        Assert.True(process.WasKilled);
    }

    private static string After(string[] arguments, string name)
    {
        return arguments[Array.IndexOf(arguments, name) + 1];
    }

    /// <summary>Answers /health with 503 while "loading", then with 200.</summary>
    private sealed class HealthServer(int loadingAnswers) : HttpMessageHandler
    {
        public int Asked { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Asked++;
            HttpStatusCode status = Asked > loadingAnswers ? HttpStatusCode.OK : HttpStatusCode.ServiceUnavailable;
            return Task.FromResult(new HttpResponseMessage(status));
        }
    }

    private sealed class FakeProcess : IServerProcess
    {
        public bool ExitsAtOnce { get; set; }

        public int Starts { get; private set; }

        public FakeProcess Start()
        {
            Starts++;
            return this;
        }

        public bool WasKilled { get; private set; }

        public bool HasExited => ExitsAtOnce || WasKilled;

        public string RecentOutput => "error: out of memory";

        public void Kill()
        {
            WasKilled = true;
        }

        public void Dispose()
        {
        }
    }
}
