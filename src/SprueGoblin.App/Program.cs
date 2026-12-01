using Avalonia;
using Velopack;

namespace SprueGoblin.App;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // Must come first: the installer and updater start the app with their own arguments (install, update,
        // uninstall) and expect it to exit again before any window opens.
        VelopackApp.Build().Run();

        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    /// <summary>Also used by the XAML previewer.</summary>
    public static AppBuilder BuildAvaloniaApp()
    {
        return AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
    }
}
