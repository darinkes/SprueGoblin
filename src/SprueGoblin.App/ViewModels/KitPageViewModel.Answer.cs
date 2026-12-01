using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SprueGoblin.App.Resources;
using SprueGoblin.Core.Catalog;
using SprueGoblin.Core.Enrichment;

namespace SprueGoblin.App.ViewModels;

/// <summary>One of the unit types to choose from when correcting the AI; the key is what the catalog stores.</summary>
/// <param name="Key">"Infantry" and so on, or empty for none.</param>
/// <param name="Name">The unit type in the user's language.</param>
public sealed record UnitTypeChoice(string Key, string Name);

/// <summary>One of the AI's tags while correcting the answer: the user keeps it or takes it off.</summary>
public sealed partial class AiTagDraftViewModel(string name) : ObservableObject
{
    public string Name { get; } = name;

    [ObservableProperty]
    public partial bool IsKept { get; set; } = true;
}

/// <summary>
/// The user's corrections of the AI's answer. They show in place of the AI's values and stay when the kit is
/// described again; a kit the AI never saw can be told its faction too.
/// </summary>
public sealed partial class KitPageViewModel
{
    /// <summary>The user's factions and unit types, read when the page opens.</summary>
    private readonly AnswerGuide _guide;

    private AnswerEdits _edits = AnswerEdits.None;

    /// <summary>True while the answer is shown as fields to correct.</summary>
    [ObservableProperty]
    public partial bool IsEditingAnswer { get; set; }

    /// <summary>Free text, so a faction outside the list can be kept; one from the list is spelled as there.</summary>
    [ObservableProperty]
    public partial string FactionDraft { get; set; } = "";

    [ObservableProperty]
    public partial UnitTypeChoice? UnitTypeDraft { get; set; }

    [ObservableProperty]
    public partial string ProxyDraft { get; set; } = "";

    [ObservableProperty]
    public partial string DescriptionDraft { get; set; } = "";

    /// <summary>The AI's tags, each to keep or take off.</summary>
    public ObservableCollection<AiTagDraftViewModel> TagDrafts { get; } = [];

    public bool HasTagDrafts => TagDrafts.Count > 0;

    /// <summary>The factions the AI chooses from, for the faction box's suggestions; empty without a list.</summary>
    public IReadOnlyList<string> FactionChoices => _guide.Factions;

    /// <summary>"Not set", then the guide's unit types, the usual ones in the user's language.</summary>
    public IReadOnlyList<UnitTypeChoice> UnitTypeChoices => field ??=
    [
        new UnitTypeChoice("", KitStrings.NoUnitType),
        .. _guide.UnitTypes.Select(unitType => new UnitTypeChoice(unitType, TagViewModel.UnitTypeName(unitType))),
    ];

    /// <summary>The user changed something in the answer; the page says so and offers the AI's answer back.</summary>
    public bool IsCorrected => !_edits.IsEmpty;

    private KitEnrichment? AiAnswer => Enrichment?.Enrichment;

    private string ShownFaction => _edits.Faction ?? AiAnswer?.Faction ?? "";

    private string ShownUnitType => _edits.UnitType ?? AiAnswer?.UnitType ?? "";

    private string ShownProxyFor => _edits.ProxyFor ?? AiAnswer?.ProxyFor ?? "";

    private string ShownDescription => _edits.Description ?? AiAnswer?.Description ?? "";

    private IReadOnlyList<string> ShownAiTags =>
        [.. (AiAnswer?.Tags ?? []).Where(tag => !_edits.HiddenTags.Contains(tag, StringComparer.OrdinalIgnoreCase))];

    [RelayCommand]
    private void EditAnswer()
    {
        FactionDraft = ShownFaction;
        UnitTypeDraft = UnitTypeChoices.FirstOrDefault(choice => string.Equals(choice.Key, ShownUnitType, StringComparison.OrdinalIgnoreCase))
            ?? UnitTypeChoices[0];
        ProxyDraft = ShownProxyFor;
        DescriptionDraft = ShownDescription;
        TagDrafts.Clear();
        foreach (string tag in AiAnswer?.Tags ?? [])
        {
            TagDrafts.Add(new AiTagDraftViewModel(tag) { IsKept = !_edits.HiddenTags.Contains(tag, StringComparer.OrdinalIgnoreCase) });
        }

        OnPropertyChanged(nameof(HasTagDrafts));
        IsEditingAnswer = true;
    }

    /// <summary>
    /// Keeps what differs from the AI's answer as a correction. A value left as the AI gave it is no correction,
    /// so the next answer may still change it.
    /// </summary>
    [RelayCommand]
    private void SaveAnswer()
    {
        string faction = _guide.Faction(FactionDraft) is { Length: > 0 } listed ? listed : FactionDraft.Trim();
        var edits = new AnswerEdits(
            Correction(faction, AiAnswer?.Faction),
            Correction(UnitTypeDraft?.Key ?? "", AiAnswer?.UnitType),
            Correction(ProxyDraft, AiAnswer?.ProxyFor),
            Correction(DescriptionDraft, AiAnswer?.Description),
            [.. TagDrafts.Where(tag => !tag.IsKept).Select(tag => tag.Name)]);
        SetEdits(edits);
    }

    [RelayCommand]
    private void CancelAnswerEdit()
    {
        IsEditingAnswer = false;
    }

    /// <summary>Drops every correction: the page shows the AI's answer again, and the next answer in full.</summary>
    [RelayCommand(CanExecute = nameof(IsCorrected))]
    private void UseAiAnswer()
    {
        SetEdits(AnswerEdits.None);
    }

    private static string? Correction(string draft, string? answered)
    {
        string value = draft.Trim();
        return value == (answered ?? "") ? null : value;
    }

    private void SetEdits(AnswerEdits edits)
    {
        _catalog.SaveAnswerEdits(Kit.Id, edits);
        _edits = _catalog.GetAnswerEdits(Kit.Id);
        IsEditingAnswer = false;
        OnAnswerChanged();
    }

    private void LoadEdits()
    {
        _edits = _catalog.GetAnswerEdits(Kit.Id);
    }

    private void OnAnswerChanged()
    {
        OnPropertyChanged(nameof(IsCorrected));
        OnPropertyChanged(nameof(ShowsAi));
        OnPropertyChanged(nameof(AiFacts));
        OnPropertyChanged(nameof(AiDescription));
        OnPropertyChanged(nameof(AiTags));
        OnPropertyChanged(nameof(HasAiTags));
        UseAiAnswerCommand.NotifyCanExecuteChanged();
    }
}
