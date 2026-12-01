using SprueGoblin.Core;
using SprueGoblin.Core.Diagnostics;
using SprueGoblin.Core.Platform;

namespace SprueGoblin.Tests.Diagnostics;

public sealed class ProblemReportTests
{
    private const string System = "Microsoft Windows 10.0.26300 X64, .NET 10.0.1, language de";

    private static readonly VideoCard s_card = new("RTX Spark 7000", 12L << 30, GpuVendor.Nvidia);

    [Fact]
    public void TheLink_OpensTheBugForm_WithTheFactsFilledIn()
    {
        var settings = new AppSettings { UseBuiltInAi = true };

        Uri link = ProblemReport.NewIssueLink("0.1.0", installed: true, System, s_card, settings, builtInAiDownloaded: true);

        Assert.Equal("https://github.com/darinkes/SprueGoblin/issues/new", link.GetLeftPart(UriPartial.Path));
        Assert.Equal(
            new Dictionary<string, string>
            {
                ["template"] = "bug.yml",
                ["version"] = "0.1.0, installed",
                ["system"] = System,
                ["graphics-card"] = "RTX Spark 7000, 12 GB",
                ["ai"] = "built-in, downloaded",
            },
            Query(link));
    }

    [Fact]
    public void AnOwnServer_IsNamedWithoutItsAddress()
    {
        var settings = new AppSettings { AiEndpoint = "http://192.168.1.20:11434", AiModel = "gemma4:12b" };

        Uri link = ProblemReport.NewIssueLink("0.1.0", installed: false, System, card: null, settings, builtInAiDownloaded: false);

        Dictionary<string, string> query = Query(link);
        Assert.Equal("own server, model gemma4:12b", query["ai"]);
        Assert.Equal("none found", query["graphics-card"]);
        Assert.DoesNotContain("192.168", link.AbsoluteUri, StringComparison.Ordinal);
    }

    private static Dictionary<string, string> Query(Uri link)
    {
        return link.Query.TrimStart('?').Split('&')
            .Select(pair => pair.Split('=', 2))
            .ToDictionary(pair => pair[0], pair => Uri.UnescapeDataString(pair[1]));
    }
}
