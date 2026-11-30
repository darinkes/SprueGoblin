using CommunityToolkit.Mvvm.ComponentModel;
using SprueGoblin.App.Resources;
using SprueGoblin.Core.Catalog;

namespace SprueGoblin.App.ViewModels;

/// <summary>
/// What the library shows: the search text, the chosen collection and tags, and the order, the one choice left as
/// a drop-down.
/// </summary>
public sealed partial class LibraryViewModel
{
    private static readonly FilterChoice[] s_sortChoices =
    [
        new(LibraryStrings.SortBestMatch, KitSort.BestMatch),
        new(LibraryStrings.SortTitle, KitSort.Title),
        new(LibraryStrings.SortNewest, KitSort.Newest),
        new(LibraryStrings.SortMostParts, KitSort.MostParts),
        new(LibraryStrings.SortCollection, KitSort.Collection),
        new(LibraryStrings.SortFaction, KitSort.Faction),
        new(LibraryStrings.SortUnitType, KitSort.UnitType),
        new(LibraryStrings.SortAiState, KitSort.AiState),
    ];

    // Nullable because a drop-down briefly reports no selection while its list is replaced.
    [ObservableProperty]
    public partial FilterChoice? SelectedSort { get; set; } = s_sortChoices[0];

    public IReadOnlyList<FilterChoice> SortChoices => s_sortChoices;

    /// <summary>True while the search text, a collection or a tag narrows the list.</summary>
    public bool IsFiltering
    {
        get
        {
            KitQuery query = Query;
            return query.Collection is not null || query.Tags is { Count: > 0 } || !string.IsNullOrWhiteSpace(query.Text) || query.KitIds is not null;
        }
    }

    private KitQuery Query => new(
        Text: SearchText,
        Collection: SelectedCollection is { IsAll: false } collection ? collection.Name : null,
        Tags: [.. _activeTags],
        Sort: SelectedSort?.Value as KitSort? ?? KitSort.BestMatch,
        Descending: _descending,
        KitIds: IsShowingAdded ? _addedKitIds : null);

    partial void OnSelectedSortChanged(FilterChoice? value)
    {
        _descending = false;
        ShowKits();
        NotifySortGlyphs();
    }
}
