using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace SprueGoblin.App.ViewModels;

/// <summary>
/// The main window: the library, empty until the user adds folders or files, and the settings page over it.
/// </summary>
public sealed partial class MainWindowViewModel : ObservableObject
{
    private readonly Func<IReadOnlyList<string>, LibraryViewModel>? _createLibrary;
    private readonly Func<Action<SettingsResult>, SettingsViewModel>? _createSettings;
    private readonly Func<SettingsResult, IReadOnlyList<string>>? _applySettings;

    /// <param name="sources">The folders and model files the library is made of; empty at first.</param>
    /// <param name="createLibrary">Makes the library for the given sources.</param>
    /// <param name="createSettings">Makes the settings page; the action it gets closes it with the result.</param>
    /// <param name="applySettings">Saves what the settings page returned; gives the sources now in effect.</param>
    public MainWindowViewModel(
        IReadOnlyList<string> sources,
        Func<IReadOnlyList<string>, LibraryViewModel>? createLibrary = null,
        Func<Action<SettingsResult>, SettingsViewModel>? createSettings = null,
        Func<SettingsResult, IReadOnlyList<string>>? applySettings = null)
    {
        _createLibrary = createLibrary;
        _createSettings = createSettings;
        _applySettings = applySettings;
        Library = createLibrary?.Invoke(sources);
    }

    /// <summary>The library, also while it is empty.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLibraryFolders))]
    public partial LibraryViewModel? Library { get; set; }

    /// <summary>The settings page shown over the window; null while it is closed.</summary>
    [ObservableProperty]
    public partial SettingsViewModel? CurrentSettings { get; set; }

    /// <summary>
    /// True: there is no first-run screen any more, the library shows from the start. Only until the window's view
    /// no longer asks.
    /// </summary>
    public bool HasLibraryFolders => Library is not null;

    [RelayCommand]
    private void OpenSettings()
    {
        CurrentSettings = _createSettings?.Invoke(CloseSettings);
    }

    /// <summary>Only until the window's view no longer offers it; adds a folder to the library.</summary>
    [RelayCommand]
    private Task ChooseLibraryFolderAsync()
    {
        return Library?.AddFolderCommand.ExecuteAsync(null) ?? Task.CompletedTask;
    }

    /// <summary>Saves the settings; when the sources changed, the library starts over with the new ones.</summary>
    private void CloseSettings(SettingsResult result)
    {
        CurrentSettings = null;
        if (_applySettings is null)
        {
            return;
        }

        IReadOnlyList<string> before = Library?.Sources ?? [];
        IReadOnlyList<string> sources = _applySettings(result);

        // The AI server may have been set up, changed or switched off.
        Library?.Queue.SettingsChanged();
        if (sources.SequenceEqual(before))
        {
            return;
        }

        Library?.StopWork();
        Library = _createLibrary?.Invoke(sources);
        Library?.RefreshCommand.Execute(null);
    }
}
