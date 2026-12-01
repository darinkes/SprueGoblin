using System.Globalization;
using System.Runtime.InteropServices;
using SprueGoblin.Core.Platform;

namespace SprueGoblin.Core.Diagnostics;

/// <summary>The log's first entry of each session: what a problem report needs to know about this copy and computer.</summary>
public static class StartEntry
{
    /// <summary>The system, the .NET runtime and the interface's language, e.g. for <see cref="Describe"/>.</summary>
    public static string CurrentSystem()
    {
        return $"{RuntimeInformation.OSDescription} {RuntimeInformation.OSArchitecture}, "
            + $"{RuntimeInformation.FrameworkDescription}, language {CultureInfo.CurrentUICulture.Name}";
    }

    /// <param name="installed">Installed with Setup, so it can update itself.</param>
    /// <param name="modelFolders">The folders in use, also those given for this session only.</param>
    public static string Describe(string version, bool installed, string system, VideoCard? card, AppSettings settings, bool builtInAiDownloaded, int modelFolders)
    {
        string copy = installed ? "installed" : "portable or development build";
        string graphicsCard = card is null ? "none found" : $"{card.Name}, {card.MemoryGigabytes} GB";
        return $"SprueGoblin {version}, {copy}, on {system}\n"
            + $"Graphics card: {graphicsCard}\n"
            + $"AI: {DescribeAi(settings, builtInAiDownloaded)}\n"
            + $"Model folders: {modelFolders}";
    }

    private static string DescribeAi(AppSettings settings, bool builtInAiDownloaded)
    {
        if (settings.UseBuiltInAi)
        {
            return builtInAiDownloaded ? "built-in, downloaded" : "built-in, not downloaded";
        }

        if (string.IsNullOrWhiteSpace(settings.AiEndpoint) || string.IsNullOrWhiteSpace(settings.AiModel))
        {
            return "none set up";
        }

        return $"own server {settings.AiEndpoint.Trim()}, model {settings.AiModel.Trim()}";
    }
}
