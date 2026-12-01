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
        return $"SprueGoblin {DescribeCopy(version, installed)}, on {system}\n"
            + $"Graphics card: {DescribeCard(card)}\n"
            + $"AI: {DescribeAi(settings, builtInAiDownloaded, withAddress: true)}\n"
            + $"Model folders: {modelFolders}";
    }

    /// <summary>"0.1.0, installed".</summary>
    public static string DescribeCopy(string version, bool installed)
    {
        return installed ? $"{version}, installed" : $"{version}, portable or development build";
    }

    public static string DescribeCard(VideoCard? card)
    {
        return card is null ? "none found" : $"{card.Name}, {card.MemoryGigabytes} GB";
    }

    /// <param name="withAddress">
    /// Names an own server's address too. The log keeps it; a public issue leaves it out, since it may be a
    /// computer in the user's network.
    /// </param>
    public static string DescribeAi(AppSettings settings, bool builtInAiDownloaded, bool withAddress)
    {
        if (settings.UseBuiltInAi)
        {
            return builtInAiDownloaded ? "built-in, downloaded" : "built-in, not downloaded";
        }

        if (string.IsNullOrWhiteSpace(settings.AiEndpoint) || string.IsNullOrWhiteSpace(settings.AiModel))
        {
            return "none set up";
        }

        string server = withAddress ? $"own server {settings.AiEndpoint.Trim()}" : "own server";
        return $"{server}, model {settings.AiModel.Trim()}";
    }
}
