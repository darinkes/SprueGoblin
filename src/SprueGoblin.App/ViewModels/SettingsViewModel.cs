using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SprueGoblin.App.Resources;
using SprueGoblin.App.Services;
using SprueGoblin.Core;
using SprueGoblin.Enrichment;

namespace SprueGoblin.App.ViewModels;

/// <summary>What the settings page hands back when it closes.</summary>
/// <param name="SlicerPath">The chosen slicer; null for Bambu Studio where it is usually installed.</param>
/// <param name="AiEndpoint">The AI server's address as typed, trimmed; null for none.</param>
/// <param name="AiModel">The model on that server, trimmed; null for none.</param>
/// <param name="Language">The language of the user interface ("en", "de"); null follows the system.</param>
public sealed record SettingsResult(
    IReadOnlyList<string> LibraryFolders,
    string? SlicerPath,
    string? AiEndpoint = null,
    string? AiModel = null,
    string? Language = null);

/// <summary>One entry of the language list.</summary>
/// <param name="Code">"en" or "de"; null for the system's language.</param>
public sealed record LanguageChoice(string? Code, string Label);

/// <summary>The settings page: model folders, the slicer and the AI server. Changes are handed over when it closes.</summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly IFolderPicker _folderPicker;
    private readonly IFilePicker _filePicker;
    private readonly bool _defaultSlicerFound;
    private readonly Action<SettingsResult> _close;
    private readonly CultureInfo _systemLanguage;
    private readonly CultureInfo _currentLanguage;
    private readonly Action? _restart;

    /// <param name="slicerFound">Whether Bambu Studio is installed where it usually is.</param>
    /// <param name="sessionFolder">The model folder given with --folder for this session, if any.</param>
    /// <param name="systemLanguage">The system's display language; English when not given.</param>
    /// <param name="currentLanguage">The language the interface runs in now; English when not given.</param>
    /// <param name="restart">Restarts the app, after the settings have been handed over.</param>
    public SettingsViewModel(
        AppSettings settings,
        IFolderPicker folderPicker,
        IFilePicker filePicker,
        bool slicerFound,
        string? sessionFolder,
        Action<SettingsResult> close,
        CultureInfo? systemLanguage = null,
        CultureInfo? currentLanguage = null,
        Action? restart = null)
    {
        _folderPicker = folderPicker;
        _filePicker = filePicker;
        _defaultSlicerFound = slicerFound;
        _close = close;
        _systemLanguage = systemLanguage ?? UiLanguage.Supported[0];
        _currentLanguage = currentLanguage ?? UiLanguage.Supported[0];
        _restart = restart;
        Languages =
        [
            new LanguageChoice(null, Texts.Format(SettingsStrings.LanguageSystem, UiLanguage.Resolve(null, _systemLanguage).NativeName)),
            new LanguageChoice("en", "English"),
            new LanguageChoice("de", "Deutsch"),
        ];
        SelectedLanguage = Languages.FirstOrDefault(choice => choice.Code == settings.Language) ?? Languages[0];
        Folders = [.. settings.LibraryFolders];
        SlicerPath = settings.SlicerPath;
        AiEndpoint = settings.AiEndpoint ?? "";
        AiModel = settings.AiModel ?? "";
        SessionNote = sessionFolder is null ? null : Texts.Format(SettingsStrings.SessionNote, sessionFolder);
    }

    public ObservableCollection<string> Folders { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SlicerText), nameof(HasChosenSlicer))]
    public partial string? SlicerPath { get; set; }

    public bool HasChosenSlicer => SlicerPath is not null;

    /// <summary>Which slicer parts are opened in.</summary>
    public string SlicerText
    {
        get
        {
            if (SlicerPath is { } path)
            {
                return path;
            }

            return _defaultSlicerFound ? SettingsStrings.DefaultSlicerFound : SettingsStrings.NoSlicerFound;
        }
    }

    /// <summary>A note when --folder overrides the saved folders for this session; null otherwise.</summary>
    public string? SessionNote { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AiProblem))]
    public partial string AiEndpoint { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AiProblem))]
    public partial string AiModel { get; set; }

    /// <summary>What keeps the AI server from being used; null when it is complete or left empty on purpose.</summary>
    public string? AiProblem
    {
        get
        {
            bool hasEndpoint = !string.IsNullOrWhiteSpace(AiEndpoint);
            bool hasModel = !string.IsNullOrWhiteSpace(AiModel);
            if (!hasEndpoint && !hasModel)
            {
                return null;
            }

            if (OpenAiCompatibleOptions.ParseEndpoint(AiEndpoint) is null)
            {
                return SettingsStrings.AiEndpointInvalid;
            }

            return hasModel ? null : SettingsStrings.AiModelMissing;
        }
    }

    /// <summary>The system's language first, then each language in its own name, as language lists usually do.</summary>
    public IReadOnlyList<LanguageChoice> Languages { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NeedsRestart))]
    [NotifyCanExecuteChangedFor(nameof(RestartCommand))]
    public partial LanguageChoice SelectedLanguage { get; set; }

    /// <summary>The chosen language differs from the one the interface runs in; it applies after a restart.</summary>
    public bool NeedsRestart => !UiLanguage.Resolve(SelectedLanguage.Code, _systemLanguage).Equals(_currentLanguage);

    private bool CanRestart => NeedsRestart && _restart is not null;

    /// <summary>Hands the settings over, so the new language is saved, and starts SprueGoblin again.</summary>
    [RelayCommand(CanExecute = nameof(CanRestart))]
    private void Restart()
    {
        Close();
        _restart?.Invoke();
    }

    [RelayCommand]
    private async Task AddFolderAsync()
    {
        if (await _folderPicker.PickFolderAsync(SettingsStrings.AddFolderTitle) is { } folder && !Folders.Contains(folder))
        {
            Folders.Add(folder);
        }
    }

    [RelayCommand]
    private void RemoveFolder(string? folder)
    {
        if (folder is not null)
        {
            Folders.Remove(folder);
        }
    }

    [RelayCommand]
    private async Task ChooseSlicerAsync()
    {
        if (await _filePicker.PickFileAsync(SettingsStrings.ChooseSlicerTitle) is { } path)
        {
            SlicerPath = path;
        }
    }

    [RelayCommand]
    private void UseDefaultSlicer()
    {
        SlicerPath = null;
    }

    [RelayCommand]
    private void Close()
    {
        _close(new SettingsResult([.. Folders], SlicerPath, NullIfEmpty(AiEndpoint), NullIfEmpty(AiModel), SelectedLanguage.Code));
    }

    private static string? NullIfEmpty(string text)
    {
        string trimmed = text.Trim();
        return trimmed.Length == 0 ? null : trimmed;
    }
}
