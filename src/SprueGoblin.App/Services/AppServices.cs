using SprueGoblin.App.ViewModels;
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

    /// <summary>
    /// Saves what the settings page returned. A model folder taken out of the list leaves the catalog with its
    /// kits; the files themselves are never touched. Returns the model folders now in effect.
    /// </summary>
    public IReadOnlyList<string> ApplySettings(SettingsResult result)
    {
        string[] removed = [.. Settings.LibraryFolders.Except(result.LibraryFolders)];
        Settings.LibraryFolders = [.. result.LibraryFolders];
        Settings.SlicerPath = result.SlicerPath;
        SaveSettings();
        foreach (string folder in removed)
        {
            Catalog.ForgetRoot(folder);
        }

        return EffectiveLibraryFolders;
    }

    public void Dispose()
    {
        Catalog.Dispose();
    }
}
