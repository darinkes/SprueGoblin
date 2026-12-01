using System.Text;
using SprueGoblin.Core.Platform;
using SprueGoblin.Core.Updates;

namespace SprueGoblin.Core.Diagnostics;

/// <summary>
/// A new issue on GitHub with the facts about this copy already filled in. GitHub fills an issue form's fields from
/// the link's query, by the ids in <c>.github/ISSUE_TEMPLATE/bug.yml</c>. Nothing is sent: the user sees the form
/// in the browser and decides what to post.
/// </summary>
public static class ProblemReport
{
    public static Uri NewIssueLink(string version, bool installed, string system, VideoCard? card, AppSettings settings, bool builtInAiDownloaded)
    {
        (string Name, string Value)[] fields =
        [
            ("template", "bug.yml"),
            ("version", StartEntry.DescribeCopy(version, installed)),
            ("system", system),
            ("graphics-card", StartEntry.DescribeCard(card)),
            ("ai", StartEntry.DescribeAi(settings, builtInAiDownloaded, withAddress: false)),
        ];
        StringBuilder link = new StringBuilder(VelopackUpdateService.RepositoryUrl).Append("/issues/new");
        char separator = '?';
        foreach ((string name, string value) in fields)
        {
            link.Append(separator).Append(name).Append('=').Append(Uri.EscapeDataString(value));
            separator = '&';
        }

        return new Uri(link.ToString());
    }
}
