using CommunityToolkit.Mvvm.ComponentModel;
using SprueGoblin.App.Resources;

namespace SprueGoblin.App.ViewModels;

/// <summary>The main window. For now it only says which model folders are in effect; the library comes next.</summary>
public sealed class MainWindowViewModel : ObservableObject
{
    public MainWindowViewModel(IReadOnlyList<string> libraryFolders)
    {
        LibraryFolders = libraryFolders;
    }

    public IReadOnlyList<string> LibraryFolders { get; }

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
