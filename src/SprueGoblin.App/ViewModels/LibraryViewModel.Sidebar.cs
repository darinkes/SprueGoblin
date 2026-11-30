using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SprueGoblin.App.Resources;
using SprueGoblin.Core.Catalog;

namespace SprueGoblin.App.ViewModels;

/// <summary>
/// The sidebar: the collections as folders, the AI's queue, and the tags to filter by, each with its count in the
/// current view.
/// </summary>
public sealed partial class LibraryViewModel
{
    /// <summary>The order of the tag groups in the sidebar: what the user looks for most first.</summary>
    private static readonly TagKind[] s_tagKindOrder =
    [
        TagKind.Status, TagKind.UserTag, TagKind.Faction, TagKind.UnitType, TagKind.AiTag,
        TagKind.Part, TagKind.FileType, TagKind.Support, TagKind.Creator, TagKind.Source,
    ];

    private readonly List<KitTag> _activeTags = [];
    private readonly HashSet<TagKind> _kindsShowingAll = [];
    private string _kitsSubtitle = "";

    /// <summary>"All kits" first, then every collection, with counts.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<CollectionViewModel> Collections { get; private set; } = [];

    /// <summary>The folder shown; null while the queue is shown.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PageTitle))]
    public partial CollectionViewModel? SelectedCollection { get; set; }

    /// <summary>The content area shows the AI's queue instead of kits.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PageTitle), nameof(PageSubtitle))]
    public partial bool IsQueueShown { get; private set; }

    /// <summary>The tags of the kits in view, by kind.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<TagGroupViewModel> TagGroups { get; private set; } = [];

    /// <summary>The tags filtering the view, as chips in the header.</summary>
    public ObservableCollection<TagViewModel> ActiveTags { get; } = [];

    public bool HasActiveTags => ActiveTags.Count > 0;

    /// <summary>"All kits", the collection's name, or "AI queue".</summary>
    public string PageTitle
    {
        get
        {
            if (IsQueueShown)
            {
                return LibraryStrings.AiQueue;
            }

            return SelectedCollection is { IsAll: false } collection ? collection.Label : LibraryStrings.AllKits;
        }
    }

    /// <summary>"142 kits · 126 not described", or how many kits wait in the queue.</summary>
    public string PageSubtitle => IsQueueShown ? Queue.CountText : _kitsSubtitle;

    [RelayCommand]
    private void ShowQueue()
    {
        CurrentKit = null;
        SelectedCollection = null;
        IsQueueShown = true;
    }

    [RelayCommand]
    private void ClearTags()
    {
        _activeTags.Clear();
        ShowKits();
    }

    partial void OnSelectedCollectionChanged(CollectionViewModel? value)
    {
        if (value is null)
        {
            return;
        }

        CurrentKit = null;
        IsQueueShown = false;
        ShowKits();
    }

    private void ToggleTag(KitTag tag)
    {
        if (!_activeTags.Remove(tag))
        {
            _activeTags.Add(tag);
        }

        ShowKits();
    }

    /// <summary>Reads the collections anew, e.g. after a scan; the chosen one stays chosen while it exists.</summary>
    private void UpdateCollections()
    {
        IReadOnlyList<CollectionCount> counts = _catalog.GetCollections();
        var all = new CollectionViewModel("", LibraryStrings.AllKits, counts.Sum(collection => collection.Count), isAll: true);
        CollectionViewModel[] collections =
        [
            all,
            .. counts.Select(collection => new CollectionViewModel(
                collection.Name,
                collection.Name.Length == 0 ? LibraryStrings.LooseKits : collection.Name,
                collection.Count,
                isAll: false)),
        ];

        CollectionViewModel? chosen = SelectedCollection;
        Collections = collections;
        if (IsQueueShown)
        {
            return;
        }

        SelectedCollection = chosen is { IsAll: false }
            ? collections.FirstOrDefault(collection => !collection.IsAll && collection.Name == chosen.Name) ?? all
            : all;
    }

    /// <summary>Counts the tags of the kits in view and fills the sidebar and the header's chips.</summary>
    private void UpdateTags(KitQuery query)
    {
        ReadUserTagTones();
        IReadOnlyList<TagCount> counts = _catalog.GetTagCounts(query);
        ILookup<TagKind, TagCount> byKind = counts.ToLookup(count => count.Kind);
        List<TagGroupViewModel> groups = [];
        foreach (TagKind kind in s_tagKindOrder)
        {
            List<TagViewModel> tags = [.. byKind[kind].Select(count => TagFor(count.Kind, count.Name, count.Count))];

            // An active tag no kit in view has any more still shows, so it can be turned off.
            foreach (KitTag active in _activeTags.Where(tag => tag.Kind == kind && !tags.Any(shown => shown.Tag == tag)))
            {
                tags.Add(TagFor(active.Kind, active.Name, 0));
            }

            if (tags.Count > 0)
            {
                groups.Add(new TagGroupViewModel(kind, tags, _kindsShowingAll.Contains(kind), RememberShowAll));
            }
        }

        TagGroups = groups;
        ActiveTags.Clear();
        foreach (TagViewModel active in groups.SelectMany(group => group.Tags).Where(tag => tag.IsActive))
        {
            ActiveTags.Add(active);
        }

        OnPropertyChanged(nameof(HasActiveTags));
        int notDescribed = counts.FirstOrDefault(count => count.Kind == TagKind.Status && count.Name == KitTags.NotDescribed)?.Count ?? 0;
        _kitsSubtitle = notDescribed == 0 ? CountText() : Texts.Format(LibraryStrings.PageSubtitleNotDescribed, CountText(), notDescribed);
        OnPropertyChanged(nameof(PageSubtitle));
    }

    private TagViewModel TagFor(TagKind kind, string name, int count)
    {
        var tag = new KitTag(kind, name);
        TagTone? tone = kind == TagKind.UserTag ? UserTagTone(name) : null;
        return new TagViewModel(tag, count, _activeTags.Contains(tag), ToggleTag, tone);
    }

    private void RememberShowAll(TagKind kind, bool isShowingAll)
    {
        if (isShowingAll)
        {
            _kindsShowingAll.Add(kind);
        }
        else
        {
            _kindsShowingAll.Remove(kind);
        }
    }
}
