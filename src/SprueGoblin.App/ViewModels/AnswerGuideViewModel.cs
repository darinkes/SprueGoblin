using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SprueGoblin.App.Resources;
using SprueGoblin.App.Services;
using SprueGoblin.Core.Catalog;
using SprueGoblin.Core.Enrichment;

namespace SprueGoblin.App.ViewModels;

/// <summary>A faction for the guide, to tick and add.</summary>
public sealed partial class FactionSuggestionViewModel(FactionSuggestion suggestion) : ObservableObject
{
    public string Name { get; } = suggestion.Name;

    public int KitCount { get; } = suggestion.KitCount;

    public FactionSource Source { get; } = suggestion.Source;

    /// <summary>Where it comes from and how many kits it covers: "Folder · 12 kits".</summary>
    public string SourceText => Source == FactionSource.Folder
        ? Texts.ForCount(KitCount, SettingsStrings.SuggestionFromFolderOne, SettingsStrings.SuggestionFromFolder)
        : Texts.ForCount(KitCount, SettingsStrings.SuggestionFromAiOne, SettingsStrings.SuggestionFromAi);

    [ObservableProperty]
    public partial bool IsChosen { get; set; }
}

/// <summary>
/// The user's answer guide in the settings: the factions, unit types, units and notes the AI uses, one editor per
/// section of the file, so the user's own comments stay. Factions can be ticked in from the library's folders and
/// the AI's own answers instead of typed.
/// </summary>
public sealed partial class AnswerGuideViewModel : ObservableObject
{
    private const string ExportName = "spruegoblin-answer-guide.txt";

    private readonly string _path;
    private readonly CatalogDatabase _catalog;
    private readonly ITextFilePicker? _files;
    private AnswerGuideSections _saved;

    /// <param name="path">The guide file in the app data folder; it need not exist yet.</param>
    /// <param name="files">For import and export; null hides nothing but makes both do nothing.</param>
    public AnswerGuideViewModel(string path, CatalogDatabase catalog, ITextFilePicker? files = null)
    {
        _path = path;
        _catalog = catalog;
        _files = files;
        _saved = Read(path);
        Show(_saved);
        RefreshSuggestions();
    }

    /// <summary>One faction per line; short names after a bar: "Goblin Warband | GOB".</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsChanged))]
    public partial string FactionsText { get; set; } = "";

    /// <summary>One unit type per line; left empty, the usual ones apply.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsChanged))]
    public partial string UnitTypesText { get; set; } = "";

    /// <summary>"Unit = unit type" per line; "*" stands for any text.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsChanged))]
    public partial string UnitsText { get; set; } = "";

    /// <summary>Free text added to the AI's question.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsChanged))]
    public partial string NotesText { get; set; } = "";

    /// <summary>The editors hold something not yet saved.</summary>
    public bool IsChanged => Current != _saved;

    /// <summary>What the last action did, or why it failed; null when there is nothing to say.</summary>
    [ObservableProperty]
    public partial string? StatusText { get; private set; }

    /// <summary>The status says something failed, so the view can show it as a problem.</summary>
    [ObservableProperty]
    public partial bool IsStatusAProblem { get; private set; }

    /// <summary>Factions from the library's folders and the AI's answers that the guide does not list yet.</summary>
    public ObservableCollection<FactionSuggestionViewModel> Suggestions { get; } = [];

    public bool HasSuggestions => Suggestions.Count > 0;

    /// <summary>Any new status starts as no problem; a failure says so after setting its text.</summary>
    partial void OnStatusTextChanged(string? value)
    {
        IsStatusAProblem = false;
    }

    private AnswerGuideSections Current => new(FactionsText, UnitTypesText, UnitsText, NotesText);

    // What the last action said ("Saved.") no longer holds once the user types again. Import and revert fill the
    // editors first and set their own status after.
    partial void OnFactionsTextChanged(string value)
    {
        StatusText = null;
    }

    partial void OnUnitTypesTextChanged(string value)
    {
        StatusText = null;
    }

    partial void OnUnitsTextChanged(string value)
    {
        StatusText = null;
    }

    partial void OnNotesTextChanged(string value)
    {
        StatusText = null;
    }

