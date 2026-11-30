using System.Text.RegularExpressions;

namespace SprueGoblin.Core.Scanning;

/// <summary>
/// Whether a file carries printing supports. Supported files are for resin printers; for a filament printer the
/// unsupported ones are the useful ones.
/// </summary>
public enum SupportStatus
{
    Unknown,
    Unsupported,
    Supported,
    Presupported,
}

public static partial class SupportStatuses
{
    /// <summary>
    /// Reads the support status from a path inside a kit. The folder or name closest to the file wins, so
    /// "Supported/extras unsupported/body.stl" is unsupported.
    /// </summary>
    public static SupportStatus FromPath(string pathInKit)
    {
        string[] segments = pathInKit.Split('/', '\\');
        for (int index = segments.Length - 1; index >= 0; index--)
        {
            SupportStatus status = FromName(segments[index]);
            if (status != SupportStatus.Unknown)
            {
                return status;
            }
        }

        return SupportStatus.Unknown;
    }

    private static SupportStatus FromName(string name)
    {
        if (WithoutSupports().IsMatch(name))
        {
            return SupportStatus.Unsupported;
        }

        if (WithSupports().IsMatch(name))
        {
            return SupportStatus.Supported;
        }

        Match match = SupportWord().Match(name);
        if (!match.Success)
        {
            return SupportStatus.Unknown;
        }

        string prefix = match.Groups["prefix"].Value;
        if (prefix.StartsWith("un", StringComparison.OrdinalIgnoreCase))
        {
            return SupportStatus.Unsupported;
        }

        return prefix.Length > 0 ? SupportStatus.Presupported : SupportStatus.Supported;
    }

    // Letters around the word are not allowed, so "B_wing_sup" (superior) and "insupportable" stay unknown.
    [GeneratedRegex(@"(?<![a-z])(?<prefix>un|pre[ _-]?)?supported(?![a-z])", RegexOptions.IgnoreCase)]
    private static partial Regex SupportWord();

    [GeneratedRegex(@"(?<![a-z])(no|without)[ _-]?supports?(?![a-z])", RegexOptions.IgnoreCase)]
    private static partial Regex WithoutSupports();

    [GeneratedRegex(@"(?<![a-z])with[ _-]?supports?(?![a-z])", RegexOptions.IgnoreCase)]
    private static partial Regex WithSupports();
}
