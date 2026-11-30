using System.Collections.ObjectModel;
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
public sealed record SettingsResult(IReadOnlyList<string> LibraryFolders, string? SlicerPath, string? AiEndpoint = null, string? AiModel = null);

/// <summary>The settings page: model folders, the slicer and the AI server. Changes are handed over when it closes.</summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly IFolderPicker _folderPicker;
    private readonly IFilePicker _filePicker;
    private readonly bool _defaultSlicerFound;
    private readonly Action<SettingsResult> _close;

    /// <param name="slicerFound">Whether Bambu Studio is installed where it usually is.</param>
    /// <param name="sessionFolder">The model folder given with --folder for this session, if any.</param>
    public SettingsViewModel(
        AppSettings settings,
        IFolderPicker folderPicker,
        IFilePicker filePicker,
        bool slicerFound,
        string? sessionFolder,
        Action<SettingsResult> close)
    {
        _folderPicker = folderPicker;
        _filePicker = filePicker;
        _defaultSlicerFound = slicerFound;
        _close = close;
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
        _close(new SettingsResult([.. Folders], SlicerPath, NullIfEmpty(AiEndpoint), NullIfEmpty(AiModel)));
    }

    private static string? NullIfEmpty(string text)
    {
        string trimmed = text.Trim();
        return trimmed.Length == 0 ? null : trimmed;
    }
}
