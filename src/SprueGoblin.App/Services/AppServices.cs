using SprueGoblin.Core;
using SprueGoblin.Core.Catalog;
using SprueGoblin.Meshes;

namespace SprueGoblin.App.Services;

/// <summary>The app's long-lived services, created once at startup and disposed on exit.</summary>
public sealed class AppServices : IDisposable
{
    public AppServices(AppPaths paths)
    {
        Paths = paths;
        Settings = SettingsStore.Load(paths.SettingsPath);
        Catalog = new CatalogDatabase(paths.DatabasePath);
        Previews = new PreviewStore(paths.ThumbnailDirectory);
    }

    public AppPaths Paths { get; }

    public AppSettings Settings { get; }

    public CatalogDatabase Catalog { get; }

    public PreviewStore Previews { get; }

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

    public void SaveSettings()
    {
        SettingsStore.Save(Paths.SettingsPath, Settings);
    }

    public void Dispose()
    {
        Catalog.Dispose();
    }
}
