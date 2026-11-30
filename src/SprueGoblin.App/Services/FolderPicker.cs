using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace SprueGoblin.App.Services;

/// <summary>Lets the user pick a folder; null when they cancel.</summary>
public interface IFolderPicker
{
    Task<string?> PickFolderAsync(string title);
}

/// <summary>Lets the user pick a file; null when they cancel.</summary>
public interface IFilePicker
{
    Task<string?> PickFileAsync(string title);
}

/// <summary>The system's file picker, from the window's storage provider.</summary>
public sealed class FilePicker(Func<TopLevel?> topLevel) : IFilePicker
{
    public async Task<string?> PickFileAsync(string title)
    {
        if (topLevel() is not { } top)
        {
            return null;
        }

        IReadOnlyList<IStorageFile> files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
        });
        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }
}

/// <summary>The system's folder picker, from the window's storage provider, so it works on every platform.</summary>
public sealed class FolderPicker(Func<TopLevel?> topLevel) : IFolderPicker
{
    public async Task<string?> PickFolderAsync(string title)
    {
        if (topLevel() is not { } top)
        {
            return null;
        }

        IReadOnlyList<IStorageFolder> folders = await top.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
        });
        return folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
    }
}
