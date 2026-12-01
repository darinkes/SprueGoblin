using Avalonia.Controls;
using Avalonia.Input.Platform;
using SprueGoblin.Core.Platform;

namespace SprueGoblin.App.Services;

/// <summary>What the kit page asks of the system, behind an interface so view models stay testable.</summary>
public interface ISystemActions
{
    /// <summary>Opens the files in the slicer; false when no slicer was found or it could not be started.</summary>
    bool OpenInSlicer(IReadOnlyList<string> files);

    void Reveal(string path);

    void OpenWebPage(string url);

    /// <summary>Puts the text on the clipboard, to paste into a problem report.</summary>
    Task CopyTextAsync(string text);
}

public sealed class SystemActions(AppServices services, Func<TopLevel?> topLevel) : ISystemActions
{
    private readonly SystemEnvironment _environment = new();

    public bool OpenInSlicer(IReadOnlyList<string> files)
    {
        SystemCommand? command = SlicerCommands.Open(_environment, services.Settings.SlicerPath, files);
        return command is not null && command.TryStart();
    }

    public void Reveal(string path)
    {
        RevealCommands.Reveal(_environment, path).TryStart();
    }

    /// <summary>Web pages go through Avalonia's launcher, which knows each system's default browser.</summary>
    public void OpenWebPage(string url)
    {
        if (topLevel() is { } top && Uri.TryCreate(url, UriKind.Absolute, out Uri? uri))
        {
            _ = top.Launcher.LaunchUriAsync(uri);
        }
    }

    /// <summary>
    /// The clipboard is the window's, through Avalonia, so it works the same on every system. Flushed, because on
    /// Windows the text was gone once SprueGoblin closed, and a report is often written after that.
    /// </summary>
    public async Task CopyTextAsync(string text)
    {
        if (topLevel()?.Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(text);
            await clipboard.FlushAsync();
        }
    }
}
