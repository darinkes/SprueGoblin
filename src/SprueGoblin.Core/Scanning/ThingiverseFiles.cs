using System.Globalization;
using System.Text.RegularExpressions;

namespace SprueGoblin.Core.Scanning;

/// <summary>Where a kit came from, as far as the files that came with it say.</summary>
/// <param name="Site">"Thingiverse", "Cults"; null when unknown.</param>
/// <param name="Title">The title on the site, which the folder name may have lost.</param>
/// <param name="License">Short form such as "CC BY-NC-SA", or the text as found.</param>
public sealed record SourceInfo(
    string? Site = null,
    string? Url = null,
    string? Title = null,
    string? Creator = null,
    string? License = null,
    DateOnly? PublishedOn = null,
    string? Description = null);

/// <summary>
/// Reads README.txt, LICENSE.txt and attribution_card.html from Thingiverse downloads. Different download tools
/// wrote them in different shapes, some with Go formatting bugs ("{name %!s(bool=true)}"); each shape seen in a
/// real library has a pattern here, and each field is taken from the first file that has it.
/// </summary>
public static partial class ThingiverseFiles
{
    public const string SiteName = "Thingiverse";

    private static readonly Dictionary<string, string> s_licenseCodes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["cc"] = "CC BY",
        ["cc-sa"] = "CC BY-SA",
        ["cc-nd"] = "CC BY-ND",
        ["cc-nc"] = "CC BY-NC",
        ["cc-nc-sa"] = "CC BY-NC-SA",
        ["cc-nc-nd"] = "CC BY-NC-ND",
        ["pd0"] = "CC0",
        ["public domain"] = "CC0",
        ["gpl"] = "GPL",
        ["lgpl"] = "LGPL",
        ["bsd"] = "BSD",
    };

    public static SourceInfo Read(string? readme, string? license, string? attributionCard)
    {
        string[] texts = [.. new[] { readme, license, attributionCard }.Select(Clean)];

        string? url = FirstMatch(texts, ThingUrl(), "id") is { } id ? $"https://www.thingiverse.com/thing:{id}" : null;
        string? licenseText = FirstMatch(texts, LicensedUnder(), "license")
            ?? FirstMatch(texts, CreatedByUser(), "license")
            ?? FirstMatch(texts, LicenseLine(), "license");

        return new SourceInfo(
            Site: url is null ? null : SiteName,
            Url: url,
            Title: FirstMatch(texts, OnThingiverse(), "title")
                ?? FirstMatch(texts, LicensedUnder(), "title")
                ?? FirstMatch(texts, CardHeading(), "title"),
            Creator: FirstMatch(texts, OnThingiverse(), "creator")
                ?? FirstMatch(texts, LicensedUnder(), "creator")
                ?? FirstMatch(texts, CreatedByUser(), "creator")
                ?? FirstMatch(texts, CreatorLine(), "creator")
                ?? FirstMatch(texts, CardHeading(), "creator"),
            License: licenseText is null ? null : ShortLicense(licenseText),
            PublishedOn: ReadPublishedOn(attributionCard),
            Description: ReadSummary(texts[0]));
    }

    /// <summary>"cc-nc-sa" and "Creative Commons - Attribution - Non-Commercial - Share Alike" both become "CC BY-NC-SA".</summary>
    public static string ShortLicense(string license)
    {
        string text = license.Trim();
        if (s_licenseCodes.TryGetValue(text, out string? code))
        {
            return code;
        }

        if (!text.StartsWith("Creative Commons", StringComparison.OrdinalIgnoreCase))
        {
            return text;
        }

        if (text.Contains("Public Domain", StringComparison.OrdinalIgnoreCase))
        {
            return "CC0";
        }

        List<string> parts = ["BY"];
        if (text.Contains("Non-Commercial", StringComparison.OrdinalIgnoreCase))
        {
            parts.Add("NC");
        }

        if (text.Contains("No Derivatives", StringComparison.OrdinalIgnoreCase))
        {
            parts.Add("ND");
        }

        if (text.Contains("Share Alike", StringComparison.OrdinalIgnoreCase))
        {
            parts.Add("SA");
        }

        return "CC " + string.Join('-', parts);
    }

    /// <summary>Normalises line ends and undoes the Go formatting bugs: "{name %!s(bool=true)}" and "{Name true}" become "name".</summary>
    private static string Clean(string? text)
    {
        if (text is null)
        {
            return "";
        }

        string cleaned = text.Replace("\r\n", "\n", StringComparison.Ordinal);
        return GoFormatting().Replace(cleaned, match => match.Groups["value"].Value.Trim());
    }

    private static string? FirstMatch(string[] texts, Regex pattern, string group)
    {
        foreach (string text in texts)
        {
            Match match = pattern.Match(text);
            if (!match.Success)
            {
                continue;
            }

            string value = Spaces().Replace(match.Groups[group].Value, " ").Trim();
            if (value.Length > 0)
            {
                return value;
            }
        }

        return null;
    }

    private static DateOnly? ReadPublishedOn(string? attributionCard)
    {
        if (attributionCard is null)
        {
            return null;
        }

        Match match = PublishedOn().Match(attributionCard);
        bool isDate = DateOnly.TryParseExact(match.Groups["date"].Value, "MMMM d, yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly date);
        return match.Success && isDate ? date : null;
    }

    /// <summary>The text under "# Summary", up to the next heading.</summary>
    private static string? ReadSummary(string readme)
    {
        Match match = Summary().Match(readme);
        if (!match.Success)
        {
            return null;
        }

        string[] lines = [.. match.Groups["text"].Value.Split('\n').Select(line => line.TrimEnd())];
        string summary = string.Join('\n', lines).Trim();
        summary = BlankLines().Replace(summary, "\n\n");
        return summary.Length > 0 ? summary : null;
    }

    [GeneratedRegex(@"\{(?<value>[^{}]*?)\s*(?:%!s\(bool=(?:true|false)\)|true|false)\}")]
    private static partial Regex GoFormatting();

    [GeneratedRegex(@"[ \t]+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"\n{3,}")]
    private static partial Regex BlankLines();

    [GeneratedRegex(@"thingiverse\.com/thing:(?<id>\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex ThingUrl();

    // "Rusty Robot Bodies by MakerMoss on Thingiverse: https://..." The title is greedy: titles contain " by "
    // more often than creator names do.
    [GeneratedRegex(@"^(?<title>.+) by (?<creator>.+?) on Thingiverse:", RegexOptions.Multiline)]
    private static partial Regex OnThingiverse();

    // "Bogbloats by maker_n is licensed under the Creative Commons - Attribution license." and the LICENSE.txt
    // variant with the URL after the title.
    [GeneratedRegex(@"^(?<title>.+?)(?: \(https?://[^)]*\))? by (?<creator>.+?) is licensed under (?:the )?(?<license>.+?)(?: license)?\.?$", RegexOptions.Multiline)]
    private static partial Regex LicensedUnder();

    [GeneratedRegex(@"created by Thingiverse user (?<creator>.+?), and is licensed under (?<license>.+?)\.?$", RegexOptions.Multiline)]
    private static partial Regex CreatedByUser();

    [GeneratedRegex(@"^Creator:(?<creator>.*)$", RegexOptions.Multiline)]
    private static partial Regex CreatorLine();

    [GeneratedRegex(@"^\s*License:(?<license>.*)$", RegexOptions.Multiline)]
    private static partial Regex LicenseLine();

    [GeneratedRegex(@"<h1>(?<title>.+) by (?<creator>.+?)</h1>")]
    private static partial Regex CardHeading();

    [GeneratedRegex(@"Published on (?<date>[A-Z][a-z]+ \d{1,2}, \d{4})")]
    private static partial Regex PublishedOn();

    [GeneratedRegex(@"^# Summary[ \t]*\n(?<text>.*?)(?=^# |\z)", RegexOptions.Multiline | RegexOptions.Singleline)]
    private static partial Regex Summary();
}
