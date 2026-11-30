using Avalonia;
using SprueGoblin.App.Services;
using SprueGoblin.Core;

namespace SprueGoblin.Tests;

public sealed class WindowPlacementTests
{
    private static readonly PixelRect[] s_screens = [new(0, 0, 1920, 1040), new(1920, 0, 2560, 1400)];

    [Fact]
    public void WindowOnAScreen_IsReachable()
    {
        Assert.True(WindowPlacementKeeper.IsReachable(new PixelRect(100, 100, 1400, 860), s_screens));
    }

    [Fact]
    public void WindowOnTheSecondScreen_IsReachable()
    {
        Assert.True(WindowPlacementKeeper.IsReachable(new PixelRect(2200, 50, 1400, 860), s_screens));
    }

    [Fact]
    public void WindowOnAnUnpluggedScreen_IsNotReachable()
    {
        Assert.False(WindowPlacementKeeper.IsReachable(new PixelRect(-2000, 100, 1400, 860), s_screens));
    }

    [Fact]
    public void WindowWithItsTitleBarAboveTheScreen_IsNotReachable()
    {
        Assert.False(WindowPlacementKeeper.IsReachable(new PixelRect(100, -500, 1400, 860), s_screens));
    }

    [Fact]
    public void Placement_SurvivesSaveAndLoad()
    {
        using var folder = new TemporaryFolder();
        string path = folder.Combine("settings.json");
        var settings = new AppSettings { MainWindow = new WindowPlacement { X = -1200, Y = 40, Width = 1300.5, Height = 800, IsMaximized = true } };

        SettingsStore.Save(path, settings);
        WindowPlacement loaded = SettingsStore.Load(path).MainWindow!;

        Assert.Equal((-1200, 40, 1300.5, 800.0, true), (loaded.X, loaded.Y, loaded.Width, loaded.Height, loaded.IsMaximized));
    }
}
