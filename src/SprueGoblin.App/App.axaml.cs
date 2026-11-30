using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using SprueGoblin.App.Services;
using SprueGoblin.App.ViewModels;
using SprueGoblin.App.Views;
using SprueGoblin.Core;
using SprueGoblin.Core.Platform;
using SprueGoblin.Meshes;

namespace SprueGoblin.App;

public partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);

        // The native title bar would take the Windows accent colour; every window gets the app's instead.
        Window.WindowOpenedEvent.AddClassHandler<Window>((window, _) => WindowCaption.ApplyBrandColors(window));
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
            var placement = new WindowPlacementKeeper(window);
            placement.Restore(services.Settings.MainWindow);
            var previewWorker = new PreviewWorker(services.Catalog, services.Previews);
            var covers = new CoverLoader(services.Previews, new AvaloniaUiDispatcher());
            var images = new ImageLoader();
            var system = new SystemActions(services, () => window);
            LibraryViewModel CreateLibrary(IReadOnlyList<string> folders)
            {
                return new LibraryViewModel(
                    services.Catalog,
                    folders,
                    previewWorker,
                    covers,
                    (kitId, close) => new KitPageViewModel(services.Catalog, kitId, services.Previews, images, system, close, services.CreateEnrichmentRunner()),
                    services.CreateEnrichmentRunner,
                    services.Queue,
                    system,
                    services.Settings);
            }

            void SaveFolders(IReadOnlyList<string> folders)
            {
                services.Settings.LibraryFolders = [.. folders];
                services.SaveSettings();
            }

            var folderPicker = new FolderPicker(() => window);
            SettingsViewModel CreateSettings(Action<SettingsResult> close)
            {
                bool slicerFound = SlicerCommands.Open(new SystemEnvironment(), slicerPath: null, []) is not null;
                return new SettingsViewModel(services.Settings, folderPicker, new FilePicker(() => window), slicerFound, services.SessionLibraryFolder, close);
            }

            var viewModel = new MainWindowViewModel(
                services.EffectiveLibraryFolders, CreateLibrary, folderPicker, SaveFolders, CreateSettings, services.ApplySettings);
            window.DataContext = viewModel;

            // Scanning starts once the window shows, so the kits the catalog already knows appear at once.
            window.Opened += (_, _) => viewModel.Library?.RefreshCommand.Execute(null);
            window.Closing += async (_, e) =>
            {
                // A scan, render or AI run still going would use the catalog after it is closed: stop them, wait
                // for them, then close for real.
                List<Task> running = [.. viewModel.Library?.RunningWork() ?? []];
                if (services.Queue.IsRunning)
                {
                    running.Add(services.Queue.Idle);
                }

                if (running.Count > 0)
                {
                    e.Cancel = true;
                    viewModel.Library?.StopWork();
                    _ = services.Queue.StopAsync();
                    await Task.WhenAll(running.Select(task => Task.WhenAny(task)));
                    window.Close();
                }
            };
            desktop.MainWindow = window;
            desktop.Exit += (_, _) =>
            {
                services.Settings.MainWindow = placement.Current;
                services.SaveSettings();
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
