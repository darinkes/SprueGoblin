using CommunityToolkit.Mvvm.ComponentModel;
using SprueGoblin.App.Resources;
using SprueGoblin.Core.Catalog;
using SprueGoblin.Core.Scanning;

namespace SprueGoblin.App.ViewModels;

/// <summary>The library's filters and sort order, each a drop-down whose first entry means "all".</summary>
public sealed partial class LibraryViewModel
{
    private static readonly FilterChoice s_allCollections = new(LibraryStrings.AllCollections, null);
    private static readonly FilterChoice s_allCreators = new(LibraryStrings.AllCreators, null);
    private static readonly FilterChoice s_allSources = new(LibraryStrings.AllSources, null);
    private static readonly FilterChoice s_allFactions = new(LibraryStrings.AllFactions, null);

    [ObservableProperty]
    public partial IReadOnlyList<FilterChoice> CollectionChoices { get; set; } = [s_allCollections];

    [ObservableProperty]
    public partial IReadOnlyList<FilterChoice> CreatorChoices { get; set; } = [s_allCreators];

    [ObservableProperty]
    public partial IReadOnlyList<FilterChoice> SiteChoices { get; set; } = [s_allSources];

    /// <summary>The factions the AI named; only "all" until it has described some kits.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFactions))]
    public partial IReadOnlyList<FilterChoice> FactionChoices { get; set; } = [s_allFactions];

    public bool HasFactions => FactionChoices.Count > 1;

    private static readonly FilterChoice[] s_fileTypeChoices =
    [
        new(LibraryStrings.AllFileTypes, null),
        new("STL", ModelFileType.Stl),
        new("OBJ", ModelFileType.Obj),
        new("3MF", ModelFileType.ThreeMf),
    ];

    private static readonly FilterChoice[] s_supportChoices =
    [
        new(LibraryStrings.AnySupports, SupportFilter.Any),
        new(LibraryStrings.WithUnsupported, SupportFilter.WithUnsupported),
        new(LibraryStrings.WithSupported, SupportFilter.WithSupported),
    ];

    private static readonly FilterChoice[] s_roleChoices =
    [
        new(LibraryStrings.AnyRole, null),
        .. new[]
        {
            (PartRole.Head, KitStrings.RoleHead), (PartRole.Torso, KitStrings.RoleTorso), (PartRole.Arm, KitStrings.RoleArm),
            (PartRole.Leg, KitStrings.RoleLeg), (PartRole.Backpack, KitStrings.RoleBackpack), (PartRole.Shoulder, KitStrings.RoleShoulder),
            (PartRole.Wing, KitStrings.RoleWing), (PartRole.Shield, KitStrings.RoleShield), (PartRole.Weapon, KitStrings.RoleWeapon),
            (PartRole.Base, KitStrings.RoleBase), (PartRole.Model, KitStrings.RoleModel),
        }.Select(role => new FilterChoice(Texts.Format(LibraryStrings.HasRole, role.Item2), role.Item1)),
    ];

    private static readonly FilterChoice[] s_sortChoices =
    [
        new(LibraryStrings.SortBestMatch, KitSort.BestMatch),
        new(LibraryStrings.SortTitle, KitSort.Title),
        new(LibraryStrings.SortNewest, KitSort.Newest),
        new(LibraryStrings.SortMostParts, KitSort.MostParts),
    ];

    // Nullable because a drop-down briefly reports no selection while its list is replaced; null means "all".
    [ObservableProperty]
    public partial FilterChoice? SelectedCollection { get; set; } = s_allCollections;

    [ObservableProperty]
    public partial FilterChoice? SelectedCreator { get; set; } = s_allCreators;

    [ObservableProperty]
    public partial FilterChoice? SelectedSite { get; set; } = s_allSources;

    [ObservableProperty]
    public partial FilterChoice? SelectedFaction { get; set; } = s_allFactions;

