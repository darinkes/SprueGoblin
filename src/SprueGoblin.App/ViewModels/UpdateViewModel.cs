using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SprueGoblin.App.Resources;
using SprueGoblin.Core;
using SprueGoblin.Core.Updates;

namespace SprueGoblin.App.ViewModels;

/// <summary>
/// Update checks and installing new versions. Nothing is downloaded until the user agrees, and with "check at
/// startup" turned off GitHub is only asked when the user checks by hand, as the privacy page says.
/// </summary>
public sealed partial class UpdateViewModel : ObservableObject
{
    private readonly IUpdateService _updates;
    private readonly AppSettings _settings;
    private readonly Action _saveSettings;
    private readonly Action<string> _openWebPage;
    private readonly Func<bool> _isAiWorking;
    private readonly Action _requestShutdown;

    /// <param name="openWebPage">Opens the releases page for copies that cannot update themselves.</param>
    /// <param name="isAiWorking">Whether the AI queue is describing kits, which the restart interrupts.</param>
    /// <param name="requestShutdown">
    /// Closes the app the normal way, so the AI queue stops and the catalog closes before the update installs.
    /// </param>
    public UpdateViewModel(
        IUpdateService updates,
        AppSettings settings,
        Action saveSettings,
        Action<string> openWebPage,
        Func<bool> isAiWorking,
        Action requestShutdown)
    {
        _updates = updates;
        _settings = settings;
        _saveSettings = saveSettings;
        _openWebPage = openWebPage;
        _isAiWorking = isAiWorking;
        _requestShutdown = requestShutdown;
    }

    /// <summary>The releases page, where copies that cannot update themselves find new versions.</summary>
    public static string ReleasesPage => $"{VelopackUpdateService.RepositoryUrl}/releases";

    /// <summary>
    /// Warns before restarting that the AI queue stops and waits afterwards; null when nothing runs. Read when the
    /// offer shows and again when the user agrees.
    /// </summary>
    public string? RestartHint => _isAiWorking() ? UpdateStrings.RestartHint : null;

    /// <summary>False for the portable zip and development builds; they get a link to the releases page instead.</summary>
    public bool CanUpdate => _updates.CanUpdate;

    public string VersionText => Texts.Format(UpdateStrings.Version, _updates.CurrentVersion);

    public bool CheckAtStartup
    {
        get => _settings.CheckForUpdates;
        set
        {
            if (_settings.CheckForUpdates == value)
            {
                return;
            }

            // Changing it in the settings means the user knows about the check; the notice has done its job.
            _settings.CheckForUpdates = value;
            _settings.UpdateCheckNoticeSeen = true;
            _saveSettings();
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsCheckNoticeShown));
        }
    }

    /// <summary>
    /// First start of an installed copy: tells the user that SprueGoblin asks GitHub for updates, before it does.
    /// Copies that can't update never ask, so they need no notice.
    /// </summary>
    public bool IsCheckNoticeShown => CanUpdate && _settings.CheckForUpdates && !_settings.UpdateCheckNoticeSeen;

    /// <summary>The newer version found by the last check, until installed or put off with "Later".</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsUpdateAvailable), nameof(AvailableText), nameof(RestartHint))]
    [NotifyCanExecuteChangedFor(nameof(DownloadAndRestartCommand))]
    public partial AvailableUpdate? Available { get; private set; }

    public bool IsUpdateAvailable => Available is not null;

    public string AvailableText => Available is null ? "" : Texts.Format(UpdateStrings.Available, Available.Version);

    /// <summary>Download progress from 0 to 1.</summary>
    [ObservableProperty]
    public partial double DownloadProgress { get; private set; }

    /// <summary>Result of a check the user started, or why a download failed; null when there is nothing to say.</summary>
    [ObservableProperty]
    public partial string? StatusText { get; private set; }

    /// <summary>The status says something went wrong, so the view can show it as a problem.</summary>
    [ObservableProperty]
    public partial bool IsStatusAProblem { get; private set; }

    /// <summary>
    /// The quiet check at startup: does nothing when turned off, waits for the answer to the first-start notice,
    /// and never bothers the user with errors.
    /// </summary>
    public async Task CheckAtStartupAsync()
    {
        if (IsCheckNoticeShown)
        {
            return;
        }

        try
        {
            Available = await _updates.CheckAsync(CancellationToken.None);
        }
        catch (UpdateException)
        {
            // Offline or GitHub unavailable: try again on the next start, the user didn't ask for this check.
        }
    }

    [RelayCommand]
    private async Task CheckNowAsync()
    {
        ShowStatus(UpdateStrings.Checking, isProblem: false);
        try
        {
            Available = await _updates.CheckNowAsync(CancellationToken.None);
            ShowStatus(Available is null ? UpdateStrings.UpToDate : null, isProblem: false);
        }
        catch (UpdateException e)
        {
            ShowStatus(Texts.Format(UpdateStrings.CheckFailed, e.Message), isProblem: true);
        }
    }

    [RelayCommand(CanExecute = nameof(IsUpdateAvailable), IncludeCancelCommand = true)]
    private async Task DownloadAndRestartAsync(CancellationToken cancellationToken)
    {
        AvailableUpdate update = Available!;
        ShowStatus(null, isProblem: false);
        DownloadProgress = 0;
        var progress = new Progress<int>(percent => DownloadProgress = percent / 100.0);
        try
        {
            await _updates.DownloadAsync(update, progress, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return;
        }
        catch (UpdateException e)
        {
            ShowStatus(Texts.Format(UpdateStrings.DownloadFailed, e.Message), isProblem: true);
            return;
        }

        try
        {
            // The updater waits for this process to exit, then installs and starts the new version.
            _updates.PrepareRestart(update);
        }
        catch (UpdateException e)
        {
            ShowStatus(Texts.Format(UpdateStrings.InstallFailed, e.Message), isProblem: true);
            return;
        }

        _requestShutdown();
    }

    /// <summary>"OK" on the first-start notice: from now on the startup check runs, starting right away.</summary>
    [RelayCommand]
    private Task KeepCheckingAsync()
    {
        _settings.UpdateCheckNoticeSeen = true;
        _saveSettings();
        OnPropertyChanged(nameof(IsCheckNoticeShown));
        return CheckAtStartupAsync();
    }

    /// <summary>"Turn off" on the first-start notice: GitHub is only asked when the user checks by hand.</summary>
    [RelayCommand]
    private void TurnOffChecks()
    {
        CheckAtStartup = false;
    }

    [RelayCommand]
    private void Later()
    {
        DownloadAndRestartCancelCommand.Execute(null);
        Available = null;
    }

    [RelayCommand]
    private void OpenReleasesPage()
    {
        _openWebPage(ReleasesPage);
    }

    private void ShowStatus(string? text, bool isProblem)
    {
        StatusText = text;
        IsStatusAProblem = isProblem && text is not null;
    }
}
