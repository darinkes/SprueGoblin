using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace SprueGoblin.App.Services;

/// <summary>Lets the user pick folders; none or null when they cancel.</summary>
public interface IFolderPicker
{
    Task<string?> PickFolderAsync(string title);

    Task<IReadOnlyList<string>> PickFoldersAsync(string title);
}

/// <summary>Lets the user pick files; none or null when they cancel.</summary>
public interface IFilePicker
{
    Task<string?> PickFileAsync(string title);

    /// <summary>Several model files (STL, OBJ, 3MF).</summary>
    Task<IReadOnlyList<string>> PickModelFilesAsync(string title);
}

/// <summary>Lets the user pick a text file to read or a place to save one; null when they cancel.</summary>
public interface ITextFilePicker
{
    Task<string?> PickTextFileAsync(string title);

    Task<string?> PickSaveTextFileAsync(string title, string suggestedName);
}

/// <summary>The system's file picker, from the window's storage provider.</summary>
public sealed class FilePicker(Func<TopLevel?> topLevel) : IFilePicker, ITextFilePicker
{
    private static readonly FilePickerFileType s_text = new("Text") { Patterns = ["*.txt"] };

    public async Task<string?> PickTextFileAsync(string title)
    {
        IReadOnlyList<string> files = await PickAsync(title, allowMultiple: false, s_text);
        return files.Count > 0 ? files[0] : null;
    }

    public async Task<string?> PickSaveTextFileAsync(string title, string suggestedName)
    {
        if (topLevel() is not { } top)
        {
            return null;
        }

        IStorageFile? file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = suggestedName,
            DefaultExtension = "txt",
            FileTypeChoices = [s_text],
        });
        return file?.TryGetLocalPath();
    }

    public async Task<string?> PickFileAsync(string title)
    {
        IReadOnlyList<string> files = await PickAsync(title, allowMultiple: false, filter: null);
        return files.Count > 0 ? files[0] : null;
    }

    public Task<IReadOnlyList<string>> PickModelFilesAsync(string title)
    {
        var models = new FilePickerFileType("STL, OBJ, 3MF") { Patterns = ["*.stl", "*.obj", "*.3mf"] };
        return PickAsync(title, allowMultiple: true, models);
    }

    private async Task<IReadOnlyList<string>> PickAsync(string title, bool allowMultiple, FilePickerFileType? filter)
    {
        if (topLevel() is not { } top)
        {
            return [];
        }

        IReadOnlyList<IStorageFile> files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = allowMultiple,
            FileTypeFilter = filter is null ? null : [filter],
        });
        return [.. files.Select(file => file.TryGetLocalPath()).OfType<string>()];
    }
}

/// <summary>The system's folder picker, from the window's storage provider, so it works on every platform.</summary>
public sealed class FolderPicker(Func<TopLevel?> topLevel) : IFolderPicker
{
    public async Task<string?> PickFolderAsync(string title)
    {
        IReadOnlyList<string> folders = await PickAsync(title, allowMultiple: false);
        return folders.Count > 0 ? folders[0] : null;
    }

    public Task<IReadOnlyList<string>> PickFoldersAsync(string title)
    {
        return PickAsync(title, allowMultiple: true);
    }

    private async Task<IReadOnlyList<string>> PickAsync(string title, bool allowMultiple)
    {
        if (topLevel() is not { } top)
        {
            return [];
        }

        IReadOnlyList<IStorageFolder> folders = await top.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = title,
            AllowMultiple = allowMultiple,
        });
        return [.. folders.Select(folder => folder.TryGetLocalPath()).OfType<string>()];
    }
}
