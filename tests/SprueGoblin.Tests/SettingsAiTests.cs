using SprueGoblin.App.Services;
using SprueGoblin.App.ViewModels;
using SprueGoblin.Core;
using SprueGoblin.Core.Enrichment;
using SprueGoblin.Core.Platform;
using SprueGoblin.Enrichment;

namespace SprueGoblin.Tests;

public sealed class SettingsAiTests
{
    private static readonly AiServerInfo s_ollama = new(
        AiServerKind.Ollama,
        new Uri("http://localhost:11434/v1/"),
        "0.12.3",
        [new AiModelInfo("qwen3:8b", CanSeePictures: false), new AiModelInfo("llava:7b", CanSeePictures: true), new AiModelInfo("gemma4:12b", CanSeePictures: true)]);

    [Fact]
    public async Task OpeningTheAiSection_WithoutAServer_FindsOne_AndTakesGemma()
    {
        var probe = new FakeProbe { Local = [s_ollama] };
        SettingsViewModel settings = Settings(new AppSettings(), probe);

        settings.SelectedSection = settings.Sections.Single(section => section.Kind == SettingsSection.Ai);
        await probe.Done;

        Assert.Equal("Ollama 0.12.3 · localhost:11434 · 3 models", Assert.Single(settings.FoundServers).Text);
        Assert.Equal(("http://localhost:11434/v1/", "gemma4:12b"), (settings.AiEndpoint, settings.AiModel));
        Assert.Equal(["llava:7b", "gemma4:12b", "qwen3:8b"], settings.AvailableModels);
        Assert.Equal("Ollama 0.12.3 answers · 3 models", settings.ConnectionText);
        Assert.Equal("gemma4:12b can see pictures.", settings.ModelNote);
        Assert.False(settings.IsModelNoteAWarning);
    }

    [Fact]
    public async Task NoServerFound_SaysWhatToDo()
    {
        var probe = new FakeProbe();
        SettingsViewModel settings = Settings(new AppSettings(), probe);

        await settings.FindServersCommand.ExecuteAsync(null);

        Assert.Empty(settings.FoundServers);
        Assert.StartsWith("No AI server found", settings.ServerSearchText, StringComparison.Ordinal);
        Assert.Equal("", settings.AiEndpoint);
    }

    [Fact]
    public async Task OpeningTheAiSection_WithAServer_AsksIt_AndWarnsAboutABlindModel()
    {
        var probe = new FakeProbe { Answer = s_ollama };
        SettingsViewModel settings = Settings(new AppSettings { AiEndpoint = "http://localhost:11434/v1", AiModel = "qwen3:8b" }, probe);

        settings.SelectedSection = settings.Sections.Single(section => section.Kind == SettingsSection.Ai);
        await probe.Done;

        Assert.True(settings.IsConnected);
        Assert.Equal("qwen3:8b", settings.AiModel);
        Assert.StartsWith("qwen3:8b can't see pictures.", settings.ModelNote, StringComparison.Ordinal);
        Assert.True(settings.IsModelNoteAWarning);

        settings.AiModel = "mistral";
        Assert.Equal("mistral is not on this server.", settings.ModelNote);
    }

    [Fact]
    public async Task TestConnection_SaysWhyItFailed_AndAnotherAddressForgetsTheAnswer()
    {
        var probe = new FakeProbe { Failure = "The server could not be reached: refused" };
        SettingsViewModel settings = Settings(new AppSettings { AiEndpoint = "http://laptop:11434/v1", AiModel = "gemma4:12b" }, probe);

        await settings.TestConnectionCommand.ExecuteAsync(null);

        Assert.False(settings.IsConnected);
        Assert.Equal("No answer: The server could not be reached: refused", settings.ConnectionText);
        Assert.Null(settings.ModelNote);

        settings.AiEndpoint = "http://laptop:1234/v1";
        Assert.Null(settings.IsConnected);
        Assert.Null(settings.ConnectionText);
    }

