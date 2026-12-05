using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SprueGoblin.App.Resources;
using SprueGoblin.Core.Enrichment;
using SprueGoblin.Core.Platform;
using SprueGoblin.Enrichment;

namespace SprueGoblin.App.ViewModels;

/// <summary>An AI server found on this computer, to take with one click.</summary>
public sealed class AiServerChoiceViewModel(AiServerInfo server)
{
    public AiServerInfo Server { get; } = server;

    /// <summary>"Ollama 0.12.3 · localhost:11434 · 6 models".</summary>
    public string Text { get; } = string.Join(" · ", SettingsViewModel.ServerName(server), server.Endpoint.Authority, SettingsViewModel.ModelCountText(server.Models.Count));
}

/// <summary>Settings › AI: finding a server and choosing a model on it.</summary>
public sealed partial class SettingsViewModel
{
    private readonly IAiServerProbe? _aiProbe;
    private IReadOnlyList<AiModelInfo> _serverModels = [];
    private bool _hasLookedForServers;

    // The server whose answer is shown; null when none is.
    private Uri? _askedEndpoint;

    /// <summary>The built-in AI: its download and state; null where the app has none (tests).</summary>
    public BuiltInAiViewModel? BuiltInAi { get; }

    /// <summary>Describe with the built-in AI; the server fields below apply otherwise.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UseOwnServer))]
    public partial bool UseBuiltInAi { get; set; }

    public bool UseOwnServer
    {
        get => !UseBuiltInAi;
        set => UseBuiltInAi = !value;
    }

    /// <summary>The key for a server that wants one, such as a cloud service; empty for none.</summary>
    [ObservableProperty]
    public partial string AiApiKey { get; set; }

    /// <summary>The key is kept only until SprueGoblin closes, since the system has no password store.</summary>
    public bool IsKeyKeptForSessionOnly { get; private set; }

    /// <summary>What happens to the kits when the server is a service on the internet; null for one nearby.</summary>
    public string? CloudNote =>
        OpenAiCompatibleOptions.ParseEndpoint(AiEndpoint) is { } endpoint && !OpenAiCompatibleOptions.IsNearby(endpoint)
            ? Texts.Format(SettingsStrings.AiCloudNote, endpoint.Host)
            : null;

    /// <summary>The key kept for the server in the settings; the field stays empty without one.</summary>
    private void LoadApiKey(SessionSecretStore? secrets)
    {
        AiApiKey = "";
        if (secrets is null || OpenAiCompatibleOptions.ParseEndpoint(AiEndpoint) is not { } endpoint)
        {
            return;
        }

        string name = OpenAiCompatibleOptions.KeyName(endpoint);
        AiApiKey = secrets.Read(name) ?? "";
        IsKeyKeptForSessionOnly = secrets.IsKeptForSessionOnly(name);
    }

    /// <summary>Servers found on this computer; empty until searched or when none answered.</summary>
    public ObservableCollection<AiServerChoiceViewModel> FoundServers { get; } = [];

    /// <summary>"Looking for…", or that none was found; null when there is nothing to say.</summary>
    [ObservableProperty]
    public partial string? ServerSearchText { get; set; }

    /// <summary>What the server at <see cref="AiEndpoint"/> said when last asked; null before.</summary>
    [ObservableProperty]
    public partial string? ConnectionText { get; set; }

    /// <summary>True when the server answered, false when it did not, null before it was asked.</summary>
    [ObservableProperty]
    public partial bool? IsConnected { get; set; }

    /// <summary>The models on the server, for the model box's suggestions; those that see pictures first.</summary>
    public ObservableCollection<string> AvailableModels { get; } = [];

    public bool HasAvailableModels => AvailableModels.Count > 0;

    /// <summary>Whether the chosen model can see pictures, when the server says; null otherwise.</summary>
    public string? ModelNote
    {
        get
        {
            string model = AiModel.Trim();
            if (model.Length == 0 || _serverModels.Count == 0)
            {
                return null;
            }

            AiModelInfo? known = _serverModels.FirstOrDefault(info => info.Name == model);
            string? note = known switch
            {
                null => Texts.Format(SettingsStrings.AiModelNotOnServer, model),
                { CanSeePictures: true } => Texts.Format(SettingsStrings.AiModelSees, model),
                { CanSeePictures: false } => Texts.Format(SettingsStrings.AiModelBlind, model),
                _ => null,
            };
            if (known?.Price is not { } price)
            {
                return note;
            }

            string priceText = PriceText(price);
            return note is null ? priceText : note + " " + priceText;
        }
    }

    /// <summary>"Costs $0.10 per million tokens in and $0.40 out.", or that the model is free.</summary>
    public static string PriceText(AiModelPrice price)
    {
        if (price.IsFree)
        {
            return SettingsStrings.AiModelFree;
        }

        return Texts.Format(SettingsStrings.AiModelPrice, price.InputPerMillion.ToString("0.00##", CultureInfo.CurrentCulture), price.OutputPerMillion.ToString("0.00##", CultureInfo.CurrentCulture));
    }

    /// <summary>A warning rather than a confirmation: the model is missing or can't see pictures.</summary>
    public bool IsModelNoteAWarning =>
        _serverModels.Count > 0 && _serverModels.FirstOrDefault(info => info.Name == AiModel.Trim()) is null or { CanSeePictures: false };

