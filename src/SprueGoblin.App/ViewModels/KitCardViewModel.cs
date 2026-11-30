using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using SprueGoblin.App.Resources;
using SprueGoblin.Core.Catalog;

namespace SprueGoblin.App.ViewModels;

/// <summary>
/// One kit in the library's grid and details list. The cover arrives later, loaded in the background. A card lives
/// as long as the library and is updated in place, so the selection and the cover survive a refresh.
/// </summary>
public sealed partial class KitCardViewModel : ObservableObject
{
    /// <summary>A card shows this many tags at most.</summary>
    public const int MaximumTags = 3;

    /// <summary>The cover shows this many of the user's tags; more are counted as "+2".</summary>
    public const int MaximumCoverTags = 2;

    private readonly Action<KitTag>? _toggleTag;
    private readonly Func<string, TagTone>? _userTagTone;
    private QueueItemViewModel? _queueItem;

    /// <param name="toggleTag">Filters the library by a tag clicked on the card.</param>
    /// <param name="userTagTone">The colour the user chose for one of their tags.</param>
    public KitCardViewModel(KitSummary summary, Action<KitTag>? toggleTag = null, Func<string, TagTone>? userTagTone = null)
    {
        _toggleTag = toggleTag;
        _userTagTone = userTagTone;
        Summary = summary;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(
        nameof(Title), nameof(Details), nameof(Subtitle), nameof(Collection), nameof(Faction), nameof(UnitType),
        nameof(PartCount), nameof(Tags), nameof(HasTags), nameof(CoverTags), nameof(HasCoverTags), nameof(MoreCoverTagsText),
        nameof(CoverTagsToolTip))]
    public partial KitSummary Summary { get; private set; }

    public long Id => Summary.Id;

    public string Title => Summary.Title;

    /// <summary>"MakerSun · 43 parts", or just the parts when the creator is unknown.</summary>
    public string Details => PartsWith(Summary.Creator);

    /// <summary>"Dusk Guard · 7 parts": the faction once the AI named one, else the creator.</summary>
    public string Subtitle => PartsWith(Summary.Faction ?? Summary.Creator);

    public string Collection => Summary.Collection;

    public string? Faction => Summary.Faction;

    /// <summary>The AI's unit type in the user's language.</summary>
    public string? UnitType => Summary.UnitType is { } unitType ? TagViewModel.UnitTypeName(unitType) : null;

    public int PartCount => Summary.PartCount;

    /// <summary>The user's tags first, then the AI's, at most <see cref="MaximumTags"/>.</summary>
    public IReadOnlyList<TagViewModel> Tags =>
    [
        .. (Summary.UserTags ?? []).Select(tag => new KitTag(TagKind.UserTag, tag))
            .Concat((Summary.AiTags ?? []).Select(tag => new KitTag(TagKind.AiTag, tag)))
            .Take(MaximumTags)
            .Select(tag => new TagViewModel(tag, count: 0, isActive: false, _toggleTag, tag.Kind == TagKind.UserTag ? _userTagTone?.Invoke(tag.Name) : null)),
    ];

    public bool HasTags => Tags.Count > 0;

    /// <summary>The user's own tags for the cover, in their colours, at most <see cref="MaximumCoverTags"/>.</summary>
    public IReadOnlyList<TagViewModel> CoverTags =>
    [
        .. UserTags.Take(MaximumCoverTags)
            .Select(tag => new TagViewModel(new KitTag(TagKind.UserTag, tag), count: 0, isActive: false, _toggleTag, _userTagTone?.Invoke(tag))),
    ];

    public bool HasCoverTags => UserTags.Count > 0;

    /// <summary>"+2" when the user gave the kit more tags than the cover shows; null otherwise.</summary>
    public string? MoreCoverTagsText => UserTags.Count > MaximumCoverTags ? $"+{UserTags.Count - MaximumCoverTags}" : null;

    /// <summary>All of the user's tags, for the tooltip on the cover's tags.</summary>
    public string? CoverTagsToolTip => HasCoverTags ? string.Join(", ", UserTags) : null;

    private IReadOnlyList<string> UserTags => Summary.UserTags ?? [];

    [ObservableProperty]
    public partial Bitmap? Cover { get; set; }

    /// <summary>
    /// True when the cover is a picture that came with the kit, which fills the card; a render has a clear
    /// background and is shown whole.
    /// </summary>
    [ObservableProperty]
    public partial bool IsCoverPhoto { get; set; }

    // The badge on the cover: one at most, the most urgent wins.

    /// <summary>The AI is asked about this kit right now.</summary>
    public bool IsDescribing => _queueItem is { IsRunning: true };

    /// <summary>The last try failed; the kit waits in the queue with the reason.</summary>
    public bool HasFailed => !IsDescribing && _queueItem is { HasFailed: true };

    public string? FailureText => HasFailed ? _queueItem?.Problem : null;

    public bool IsQueued => _queueItem is { IsWaiting: true };

    /// <summary>The AI has described the kit, and it is not in the queue again.</summary>
    public bool IsDescribed => _queueItem is null && Summary.IsDescribed;

    /// <summary>The details list's AI column.</summary>
    public string AiStateText
    {
        get
        {
            if (_queueItem is { } item)
            {
                return item.StateText;
            }

            return Summary.IsDescribed ? LibraryStrings.AiStateDescribed : LibraryStrings.TagNotDescribed;
        }
    }

    /// <summary>Takes the latest from the catalog; a new cover source drops the old cover so it is loaded anew.</summary>
    public void Update(KitSummary summary)
    {
        if (summary == Summary)
        {
            return;
        }

        bool coverChanged = summary.CoverPicturePath != Summary.CoverPicturePath || summary.CoverFingerprint != Summary.CoverFingerprint;
        Summary = summary;
        OnPropertyChanged(nameof(IsDescribed));
        OnPropertyChanged(nameof(AiStateText));
        if (coverChanged)
        {
            Cover = null;
            IsCoverPhoto = false;
        }
    }

    /// <summary>The kit's row in the AI's queue; null when it is not in the queue.</summary>
    public void SetQueueItem(QueueItemViewModel? item)
    {
        // Rows change in place, so a comparison with the old one says nothing: always tell the badges.
        _queueItem = item;
        OnPropertyChanged(nameof(IsDescribing));
        OnPropertyChanged(nameof(HasFailed));
        OnPropertyChanged(nameof(FailureText));
        OnPropertyChanged(nameof(IsQueued));
        OnPropertyChanged(nameof(IsDescribed));
        OnPropertyChanged(nameof(AiStateText));
    }

    private string PartsWith(string? name)
    {
        return name is null
            ? Texts.ForCount(Summary.PartCount, LibraryStrings.CardPart, LibraryStrings.CardParts)
            : Texts.ForCount(Summary.PartCount, LibraryStrings.CardCreatorPart, LibraryStrings.CardCreatorParts, name);
    }
}
