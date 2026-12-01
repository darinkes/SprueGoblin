using SprueGoblin.Core;
using SprueGoblin.Core.Diagnostics;
using SprueGoblin.Core.Platform;

namespace SprueGoblin.Tests.Diagnostics;

public sealed class StartEntryTests
{
    private const string System = "Microsoft Windows 10.0.26300 X64, .NET 10.0.1, language de-DE";

    private static readonly VideoCard s_card = new("RTX Spark 7000", 12L << 30, GpuVendor.Nvidia);

    [Fact]
    public void TheBuiltInAi_IsNamedWithWhetherItIsDownloaded()
    {
        var settings = new AppSettings { UseBuiltInAi = true };

        string entry = StartEntry.Describe("0.1.0", installed: true, System, s_card, settings, builtInAiDownloaded: true, modelFolders: 2);

        Assert.Equal(
            """
            SprueGoblin 0.1.0, installed, on Microsoft Windows 10.0.26300 X64, .NET 10.0.1, language de-DE
            Graphics card: RTX Spark 7000, 12 GB
            AI: built-in, downloaded
            Model folders: 2
            """.ReplaceLineEndings("\n"),
            entry);
    }

    [Fact]
    public void AnOwnServer_IsNamedWithItsAddressAndModel()
    {
        var settings = new AppSettings { AiEndpoint = "http://192.168.1.20:11434", AiModel = "gemma4:12b" };

        string entry = StartEntry.Describe("0.1.0", installed: false, System, card: null, settings, builtInAiDownloaded: false, modelFolders: 1);

        Assert.Contains("SprueGoblin 0.1.0, portable or development build, on ", entry, StringComparison.Ordinal);
        Assert.Contains("Graphics card: none found", entry, StringComparison.Ordinal);
        Assert.Contains("AI: own server http://192.168.1.20:11434, model gemma4:12b", entry, StringComparison.Ordinal);
    }

    [Fact]
    public void WithoutAServerAndModel_ThereIsNoAi()
    {
        var settings = new AppSettings { AiEndpoint = "http://localhost:11434" };

        string entry = StartEntry.Describe("0.1.0", installed: true, System, s_card, settings, builtInAiDownloaded: true, modelFolders: 1);

        Assert.Contains("AI: none set up", entry, StringComparison.Ordinal);
    }
}
