using SprueGoblin.Core.Catalog;
using SprueGoblin.Core.Scanning;

namespace SprueGoblin.Tests;

/// <summary>
/// Checks against a real model library, run by hand: set SPRUEGOBLIN_LIBRARY to its folder, build, and run
/// <c>tests/SprueGoblin.Tests/bin/Debug/net10.0/SprueGoblin.Tests -class SprueGoblin.Tests.RealLibraryTests
/// -explicit only -showLiveOutput</c>. They only read the library. The numbers go to the test output for
/// comparing with the survey in AGENTS.md.
/// </summary>
public sealed class RealLibraryTests(ITestOutputHelper output)
{
    private static string? LibraryFolder => Environment.GetEnvironmentVariable("SPRUEGOBLIN_LIBRARY");

    [Fact(Explicit = true)]
    public void Classify_EveryFile()
    {
        Assert.NotNull(LibraryFolder);
        Dictionary<string, int> counts = [];
        foreach (string path in Directory.EnumerateFiles(LibraryFolder, "*", SearchOption.AllDirectories))
        {
            string relativePath = Path.GetRelativePath(LibraryFolder, path);
            FileKind kind = FileClassifier.IsJunk(relativePath) ? FileKind.Junk : FileClassifier.Classify(path).Kind;
            string key = $"{Path.GetExtension(path).ToLowerInvariant()} -> {kind}";
            counts[key] = counts.GetValueOrDefault(key) + 1;
        }

        foreach ((string key, int count) in counts.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            output.WriteLine($"{count,6}  {key}");
        }
    }

    [Fact(Explicit = true)]
    public void Analyze_EveryKit()
    {
        Assert.NotNull(LibraryFolder);
        LibraryContents contents = LibraryLayout.Read(LibraryFolder);
        LibraryFile[] looseFiles = [.. contents.LooseFiles.Select(Describe)];
        KitLocation[] locations = [.. contents.KitFolders, .. LibraryLayout.LooseKits(looseFiles)];

        foreach (KitLocation location in locations)
        {
            LibraryFile[] files = [.. location.Files.Where(path => !FileClassifier.IsJunk(path)).Select(Describe)];
            Kit kit = KitAnalyzer.Analyze(LibraryFolder, location, files);
            int linkedPictures = kit.Pictures.Count(picture => picture.PictureOf is not null && picture.IsBestPicture);
            int kitPictures = kit.Pictures.Count(picture => picture.PictureOf is null && picture.IsBestPicture);
            string roles = string.Join(" ", kit.Parts.GroupBy(part => part.Role).Select(group => $"{group.Key}:{group.Count()}"));
            string support = string.Join(" ", kit.Parts.GroupBy(part => part.Support).Select(group => $"{group.Key}:{group.Count()}"));
            output.WriteLine(
                $"{kit.Title} | {kit.Source.Site} | {kit.Source.Creator} | {kit.Source.License} | {kit.Source.PublishedOn}{kit.DownloadedOn} | "
                + $"parts {kit.Parts.Count} | part pictures {linkedPictures} | kit pictures {kitPictures} | attachments {kit.Attachments.Count} | {roles} | {support}");
        }

        output.WriteLine($"{locations.Length} kits");
    }

    [Fact(Explicit = true)]
    public async Task Scan_TwiceAndSearch()
    {
        Assert.NotNull(LibraryFolder);
        using var data = new TemporaryFolder();
        using var catalog = new CatalogDatabase(data.Combine("catalog.db"));
        var scanner = new LibraryScanner(catalog);

        ScanReport first = await scanner.ScanAsync(LibraryFolder, progress: null, CancellationToken.None);
        ScanReport second = await scanner.ScanAsync(LibraryFolder, progress: null, CancellationToken.None);

        output.WriteLine($"first:  {first}");
        output.WriteLine($"second: {second}");
        foreach (IReadOnlyList<DuplicateFile> group in catalog.GetDuplicateGroups())
        {
            output.WriteLine($"duplicate ({group[0].Size / 1024} KB): {string.Join("  =  ", group.Select(file => file.RelativePath))}");
        }

        foreach (string query in new[] { "brass behemoth", "MakerMoss", "MakerSun", "backpack", "nettle", "pik gob", "jakhal" })
        {
            string titles = string.Join(", ", catalog.Search(query).Select(kit => kit.Title));
            output.WriteLine($"search \"{query}\": {titles}");
        }
    }

    private static LibraryFile Describe(string relativePath)
    {
        string path = Path.Combine(LibraryFolder!, relativePath);
        var info = new FileInfo(path);
        FileClassification classification = FileClassifier.Classify(path);
        return new LibraryFile(relativePath, info.Length, info.LastWriteTimeUtc, classification.Kind, classification.TriangleCount, Fingerprint: "");
    }
}
