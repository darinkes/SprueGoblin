using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SprueGoblin.App.Resources;
using SprueGoblin.App.Services;

namespace SprueGoblin.App.ViewModels;

/// <summary>
/// Settings › AI › built-in: whether this computer can run it, the download with its progress, and taking it away
/// again. The download belongs to the app and goes on when the page closes.
/// </summary>
public sealed partial class BuiltInAiViewModel : ObservableObject, IDisposable
{
    private readonly BuiltInAiService _service;
    private readonly IConfirmDialog? _confirm;

    public BuiltInAiViewModel(BuiltInAiService service, IConfirmDialog? confirm)
    {
        _service = service;
        _confirm = confirm;
        _service.Changed += OnChanged;
    }

    public bool IsAvailable => _service.IsAvailable;

    /// <summary>"NVIDIA GeForce RTX 2080 Ti · 11 GB", or that no card was found.</summary>
    public string CardText => _service.Card is { } card
        ? Texts.Format(SettingsStrings.BuiltInCard, card.Name, card.MemoryGigabytes)
        : SettingsStrings.BuiltInNoCard;

    /// <summary>The card has less memory than the model needs to run on it alone.</summary>
    public bool IsCardSmall => _service.Card is not { } card || card.MemoryGigabytes < BuiltInAiService.RecommendedVideoMemoryGigabytes;

    public string? CardWarning => IsAvailable && IsCardSmall
        ? Texts.Format(SettingsStrings.BuiltInCardSmall, BuiltInAiService.RecommendedVideoMemoryGigabytes)
        : null;

    /// <summary>"Download: 8.0 GB" before; the note on systems without a pinned build.</summary>
    public string SizeText => IsAvailable
        ? Texts.Format(SettingsStrings.BuiltInSize, Gigabytes(_service.DownloadSize))
        : SettingsStrings.BuiltInNotHere;

    public bool IsInstalled => _service.IsInstalled;

    public bool IsInstalling => _service.IsInstalling;

    public bool CanDownload => IsAvailable && !IsInstalled && !IsInstalling;

    /// <summary>From 0 to 1 while downloading.</summary>
    public double Progress => _service.Progress is { BytesTotal: > 0 } progress ? (double)progress.BytesDone / progress.BytesTotal : 0;

    /// <summary>"2.1 of 8.0 GB · gemma-4-12B-it-Q4_0.gguf".</summary>
    public string? ProgressText => IsInstalling && _service.Progress is { } progress
        ? Texts.Format(SettingsStrings.BuiltInProgress, Gigabytes(progress.BytesDone), Gigabytes(progress.BytesTotal), progress.File ?? "")
        : null;

    public string? Problem => _service.Problem;

    /// <summary>Whose model it is and under which license, shown before the download.</summary>
    public string LicenseText => SettingsStrings.BuiltInLicense;

    public void Dispose()
    {
        _service.Changed -= OnChanged;
    }

    [RelayCommand(CanExecute = nameof(CanDownload))]
    private void Download()
    {
        _service.StartInstalling();
    }

    [RelayCommand(CanExecute = nameof(IsInstalling))]
    private void Cancel()
    {
        _service.CancelInstalling();
    }

    [RelayCommand(CanExecute = nameof(IsInstalled))]
    private async Task RemoveAsync()
    {
        if (_confirm is not null
            && !await _confirm.ConfirmAsync(SettingsStrings.BuiltInRemoveTitle, Texts.Format(SettingsStrings.BuiltInRemoveMessage, Gigabytes(_service.DownloadSize)),
                SettingsStrings.BuiltInRemove, isDestructive: true))
        {
            return;
        }

        await _service.RemoveAsync();
    }

    private static double Gigabytes(long bytes)
    {
        return Math.Round(bytes / 1e9, 1);
    }

    private void OnChanged()
    {
        OnPropertyChanged(nameof(IsInstalled));
        OnPropertyChanged(nameof(IsInstalling));
        OnPropertyChanged(nameof(CanDownload));
        OnPropertyChanged(nameof(Progress));
        OnPropertyChanged(nameof(ProgressText));
        OnPropertyChanged(nameof(Problem));
        DownloadCommand.NotifyCanExecuteChanged();
        CancelCommand.NotifyCanExecuteChanged();
        RemoveCommand.NotifyCanExecuteChanged();
    }
}
