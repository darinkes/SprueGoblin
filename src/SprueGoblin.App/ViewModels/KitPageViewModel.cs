using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SprueGoblin.App.Resources;
using SprueGoblin.App.Services;
using SprueGoblin.Core.Catalog;
using SprueGoblin.Core.Enrichment;
using SprueGoblin.Core.Scanning;
using SprueGoblin.Meshes;

namespace SprueGoblin.App.ViewModels;

/// <summary>
/// One kit: what is known about it, its pictures, and its parts with their previews, to pick and open in the
/// slicer.
/// </summary>
public sealed partial class KitPageViewModel : ObservableObject
{
    // Unsupported parts are selected by default, but a big kit is better picked from by hand than sent whole.
    private const int MaximumDefaultSelection = 20;
    private const int PartPreviewWidth = 240;
    private const int PictureWidth = 480;

    private readonly ISystemActions _system;
    private readonly CatalogDatabase _catalog;
    private readonly PreviewStore _previews;
    private readonly IImageLoader _images;
    private readonly Action _close;
    private readonly CancellationTokenSource _loading = new();
    private readonly string _kitFolder;
    private readonly string _archiveCache;
    private readonly QueueViewModel? _queue;

    /// <summary>Draws a turned part again at once; null where nothing renders (some tests).</summary>
    private readonly PreviewWorker? _previewWorker;

    /// <param name="queue">The AI's queue, which describes the kit; null where there is none (some tests).</param>
    /// <param name="archiveCache">Where parts inside ZIP archives are unpacked for the slicer; a temporary folder if null.</param>
    public KitPageViewModel(
        CatalogDatabase catalog,
        long kitId,
        PreviewStore previews,
        IImageLoader images,
        ISystemActions system,
        Action close,
        QueueViewModel? queue = null,
        Func<AnswerGuide>? answerGuide = null,
        PreviewWorker? previewWorker = null,
        string? archiveCache = null)
    {
        _archiveCache = archiveCache ?? Path.Combine(Path.GetTempPath(), "SprueGoblin", "archive-cache");
        _guide = answerGuide?.Invoke() ?? AnswerGuide.Empty;
        _previewWorker = previewWorker;
        _system = system;
        _queue = queue;
        if (queue is not null)
        {
            queue.Refreshed += OnQueueRefreshed;
        }

        _catalog = catalog;
        _close = close;
        CatalogKit kit = catalog.GetKit(kitId) ?? throw new ArgumentException($"There is no kit {kitId}.", nameof(kitId));
        Kit = kit;
        Title = kit.DisplayTitle;
        Tags = [.. catalog.GetTags(kitId)];
        _userTags = catalog.GetUserTags();
        _kitFolder = LibraryLayout.FullPath(kit.RootPath, kit.RelativePath);

        IReadOnlyList<CatalogFile> files = catalog.GetFiles(kitId);
        IReadOnlyDictionary<string, MeshFacts> facts = catalog.GetMeshFactsForKit(kitId);
        // Unsupported parts first: they are what a filament printer needs.
        Parts = [.. files
            .Where(file => file.Kind.IsMesh())
            .Select(file => new PartViewModel(file, FullPath(file), PathInKit(file), facts.GetValueOrDefault(file.Fingerprint), OnSelectionChanged))
            .OrderBy(part => part.IsSupported)];
        IReadOnlyDictionary<string, int> turns = catalog.GetMeshTurns();
        foreach (PartViewModel part in Parts)
        {
            part.QuarterTurns = turns.GetValueOrDefault(part.File.Fingerprint);
        }

        _previews = previews;
        _images = images;
        Pictures = [.. files
            .Where(file => file.Kind == FileKind.Image && file.IsBestPicture && file.PictureOf is null)
            .Select(file => new PictureViewModel(FullPath(file)))];

        SelectUnsupported(onlyIfFew: true);
        LoadEdits();
        Enrichment = catalog.GetEnrichment(kitId);
        _ = LoadImagesAsync(previews, images, _loading.Token);
    }

