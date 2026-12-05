using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using SprueGoblin.App.Services;
using SprueGoblin.App.ViewModels;
using SprueGoblin.App.Views;
using SprueGoblin.Core;
using SprueGoblin.Core.Diagnostics;
using SprueGoblin.Core.Platform;
using SprueGoblin.Core.Updates;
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
            var log = new FileAppLog(paths.DataDirectory);
            CrashLog.Install(log);

            // Every view model and view reads its texts when it is created, so the language is set before any
            // of them exists; the settings file is read once just for it.
            string? savedLanguage = SettingsStore.Load(paths.SettingsPath).Language;
            UiLanguage.Apply(UiLanguage.Resolve(savedLanguage, UiLanguage.SystemLanguage));

            var services = new AppServices(paths, log, SecretStores.ForThisSystem())
            {
                SessionLibraryFolder = GetArgument(args, "--folder"),
            };
            var updateService = new VelopackUpdateService(() => services.Settings.CheckForUpdates);
            log.Detailed = services.Settings.DetailedLog;
            log.Info("Start", StartEntry.Describe(
                updateService.CurrentVersion,
                updateService.CanUpdate,
                StartEntry.CurrentSystem(),
                services.BuiltInAi.Card,
                services.Settings,
                services.BuiltInAi.IsInstalled,
                services.EffectiveSources.Count));
            if (log.Detailed)
            {
                log.Info("Log", "Detailed: the AI's questions and replies are logged too");
            }

            void SetDetailedLog(bool detailed)
            {
                services.Settings.DetailedLog = detailed;
                services.SaveSettings();
                log.Detailed = detailed;
                log.Info("Log", detailed ? "Detailed log switched on" : "Detailed log switched off");
            }

            var window = new MainWindow();
            var placement = new WindowPlacementKeeper(window);
            placement.Restore(services.Settings.MainWindow);
            var previewWorker = new PreviewWorker(services.Catalog, services.Previews);
            var covers = new CoverLoader(services.Previews, new AvaloniaUiDispatcher());
            var images = new ImageLoader();
            var system = new SystemActions(services, () => window);
            var folderPicker = new FolderPicker(() => window);
            var filePicker = new FilePicker(() => window);

            // Only a copy installed with Setup asks GitHub, and only once the user has seen the notice about it.
            var updates = new UpdateViewModel(
                updateService,
                services.Settings,
                services.SaveSettings,
                system.OpenWebPage,
                () => services.Queue.IsRunning,
                () => window.Close());
            LibraryViewModel CreateLibrary(IReadOnlyList<string> sources)
            {
                return new LibraryViewModel(
                    services.Catalog,
                    sources,
                    previewWorker,
                    covers,
                    (kitId, close, queue) => new KitPageViewModel(services.Catalog, kitId, services.Previews, images, system, close, queue, services.LoadAnswerGuide, previewWorker, services.Paths.ArchiveCacheDirectory),
                    services.CreateEnrichmentRunner,
                    services.Queue,
                    system,
                    services.Settings,
                    services.SaveSources,
                    folderPicker,
                    filePicker)
                {
                    AnswerGuide = services.LoadAnswerGuide,
                    Updates = updates,
                    Log = log,
                };
            }

            // A new language needs a restart: closing goes through the usual clean-up first, and the new instance
            // starts once the catalog is closed (see Exit below).
            bool restartRequested = false;
            void Restart()
            {
                restartRequested = true;
                window.Close();
            }

            SettingsViewModel CreateSettings(Action<SettingsResult> close)
            {
                string? defaultSlicer = SlicerCommands.DefaultLocation(new SystemEnvironment());
                return new SettingsViewModel(
                    services.Settings,
                    folderPicker,
                    filePicker,
                    defaultSlicer,
                    services.SessionLibraryFolder,
                    close,
                    UiLanguage.SystemLanguage,
                    UiLanguage.Current,
                    Restart,
                    services.Catalog,
                    new ConfirmDialog(() => window),
                    services.AiProbe,
                    services.BuiltInAi,
                    services.Secrets)
                {
                    AnswerGuide = new AnswerGuideViewModel(services.Paths.AnswerGuidePath, services.Catalog, filePicker),
                    Updates = updates,
                    ProblemReport = new ProblemReportViewModel(NewIssueLink, log.Path, system, log.Detailed, SetDetailedLog),
                };
            }

            Uri NewIssueLink()
            {
                return ProblemReport.NewIssueLink(
                    updateService.CurrentVersion,
                    updateService.CanUpdate,
                    StartEntry.CurrentSystem(),
                    services.BuiltInAi.Card,
                    services.Settings,
                    services.BuiltInAi.IsInstalled);
            }

            var viewModel = new MainWindowViewModel(services.EffectiveSources, CreateLibrary, CreateSettings, services.ApplySettings);
            window.DataContext = viewModel;

            // A download of the built-in AI may end after the settings closed: the queue then has an AI to ask.
            services.BuiltInAi.Changed += () =>
            {
                if (!services.BuiltInAi.IsInstalling)
                {
                    viewModel.Library?.Queue.SettingsChanged();
                }
            };

            // Scanning starts once the window shows, so the kits the catalog already knows appear at once.
            window.Opened += (_, _) =>
            {
                viewModel.Library?.RefreshCommand.Execute(null);
                _ = updates.CheckAtStartupAsync();
            };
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

                // A start without this line after it ended in a crash, a hang or the task manager.
                log.Info("Exit", restartRequested ? "Closed to restart" : "Closed");
                if (restartRequested && Environment.ProcessPath is { } executable)
                {
                    Process.Start(new ProcessStartInfo(executable, args) { UseShellExecute = false });
                }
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
