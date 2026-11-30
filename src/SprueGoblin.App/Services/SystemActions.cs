using Avalonia.Controls;
using SprueGoblin.Core.Platform;

namespace SprueGoblin.App.Services;

/// <summary>What the kit page asks of the system, behind an interface so view models stay testable.</summary>
public interface ISystemActions
{
    /// <summary>Opens the files in the slicer; false when no slicer was found or it could not be started.</summary>
    bool OpenInSlicer(IReadOnlyList<string> files);

    void Reveal(string path);

    void OpenWebPage(string url);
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
}
