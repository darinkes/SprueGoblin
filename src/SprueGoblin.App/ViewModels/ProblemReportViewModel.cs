using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SprueGoblin.App.Services;

namespace SprueGoblin.App.ViewModels;

/// <summary>
/// The settings' "Report a problem" card: a new issue on GitHub with the facts about this copy filled in, the way
/// to the log to attach to it, and the switch for a detailed log.
/// </summary>
public sealed partial class ProblemReportViewModel : ObservableObject
{
    private readonly Func<Uri> _newIssueLink;
    private readonly string _logPath;
    private readonly ISystemActions _system;
    private readonly Action<bool>? _setDetailedLog;

    /// <param name="newIssueLink">Made at each click, from the settings as they are saved at that moment.</param>
    /// <param name="logPath">The log file, shown selected in the file manager.</param>
    /// <param name="detailedLog">Whether the log is detailed now.</param>
    /// <param name="setDetailedLog">Switches the detailed log at once and keeps the choice.</param>
    public ProblemReportViewModel(Func<Uri> newIssueLink, string logPath, ISystemActions system, bool detailedLog = false, Action<bool>? setDetailedLog = null)
    {
        _newIssueLink = newIssueLink;
        _logPath = logPath;
        _system = system;
        DetailedLog = detailedLog;

        // Set after the first value, so showing the saved choice doesn't count as switching it.
        _setDetailedLog = setDetailedLog;
    }

    /// <summary>The log also keeps what is sent to the AI and what it answers.</summary>
    [ObservableProperty]
    public partial bool DetailedLog { get; set; }

    partial void OnDetailedLogChanged(bool value)
    {
        _setDetailedLog?.Invoke(value);
    }

    [RelayCommand]
    private void Report()
    {
        _system.OpenWebPage(_newIssueLink().AbsoluteUri);
    }

    [RelayCommand]
    private void OpenLogFolder()
    {
        _system.Reveal(_logPath);
    }
}
