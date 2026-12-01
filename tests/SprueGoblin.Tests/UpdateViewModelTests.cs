using SprueGoblin.App.Resources;
using SprueGoblin.App.ViewModels;
using SprueGoblin.Core;
using SprueGoblin.Core.Updates;

namespace SprueGoblin.Tests;

public sealed class UpdateViewModelTests
{
    private readonly AppSettings _settings = new() { UpdateCheckNoticeSeen = true };
    private readonly FakeUpdateService _updates;
    private readonly List<string> _openedPages = [];
    private int _saves;
    private int _shutdowns;
    private bool _isAiWorking;

    public UpdateViewModelTests()
    {
        _updates = new FakeUpdateService(() => _settings.CheckForUpdates);
    }

    [Fact]
    public async Task TheStartupCheck_OffersANewerVersion()
    {
        _updates.NextUpdate = new AvailableUpdate("0.2.0", null);
        UpdateViewModel updates = Create();

        await updates.CheckAtStartupAsync();

        Assert.True(updates.IsUpdateAvailable);
        Assert.Equal(Texts.Format(UpdateStrings.Available, "0.2.0"), updates.AvailableText);
    }

    [Fact]
    public async Task WithTheCheckTurnedOff_GitHubHearsNothing()
    {
        _updates.NextUpdate = new AvailableUpdate("0.2.0", null);
        UpdateViewModel updates = Create();

        updates.CheckAtStartup = false;
        await updates.CheckAtStartupAsync();

        Assert.False(updates.IsUpdateAvailable);
        Assert.Equal(0, _updates.Requests);
        Assert.False(_settings.CheckForUpdates);
        Assert.Equal(1, _saves);
    }

    [Fact]
    public async Task TheStartupCheck_StaysQuietWhenOffline()
    {
        _updates.NextError = new UpdateException("offline");
        UpdateViewModel updates = Create();

        await updates.CheckAtStartupAsync();

        Assert.Null(updates.StatusText);
        Assert.False(updates.IsUpdateAvailable);
    }

    [Fact]
    public async Task CheckingByHand_SaysWhenUpToDate_AndExplainsAFailure()
    {
        UpdateViewModel updates = Create();

        await updates.CheckNowCommand.ExecuteAsync(null);
        Assert.Equal(UpdateStrings.UpToDate, updates.StatusText);
        Assert.False(updates.IsStatusAProblem);

        _updates.NextError = new UpdateException("no network");
        await updates.CheckNowCommand.ExecuteAsync(null);
        Assert.Equal(Texts.Format(UpdateStrings.CheckFailed, "no network"), updates.StatusText);
        Assert.True(updates.IsStatusAProblem);
    }

    [Fact]
    public async Task Agreeing_DownloadsAndThenRestarts()
    {
        _updates.NextUpdate = new AvailableUpdate("0.2.0", null);
        UpdateViewModel updates = Create();
        await updates.CheckAtStartupAsync();

        await updates.DownloadAndRestartCommand.ExecuteAsync(null);

        Assert.Equal([0, 50, 100], _updates.ReportedProgress);
        Assert.Equal("0.2.0", _updates.Prepared?.Version);
        Assert.Equal(1, _shutdowns);
    }

    [Fact]
    public async Task AFailedDownload_SaysSo_AndDoesNotRestart()
    {
        _updates.NextUpdate = new AvailableUpdate("0.2.0", null);
        UpdateViewModel updates = Create();
        await updates.CheckAtStartupAsync();
        _updates.NextError = new UpdateException("broken");

        await updates.DownloadAndRestartCommand.ExecuteAsync(null);

        Assert.Equal(Texts.Format(UpdateStrings.DownloadFailed, "broken"), updates.StatusText);
        Assert.True(updates.IsStatusAProblem);
        Assert.Equal(0, _shutdowns);
    }

    [Fact]
    public async Task Later_HidesTheOffer()
    {
        _updates.NextUpdate = new AvailableUpdate("0.2.0", null);
        UpdateViewModel updates = Create();
        await updates.CheckAtStartupAsync();

        updates.LaterCommand.Execute(null);

        Assert.False(updates.IsUpdateAvailable);
        Assert.Null(_updates.Prepared);
    }

