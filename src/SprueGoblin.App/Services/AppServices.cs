using System.Globalization;
using SprueGoblin.App.ViewModels;
using SprueGoblin.Core;
using SprueGoblin.Core.Catalog;
using SprueGoblin.Core.Enrichment;
using SprueGoblin.Enrichment;
using SprueGoblin.Meshes;

namespace SprueGoblin.App.Services;

/// <summary>The app's long-lived services, created once at startup and disposed on exit.</summary>
public sealed class AppServices : IDisposable
{
    /// <summary>Stored with each answer, to tell local answers from Claude's later.</summary>
    private const string OpenAiCompatibleProvider = "openai-compatible";

    /// <summary>Downloads ship photos of several megapixels; this is plenty for a model to see what a kit is.</summary>
    private const int MaximumPictureSide = 1024;

    // One client for every request to the AI server, made only once AI is used.
    private readonly Lazy<HttpClient> _http = new(OpenAiCompatibleEnricher.CreateHttpClient);

    public AppServices(AppPaths paths)
    {
        Paths = paths;
        Settings = SettingsStore.Load(paths.SettingsPath);
        Catalog = new CatalogDatabase(paths.DatabasePath);
        Previews = new PreviewStore(paths.ThumbnailDirectory);
        Queue = new EnrichmentQueue(Catalog, CreateEnrichmentRunner);
    }

    public AppPaths Paths { get; }

    public AppSettings Settings { get; }

    public CatalogDatabase Catalog { get; }

    public PreviewStore Previews { get; }

    /// <summary>The kits waiting for the AI; it outlives the library, which is made anew when the folders change.</summary>
    public EnrichmentQueue Queue { get; }

    /// <summary>
    /// Model folder from the command line (--folder), used for this session only and never saved.
    /// Handy for testing with a separate folder without touching the user's settings.
    /// </summary>
    public string? SessionLibraryFolder { get; set; }

    /// <summary>The model folders in effect: the session override, else the saved ones (empty = none chosen yet).</summary>
    public IReadOnlyList<string> EffectiveLibraryFolders
    {
        get
        {
            if (SessionLibraryFolder is { } folder)
            {
                return [folder];
            }

            return Settings.LibraryFolders;
        }
    }

    /// <summary>
    /// Asks the AI server in the settings, read anew each time so a changed setting counts at once; null while
    /// none is set up completely.
    /// </summary>
    public EnrichmentRunner? CreateEnrichmentRunner()
    {
        if (OpenAiCompatibleOptions.ParseEndpoint(Settings.AiEndpoint) is not { } endpoint || string.IsNullOrWhiteSpace(Settings.AiModel))
        {
            return null;
        }

        var enricher = new OpenAiCompatibleEnricher(_http.Value, new OpenAiCompatibleOptions(endpoint, Settings.AiModel.Trim(), ApiKey: null));
        return new EnrichmentRunner(Catalog, enricher, OpenAiCompatibleProvider, BuildEnrichmentRequest);
    }

    /// <summary>
    /// The contact sheets rendered for the parts, and the kit's own pictures made small enough to send. The model
    /// answers in the interface's language.
    /// </summary>
    private EnrichmentRequest BuildEnrichmentRequest(long kitId)
    {
        return EnrichmentRequestBuilder.Build(
            Catalog,
            kitId,
            ReadContactSheet,
            path => ImageCodec.ShrinkToWebP(path, MaximumPictureSide),
            AnswerLanguage(CultureInfo.CurrentUICulture));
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
    /// Saves what the settings page returned. A model folder taken out of the list leaves the catalog with its
    /// kits; the files themselves are never touched. Returns the model folders now in effect.
    /// </summary>
    public IReadOnlyList<string> ApplySettings(SettingsResult result)
    {
        string[] removed = [.. Settings.LibraryFolders.Except(result.LibraryFolders)];
        Settings.LibraryFolders = [.. result.LibraryFolders];
        Settings.SlicerPath = result.SlicerPath;
        Settings.AiEndpoint = result.AiEndpoint;
        Settings.AiModel = result.AiModel;
        Settings.Language = result.Language;
        SaveSettings();
        foreach (string folder in removed)
        {
            Catalog.ForgetRoot(folder);
        }

        return EffectiveLibraryFolders;
    }

    public void Dispose()
    {
        if (_http.IsValueCreated)
        {
            _http.Value.Dispose();
        }

        Catalog.Dispose();
    }
}