    internal static string ServerName(AiServerInfo server)
    {
        return server.Kind == AiServerKind.Ollama
            ? Texts.Format(SettingsStrings.AiOllamaName, server.Version ?? "")
            : SettingsStrings.AiOtherServerName;
    }

    internal static string ModelCountText(int count)
    {
        return Texts.ForCount(count, SettingsStrings.AiModelsOne, SettingsStrings.AiModels);
    }

    /// <summary>
    /// The model to suggest on a server: gemma first, the family SprueGoblin was tuned with, else any model that
    /// sees pictures; null when none is known to.
    /// </summary>
    internal static string? RecommendedModel(IReadOnlyList<AiModelInfo> models)
    {
        AiModelInfo[] seeing = [.. models.Where(model => model.CanSeePictures == true)];
        return (seeing.FirstOrDefault(model => model.Name.StartsWith("gemma", StringComparison.OrdinalIgnoreCase)) ?? seeing.FirstOrDefault())?.Name;
    }

    /// <summary>Looks for servers on this computer; with no server set yet, the first one found is taken.</summary>
    [RelayCommand]
    private async Task FindServersAsync(CancellationToken cancellationToken)
    {
        if (_aiProbe is null)
        {
            return;
        }

        _hasLookedForServers = true;
        FoundServers.Clear();
        ServerSearchText = SettingsStrings.AiSearching;
        IReadOnlyList<AiServerInfo> found = await _aiProbe.FindLocalAsync(cancellationToken);
        foreach (AiServerInfo server in found)
        {
            FoundServers.Add(new AiServerChoiceViewModel(server));
        }

        ServerSearchText = found.Count == 0 ? SettingsStrings.AiNoServerFound : null;
        if (found.Count > 0 && string.IsNullOrWhiteSpace(AiEndpoint))
        {
            UseServer(FoundServers[0]);
        }
    }

    /// <summary>Takes a found server, and its best model when none is chosen or the chosen one isn't there.</summary>
    [RelayCommand]
    private void UseServer(AiServerChoiceViewModel? choice)
    {
        if (choice is null)
        {
            return;
        }

        AiEndpoint = choice.Server.Endpoint.ToString();
        ShowServer(choice.Server);
        bool hasModelThere = choice.Server.Models.Any(model => model.Name == AiModel.Trim());
        if (!hasModelThere && RecommendedModel(choice.Server.Models) is { } recommended)
        {
            AiModel = recommended;
        }
    }

    /// <summary>Asks the server at <see cref="AiEndpoint"/> what it is and which models it has.</summary>
    [RelayCommand]
    private async Task TestConnectionAsync(CancellationToken cancellationToken)
    {
        if (_aiProbe is null || OpenAiCompatibleOptions.ParseEndpoint(AiEndpoint) is not { } endpoint)
        {
            return;
        }

        IsConnected = null;
        ConnectionText = Texts.Format(SettingsStrings.AiTesting, endpoint.Authority);
        try
        {
            ShowServer(await _aiProbe.ProbeAsync(endpoint, NullIfEmpty(AiApiKey), cancellationToken));
        }
        catch (EnrichmentException e)
        {
            _askedEndpoint = endpoint;
            SetModels([]);
            IsConnected = false;
            ConnectionText = Texts.Format(SettingsStrings.AiNoAnswer, e.Message);
        }
    }

    private void ShowServer(AiServerInfo server)
    {
        _askedEndpoint = server.Endpoint;
        SetModels(server.Models);
        IsConnected = true;
        ConnectionText = Texts.Format(SettingsStrings.AiConnected, ServerName(server), ModelCountText(server.Models.Count));
    }

    private void SetModels(IReadOnlyList<AiModelInfo> models)
    {
        _serverModels = models;
        AvailableModels.Clear();
        foreach (AiModelInfo model in models.OrderByDescending(model => model.CanSeePictures == true))
        {
            AvailableModels.Add(model.Name);
        }

        OnPropertyChanged(nameof(HasAvailableModels));
        OnPropertyChanged(nameof(ModelNote));
        OnPropertyChanged(nameof(IsModelNoteAWarning));
    }

    /// <summary>
    /// The first visit to the AI section asks the server already set, or looks for one on this computer. Typing
    /// leaves the server alone until the user tests it.
    /// </summary>
    partial void OnSelectedSectionChanged(SettingsSectionViewModel? value)
    {
        if (value?.Kind != SettingsSection.Ai || _hasLookedForServers || _aiProbe is null)
        {
            return;
        }

        _hasLookedForServers = true;
        if (OpenAiCompatibleOptions.ParseEndpoint(AiEndpoint) is not null)
        {
            _ = TestConnectionCommand.ExecuteAsync(null);
        }
        else
        {
            _ = FindServersCommand.ExecuteAsync(null);
        }
    }

    partial void OnAiModelChanged(string value)
    {
        OnPropertyChanged(nameof(ModelNote));
        OnPropertyChanged(nameof(IsModelNoteAWarning));
    }

    partial void OnAiEndpointChanged(string value)
    {
        OnPropertyChanged(nameof(CloudNote));

        // Another address is another server: what the last one said no longer holds.
        if (_askedEndpoint is not null && OpenAiCompatibleOptions.ParseEndpoint(value) != _askedEndpoint)
        {
            _askedEndpoint = null;
            IsConnected = null;
            ConnectionText = null;
            SetModels([]);
        }
    }
}
