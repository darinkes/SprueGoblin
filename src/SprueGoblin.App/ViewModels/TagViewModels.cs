using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SprueGoblin.App.Resources;
using SprueGoblin.Core.Catalog;
using SprueGoblin.Core.Scanning;

namespace SprueGoblin.App.ViewModels;

/// <summary>How a tag is coloured; the view maps each tone to its brushes.</summary>
public enum TagTone
{
    Green,
    Purple,
    Gold,
    Blue,
    Lilac,
    Grey,

    /// <summary>No fill, a green outline: the user's own tags.</summary>
    Outline,
}

/// <summary>An entry in the sidebar's LIBRARY list: every kit, or one collection.</summary>
public sealed class CollectionViewModel(string name, string label, int count, bool isAll)
{
    /// <summary>The collection as the catalog knows it; empty for "All kits" and for kits lying at the top.</summary>
    public string Name { get; } = name;

    /// <summary>What the sidebar shows.</summary>
    public string Label { get; } = label;

    public int Count { get; } = count;

    public bool IsAll { get; } = isAll;

    /// <summary>The kits of no collection: single model files and kit folders added on their own.</summary>
    public bool IsSingleKits => !IsAll && Name.Length == 0;
}

/// <summary>A tag in the sidebar, the filter chips or on a card; a click turns it on or off as a filter.</summary>
public sealed partial class TagViewModel(KitTag tag, int count, bool isActive, Action<KitTag>? toggle = null, TagTone? tone = null) : ObservableObject
{
    public KitTag Tag { get; } = tag;

    public TagKind Kind => Tag.Kind;

    /// <summary>What the user reads: the name, or for the catalog's own tags a text in their language.</summary>
    public string Name { get; } = DisplayName(tag);

    /// <summary>How many kits in the view have it.</summary>
    public int Count { get; } = count;

    public bool IsActive { get; } = isActive;

    /// <summary>The colour: the one the user chose for their own tag, else the kind's.</summary>
    public TagTone Tone { get; } = tone ?? ToneOf(tag);

    /// <summary>
    /// For a faction in the sidebar: the factions it can be merged into, so two spellings of one army become one
    /// filter. Empty for every other tag.
    /// </summary>
    public IReadOnlyList<MergeTargetViewModel> MergeTargets { get; init; } = [];

    public bool CanMerge => MergeTargets.Count > 0;

    public static string DisplayName(KitTag tag)
    {
        return (tag.Kind, tag.Name) switch
        {
            (TagKind.Status, KitTags.Described) => LibraryStrings.TagDescribed,
            (TagKind.Status, KitTags.NotDescribed) => LibraryStrings.TagNotDescribed,
            (TagKind.Status, KitTags.Queued) => LibraryStrings.TagQueued,
            (TagKind.Status, KitTags.Outdated) => LibraryStrings.TagOutdated,
            (TagKind.FileType, KitTags.Stl) => "STL",
            (TagKind.FileType, KitTags.Obj) => "OBJ",
            (TagKind.FileType, KitTags.ThreeMf) => "3MF",
            (TagKind.Support, KitTags.Supported) => KitStrings.Supported,
            (TagKind.Support, KitTags.Unsupported) => KitStrings.Unsupported,
            (TagKind.Part, string role) => RoleName(role),
            (TagKind.UnitType, string unitType) => UnitTypeName(unitType),
            _ => tag.Name,
        };
    }

    /// <summary>
    /// A unit type in the user's language. The AI answers with one of a fixed list in English, so filters work in
    /// every language; anything else it says is shown as it came.
    /// </summary>
    public static string UnitTypeName(string unitType)
    {
        return unitType.ToUpperInvariant() switch
        {
            "INFANTRY" => LibraryStrings.UnitInfantry,
            "CHARACTER" => LibraryStrings.UnitCharacter,
            "MONSTER" => LibraryStrings.UnitMonster,
            "VEHICLE" => LibraryStrings.UnitVehicle,
            "TERRAIN" => LibraryStrings.UnitTerrain,
            "BITS" => LibraryStrings.UnitBits,
            _ => unitType,
        };
    }