    [Fact]
    public void ACopyThatCannotUpdate_LinksToTheReleasesPage_AndShowsNoNotice()
    {
        _updates.CanUpdate = false;
        _settings.UpdateCheckNoticeSeen = false;
        UpdateViewModel updates = Create();

        updates.OpenReleasesPageCommand.Execute(null);

        Assert.False(updates.IsCheckNoticeShown);
        Assert.Equal([UpdateViewModel.ReleasesPage], _openedPages);
        Assert.EndsWith("/SprueGoblin/releases", UpdateViewModel.ReleasesPage, StringComparison.Ordinal);
    }

    [Fact]
    public void TheAiAtWork_IsMentionedBeforeRestarting()
    {
        UpdateViewModel updates = Create();
        Assert.Null(updates.RestartHint);

        _isAiWorking = true;

        Assert.Equal(UpdateStrings.RestartHint, updates.RestartHint);
    }

    [Fact]
    public async Task TheFirstStart_AsksGitHubOnlyAfterTheNoticeIsAnswered()
    {
        _settings.UpdateCheckNoticeSeen = false;
        _updates.NextUpdate = new AvailableUpdate("0.2.0", null);
        UpdateViewModel updates = Create();

        await updates.CheckAtStartupAsync();
        Assert.True(updates.IsCheckNoticeShown);
        Assert.Equal(0, _updates.Requests);

        await updates.KeepCheckingCommand.ExecuteAsync(null);

        Assert.False(updates.IsCheckNoticeShown);
        Assert.True(updates.IsUpdateAvailable);
        Assert.True(_settings.UpdateCheckNoticeSeen);
    }

    [Fact]
    public async Task TurningChecksOffOnTheNotice_KeepsGitHubOutOfIt()
    {
        _settings.UpdateCheckNoticeSeen = false;
        UpdateViewModel updates = Create();

        updates.TurnOffChecksCommand.Execute(null);
        await updates.CheckAtStartupAsync();

        Assert.False(updates.IsCheckNoticeShown);
        Assert.False(_settings.CheckForUpdates);
        Assert.Equal(0, _updates.Requests);
    }

    private UpdateViewModel Create()
    {
        return new UpdateViewModel(_updates, _settings, () => _saves++, _openedPages.Add, () => _isAiWorking, () => _shutdowns++);
    }

    /// <summary>An update service that never talks to GitHub; the test decides what a check finds.</summary>
    private sealed class FakeUpdateService(Func<bool> isCheckEnabled) : IUpdateService
    {
        public bool CanUpdate { get; set; } = true;

        public string CurrentVersion => "0.1.0";

        public AvailableUpdate? NextUpdate { get; set; }

        /// <summary>Thrown by the next check or download instead of returning.</summary>
        public UpdateException? NextError { get; set; }

        /// <summary>How often GitHub would have been asked.</summary>
        public int Requests { get; private set; }

        public List<int> ReportedProgress { get; } = [];

        public AvailableUpdate? Prepared { get; private set; }

        public Task<AvailableUpdate?> CheckAsync(CancellationToken cancellationToken)
        {
            return isCheckEnabled() ? CheckNowAsync(cancellationToken) : Task.FromResult<AvailableUpdate?>(null);
        }

        public Task<AvailableUpdate?> CheckNowAsync(CancellationToken cancellationToken)
        {
            if (!CanUpdate)
            {
                return Task.FromResult<AvailableUpdate?>(null);
            }

            Requests++;
            ThrowIfError();
            return Task.FromResult(NextUpdate);
        }

        public Task DownloadAsync(AvailableUpdate update, IProgress<int>? progress, CancellationToken cancellationToken)
        {
            Requests++;
            ThrowIfError();
            foreach (int percent in (int[])[0, 50, 100])
            {
                ReportedProgress.Add(percent);
                progress?.Report(percent);
            }

            return Task.CompletedTask;
        }

        public void PrepareRestart(AvailableUpdate update)
        {
            Prepared = update;
        }

        private void ThrowIfError()
        {
            if (NextError is { } error)
            {
                NextError = null;
                throw error;
            }
        }
    }
}
