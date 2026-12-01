using System.Text.Json;
using System.Text.Json.Serialization;

namespace SprueGoblin.Core;

/// <summary>User settings, stored as JSON next to the catalog database.</summary>
public sealed class AppSettings
{
    /// <summary>
    /// The folders and model files the library is made of, as the user added them; what each one is, a library,
    /// a collection, a kit or a single file, is told anew at every scan. Empty until the user adds something.
    /// </summary>
    public List<string> Sources { get; set; } = [];

    /// <summary>The slicer to open parts in; null for Bambu Studio where it is usually installed.</summary>
    public string? SlicerPath { get; set; }

    /// <summary>
    /// The base address of a server that speaks OpenAI's chat completions API and describes kits, e.g.
    /// "http://localhost:11434/v1" for Ollama. Null: no AI.
    /// </summary>
    public string? AiEndpoint { get; set; }

    /// <summary>The model on that server, e.g. "qwen3.5:35b-a3b".</summary>
    public string? AiModel { get; set; }

    /// <summary>Describe kits with the built-in AI, once downloaded, instead of the server above.</summary>
    public bool UseBuiltInAi { get; set; }

    /// <summary>The language of the user interface, "en" or "de"; null follows the system's language.</summary>
    public string? Language { get; set; }

    /// <summary>The width the library's cards aim for; null for the default.</summary>
    public double? CardWidth { get; set; }

    /// <summary>The width the user dragged the library's sidebar to; null for the default.</summary>
    public double? SidebarWidth { get; set; }

    /// <summary>The library shows the details list instead of the grid of cards.</summary>
    public bool LibraryShowsDetails { get; set; }

    /// <summary>Ask GitHub for a new version at every start. Copies not installed with Setup never ask.</summary>
    public bool CheckForUpdates { get; set; } = true;

    /// <summary>The user has seen the first-start notice about the update check, or changed the setting.</summary>
    public bool UpdateCheckNoticeSeen { get; set; }

    /// <summary>The log also keeps what is sent to the AI and what it answers, for a problem report.</summary>
    public bool DetailedLog { get; set; }

    /// <summary>Where the main window was when SprueGoblin closed. Null until the first exit: then it opens centred.</summary>
    public WindowPlacement? MainWindow { get; set; }
}

/// <summary>
/// The main window's size and place in its normal (not maximised) state, plus whether it was maximised,
/// so un-maximising after a restart goes back to where the user had it.
/// </summary>
public sealed class WindowPlacement
{
    /// <summary>Left edge on the virtual desktop, in physical pixels (negative on a monitor left of the main one).</summary>
    public int X { get; set; }

    /// <summary>Top edge on the virtual desktop, in physical pixels.</summary>
    public int Y { get; set; }

    /// <summary>Width of the window's content, in device-independent pixels.</summary>
    public double Width { get; set; }

    /// <summary>Height of the window's content, in device-independent pixels.</summary>
    public double Height { get; set; }

    public bool IsMaximized { get; set; }
}

public static class SettingsStore
{
    public static AppSettings Load(string path)
    {
        if (!File.Exists(path))
        {
            return new AppSettings();
        }

        try
        {
            using FileStream stream = File.OpenRead(path);
            AppSettings? settings = JsonSerializer.Deserialize(stream, SettingsJsonContext.Default.AppSettings);
            return settings ?? new AppSettings();
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            // A broken settings file must never keep the app from starting.
            return new AppSettings();
        }
    }

    public static void Save(string path, AppSettings settings)
    {
        // Write to a temporary file first so a crash can't leave a half-written settings file.
        string temporaryPath = path + ".tmp";
        using (FileStream stream = File.Create(temporaryPath))
        {
            JsonSerializer.Serialize(stream, settings, SettingsJsonContext.Default.AppSettings);
        }

        File.Move(temporaryPath, path, overwrite: true);
    }
}

/// <summary>Source-generated serializer: no reflection, and a type it can't handle fails the build.</summary>
[JsonSourceGenerationOptions(
    WriteIndented = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    UseStringEnumConverter = true)]
[JsonSerializable(typeof(AppSettings))]
internal sealed partial class SettingsJsonContext : JsonSerializerContext;
