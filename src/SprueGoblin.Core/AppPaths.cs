namespace SprueGoblin.Core;

/// <summary>
/// Where SprueGoblin keeps its own data: %LOCALAPPDATA%\SprueGoblin on Windows, ~/.local/share/SprueGoblin on
/// Linux and ~/Library/Application Support/SprueGoblin on macOS. Nothing is ever written into a model library.
/// </summary>
public sealed class AppPaths
{
    public AppPaths(string dataDirectory)
    {
        DataDirectory = dataDirectory;
        Directory.CreateDirectory(DataDirectory);
        Directory.CreateDirectory(ThumbnailDirectory);
    }

    public static AppPaths Default { get; } = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create),
        "SprueGoblin"));

    public string DataDirectory { get; }

    public string ThumbnailDirectory => Path.Combine(DataDirectory, "thumbnails");

    public string DatabasePath => Path.Combine(DataDirectory, "catalog.db");

    public string SettingsPath => Path.Combine(DataDirectory, "settings.json");

    /// <summary>The user's factions, unit types and notes for the AI; see AnswerGuideText.</summary>
    public string AnswerGuidePath => Path.Combine(DataDirectory, "answer-guide.txt");

    /// <summary>Parts unpacked from ZIP archives in the library, for programs that need a real file (the slicer).</summary>
    public string ArchiveCacheDirectory => Path.Combine(DataDirectory, "archive-cache");
}