    public static TagTone ToneOf(KitTag tag)
    {
        return (tag.Kind, tag.Name) switch
        {
            (TagKind.Status, KitTags.Described) => TagTone.Green,
            (TagKind.Status, KitTags.Queued) => TagTone.Purple,
            (TagKind.UserTag, _) => TagTone.Outline,
            (TagKind.Faction, _) => TagTone.Gold,
            (TagKind.UnitType, _) => TagTone.Blue,
            (TagKind.AiTag, _) => TagTone.Lilac,
            _ => TagTone.Grey,
        };
    }

    [RelayCommand]
    private void Toggle()
    {
        toggle?.Invoke(Tag);
    }

    private static string RoleName(string role)
    {
        return Enum.TryParse(role, out PartRole parsed) ? PartViewModel.RoleText(parsed) ?? role : role;
    }
}

/// <summary>A faction another one can be merged into; the command corrects every kit of the other one to it.</summary>
public sealed partial class MergeTargetViewModel(string name, Action merge)
{
    public string Name { get; } = name;

    [RelayCommand]
    private void Merge()
    {
        merge();
    }
}

/// <summary>The tags of one kind in the sidebar: the most used few, or all of them.</summary>
public sealed partial class TagGroupViewModel : ObservableObject
{
    /// <summary>The sidebar shows this many tags of a kind until the user asks for all.</summary>
    public const int CollapsedCount = 5;

    private readonly IReadOnlyList<TagViewModel> _all;
    private readonly Action<TagKind, bool> _showAllChanged;

    /// <param name="showAllChanged">Remembers "show all" per kind, so a refilled sidebar keeps it.</param>
    public TagGroupViewModel(TagKind kind, IReadOnlyList<TagViewModel> tags, bool isShowingAll, Action<TagKind, bool> showAllChanged)
    {
        Kind = kind;
        _all = tags;
        _showAllChanged = showAllChanged;
        IsShowingAll = isShowingAll;
    }

    public TagKind Kind { get; }

    public string Title => TitleOf(Kind);

    /// <summary>The tags shown: the most used few and every active one, or all of them.</summary>
    public IReadOnlyList<TagViewModel> Tags => IsShowingAll
        ? _all
        : [.. _all.Where((tag, index) => index < CollapsedCount || tag.IsActive)];

    public bool HasMore => _all.Count > CollapsedCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Tags), nameof(ShowAllText))]
    public partial bool IsShowingAll { get; set; }

    /// <summary>"Show all 12" or "Show fewer".</summary>
    public string ShowAllText => IsShowingAll ? LibraryStrings.ShowFewerTags : Texts.Format(LibraryStrings.ShowAllTags, _all.Count);

    public static string TitleOf(TagKind kind)
    {
        return kind switch
        {
            TagKind.Status => LibraryStrings.TagGroupStatus,
            TagKind.UserTag => LibraryStrings.TagGroupUserTags,
            TagKind.Faction => LibraryStrings.TagGroupFaction,
            TagKind.UnitType => LibraryStrings.TagGroupUnitType,
            TagKind.AiTag => LibraryStrings.TagGroupAiTags,
            TagKind.Part => LibraryStrings.TagGroupParts,
            TagKind.FileType => LibraryStrings.TagGroupFileType,
            TagKind.Support => LibraryStrings.TagGroupSupports,
            TagKind.Creator => LibraryStrings.TagGroupCreator,
            _ => LibraryStrings.TagGroupSource,
        };
    }

    [RelayCommand]
    private void ToggleShowAll()
    {
        IsShowingAll = !IsShowingAll;
        _showAllChanged(Kind, IsShowingAll);
    }
}
