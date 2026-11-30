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

    /// <param name="createLibrary">Makes the library for the given model folders.</param>
    /// <param name="saveFolders">Stores newly chosen model folders in the settings.</param>
    public MainWindowViewModel(
        IReadOnlyList<string> libraryFolders,
        Func<IReadOnlyList<string>, LibraryViewModel>? createLibrary = null,
        IFolderPicker? folderPicker = null,
        Action<IReadOnlyList<string>>? saveFolders = null)
    {
        LibraryFolders = libraryFolders;
        _createLibrary = createLibrary;
        _folderPicker = folderPicker;
        _saveFolders = saveFolders;
        if (libraryFolders.Count > 0)
        {
            Library = createLibrary?.Invoke(libraryFolders);
        }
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
