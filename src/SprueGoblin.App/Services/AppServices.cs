using System.Globalization;
using SprueGoblin.App.ViewModels;
using SprueGoblin.Core;
using SprueGoblin.Core.Catalog;
using SprueGoblin.Core.Diagnostics;
using SprueGoblin.Core.Enrichment;
using SprueGoblin.Core.Platform;
using SprueGoblin.Core.Scanning;
using SprueGoblin.Enrichment;
using SprueGoblin.Meshes;

namespace SprueGoblin.App.Services;

/// <summary>The app's long-lived services, created once at startup and disposed on exit.</summary>
public sealed class AppServices : IDisposable
{
    /// <summary>Stored with each answer, to tell local answers from Claude's later.</summary>
    private const string OpenAiCompatibleProvider = "openai-compatible";

    private const string BuiltInProvider = "built-in";

    /// <summary>Downloads ship photos of several megapixels; this is plenty for a model to see what a kit is.</summary>
    private const int MaximumPictureSide = 1024;

    // One client for every request to the AI server, made only once AI is used.
    private readonly Lazy<HttpClient> _http = new(OpenAiCompatibleEnricher.CreateHttpClient);

    /// <param name="log">The app's log; tests leave it out.</param>
    /// <param name="secrets">
    /// The system's password store, for the AI server's key; tests leave it out, so they never touch the user's keys.
    /// </param>
    public AppServices(AppPaths paths, IAppLog? log = null, ISecretStore? secrets = null)
    {
        Paths = paths;
        Log = log ?? NullAppLog.Instance;
        Secrets = new SessionSecretStore(secrets ?? SecretStores.None);
        Settings = SettingsStore.Load(paths.SettingsPath);
        Catalog = new CatalogDatabase(paths.DatabasePath);
        Previews = new PreviewStore(paths.ThumbnailDirectory);
        BuiltInAi = BuiltInAiService.Create(Path.Combine(paths.DataDirectory, "ai"), _http.Value, Log);
        Queue = new EnrichmentQueue(Catalog, CreateEnrichmentRunner);
    }

    public AppPaths Paths { get; }

    public IAppLog Log { get; }

    public AppSettings Settings { get; }

    /// <summary>API keys for AI servers, one per server; never in the settings file.</summary>
    public SessionSecretStore Secrets { get; }

    public CatalogDatabase Catalog { get; }

    public PreviewStore Previews { get; }

    /// <summary>The built-in AI: llama.cpp and gemma in the data folder, once downloaded.</summary>
    public BuiltInAiService BuiltInAi { get; }

    /// <summary>Finds AI servers for the settings, over the same client as the requests.</summary>
    public IAiServerProbe AiProbe => new AiServerProbe(_http.Value);

    /// <summary>The kits waiting for the AI; it outlives the library, which is made anew when the folders change.</summary>
    public EnrichmentQueue Queue { get; }

    /// <summary>
    /// Model folder from the command line (--folder), used for this session only and never saved.
    /// Handy for testing with a separate folder without touching the user's settings.
    /// </summary>
    public string? SessionLibraryFolder
    {
        get;
        set
        {
            field = value;
            _sessionSources = value is null ? null : [value];
        }
    }

    // What this session added on top of --folder; kept in memory only, like the folder itself.
    private List<string>? _sessionSources;

    /// <summary>The sources in effect: this session's (--folder and what was added to it), else the saved ones.</summary>
    public IReadOnlyList<string> EffectiveSources => _sessionSources ?? Settings.Sources;

    /// <summary>
    /// Keeps the library's sources after it added some: in the settings, or for a --folder session in memory only.
    /// </summary>
    public void SaveSources(IReadOnlyList<string> sources)
    {
        if (_sessionSources is not null)
        {
            _sessionSources = [.. sources];
            return;
        }

        Settings.Sources = [.. sources];
        SaveSettings();
    }

    /// <summary>
    /// Asks the AI server in the settings, read anew each time so a changed setting counts at once; null while
    /// none is set up completely.
    /// </summary>
    public EnrichmentRunner? CreateEnrichmentRunner()
    {
        if (Settings.UseBuiltInAi)
        {
            return BuiltInAi.CreateEnricher() is { } builtIn
                ? new EnrichmentRunner(Catalog, builtIn, BuiltInProvider, BuildEnrichmentRequest, Log)
                : null;
        }

        if (OpenAiCompatibleOptions.ParseEndpoint(Settings.AiEndpoint) is not { } endpoint || string.IsNullOrWhiteSpace(Settings.AiModel))
        {
            return null;
        }

        string? apiKey = Secrets.Read(OpenAiCompatibleOptions.KeyName(endpoint));
        var enricher = new OpenAiCompatibleEnricher(_http.Value, new OpenAiCompatibleOptions(endpoint, Settings.AiModel.Trim(), apiKey), Log);
        return new EnrichmentRunner(Catalog, enricher, OpenAiCompatibleProvider, BuildEnrichmentRequest, Log, OpenAiCompatibleOptions.ParallelRequests(endpoint));
    }

