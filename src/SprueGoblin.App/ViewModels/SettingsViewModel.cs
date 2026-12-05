using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SprueGoblin.App.Resources;
using SprueGoblin.App.Services;
using SprueGoblin.Core;
using SprueGoblin.Core.Catalog;
using SprueGoblin.Core.Platform;
using SprueGoblin.Core.Scanning;
using SprueGoblin.Enrichment;

namespace SprueGoblin.App.ViewModels;

/// <summary>What the settings page hands back when it closes.</summary>
/// <param name="SlicerPath">The chosen slicer; null for Bambu Studio where it is usually installed.</param>
/// <param name="AiEndpoint">The AI server's address as typed, trimmed; null for none.</param>
/// <param name="AiModel">The model on that server, trimmed; null for none.</param>
/// <param name="Language">The language of the user interface ("en", "de"); null follows the system.</param>
/// <param name="UseBuiltInAi">Describe with the built-in AI instead of the server.</param>
/// <param name="Sources">The folders and model files the library is made of.</param>
/// <param name="AiApiKey">The key for that server, trimmed; null for none. Kept in the password store, not the settings.</param>
public sealed record SettingsResult(
    IReadOnlyList<string> Sources,
    string? SlicerPath,
    string? AiEndpoint = null,
    string? AiModel = null,
    string? Language = null,
    bool UseBuiltInAi = false,
    string? AiApiKey = null);

/// <summary>A folder or model file the library is made of.</summary>
public sealed class SourceViewModel(string path)
{
    public string Path { get; } = path;

    /// <summary>The folder's or file's own name, for the list; the full path goes in the tooltip.</summary>
    public string Name { get; } = System.IO.Path.GetFileName(System.IO.Path.TrimEndingDirectorySeparator(path)) is { Length: > 0 } name ? name : path;

    public bool IsFile { get; } = File.Exists(path);
}

/// <summary>One entry of the language list.</summary>
/// <param name="Code">"en" or "de"; null for the system's language.</param>
public sealed record LanguageChoice(string? Code, string Label);

