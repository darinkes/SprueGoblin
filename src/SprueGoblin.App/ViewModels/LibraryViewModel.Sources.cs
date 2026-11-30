using CommunityToolkit.Mvvm.Input;
using SprueGoblin.App.Resources;
using SprueGoblin.Core.Scanning;

namespace SprueGoblin.App.ViewModels;

/// <summary>
/// What the library is made of: folders and model files the user added by dropping them or with the Add buttons.
/// They are read where they lie; nothing is copied or moved.
/// </summary>
public sealed partial class LibraryViewModel
{
    /// <summary>The folders and model files the library is made of.</summary>
    public IReadOnlyList<string> Sources => _sources;

    /// <summary>Nothing was added yet: the view invites the user to drop folders or files.</summary>
    public bool IsLibraryEmpty => _sources.Count == 0;

    /// <summary>Whether anything among dragged items could be added: a folder, or a model file. Cheap, for dragging.</summary>
    public static bool CanAdd(IReadOnlyList<string> paths)
    {
        return paths.Any(LibrarySources.CanAdd);
    }

    /// <summary>
    /// Adds folders and model files and scans them; the status line tells what came of it. What a source already
    /// holds is left out, and a new folder takes the place of sources inside it. Other items are skipped.
    /// </summary>
    public async Task AddSourcesAsync(IReadOnlyList<string> paths)
    {
        string[] accepted = [.. paths.Where(LibrarySources.CanAdd).Select(Path.GetFullPath)];
        int skipped = paths.Count - accepted.Length;
        string[] added = [.. accepted.Distinct().Where(path => !_sources.Any(source => LibrarySources.IsInside(path, source)))];
        if (added.Length == 0)
        {
            Status = skipped > 0 ? Texts.ForCount(skipped, LibraryStrings.SkippedOneItem, LibraryStrings.SkippedItems) : LibraryStrings.AlreadyInLibrary;
            return;
        }

        _sources.RemoveAll(source => added.Any(path => LibrarySources.IsInside(source, path)));
        _sources.AddRange(added);
        _saveSources?.Invoke([.. _sources]);
        OnPropertyChanged(nameof(Sources));
        OnPropertyChanged(nameof(IsLibraryEmpty));

        int kitsBefore = _catalog.Search(new Core.Catalog.KitQuery()).Count;
        await RescanAsync();
        int kitsAdded = _catalog.Search(new Core.Catalog.KitQuery()).Count - kitsBefore;
        string result = Texts.ForCount(kitsAdded, LibraryStrings.AddedOneKit, LibraryStrings.AddedKits);
        Status = skipped == 0 ? result : $"{result} {Texts.ForCount(skipped, LibraryStrings.SkippedOneItem, LibraryStrings.SkippedItems)}";
    }

    [RelayCommand]
    private async Task AddFolderAsync()
    {
        if (_folderPicker is not null)
        {
            await AddPickedAsync(await _folderPicker.PickFoldersAsync(SettingsStrings.AddFolderTitle));
        }
    }

    [RelayCommand]
    private async Task AddFilesAsync()
    {
        if (_filePicker is not null)
        {
            await AddPickedAsync(await _filePicker.PickModelFilesAsync(SettingsStrings.AddFilesTitle));
        }
    }

    private async Task AddPickedAsync(IReadOnlyList<string> paths)
    {
        if (paths.Count > 0)
        {
            await AddSourcesAsync(paths);
        }
    }

    /// <summary>A scan that runs is stopped and started anew, so it sees the new sources.</summary>
    private async Task RescanAsync()
    {
        if (RefreshCommand.ExecutionTask is { IsCompleted: false } running)
        {
            RefreshCancelCommand.Execute(null);
            await Task.WhenAny(running);
        }

        await RefreshCommand.ExecuteAsync(null);
    }
}
