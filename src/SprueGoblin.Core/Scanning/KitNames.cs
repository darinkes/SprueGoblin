using System.Globalization;
using System.Text.RegularExpressions;

namespace SprueGoblin.Core.Scanning;

/// <param name="Slug">The model's URL name on Cults, e.g. "cinder-troop-soldier".</param>
public sealed record CultsFolderName(string Slug, DateOnly DownloadedOn);

/// <summary>Reads what the names of downloaded folders and files say about a kit.</summary>
public static partial class KitNames
{
    /// <summary>
    /// Turns a folder or file name (without extension) into a title: "+" and "_" become spaces, as do the hyphens
    /// of URL slugs; a Cults download suffix and a trailing "_stls" go away; "_s" and "_t" become "'s" and "'t",
    /// because Thingiverse replaces apostrophes with underscores.
    /// </summary>
    public static string CleanTitle(string name)
    {
        string title = name.Trim();
        if (ParseCultsFolder(title) is { } cults)
        {
            title = cults.Slug;
        }

        title = StlsSuffix().Replace(title, "");
        title = ThingNumberSuffix().Replace(title, "");
        title = ApostropheUnderscore().Replace(title, "'$1");
        bool isSlug = !title.Contains(' ') && !title.Contains('+');
        title = title.Replace('+', ' ').Replace('_', ' ');
        if (isSlug)
        {
            title = title.Replace('-', ' ');
        }

        title = Whitespace().Replace(title, " ").Trim();
        return title.Length > 0 ? title : name;
    }

    /// <summary>Recognises the folder Cults puts a download in: the slug, the date and a counter and hash.</summary>
    public static CultsFolderName? ParseCultsFolder(string name)
    {
        Match match = CultsSuffix().Match(name);
        if (!match.Success)
        {
            return null;
        }

        bool isDate = DateOnly.TryParseExact(match.Groups["date"].Value, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly date);
        return isDate ? new CultsFolderName(match.Groups["slug"].Value, date) : null;
    }

    /// <summary>A creator named in a folder or file name: "... by @name" or "... - By name".</summary>
    public static string? CreatorFromName(string name)
    {
        Match match = CreatorSuffix().Match(name);
        return match.Success ? match.Groups["creator"].Value : null;
    }

    [GeneratedRegex(@"^(?<slug>.+?)(?<date>\d{8})-\d+-[a-z0-9]+$")]
    private static partial Regex CultsSuffix();

    [GeneratedRegex(@"_stls$", RegexOptions.IgnoreCase)]
    private static partial Regex StlsSuffix();

    // Thingiverse names a download "<Name> - <thing number>"; the number says nothing. Four digits may be a year.
    [GeneratedRegex(@"[\s_+]+-[\s_+]+\d{5,}$")]
    private static partial Regex ThingNumberSuffix();

    [GeneratedRegex(@"(?<=[A-Za-z])_([st])(?=[_+ ]|$)")]
    private static partial Regex ApostropheUnderscore();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    [GeneratedRegex(@"(\bby\s+@(?<creator>[\w.-]+))|(\s-\s+by\s+(?<creator>[\w.-]+))", RegexOptions.IgnoreCase)]
    private static partial Regex CreatorSuffix();
}