    [RelayCommand]
    private void Save()
    {
        try
        {
            AnswerGuideText.Save(_path, AnswerGuideText.Join(Current));
            _saved = Current;
            OnPropertyChanged(nameof(IsChanged));
            StatusText = SettingsStrings.GuideSaved;
            RefreshSuggestions();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            StatusText = Texts.Format(SettingsStrings.GuideSaveFailed, e.Message);
            IsStatusAProblem = true;
        }
    }

    [RelayCommand]
    private void Revert()
    {
        Show(_saved);
        StatusText = null;
    }

    /// <summary>Adds the ticked suggestions to the faction list; saving is still the user's step.</summary>
    [RelayCommand]
    private void AddSuggestions()
    {
        FactionSuggestionViewModel[] chosen = [.. Suggestions.Where(suggestion => suggestion.IsChosen)];
        if (chosen.Length == 0)
        {
            return;
        }

        IEnumerable<string> lines = FactionsText.Trim().Length > 0 ? [FactionsText.TrimEnd(), .. chosen.Select(suggestion => suggestion.Name)] : chosen.Select(suggestion => suggestion.Name);
        FactionsText = string.Join('\n', lines);
        foreach (FactionSuggestionViewModel suggestion in chosen)
        {
            Suggestions.Remove(suggestion);
        }

        OnPropertyChanged(nameof(HasSuggestions));
        StatusText = null;
    }

    /// <summary>
    /// Adds a guide someone shared, such as a ready-made faction list, to the editors. The user's own lines stay,
    /// so importing the lists of two games gives both; nothing is saved until the user saves.
    /// </summary>
    [RelayCommand]
    private async Task ImportAsync()
    {
        if (_files is null || await _files.PickTextFileAsync(SettingsStrings.GuideImportTitle) is not { } path)
        {
            return;
        }

        try
        {
            AnswerGuideSections imported = AnswerGuideText.Split(await File.ReadAllTextAsync(path));
            (AnswerGuideSections merged, int added) = AnswerGuideText.Merge(Current, imported);
            Show(merged);
            StatusText = ImportedText(added);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            StatusText = Texts.Format(SettingsStrings.GuideFileFailed, e.Message);
            IsStatusAProblem = true;
        }
    }

    /// <summary>Writes the editors' guide to a file to keep or share.</summary>
    [RelayCommand]
    private async Task ExportAsync()
    {
        if (_files is null || await _files.PickSaveTextFileAsync(SettingsStrings.GuideExportTitle, ExportName) is not { } path)
        {
            return;
        }

        try
        {
            await File.WriteAllTextAsync(path, AnswerGuideText.Join(Current));
            StatusText = SettingsStrings.GuideExported;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            StatusText = Texts.Format(SettingsStrings.GuideFileFailed, e.Message);
            IsStatusAProblem = true;
        }
    }

    /// <summary>The saved guide; a new one shows the usual unit types to start from.</summary>
    private static AnswerGuideSections Read(string path)
    {
        if (File.Exists(path))
        {
            return AnswerGuideText.Split(File.ReadAllText(path));
        }

        return new AnswerGuideSections("", string.Join('\n', AnswerGuide.DefaultUnitTypes), "", "");
    }

    private static string ImportedText(int added)
    {
        if (added == 0)
        {
            return SettingsStrings.GuideImportedNothing;
        }

        return Texts.ForCount(added, SettingsStrings.GuideImportedOne, SettingsStrings.GuideImported);
    }

    private void Show(AnswerGuideSections sections)
    {
        FactionsText = sections.Factions;
        UnitTypesText = sections.UnitTypes;
        UnitsText = sections.Units;
        NotesText = sections.Notes;
    }

    private void RefreshSuggestions()
    {
        AnswerGuide guide = AnswerGuideText.Parse(AnswerGuideText.Join(Current));
        IReadOnlyList<FactionSuggestion> suggestions = AnswerGuideSuggestions.Factions(
            _catalog.GetCollections(),
            _catalog.GetTagCounts(new KitQuery()),
            guide);
        Suggestions.Clear();
        foreach (FactionSuggestion suggestion in suggestions)
        {
            Suggestions.Add(new FactionSuggestionViewModel(suggestion));
        }

        OnPropertyChanged(nameof(HasSuggestions));
    }
}
