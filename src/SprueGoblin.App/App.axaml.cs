using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using SprueGoblin.App.Services;
using SprueGoblin.App.ViewModels;
using SprueGoblin.App.Views;
using SprueGoblin.Core;
using SprueGoblin.Meshes;

namespace SprueGoblin.App;

public partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    /// <summary>Composition root: creates the services and view models and wires them together.</summary>
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            string[] args = desktop.Args ?? [];
            string? dataDirectory = GetArgument(args, "--data");
            AppPaths paths = dataDirectory is null ? AppPaths.Default : new AppPaths(dataDirectory);

            var services = new AppServices(paths)
            {
                SessionLibraryFolder = GetArgument(args, "--folder"),
            };

            var window = new MainWindow();
            IReadOnlyList<string> folders = services.EffectiveLibraryFolders;
            LibraryViewModel? library = null;
            if (folders.Count > 0)
            {
                var previewWorker = new PreviewWorker(services.Catalog, services.Previews);
                var covers = new CoverLoader(services.Previews, new AvaloniaUiDispatcher());
                var images = new ImageLoader();
                var system = new SystemActions(services, () => window);
                library = new LibraryViewModel(services.Catalog, folders, previewWorker, covers, (kitId, close) =>
                    new KitPageViewModel(services.Catalog, kitId, services.Previews, images, system, close));
            }

            window.DataContext = new MainWindowViewModel(folders, library);

            // Scanning starts once the window shows, so the kits the catalog already knows appear at once.
            window.Opened += (_, _) => library?.RefreshCommand.Execute(null);
            desktop.MainWindow = window;
            desktop.Exit += (_, _) =>
            {
                library?.RefreshCancelCommand.Execute(null);
                services.Dispose();
            };
        }

        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>
    /// Reads "--folder &lt;path&gt;" (model folder) or "--data &lt;path&gt;" (app data instead of the system's
    /// app data folder) from the command line. Both are for testing without touching the user's own
    /// library or settings.
    /// </summary>
    private static string? GetArgument(string[] args, string name)
    {
        int index = Array.IndexOf(args, name);
        bool hasValue = index >= 0 && index + 1 < args.Length;
        return hasValue ? args[index + 1] : null;
    }
}
