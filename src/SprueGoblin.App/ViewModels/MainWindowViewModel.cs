using CommunityToolkit.Mvvm.ComponentModel;
using SprueGoblin.App.Resources;

namespace SprueGoblin.App.ViewModels;

/// <summary>The main window: the library, or a note when no model folder has been chosen yet.</summary>
public sealed class MainWindowViewModel : ObservableObject
{
    public MainWindowViewModel(IReadOnlyList<string> libraryFolders, LibraryViewModel? library = null)
    {
        LibraryFolders = libraryFolders;
        Library = library;
    }

    public IReadOnlyList<string> LibraryFolders { get; }

    public LibraryViewModel? Library { get; }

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
}
