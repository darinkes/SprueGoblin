using SprueGoblin.App.Services;
using SprueGoblin.App.ViewModels;
using SprueGoblin.Core;
using SprueGoblin.Core.Platform;

namespace SprueGoblin.Tests;

public sealed class AppServicesTests
{
    [Fact]
    public void EffectiveSources_AreTheSavedOnes()
    {
        using var folder = new TemporaryFolder();
        var paths = new AppPaths(folder.Path);
        SettingsStore.Save(paths.SettingsPath, new AppSettings { Sources = ["/models/cinder"] });

        using var services = new AppServices(paths);

        Assert.Equal(["/models/cinder"], services.EffectiveSources);
    }

    [Fact]
    public void ApplySettings_SavesThemAndForgetsRemovedSources()
    {
        using var folder = new TemporaryFolder();
        var paths = new AppPaths(folder.Combine("data"));
        string cinder = folder.Combine("cinder");
        string devils = folder.Combine("devils");
        SettingsStore.Save(paths.SettingsPath, new AppSettings { Sources = [cinder, devils] });
        using var services = new AppServices(paths);
        services.Catalog.SaveScan(cinder, [], DateTimeOffset.UnixEpoch);
        services.Catalog.SaveScan(devils, [], DateTimeOffset.UnixEpoch);

        IReadOnlyList<string> inEffect = services.ApplySettings(new SettingsResult([devils], "/opt/orca"));

        Assert.Equal([devils], inEffect);
        Assert.Equal([Path.GetFullPath(devils)], services.Catalog.GetRoots());
        AppSettings saved = SettingsStore.Load(paths.SettingsPath);
        Assert.Equal([devils], saved.Sources);
        Assert.Equal("/opt/orca", saved.SlicerPath);
    }

    [Fact]
    public void SessionLibraryFolder_ReplacesTheSavedOnes_WithoutSavingIt()
    {
        using var folder = new TemporaryFolder();
        var paths = new AppPaths(folder.Path);
        SettingsStore.Save(paths.SettingsPath, new AppSettings { Sources = ["/models/cinder"] });

        using var services = new AppServices(paths)
        {
            SessionLibraryFolder = "/models/test",
        };
        services.SaveSettings();

        Assert.Equal(["/models/test"], services.EffectiveSources);
        Assert.Equal(["/models/cinder"], SettingsStore.Load(paths.SettingsPath).Sources);
    }

    [Fact]
    public void ApplySettings_KeepsTheApiKeyInThePasswordStore_NotTheSettingsFile()
    {
        using var folder = new TemporaryFolder();
        var paths = new AppPaths(folder.Path);
        var store = new MemorySecretStore();
        using var services = new AppServices(paths, secrets: store);

        services.ApplySettings(new SettingsResult([], null, "https://router.example.com/api/v1", "vendor/seer-12b", AiApiKey: "sk-secret"));

        Assert.Equal("sk-secret", store.Saved["ai-key:router.example.com"]);
        Assert.DoesNotContain("sk-secret", File.ReadAllText(paths.SettingsPath), StringComparison.Ordinal);

        services.ApplySettings(new SettingsResult([], null, "https://router.example.com/api/v1", "vendor/seer-12b", AiApiKey: null));

        Assert.Empty(store.Saved);
    }

    private sealed class MemorySecretStore : ISecretStore
    {
        public Dictionary<string, string> Saved { get; } = [];

        public string? Read(string name)
        {
            return Saved.TryGetValue(name, out string? secret) ? secret : null;
        }

        public bool Save(string name, string secret)
        {
            Saved[name] = secret;
            return true;
        }

        public void Delete(string name)
        {
            Saved.Remove(name);
        }
    }
}
