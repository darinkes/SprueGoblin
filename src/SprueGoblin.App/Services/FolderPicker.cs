using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace SprueGoblin.App.Services;

/// <summary>Lets the user pick a folder; null when they cancel.</summary>
public interface IFolderPicker
{
    Task<string?> PickFolderAsync(string title);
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