/// <summary>The settings page: the library's sources, the slicer, the AI server and the language. Changes are handed over when it closes.</summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly IFolderPicker _folderPicker;
    private readonly IFilePicker _filePicker;
    private readonly string? _defaultSlicer;
    private readonly Action<SettingsResult> _close;
    private readonly CultureInfo _systemLanguage;
    private readonly CultureInfo _currentLanguage;
    private readonly Action? _restart;
    private readonly CatalogDatabase? _catalog;
    private readonly IConfirmDialog? _confirm;

    /// <summary>The factions, unit types and notes for the AI; null where nothing needs it.</summary>
    public AnswerGuideViewModel? AnswerGuide { get; init; }

    /// <summary>The version and the update check, for the Updates section.</summary>
    public UpdateViewModel? Updates { get; init; }

    /// <summary>A new issue on GitHub and the way to the log.</summary>
    public ProblemReportViewModel? ProblemReport { get; init; }

    /// <param name="defaultSlicer">Where Bambu Studio was found in its usual place; null when it was not.</param>
    /// <param name="sessionFolder">The model folder given with --folder for this session, if any.</param>
    /// <param name="systemLanguage">The system's display language; English when not given.</param>
    /// <param name="currentLanguage">The language the interface runs in now; English when not given.</param>
    /// <param name="restart">Restarts the app, after the settings have been handed over.</param>
    public SettingsViewModel(
        AppSettings settings,
        IFolderPicker folderPicker,
        IFilePicker filePicker,
        string? defaultSlicer,
        string? sessionFolder,
        Action<SettingsResult> close,
        CultureInfo? systemLanguage = null,
        CultureInfo? currentLanguage = null,
        Action? restart = null,
        CatalogDatabase? catalog = null,
        IConfirmDialog? confirm = null,
        IAiServerProbe? aiProbe = null,
        BuiltInAiService? builtInAi = null,
        SessionSecretStore? secrets = null)
    {
        _catalog = catalog;
        _confirm = confirm;
        _aiProbe = aiProbe;
        BuiltInAi = builtInAi is null ? null : new BuiltInAiViewModel(builtInAi, confirm);
        UseBuiltInAi = settings.UseBuiltInAi && builtInAi is { IsAvailable: true };
        Sections =
        [
            new SettingsSectionViewModel(SettingsSection.General, SettingsStrings.SectionGeneral),
            new SettingsSectionViewModel(SettingsSection.Tags, SettingsStrings.SectionTags),
            new SettingsSectionViewModel(SettingsSection.Ai, SettingsStrings.SectionAi),
            new SettingsSectionViewModel(SettingsSection.Guide, SettingsStrings.SectionGuide),
        ];
        SelectedSection = Sections[0];
        ReloadTags();
        _folderPicker = folderPicker;
        _filePicker = filePicker;
        _defaultSlicer = defaultSlicer;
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
        Sources = [.. settings.Sources.Select(source => new SourceViewModel(source))];
        SlicerPath = settings.SlicerPath;
        AiEndpoint = settings.AiEndpoint ?? "";
        AiModel = settings.AiModel ?? "";
        LoadApiKey(secrets);
        SessionNote = sessionFolder is null ? null : Texts.Format(SettingsStrings.SessionNote, sessionFolder);
    }

    /// <summary>The folders and model files the library is made of.</summary>
    public ObservableCollection<SourceViewModel> Sources { get; }

    /// <summary>General, Tags, AI and the AI guide, listed on the left of the page.</summary>
    public IReadOnlyList<SettingsSectionViewModel> Sections { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsGeneralShown), nameof(IsTagsShown), nameof(IsAiShown), nameof(IsGuideShown))]
    public partial SettingsSectionViewModel? SelectedSection { get; set; }

    public bool IsGeneralShown => SelectedSection?.Kind is null or SettingsSection.General;

    public bool IsTagsShown => SelectedSection?.Kind == SettingsSection.Tags;

    public bool IsAiShown => SelectedSection?.Kind == SettingsSection.Ai;

    public bool IsGuideShown => SelectedSection?.Kind == SettingsSection.Guide;

    /// <summary>The user's own tags, to rename, recolour and delete; changes are saved at once.</summary>
    public ObservableCollection<UserTagSettingViewModel> TagSettings { get; } = [];

    public bool HasTagSettings => TagSettings.Count > 0;

    /// <summary>Reads the user's tags anew, e.g. after two became one or one was deleted.</summary>
    private void ReloadTags()
    {
        TagSettings.Clear();
        if (_catalog is not null)
        {
            foreach (UserTag tag in _catalog.GetUserTags())
            {
                TagSettings.Add(new UserTagSettingViewModel(tag, _catalog, _confirm, ReloadTags));
            }
        }

        OnPropertyChanged(nameof(HasTagSettings));
    }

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

            return _defaultSlicer is { } found ? Texts.Format(SettingsStrings.DefaultSlicerFound, found) : SettingsStrings.NoSlicerFound;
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
        AddSources(await _folderPicker.PickFoldersAsync(SettingsStrings.AddFolderTitle));
    }

    [RelayCommand]
    private async Task AddFilesAsync()
    {
        AddSources(await _filePicker.PickModelFilesAsync(SettingsStrings.AddFilesTitle));
    }

    [RelayCommand]
    private void RemoveSource(SourceViewModel? source)
    {
        if (source is not null)
        {
            Sources.Remove(source);
        }
    }

    private void AddSources(IReadOnlyList<string> paths)
    {
        foreach (string path in paths.Where(path => !Sources.Any(source => LibrarySources.SamePath(source.Path, path))))
        {
            Sources.Add(new SourceViewModel(path));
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
        // Leaving keeps the guide's edits rather than dropping them; a failed save keeps the page open to say so.
        if (AnswerGuide is { IsChanged: true } guide)
        {
            guide.SaveCommand.Execute(null);
            if (guide.IsChanged)
            {
                SelectedSection = Sections.First(section => section.Kind == SettingsSection.Guide);
                return;
            }
        }

        BuiltInAi?.Dispose();
        _close(new SettingsResult([.. Sources.Select(source => source.Path)], SlicerPath, NullIfEmpty(AiEndpoint), NullIfEmpty(AiModel), SelectedLanguage.Code, UseBuiltInAi, NullIfEmpty(AiApiKey)));
    }

    private static string? NullIfEmpty(string text)
    {
        string trimmed = text.Trim();
        return trimmed.Length == 0 ? null : trimmed;
    }
}
