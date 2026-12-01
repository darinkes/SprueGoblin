using SprueGoblin.App.Services;
using SprueGoblin.App.ViewModels;

namespace SprueGoblin.Tests;

public sealed class ProblemReportViewModelTests
{
    private static readonly Uri s_issue = new("https://github.com/darinkes/SprueGoblin/issues/new?template=bug.yml");

    [Fact]
    public void Report_OpensTheNewIssueInTheBrowser()
    {
        var system = new RecordingSystem();
        int asked = 0;
        var viewModel = new ProblemReportViewModel(() => { asked++; return s_issue; }, "/data/logs/SprueGoblin.log", system);

        viewModel.ReportCommand.Execute(null);

        Assert.Equal([s_issue.AbsoluteUri], system.Opened);
        Assert.Equal(1, asked);
    }

    [Fact]
    public void TheLink_IsMadeWhenTheButtonIsClicked_SoItShowsTheSettingsOfThatMoment()
    {
        int asked = 0;

        _ = new ProblemReportViewModel(() => { asked++; return s_issue; }, "/data/logs/SprueGoblin.log", new RecordingSystem());

        Assert.Equal(0, asked);
    }

    [Fact]
    public void OpenLogFolder_ShowsTheLogInTheFileManager()
    {
        var system = new RecordingSystem();
        var viewModel = new ProblemReportViewModel(() => s_issue, "/data/logs/SprueGoblin.log", system);

        viewModel.OpenLogFolderCommand.Execute(null);

        Assert.Equal(["/data/logs/SprueGoblin.log"], system.Revealed);
    }

    [Fact]
    public void TheDetailedLog_StartsAsSaved_AndASwitchIsPassedOn()
    {
        List<bool> switched = [];
        var viewModel = new ProblemReportViewModel(() => s_issue, "/data/logs/SprueGoblin.log", new RecordingSystem(), detailedLog: true, switched.Add);

        Assert.True(viewModel.DetailedLog);
        Assert.Empty(switched);

        viewModel.DetailedLog = false;

        Assert.Equal([false], switched);
    }

    private sealed class RecordingSystem : ISystemActions
    {
        public List<string> Opened { get; } = [];

        public List<string> Revealed { get; } = [];

        public bool OpenInSlicer(IReadOnlyList<string> files)
        {
            return false;
        }

        public void Reveal(string path)
        {
            Revealed.Add(path);
        }

        public void OpenWebPage(string url)
        {
            Opened.Add(url);
        }

        public Task CopyTextAsync(string text)
        {
            return Task.CompletedTask;
        }
    }
}