    public CatalogKit Kit { get; }

    /// <summary>The user's title if they gave one, else the scanned one.</summary>
    [ObservableProperty]
    public partial string Title { get; set; }

    [ObservableProperty]
    public partial bool IsEditingTitle { get; set; }

    [ObservableProperty]
    public partial string TitleDraft { get; set; } = "";

    /// <summary>The kit's tags, each saved as soon as it is added or removed.</summary>
    public ObservableCollection<string> Tags { get; }

    public bool HasTags => Tags.Count > 0;

    /// <summary>The kit's tags with the colours the user chose for them.</summary>
    public IReadOnlyList<TagViewModel> TagChips => [.. Tags.Select(TagFor)];

    /// <summary>What is typed into the tag box; filters <see cref="SuggestedTags"/>.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SuggestedTags), nameof(HasSuggestedTags))]
    public partial string NewTag { get; set; } = "";

    /// <summary>
    /// The user's tags this kit doesn't have yet, most used first, narrowed to those containing what is typed: to
    /// pick one instead of typing it again.
    /// </summary>
    public IReadOnlyList<TagViewModel> SuggestedTags
    {
        get
        {
            string typed = NewTag.Trim();
            return
            [
                .. _userTags
                    .Where(tag => !Tags.Contains(tag.Name, StringComparer.OrdinalIgnoreCase))
                    .Where(tag => tag.Name.Contains(typed, StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(tag => tag.KitCount)
                    .ThenBy(tag => tag.Name, StringComparer.OrdinalIgnoreCase)
                    .Select(tag => TagFor(tag.Name)),
            ];
        }
    }

    public bool HasSuggestedTags => SuggestedTags.Count > 0;

    // The user's tags in the whole catalog, for the suggestions and the colours; read anew after each change.
    private IReadOnlyList<UserTag> _userTags = [];

    /// <summary>"by MakerSun · dusk_guard · CC BY-NC-SA · published 30/11/2017", what is known of it.</summary>
    public string Info
    {
        get
        {
            List<string> parts = [];
            if (Kit.Source.Creator is { } creator)
            {
                parts.Add(Texts.Format(KitStrings.ByCreator, creator));
            }

            parts.Add(Kit.Collection);
            if (Kit.Source.License is { } license)
            {
                parts.Add(license);
            }

            if (Kit.Source.PublishedOn is { } published)
            {
                parts.Add(Texts.Format(KitStrings.PublishedOn, published));
            }

            if (Kit.DownloadedOn is { } downloaded)
            {
                parts.Add(Texts.Format(KitStrings.DownloadedOn, downloaded));
            }

            return string.Join(" · ", parts.Where(part => part.Length > 0));
        }
    }

    public string? Description => Kit.Source.Description;

    public bool HasSource => Kit.Source.Url is not null;

    public string SourceText => Kit.Source.Site is { } site ? Texts.Format(KitStrings.OpenSource, site) : KitStrings.OpenSourceUnnamed;

    public IReadOnlyList<PartViewModel> Parts { get; }

    public IReadOnlyList<PictureViewModel> Pictures { get; }

    public bool HasPictures => Pictures.Count > 0;

    public string SelectionText => Texts.ForCountOf(Parts.Count, KitStrings.SelectedOfOne, KitStrings.Selected, SelectedParts.Count, Parts.Count);

    /// <summary>What the AI said about the kit; null until it has been described.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasEnrichment), nameof(ShowsAi), nameof(AiFacts), nameof(AiDescription), nameof(AiTags), nameof(HasAiTags), nameof(AiNote), nameof(DescribeText), nameof(IsAnswerOutdated))]
    [NotifyPropertyChangedFor(nameof(AiExchangeText), nameof(HasAiExchange))]
    public partial StoredEnrichment? Enrichment { get; set; }

    /// <summary>What the AI was asked and what it answered, for a problem report; null for answers from before.</summary>
    public string? AiExchangeText => Enrichment is { } stored ? AiExchange.ReportText(stored) : null;

    public bool HasAiExchange => AiExchangeText is not null;

    /// <summary>The exchange went onto the clipboard; the button says so until the answer changes.</summary>
    [ObservableProperty]
    public partial bool IsAiExchangeCopied { get; set; }

    [RelayCommand]
    private async Task CopyAiExchangeAsync()
    {
        if (AiExchangeText is { } text)
        {
            await _system.CopyTextAsync(text);
            IsAiExchangeCopied = true;
        }
    }

    public bool HasEnrichment => Enrichment is not null;

    /// <summary>Whether the kit can be sent to the AI's queue; also without an AI server, where it then waits.</summary>
    public bool CanDescribe => _queue is not null;

    /// <summary>Whether an AI server is set up; without one, a queued kit waits until one is chosen.</summary>
    public bool HasAi => _queue?.HasAi == true;

    /// <summary>The AI panel shows an answer from earlier even when no server is set up any more.</summary>
    public bool ShowsAi => HasEnrichment || CanDescribe || IsCorrected;

    /// <summary>The AI is asked about this kit right now.</summary>
    public bool IsDescribing => QueueItem is { IsRunning: true };

    /// <summary>The kit waits in the AI's queue.</summary>
    public bool IsQueued => QueueItem is { IsWaiting: true };

    /// <summary>The last try failed; the kit waits in the queue with the reason.</summary>
    public bool HasFailed => QueueItem is { HasFailed: true };

    /// <summary>The kit is in the AI's queue, waiting, running or failed.</summary>
    public bool IsInQueue => QueueItem is not null;

    /// <summary>"Waiting in the AI queue", "Asking qwen3.5:35b-a3b…" or why the last try failed; null outside the queue.</summary>
    public string? QueueStateText
    {
        get
        {
            if (QueueItem is not { } item)
            {
                return null;
            }

            if (item.IsRunning)
            {
                return Texts.Format(KitStrings.Describing, _queue?.ModelName);
            }

            if (item.Problem is { } problem)
            {
                return Texts.Format(KitStrings.DescribeFailed, problem);
            }

            return HasAi ? KitStrings.QueuedForAi : KitStrings.QueuedWithoutAi;
        }
    }

    private QueueItemViewModel? QueueItem => _queue?.ItemFor(Kit.Id);

    /// <summary>"Dusk Guard · Infantry · stands in for Pike Goblins", leaving out what the AI did not name.</summary>
    public string? AiFacts
    {
        get
        {
            if (!HasEnrichment && !IsCorrected)
            {
                return null;
            }

            string?[] facts = [ShownFaction, TagViewModel.UnitTypeName(ShownUnitType), ShownProxyFor.Length > 0 ? Texts.Format(KitStrings.StandsInFor, ShownProxyFor) : null];
            return string.Join(" · ", facts.Where(fact => !string.IsNullOrEmpty(fact)));
        }
    }

    /// <summary>The AI's description, or the user's correction of it.</summary>
    public string? AiDescription => HasEnrichment || IsCorrected ? ShownDescription : null;

    /// <summary>The AI's tags, less those the user took off.</summary>
    public IReadOnlyList<string> AiTags => ShownAiTags;

    public bool HasAiTags => AiTags.Count > 0;

    /// <summary>"Described by qwen3.5:35b-a3b on 30/11/2026, 70% sure"; the model's own guess, not a measurement.</summary>
    public string? AiNote => Enrichment is { } stored
        ? Texts.Format(KitStrings.DescribedBy, stored.Model, stored.CreatedAt.ToLocalTime().DateTime, stored.Enrichment.Confidence)
        : null;

    public string DescribeText => HasEnrichment ? KitStrings.DescribeAgain : KitStrings.Describe;

    /// <summary>The answer was given to an older question; the page suggests describing the kit again.</summary>
    public bool IsAnswerOutdated => Enrichment?.IsFromOlderPrompt == true;

    /// <summary>A message after an action, such as a missing slicer; null when there is nothing to say.</summary>
    [ObservableProperty]
    public partial string? Message { get; set; }

    private List<PartViewModel> SelectedParts => [.. Parts.Where(part => part.IsSelected)];

    /// <summary>A part was turned and drawn again, by fingerprint: library cards that show it need their cover anew.</summary>
    public event Action<string>? PartTurned;

    /// <summary>
    /// Turns a part, and every copy of it, a quarter about its X axis and draws it again: a mesh exported with Y up
    /// lies on its back, and nothing in the file says so. The turn is kept for the next scan and for the AI's pictures;
    /// the file itself is not changed.
    /// </summary>
    [RelayCommand]
    private async Task TurnPartAsync(PartViewModel part)
    {
        if (_previewWorker is not { } worker || part.IsTurning)
        {
            return;
        }

        int turns = (part.QuarterTurns + 1) % 4;
        string fingerprint = part.File.Fingerprint;
        _catalog.SetMeshTurns(fingerprint, turns);
        PartViewModel[] copies = [.. Parts.Where(other => other.File.Fingerprint == fingerprint)];
        foreach (PartViewModel copy in copies)
        {
            copy.QuarterTurns = turns;
            copy.IsTurning = true;
            copy.Preview = null;
        }

        var candidate = new PreviewCandidate(fingerprint, part.FullPath, part.File.Kind, RendererVersion: null, HasFailed: false, part.File.Size, turns);
        try
        {
            MeshFacts? facts = await Task.Run(() => worker.RenderOne(candidate, _loading.Token), _loading.Token);
            foreach (PartViewModel copy in copies)
            {
                copy.Facts = facts;
                copy.IsTurning = false;
            }

            await ShowRenderedAsync(fingerprint);
            PartTurned?.Invoke(fingerprint);
        }
        catch (OperationCanceledException) when (_loading.IsCancellationRequested)
        {
            // The page was closed; the next preview run draws the part.
        }
    }

    /// <summary>Shows a preview rendered while the page is open; call on the UI thread.</summary>
    public async Task ShowRenderedAsync(string fingerprint)
    {
        foreach (PartViewModel part in Parts.Where(part => part.File.Fingerprint == fingerprint && part.Preview is null))
        {
            try
            {
                part.Preview = await _images.LoadAsync(_previews.MainPath(fingerprint), PartPreviewWidth, _loading.Token);
            }
            catch (OperationCanceledException)
            {
                // The page was closed meanwhile.
                return;
            }
        }
    }

    /// <summary>
    /// Sends the selected parts to the slicer. Bambu Studio refuses to import different file types together,
    /// so a mixed selection sends the largest group of one type and says what was left.
    /// </summary>
    [RelayCommand(CanExecute = nameof(HasSelection))]
    private async Task OpenInSlicerAsync()
    {
        List<PartViewModel> selected = SelectedParts;
        IGrouping<string, PartViewModel> largestType = selected
            .GroupBy(part => Path.GetExtension(part.FullPath).ToUpperInvariant())
            .OrderByDescending(group => group.Count())
            .First();
        PartViewModel[] sent = [.. largestType];
        string[]? files = await FilesOnDiskAsync(sent);
        if (files is null)
        {
            return;
        }

        if (!_system.OpenInSlicer(files))
        {
            Message = KitStrings.NoSlicer;
            return;
        }

        int left = selected.Count - sent.Length;
        Message = left == 0
            ? Texts.ForCount(sent.Length, KitStrings.OpenedInSlicerOne, KitStrings.OpenedInSlicer)
            : Texts.ForCount(sent.Length, KitStrings.OpenedOneTypeOne, KitStrings.OpenedOneType, largestType.Key.TrimStart('.')) + " " + Texts.ForCount(left, KitStrings.LeftOverOne, KitStrings.LeftOver);
    }

    /// <summary>
    /// The parts as files on disk: the slicer can't read inside a ZIP, so those parts are unpacked into the app's
    /// own cache first, never next to the archive. Null, with a message, when that fails.
    /// </summary>
    private async Task<string[]?> FilesOnDiskAsync(PartViewModel[] parts)
    {
        string[] paths = [.. parts.Select(part => part.FullPath)];
        if (!paths.Any(path => LibraryArchives.TrySplit(path, out _, out _)))
        {
            return paths;
        }

        Message = KitStrings.UnpackingForSlicer;
        try
        {
            return await Task.Run(() => paths.Select(path => LibraryFiles.Materialize(path, _archiveCache)).ToArray());
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            Message = Texts.Format(KitStrings.UnpackFailed, e.Message);
            return null;
        }
    }

    private bool HasSelection()
    {
        return Parts.Any(part => part.IsSelected);
    }

    [RelayCommand]
    private void ShowInFolder()
    {
        // A loose kit is a single file; a kit folder is shown with its first part selected, or the ZIP holding it.
        string target = Kit.IsLooseFile ? _kitFolder : LibraryFiles.Container(Parts.FirstOrDefault()?.FullPath ?? _kitFolder);
        _system.Reveal(target);
    }

    [RelayCommand]
    private void OpenSource()
    {
        if (Kit.Source.Url is { } url)
        {
            _system.OpenWebPage(url);
        }
    }

    [RelayCommand]
    private void EditTitle()
    {
        TitleDraft = Title;
        IsEditingTitle = true;
    }

    /// <summary>Saves the edited title; an empty one, or the scanned one, goes back to the scanned title.</summary>
    [RelayCommand]
    private void SaveTitle()
    {
        string draft = TitleDraft.Trim();
        string? userTitle = draft.Length == 0 || draft == Kit.Title ? null : draft;
        _catalog.SetUserTitle(Kit.Id, userTitle);
        Title = userTitle ?? Kit.Title;
        IsEditingTitle = false;
    }

    [RelayCommand]
    private void CancelTitle()
    {
        IsEditingTitle = false;
    }

    [RelayCommand]
    private void AddTag()
    {
        string tag = NewTag.Trim();
        NewTag = "";
        if (tag.Length == 0 || Tags.Contains(tag, StringComparer.OrdinalIgnoreCase))
        {
            return;
        }

        Tags.Add(tag);
        SaveTags();
    }

    [RelayCommand]
    private void RemoveTag(string? tag)
    {
        if (tag is not null && Tags.Remove(tag))
        {
            SaveTags();
        }
    }

    /// <summary>Puts one of the suggested tags on the kit.</summary>
    [RelayCommand]
    private void AddSuggestedTag(string? tag)
    {
        NewTag = "";
        if (tag is null || Tags.Contains(tag, StringComparer.OrdinalIgnoreCase))
        {
            return;
        }

        Tags.Add(tag);
        SaveTags();
    }

    [RelayCommand]
    private void SelectAll()
    {
        SetSelection(_ => true);
    }

    [RelayCommand]
    private void SelectNone()
    {
        SetSelection(_ => false);
    }

    [RelayCommand]
    private void SelectUnsupportedParts()
    {
        SelectUnsupported(onlyIfFew: false);
    }

    /// <summary>
    /// Puts the kit first in the AI's queue and resumes a paused queue: the user asked for this one now. The answer
    /// shows when it comes, also after leaving the page and coming back.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanDescribe))]
    private void Describe()
    {
        _queue?.DescribeNow(Kit.Id);
    }

    [RelayCommand]
    private void RemoveFromQueue()
    {
        _queue?.Remove([Kit.Id]);
    }

    /// <summary>Follows the queue: its state for this kit, and the answer once it has come.</summary>
    private void OnQueueRefreshed()
    {
        OnPropertyChanged(nameof(HasAi));
        OnPropertyChanged(nameof(IsDescribing));
        OnPropertyChanged(nameof(IsQueued));
        OnPropertyChanged(nameof(HasFailed));
        OnPropertyChanged(nameof(IsInQueue));
        OnPropertyChanged(nameof(QueueStateText));
        StoredEnrichment? stored = _catalog.GetEnrichment(Kit.Id);
        if (stored?.CreatedAt != Enrichment?.CreatedAt)
        {
            Enrichment = stored;
        }
    }

    partial void OnEnrichmentChanged(StoredEnrichment? value)
    {
        IsAiExchangeCopied = false;
        IReadOnlyList<PartEnrichment> answered = value?.Enrichment.Parts ?? [];
        foreach (PartViewModel part in Parts)
        {
            part.Ai = answered.FirstOrDefault(answer => answer.Name == part.PathInKit);
        }
    }

    [RelayCommand]
    private void Close()
    {
        // The queue goes on with this kit; the page just stops listening.
        _loading.Cancel();
        if (_queue is not null)
        {
            _queue.Refreshed -= OnQueueRefreshed;
        }

        _close();
    }

    /// <summary>
    /// Selects the parts without supports, the useful ones for a filament printer; if every part has supports,
    /// all of them. With <paramref name="onlyIfFew"/>, a selection of more than a few parts is left empty.
    /// </summary>
    private void SelectUnsupported(bool onlyIfFew)
    {
        bool hasUnsupported = Parts.Any(part => !part.IsSupported);
        Func<PartViewModel, bool> wanted = hasUnsupported ? part => !part.IsSupported : _ => true;
        int count = Parts.Count(wanted);
        if (onlyIfFew && count > MaximumDefaultSelection)
        {
            SetSelection(_ => false);
            return;
        }

        SetSelection(wanted);
    }

    private void SetSelection(Func<PartViewModel, bool> isSelected)
    {
        foreach (PartViewModel part in Parts)
        {
            part.IsSelected = isSelected(part);
        }
    }

    /// <summary>All tags are the user's for now; once Claude adds some, removing one of those needs its own call.</summary>
    private void SaveTags()
    {
        _catalog.SetUserTags(Kit.Id, [.. Tags]);
        ReadUserTags();
    }

    private void ReadUserTags()
    {
        _userTags = _catalog.GetUserTags();
        OnPropertyChanged(nameof(HasTags));
        OnPropertyChanged(nameof(TagChips));
        OnPropertyChanged(nameof(SuggestedTags));
        OnPropertyChanged(nameof(HasSuggestedTags));
    }

    private TagViewModel TagFor(string tag)
    {
        string? tone = _userTags.FirstOrDefault(userTag => userTag.Name == tag)?.Tone;
        return new TagViewModel(new KitTag(TagKind.UserTag, tag), count: 0, isActive: false, tone: UserTagTones.Parse(tone));
    }

    private void OnSelectionChanged()
    {
        OnPropertyChanged(nameof(SelectionText));
        OpenInSlicerCommand.NotifyCanExecuteChanged();
    }

    private string FullPath(CatalogFile file)
    {
        return LibraryLayout.FullPath(Kit.RootPath, file.RelativePath);
    }

    private string PathInKit(CatalogFile file)
    {
        return Kit.IsLooseFile ? Path.GetFileName(file.RelativePath) : file.RelativePath[(Kit.RelativePath.Length + 1)..];
    }

    /// <summary>Pictures first, they are few and at the top; then the parts' previews in list order.</summary>
    private async Task LoadImagesAsync(PreviewStore previews, IImageLoader images, CancellationToken cancellationToken)
    {
        try
        {
            IEnumerable<Task> pictures = Pictures.Select(async picture =>
                picture.Image = await images.LoadAsync(picture.FullPath, PictureWidth, cancellationToken));
            await Task.WhenAll(pictures);
            IEnumerable<Task> parts = Parts.Select(async part =>
                part.Preview = await images.LoadAsync(previews.MainPath(part.File.Fingerprint), PartPreviewWidth, cancellationToken));
            await Task.WhenAll(parts);
        }
        catch (OperationCanceledException)
        {
            // The page was closed before everything was shown.
        }
    }
}