    [Fact]
    public async Task ACloudService_GetsItsKey_SaysWhereKitsGo_AndWhatTheModelCosts()
    {
        var secrets = new SessionSecretStore(SecretStores.None);
        secrets.Save("ai-key:router.example.com", "sk-secret");
        var router = new AiServerInfo(
            AiServerKind.OpenAiCompatible,
            new Uri("https://router.example.com/api/v1/"),
            Version: null,
            [new AiModelInfo("vendor/seer-12b", CanSeePictures: true, new AiModelPrice(0.1m, 0.4m))]);
        var probe = new FakeProbe { Answer = router };
        SettingsResult? result = null;
        var settings = new SettingsViewModel(
            new AppSettings { AiEndpoint = "https://router.example.com/api/v1", AiModel = "vendor/seer-12b" },
            new NoPicker(),
            new NoPicker(),
            defaultSlicer: null,
            sessionFolder: null,
            closed => result = closed,
            aiProbe: probe,
            secrets: secrets);

        await settings.TestConnectionCommand.ExecuteAsync(null);

        Assert.Equal("sk-secret", settings.AiApiKey);
        Assert.True(settings.IsKeyKeptForSessionOnly);
        Assert.Equal("sk-secret", probe.AskedWithKey);
        Assert.StartsWith("router.example.com is on the internet", settings.CloudNote, StringComparison.Ordinal);
        Assert.Equal("vendor/seer-12b can see pictures. Costs $0.10 per million tokens in and $0.40 out.", settings.ModelNote);

        settings.AiApiKey = " sk-new ";
        settings.CloseCommand.Execute(null);
        Assert.Equal("sk-new", result!.AiApiKey);
    }

    [Fact]
    public void AServerNearby_HasNoCloudNote()
    {
        SettingsViewModel settings = Settings(new AppSettings { AiEndpoint = "http://laptop:11434/v1" }, new FakeProbe());

        Assert.Null(settings.CloudNote);
        Assert.Equal("", settings.AiApiKey);
    }

    [Fact]
    public void AFreeModel_SaysSo()
    {
        Assert.Equal("Free to use.", SettingsViewModel.PriceText(new AiModelPrice(0, 0)));
    }

    private static SettingsViewModel Settings(AppSettings appSettings, IAiServerProbe probe)
    {
        return new SettingsViewModel(appSettings, new NoPicker(), new NoPicker(), defaultSlicer: null, sessionFolder: null, _ => { }, aiProbe: probe);
    }

    private sealed class FakeProbe : IAiServerProbe
    {
        private readonly TaskCompletionSource _done = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public IReadOnlyList<AiServerInfo> Local { get; init; } = [];

        public AiServerInfo? Answer { get; init; }

        public string? Failure { get; init; }

        /// <summary>Done once the settings asked, and a moment later, once they took the answer in.</summary>
        public Task Done => _done.Task.ContinueWith(_ => Task.Delay(50)).Unwrap();

        public Task<IReadOnlyList<AiServerInfo>> FindLocalAsync(CancellationToken cancellationToken)
        {
            _done.TrySetResult();
            return Task.FromResult(Local);
        }

        /// <summary>The key the last question was asked with.</summary>
        public string? AskedWithKey { get; private set; }

        public Task<AiServerInfo> ProbeAsync(Uri endpoint, string? apiKey, CancellationToken cancellationToken)
        {
            AskedWithKey = apiKey;
            _done.TrySetResult();
            return Failure is null ? Task.FromResult(Answer ?? s_ollama) : Task.FromException<AiServerInfo>(new EnrichmentException(Failure));
        }
    }

    private sealed class NoPicker : IFolderPicker, IFilePicker
    {
        public Task<string?> PickFolderAsync(string title)
        {
            return Task.FromResult<string?>(null);
        }

        public Task<IReadOnlyList<string>> PickFoldersAsync(string title)
        {
            return Task.FromResult<IReadOnlyList<string>>([]);
        }

        public Task<string?> PickFileAsync(string title)
        {
            return Task.FromResult<string?>(null);
        }

        public Task<IReadOnlyList<string>> PickModelFilesAsync(string title)
        {
            return Task.FromResult<IReadOnlyList<string>>([]);
        }
    }
}