    /// <summary>
    /// The contact sheets rendered for the parts, and the kit's own pictures made small enough to send. The model
    /// answers in the interface's language.
    /// </summary>
    private EnrichmentRequest BuildEnrichmentRequest(long kitId)
    {
        EnrichmentRequest request = EnrichmentRequestBuilder.Build(
            Catalog,
            kitId,
            fingerprint => ReadContactSheet(fingerprint) is { } sheet ? ImageCodec.ToJpeg(sheet) : null,
            path => ImageCodec.ShrinkToJpeg(path, MaximumPictureSide),
            AnswerLanguage(CultureInfo.CurrentUICulture));
        return request with { Guide = LoadAnswerGuide() };
    }

    /// <summary>
    /// The user's answer guide with what their corrections taught, read anew for every kit, so an edit to the file
    /// counts for the next one.
    /// </summary>
    public AnswerGuide LoadAnswerGuide()
    {
        return AnswerGuideText.Load(Paths.AnswerGuidePath).WithCorrections(Catalog.GetCorrectedFactions(), Catalog.GetCorrectedProxyUnitTypes());
    }

    /// <summary>The language's English name ("German"), as the prompt names it; a region is left out.</summary>
    public static string AnswerLanguage(CultureInfo culture)
    {
        return CultureInfo.GetCultureInfo(culture.TwoLetterISOLanguageName).EnglishName;
    }

    private byte[]? ReadContactSheet(string fingerprint)
    {
        try
        {
            string path = Previews.SheetPath(fingerprint);
            return File.Exists(path) ? File.ReadAllBytes(path) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // A sheet being written or removed just now: the kit is described without it.
            return null;
        }
    }

    public void SaveSettings()
    {
        SettingsStore.Save(Paths.SettingsPath, Settings);
    }

    /// <summary>
    /// Saves what the settings page returned. A source taken out of the list takes its kits out of the catalog
    /// once no other source needs their folder; the files themselves are never touched. Returns the sources now
    /// in effect.
    /// </summary>
    public IReadOnlyList<string> ApplySettings(SettingsResult result)
    {
        Settings.SlicerPath = result.SlicerPath;
        Settings.AiEndpoint = result.AiEndpoint;
        Settings.AiModel = result.AiModel;
        Settings.UseBuiltInAi = result.UseBuiltInAi;
        Settings.Language = result.Language;
        SaveApiKey(result);

        // The page edits the saved sources, also while --folder stands in for them in this session.
        Settings.Sources = [.. result.Sources];
        SaveSettings();
        foreach (string root in LibrarySources.RootsNotNeeded(Catalog.GetRoots(), EffectiveSources))
        {
            Catalog.ForgetRoot(root);
        }

        return EffectiveSources;
    }

    /// <summary>
    /// Keeps the server's key in the password store, or takes it out when the field was emptied. Only a change is
    /// written, so closing the settings doesn't ask a locked keyring for anything.
    /// </summary>
    private void SaveApiKey(SettingsResult result)
    {
        if (OpenAiCompatibleOptions.ParseEndpoint(result.AiEndpoint) is not { } endpoint)
        {
            return;
        }

        string name = OpenAiCompatibleOptions.KeyName(endpoint);
        string? saved = Secrets.Read(name);
        if (result.AiApiKey == saved)
        {
            return;
        }

        if (result.AiApiKey is null)
        {
            Secrets.Delete(name);
            Log.Info("AI", $"Removed the API key for {endpoint.Authority}.");
        }
        else if (Secrets.Save(name, result.AiApiKey))
        {
            Log.Info("AI", $"Saved the API key for {endpoint.Authority} in the system's password store.");
        }
        else
        {
            Log.Warning("AI", $"The system has no password store; the API key for {endpoint.Authority} is kept until SprueGoblin closes.");
        }
    }

    public void Dispose()
    {
        // The built-in AI's server must not outlive the app, or it keeps the graphics card's memory.
        BuiltInAi.DisposeAsync().AsTask().GetAwaiter().GetResult();
        if (_http.IsValueCreated)
        {
            _http.Value.Dispose();
        }

        Catalog.Dispose();
    }
}
