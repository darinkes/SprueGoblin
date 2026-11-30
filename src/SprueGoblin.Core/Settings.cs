using System.Text.Json;
using System.Text.Json.Serialization;

namespace SprueGoblin.Core;

/// <summary>User settings, stored as JSON next to the catalog database.</summary>
public sealed class AppSettings
{
    /// <summary>The folders SprueGoblin scans for models. Empty until the user has picked one.</summary>
    public List<string> LibraryFolders { get; set; } = [];

    /// <summary>The slicer to open parts in; null for Bambu Studio where it is usually installed.</summary>
    public string? SlicerPath { get; set; }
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
