using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SprueGoblin.App.Services;

namespace SprueGoblin.App.ViewModels;

/// <summary>
/// The settings' "Report a problem" card: a new issue on GitHub with the facts about this copy filled in, and the
/// way to the log to attach to it.
/// </summary>
/// <param name="newIssueLink">Made at each click, from the settings as they are saved at that moment.</param>
/// <param name="logPath">The log file, shown selected in the file manager.</param>
public sealed partial class ProblemReportViewModel(Func<Uri> newIssueLink, string logPath, ISystemActions system) : ObservableObject
{
    [RelayCommand]
    private void Report()
    {
        system.OpenWebPage(newIssueLink().AbsoluteUri);
    }

    [RelayCommand]
    private void OpenLogFolder()
    {
        system.Reveal(logPath);
    }
}
