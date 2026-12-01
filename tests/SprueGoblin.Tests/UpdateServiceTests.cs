using SprueGoblin.Core;
using SprueGoblin.Core.Updates;
using Velopack;
using Velopack.Sources;

namespace SprueGoblin.Tests;

public sealed class UpdateServiceTests
{
    [Fact]
    public async Task ACopyNotInstalledWithSetup_NeverAsksGitHub()
    {
        // Test runs are no Velopack installation, like a portable or development copy.
        var source = new RecordingSource();
        var service = new VelopackUpdateService(source, isCheckEnabled: () => true);

        AvailableUpdate? automatic = await service.CheckAsync(CancellationToken.None);
        AvailableUpdate? manual = await service.CheckNowAsync(CancellationToken.None);

        Assert.False(service.CanUpdate);
        Assert.Null(automatic);
        Assert.Null(manual);
        Assert.Equal(0, source.Requests);
    }

    [Fact]
    public async Task ATurnedOffCheck_ReadsTheSetting_AndAsksNobody()
    {
        var source = new RecordingSource();
        int settingReads = 0;
        var service = new VelopackUpdateService(source, isCheckEnabled: () =>
        {
            settingReads++;
            return false;
        });

        AvailableUpdate? update = await service.CheckAsync(CancellationToken.None);

        Assert.Null(update);
        Assert.Equal(1, settingReads);
        Assert.Equal(0, source.Requests);
    }

    [Fact]
    public void Checks_AreOnByDefault_AndTheSettingIsKept()
    {
        using var folder = new TemporaryFolder();
        string path = folder.Combine("settings.json");

        SettingsStore.Save(path, new AppSettings { CheckForUpdates = false, UpdateCheckNoticeSeen = true });
        AppSettings loaded = SettingsStore.Load(path);

        Assert.True(new AppSettings().CheckForUpdates);
        Assert.False(loaded.CheckForUpdates);
        Assert.True(loaded.UpdateCheckNoticeSeen);
    }

    [Fact]
    public void TheVersionOfADevelopmentBuild_IsKnown()
    {
        var service = new VelopackUpdateService(new RecordingSource(), isCheckEnabled: () => true);

        Assert.Matches(@"^\d+\.\d+\.\d+", service.CurrentVersion);
    }

    /// <summary>Counts requests instead of talking to GitHub.</summary>
    private sealed class RecordingSource : IUpdateSource
    {
        public int Requests { get; private set; }

        public Task<VelopackAssetFeed> GetReleaseFeed(Velopack.Logging.IVelopackLogger logger, string? appId, string channel, Guid? stagingId = null, VelopackAsset? latestLocalRelease = null)
        {
            Requests++;
            return Task.FromResult(new VelopackAssetFeed());
        }

        public Task DownloadReleaseEntry(Velopack.Logging.IVelopackLogger logger, VelopackAsset releaseEntry, string localFile, Action<int> progress, CancellationToken cancelToken = default)
        {
            Requests++;
            return Task.CompletedTask;
        }
    }
}
