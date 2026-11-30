using SprueGoblin.App.Services;
using SprueGoblin.App.ViewModels;
using SprueGoblin.Core;

namespace SprueGoblin.Tests;

public sealed class AppServicesTests
{
    [Fact]
    public void EffectiveLibraryFolders_AreTheSavedOnes()
    {
        using var folder = new TemporaryFolder();
        var paths = new AppPaths(folder.Path);
        SettingsStore.Save(paths.SettingsPath, new AppSettings { LibraryFolders = ["/models/cinder"] });

        using var services = new AppServices(paths);

        Assert.Equal(["/models/cinder"], services.EffectiveLibraryFolders);
    }

    [Fact]
    public void ApplySettings_SavesThemAndForgetsRemovedFolders()
    {
        using var folder = new TemporaryFolder();
        var paths = new AppPaths(folder.Combine("data"));
        string cinder = folder.Combine("cinder");
        string devils = folder.Combine("devils");
        SettingsStore.Save(paths.SettingsPath, new AppSettings { LibraryFolders = [cinder, devils] });
        using var services = new AppServices(paths);
        services.Catalog.SaveScan(cinder, [], DateTimeOffset.UnixEpoch);
        services.Catalog.SaveScan(devils, [], DateTimeOffset.UnixEpoch);

        IReadOnlyList<string> inEffect = services.ApplySettings(new SettingsResult([devils], "/opt/orca"));

        Assert.Equal([devils], inEffect);
        Assert.Equal([Path.GetFullPath(devils)], services.Catalog.GetRoots());
        AppSettings saved = SettingsStore.Load(paths.SettingsPath);
        Assert.Equal([devils], saved.LibraryFolders);
        Assert.Equal("/opt/orca", saved.SlicerPath);
    }

    [Fact]
    public void SessionLibraryFolder_ReplacesTheSavedOnes_WithoutSavingIt()
    {
        using var folder = new TemporaryFolder();
        var paths = new AppPaths(folder.Path);
        SettingsStore.Save(paths.SettingsPath, new AppSettings { LibraryFolders = ["/models/cinder"] });

        using var services = new AppServices(paths)
        {
            SessionLibraryFolder = "/models/test",
        };
        services.SaveSettings();

        Assert.Equal(["/models/test"], services.EffectiveLibraryFolders);
        Assert.Equal(["/models/cinder"], SettingsStore.Load(paths.SettingsPath).LibraryFolders);
    }
}
