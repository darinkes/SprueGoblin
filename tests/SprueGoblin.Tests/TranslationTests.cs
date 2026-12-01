using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace SprueGoblin.Tests;

/// <summary>
/// Every text the user sees exists in English and German, with the same placeholders, and the German speaks to
/// the user with "du" (design/i18n.md). Reads the .resx files themselves, so a new English text without a German
/// one fails here and not in front of a German user.
/// </summary>
public sealed partial class TranslationTests
{
    /// <summary>Words both languages use alike; a German text equal to its English one must be one of these.</summary>
    private static readonly HashSet<string> s_sharedWords =
    [
        "OK",
        "SprueGoblin {0}",
        "Updates",
        "Arm",
        "Base",
        "Bits",
        "Creator",
        "Monster",
        "Name",
        "{0} · {1} GB",
        "Ollama {0}",
        "Slicer",
        "Status",
        "Supports",
        "TAGS",
        "Tags",
        "Tags",
        "Torso",
        "http://localhost:11434/v1",
        "gemma4:12b",
        "{0:0} × {1:0} × {2:0} mm",
    ];

    public static TheoryData<string> EnglishFiles()
    {
        TheoryData<string> files = [];
        foreach (string path in FindEnglishFiles())
        {
            files.Add(Path.GetRelativePath(RepositoryRoot(), path));
        }

        return files;
    }

    [Fact]
    public void EveryProjectWithTextsIsChecked()
    {
        IEnumerable<string> projects = FindEnglishFiles().Select(path => Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(path))!));

        Assert.Equal(["SprueGoblin.App", "SprueGoblin.Core", "SprueGoblin.Enrichment"], projects.Distinct().Order());
    }

    [Theory]
    [MemberData(nameof(EnglishFiles))]
    public void GermanHasExactlyTheEnglishKeys(string englishFile)
    {
        Dictionary<string, string> english = ReadTexts(englishFile);
        Dictionary<string, string> german = ReadTexts(GermanFileFor(englishFile));

        Assert.Equal(english.Keys.Order(), german.Keys.Order());
    }

    [Theory]
    [MemberData(nameof(EnglishFiles))]
    public void GermanUsesTheSamePlaceholders(string englishFile)
    {
        Dictionary<string, string> english = ReadTexts(englishFile);
        Dictionary<string, string> german = ReadTexts(GermanFileFor(englishFile));

        foreach ((string key, string englishText) in english)
        {
            if (german.TryGetValue(key, out string? germanText))
            {
                Assert.True(
                    Placeholders(englishText).SequenceEqual(Placeholders(germanText)),
                    $"{key}: \"{germanText}\" has other placeholders than \"{englishText}\".");
            }
        }
    }

    [Theory]
    [MemberData(nameof(EnglishFiles))]
    public void GermanSaysDu(string englishFile)
    {
        foreach ((string key, string text) in ReadTexts(GermanFileFor(englishFile)))
        {
            Assert.False(FormalAddress().IsMatch(text), $"{key}: \"{text}\" uses \"Sie\"; SprueGoblin says \"du\".");
        }
    }

    [Theory]
    [MemberData(nameof(EnglishFiles))]
    public void GermanIsWrittenNotCopied(string englishFile)
    {
        Dictionary<string, string> english = ReadTexts(englishFile);

        foreach ((string key, string germanText) in ReadTexts(GermanFileFor(englishFile)))
        {
            bool copied = english.TryGetValue(key, out string? englishText) && englishText == germanText;
            Assert.False(copied && !s_sharedWords.Contains(germanText), $"{key}: \"{germanText}\" is still the English text.");
        }
    }

    private static IEnumerable<string> FindEnglishFiles()
    {
        return Directory
            .EnumerateFiles(Path.Combine(RepositoryRoot(), "src"), "*Strings.resx", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal);
    }

    private static string GermanFileFor(string englishFile)
    {
        return Path.ChangeExtension(englishFile, ".de.resx");
    }

    private static Dictionary<string, string> ReadTexts(string relativePath)
    {
        string path = Path.Combine(RepositoryRoot(), relativePath);
        Assert.True(File.Exists(path), $"{relativePath} is missing.");
        var document = XDocument.Load(path);
        return document.Root!
            .Elements("data")
            .ToDictionary(data => (string)data.Attribute("name")!, data => (string?)data.Element("value") ?? "");
    }

    /// <summary>The placeholders in order of their numbers, with their formats: "{0}", "{1:d}", "{2:P0}".</summary>
    private static List<string> Placeholders(string text)
    {
        return [.. Placeholder().Matches(text).Select(match => match.Value).Order(StringComparer.Ordinal)];
    }

    /// <summary>
    /// The folder above the test binary that holds SprueGoblin.slnx; failing that, the one the build wrote into the
    /// test assembly, for a binary built outside the repository.
    /// </summary>
    private static string RepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null && !IsRepositoryRoot(directory.FullName))
        {
            directory = directory.Parent;
        }

        if (directory is not null)
        {
            return directory.FullName;
        }

        string? builtFrom = typeof(TranslationTests).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(attribute => attribute.Key == "RepositoryRoot")?.Value;
        return builtFrom is not null && IsRepositoryRoot(builtFrom)
            ? builtFrom
            : throw new InvalidOperationException("The repository root was not found.");
    }

    private static bool IsRepositoryRoot(string folder)
    {
        return File.Exists(Path.Combine(folder, "SprueGoblin.slnx"));
    }

    [GeneratedRegex(@"\{\d+(:[^}]*)?\}")]
    private static partial Regex Placeholder();

    // Capital "Sie" anywhere, "Ihnen" and "Ihr…" as forms of address; "sie" in lower case is "they".
    [GeneratedRegex(@"\b(Sie|Ihnen|Ihre?[mnrs]?)\b")]
    private static partial Regex FormalAddress();
}
