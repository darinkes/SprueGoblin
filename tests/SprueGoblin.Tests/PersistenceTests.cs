using SprueGoblin.Core;

namespace SprueGoblin.Tests;

public sealed class PersistenceTests
{
    [Fact]
    public void AppPaths_CreatesItsFolders()
    {
        using var folder = new TemporaryFolder();
        string dataDirectory = folder.Combine("data");

        var paths = new AppPaths(dataDirectory);

        Assert.True(Directory.Exists(paths.DataDirectory));
        Assert.True(Directory.Exists(paths.ThumbnailDirectory));
        Assert.StartsWith(dataDirectory, paths.DatabasePath);
        Assert.StartsWith(dataDirectory, paths.SettingsPath);
    }

    [Fact]
    public void Settings_WithoutFile_AreDefaults()
    {
        using var folder = new TemporaryFolder();

        AppSettings settings = SettingsStore.Load(folder.Combine("settings.json"));

        Assert.Empty(settings.LibraryFolders);
    }

    [Fact]
    public void Settings_SurviveSaveAndLoad()
    {
        using var folder = new TemporaryFolder();
        string path = folder.Combine("settings.json");
        var settings = new AppSettings
        {
            LibraryFolders = ["/models/cinder", @"D:\Minis\Dusk Guard"],
        };

        SettingsStore.Save(path, settings);
        AppSettings loaded = SettingsStore.Load(path);

        Assert.Equal(settings.LibraryFolders, loaded.LibraryFolders);
    }

    [Fact]
    public void Settings_SaveLeavesNoTemporaryFile()
    {
        using var folder = new TemporaryFolder();
        string path = folder.Combine("settings.json");

        SettingsStore.Save(path, new AppSettings());

        Assert.Equal([path], Directory.GetFiles(folder.Path));
    }

    [Fact]
    public void Settings_FromBrokenFile_AreDefaults()
    {
        using var folder = new TemporaryFolder();
        string path = folder.Combine("settings.json");
        File.WriteAllText(path, "{ this is not JSON");

        AppSettings settings = SettingsStore.Load(path);

        Assert.Empty(settings.LibraryFolders);
    }
}
