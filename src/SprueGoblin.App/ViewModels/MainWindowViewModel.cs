using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SprueGoblin.App.Resources;
using SprueGoblin.App.Services;

namespace SprueGoblin.App.ViewModels;

/// <summary>The main window: the library, or on the first run a way to choose the model folder.</summary>
public sealed partial class MainWindowViewModel : ObservableObject
{
    private readonly Func<IReadOnlyList<string>, LibraryViewModel>? _createLibrary;
    private readonly IFolderPicker? _folderPicker;
    private readonly Action<IReadOnlyList<string>>? _saveFolders;
    private readonly Func<Action<SettingsResult>, SettingsViewModel>? _createSettings;
    private readonly Func<SettingsResult, IReadOnlyList<string>>? _applySettings;

    /// <param name="createLibrary">Makes the library for the given model folders.</param>
    /// <param name="saveFolders">Stores newly chosen model folders in the settings.</param>
    /// <param name="createSettings">Makes the settings page; the action it gets closes it with the result.</param>
    /// <param name="applySettings">Saves what the settings page returned; gives the model folders now in effect.</param>
    public MainWindowViewModel(
        IReadOnlyList<string> libraryFolders,
        Func<IReadOnlyList<string>, LibraryViewModel>? createLibrary = null,
        IFolderPicker? folderPicker = null,
        Action<IReadOnlyList<string>>? saveFolders = null,
        Func<Action<SettingsResult>, SettingsViewModel>? createSettings = null,
        Func<SettingsResult, IReadOnlyList<string>>? applySettings = null)
    {
        LibraryFolders = libraryFolders;
        _createLibrary = createLibrary;
        _folderPicker = folderPicker;
        _saveFolders = saveFolders;
        _createSettings = createSettings;
        _applySettings = applySettings;
        if (libraryFolders.Count > 0)
        {
            Library = createLibrary?.Invoke(libraryFolders);
        }
    }

    /// <summary>The settings page shown over the window; null while it is closed.</summary>
    [ObservableProperty]
    public partial SettingsViewModel? CurrentSettings { get; set; }

    [RelayCommand]
    private void OpenSettings()
    {
        CurrentSettings = _createSettings?.Invoke(CloseSettings);
    }

    /// <summary>Saves the settings; when the model folders changed, the library starts over with the new ones.</summary>
    private void CloseSettings(SettingsResult result)
    {
        CurrentSettings = null;
        if (_applySettings is null)
        {
            return;
        }

        IReadOnlyList<string> folders = _applySettings(result);
        // The AI server may have been set up, changed or switched off.
        Library?.Queue.SettingsChanged();
        if (folders.SequenceEqual(LibraryFolders))
        {
            return;
        }

        Library?.StopWork();
        LibraryFolders = folders;
        Library = folders.Count > 0 ? _createLibrary?.Invoke(folders) : null;
        Library?.RefreshCommand.Execute(null);
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLibraryFolders), nameof(LibrarySummary))]
    public partial IReadOnlyList<string> LibraryFolders { get; set; }

    [ObservableProperty]
    public partial LibraryViewModel? Library { get; set; }

    public bool HasLibraryFolders => LibraryFolders.Count > 0;

    public string LibrarySummary
    {
        get
        {
            if (LibraryFolders.Count == 0)
            {
                return CommonStrings.NoLibraryFolder;
            }

            string folders = string.Join(", ", LibraryFolders);
            return Texts.ForCount(LibraryFolders.Count, CommonStrings.LibraryFolder, CommonStrings.LibraryFolders, folders);
        }
    }

    /// <summary>Asks for the model folder, saves it, and starts scanning it.</summary>
    [RelayCommand]
    private async Task ChooseLibraryFolderAsync()
    {
        if (_folderPicker is null || await _folderPicker.PickFolderAsync(CommonStrings.ChooseLibraryFolderTitle) is not { } folder)
        {
            return;
        }

        IReadOnlyList<string> folders = [folder];
        _saveFolders?.Invoke(folders);
        LibraryFolders = folders;
        Library = _createLibrary?.Invoke(folders);
        Library?.RefreshCommand.Execute(null);
    }
}
