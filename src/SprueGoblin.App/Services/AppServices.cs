using SprueGoblin.Core;

namespace SprueGoblin.App.Services;

/// <summary>The app's long-lived services, created once at startup.</summary>
public sealed class AppServices
{
    public AppServices(AppPaths paths)
    {
        Paths = paths;
        Settings = SettingsStore.Load(paths.SettingsPath);
    }

    public AppPaths Paths { get; }

    public AppSettings Settings { get; }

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
}