    [ObservableProperty]
    public partial FilterChoice? SelectedFileType { get; set; } = s_fileTypeChoices[0];

    [ObservableProperty]
    public partial FilterChoice? SelectedSupports { get; set; } = s_supportChoices[0];

    [ObservableProperty]
    public partial FilterChoice? SelectedRole { get; set; } = s_roleChoices[0];

    [ObservableProperty]
    public partial FilterChoice? SelectedSort { get; set; } = s_sortChoices[0];

    public IReadOnlyList<FilterChoice> FileTypeChoices => s_fileTypeChoices;

    public IReadOnlyList<FilterChoice> SupportChoices => s_supportChoices;

    public IReadOnlyList<FilterChoice> RoleChoices => s_roleChoices;

    public IReadOnlyList<FilterChoice> SortChoices => s_sortChoices;

    /// <summary>True while the search text or any filter narrows the list.</summary>
    public bool IsFiltering
    {
        get
        {
            KitQuery query = Query;
            bool hasFilter = query.Collection is not null
                || query.Creator is not null
                || query.Site is not null
                || query.FileType is not null
                || query.Supports != SupportFilter.Any
                || query.Role is not null
                || query.Faction is not null;
            return hasFilter || !string.IsNullOrWhiteSpace(query.Text);
        }
    }

    private KitQuery Query => new(
        Text: SearchText,
        Collection: SelectedCollection?.Value as string,
        Creator: SelectedCreator?.Value as string,
        Site: SelectedSite?.Value as string,
        FileType: SelectedFileType?.Value as ModelFileType?,
        Supports: SelectedSupports?.Value as SupportFilter? ?? SupportFilter.Any,
        Role: SelectedRole?.Value as PartRole?,
        Sort: SelectedSort?.Value as KitSort? ?? KitSort.BestMatch,
        Faction: SelectedFaction?.Value as string);

    /// <summary>Fills the collection, creator, source and faction lists from the catalog; a selection still offered stays.</summary>
    private void UpdateFilterChoices()
    {
        FilterOptions options = _catalog.GetFilterOptions();
        FilterChoice? collection = SelectedCollection;
        FilterChoice? creator = SelectedCreator;
        FilterChoice? site = SelectedSite;
        FilterChoice? faction = SelectedFaction;
        CollectionChoices = [s_allCollections, .. options.Collections.Select(value => new FilterChoice(value, value))];
        CreatorChoices = [s_allCreators, .. options.Creators.Select(value => new FilterChoice(value, value))];
        SiteChoices = [s_allSources, .. options.Sites.Select(value => new FilterChoice(value, value))];
        FactionChoices = [s_allFactions, .. options.Factions.Select(value => new FilterChoice(value, value))];
        SelectedCollection = CollectionChoices.Contains(collection) ? collection : s_allCollections;
        SelectedCreator = CreatorChoices.Contains(creator) ? creator : s_allCreators;
        SelectedSite = SiteChoices.Contains(site) ? site : s_allSources;
        SelectedFaction = FactionChoices.Contains(faction) ? faction : s_allFactions;
    }

    partial void OnSelectedFactionChanged(FilterChoice? value)
    {
        ShowKits();
    }

    partial void OnSelectedCollectionChanged(FilterChoice? value)
    {
        ShowKits();
    }

    partial void OnSelectedCreatorChanged(FilterChoice? value)
    {
        ShowKits();
    }

    partial void OnSelectedSiteChanged(FilterChoice? value)
    {
        ShowKits();
    }

    partial void OnSelectedFileTypeChanged(FilterChoice? value)
    {
        ShowKits();
    }

    partial void OnSelectedSupportsChanged(FilterChoice? value)
    {
        ShowKits();
    }

    partial void OnSelectedRoleChanged(FilterChoice? value)
    {
        ShowKits();
    }

    partial void OnSelectedSortChanged(FilterChoice? value)
    {
        ShowKits();
    }
}
