using SprueGoblin.App.Services;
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
