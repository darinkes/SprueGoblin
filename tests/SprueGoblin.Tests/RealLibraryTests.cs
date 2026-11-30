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
}
