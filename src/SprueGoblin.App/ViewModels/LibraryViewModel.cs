using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SprueGoblin.App.Resources;
using SprueGoblin.App.Services;
using SprueGoblin.Core;
using SprueGoblin.Core.Catalog;
using SprueGoblin.Core.Diagnostics;
using SprueGoblin.Core.Enrichment;
using SprueGoblin.Core.Scanning;
using SprueGoblin.Meshes;

namespace SprueGoblin.App.ViewModels;

/// <summary>
/// The library page: the kits as cards, searchable, kept up to date by scanning the model folders and rendering
/// the previews they are missing.
/// </summary>
public sealed partial class LibraryViewModel : ObservableObject
{
    private readonly CatalogDatabase _catalog;
    private readonly List<string> _sources;
    private readonly Action<IReadOnlyList<string>>? _saveSources;
    private readonly IFolderPicker? _folderPicker;
    private readonly IFilePicker? _filePicker;
    private readonly LibraryScanner _scanner;
    private readonly PreviewWorker _previewWorker;
    private readonly ICoverLoader _covers;
    private readonly Func<long, Action, QueueViewModel, KitPageViewModel>? _openKit;
    private readonly ISystemActions? _system;
    private readonly AppSettings? _settings;

    // Cards are kept across searches, so a cover is decoded once and not again on every keystroke.
    private readonly Dictionary<long, KitCardViewModel> _cards = [];

    /// <param name="openKit">Makes the page of a kit; it gets an action that closes the page again, and the queue.</param>
    /// <param name="createEnrichmentRunner">Asks the AI server in the settings; gives null while none is set up.</param>
    /// <param name="queue">The app's AI queue; without one (tests) the library makes its own.</param>
    /// <param name="system">Shows a kit in the file manager.</param>
    /// <param name="settings">Where the grid's card size and the chosen view are kept; saved when the app closes.</param>
    /// <param name="saveSources">Keeps the sources after the user added some.</param>
    public LibraryViewModel(
        CatalogDatabase catalog,
        IReadOnlyList<string> sources,
        PreviewWorker previewWorker,
        ICoverLoader covers,
        Func<long, Action, QueueViewModel, KitPageViewModel>? openKit = null,
        Func<EnrichmentRunner?>? createEnrichmentRunner = null,
        EnrichmentQueue? queue = null,
        ISystemActions? system = null,
        AppSettings? settings = null,
        Action<IReadOnlyList<string>>? saveSources = null,
        IFolderPicker? folderPicker = null,
        IFilePicker? filePicker = null)
    {
        _system = system;
        _saveSources = saveSources;
        _folderPicker = folderPicker;
        _filePicker = filePicker;
        CardWidth = settings?.CardWidth ?? DefaultCardWidth;
        SidebarWidth = settings?.SidebarWidth ?? DefaultSidebarWidth;
        Layout = settings?.LibraryShowsDetails == true ? KitLayout.Details : KitLayout.Cards;
        _settings = settings;
        Queue = new QueueViewModel(queue ?? new EnrichmentQueue(catalog, createEnrichmentRunner ?? (() => null)), catalog, CardFor, covers, OpenKit);
        Queue.Refreshed += OnQueueRefreshed;
        SelectedKits.CollectionChanged += OnSelectionChanged;
        _catalog = catalog;
        _sources = [.. sources];
        _scanner = new LibraryScanner(catalog);
        _previewWorker = previewWorker;
        _covers = covers;
        _openKit = openKit;
        Activity = new ActivityViewModel(StopWork, ShowAdded);
    }

    public ObservableCollection<KitCardViewModel> Kits { get; } = [];

    /// <summary>Gets a summary of every scan and the folders that could not be read.</summary>
    public IAppLog Log { get; init; } = NullAppLog.Instance;

    /// <summary>The kit page shown over the grid; null while the grid is shown. The grid keeps its place meanwhile.</summary>
    [ObservableProperty]
    public partial KitPageViewModel? CurrentKit { get; set; }

    /// <summary>The AI's queue, shown in its own view and marked on the cards.</summary>
    public QueueViewModel Queue { get; }

    [RelayCommand]
    private void OpenKit(KitCardViewModel? card)
    {
        if (card is not null)
        {
            OpenKit(card.Id);
        }
    }

    private void OpenKit(long kitId)
    {
        if (_openKit is not null)
        {
            CurrentKit = _openKit(kitId, CloseKit, Queue);
            CurrentKit.PartTurned += ReloadCoversOf;
        }
    }

    /// <summary>
    /// Loads the cover of every card that shows a part anew, after the part was turned and drawn again: a card keeps
    /// the picture it loaded, and copies of the part may be the cover of other kits too.
    /// </summary>
    public void ReloadCoversOf(string fingerprint)
    {
        foreach (KitCardViewModel card in _cards.Values.Where(card => card.Summary.CoverFingerprint == fingerprint))
        {
            card.Cover = null;
            _covers.LoadOne(card);
        }
    }

    /// <summary>Back to the grid, shown again in case the page changed a title, tags or the AI's answer.</summary>
    private void CloseKit()
    {
        CurrentKit = null;
        UpdateCollections();
        ShowKits();
    }

    [ObservableProperty]
    public partial string SearchText { get; set; } = "";

    /// <summary>What is going on: scanning, rendering, or how many kits are shown.</summary>
    [ObservableProperty]
    public partial string Status { get; set; } = "";

    /// <summary>The text in place of the grid when it is empty; null while there are kits to show.</summary>
    [ObservableProperty]
    public partial string? EmptyText { get; set; }

    /// <summary>Shows the kits matching the search, from the catalog as it is.</summary>
    public void ShowKits()
    {
        KitQuery query = Query;
        IReadOnlyList<KitSummary> summaries = _catalog.Search(query);
        Kits.Clear();
        foreach (KitSummary summary in summaries)
        {
            KitCardViewModel card = CardFor(summary);
            card.SetQueueItem(Queue.ItemFor(card.Id));
            Kits.Add(card);
        }

        UpdateTags(query);

        EmptyText = EmptyTextFor(summaries.Count);
        Status = CountText();
        _covers.Load(Kits);
    }

    partial void OnSearchTextChanged(string value)
    {
        ShowKits();
    }

    /// <summary>
    /// Shows what the catalog knows at once, then scans every source, shows the result, and renders the
    /// previews that are missing, filling in covers as they come.
    /// </summary>
    [RelayCommand(IncludeCancelCommand = true)]
    private async Task RefreshAsync(CancellationToken cancellationToken)
    {
        try
        {
            await RefreshCoreAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Cancelled, e.g. by closing the window. The command would rethrow this on the UI thread and end the
            // app; the catalog already holds whatever was finished.
        }
    }

    /// <summary>Scanning and rendering still going, which needs the catalog until it ends.</summary>
    public IReadOnlyList<Task> RunningWork()
    {
        return RefreshCommand.ExecutionTask is { IsCompleted: false } running ? [running] : [];
    }

    /// <summary>Cancels what <see cref="RunningWork"/> lists; what is finished stays in the catalog.</summary>
    public void StopWork()
    {
        RefreshCancelCommand.Execute(null);
    }

    private async Task RefreshCoreAsync(CancellationToken cancellationToken)
    {
        ActivityRun run = BeginActivity();
        try
        {
            await ReadSourcesAsync(run, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            FinishActivity(run, stopped: true);
            throw;
        }

        FinishActivity(run, stopped: false);
    }

    private async Task ReadSourcesAsync(ActivityRun run, CancellationToken cancellationToken)
    {
        UpdateCollections();
        ShowKits();
        foreach (string missing in _sources.Where(source => !Directory.Exists(source) && !File.Exists(source)))
        {
            // A disconnected drive or a moved folder: the catalog keeps what it had.
            run.Warnings.Add(Texts.Format(LibraryStrings.FolderUnavailable, missing));
            Log.Warning("Scan", $"{missing}: not found");
        }

        string[] sources = [.. _sources];
        IReadOnlyList<ScanRoot> roots = await Task.Run(() => LibrarySources.Plan(sources), cancellationToken);
        for (int index = 0; index < roots.Count; index++)
        {
            await ScanAsync(roots[index], index, roots.Count, run, cancellationToken);
        }

        UpdateCollections();
        ShowKits();
        run.IsRendering = true;
        Activity.ShowPreparingPreviews();
        await RenderPreviewsAsync(run, cancellationToken);

        // Covers that could not be loaded while rendering (cards created meanwhile) get their render now.
        _covers.Load(Kits);
    }

    /// <summary>
    /// Renders the missing previews, the parts shown as covers first, so the grid fills within seconds; each
    /// cover appears as soon as its render is saved.
    /// </summary>
    private async Task RenderPreviewsAsync(ActivityRun run, CancellationToken cancellationToken)
    {
        string[] coverParts = [.. _catalog.Search(new KitQuery())
            .Where(kit => kit.CoverPicturePath is null)
            .Select(kit => kit.CoverFingerprint)
            .OfType<string>()];

        // A snapshot, since the worker calls back on its own threads while the UI thread may change the cards.
        ILookup<string, KitCardViewModel> cardsByCoverPart = _cards.Values
            .Where(card => card.Summary.CoverFingerprint is not null)
            .ToLookup(card => card.Summary.CoverFingerprint!);

        // The status line too: the kit page shows it, and the card is not there.
        var progress = new Progress<PreviewProgress>(preview =>
        {
            run.PreviewsDone = preview.Done;
            run.PreviewsTotal = preview.Total;
            Activity.ShowRendering(preview);
            Status = Texts.ForCountOf(preview.Total, LibraryStrings.RenderingPreviewsOne, LibraryStrings.RenderingPreviews, preview.Done, preview.Total);
        });

        // Created here on the UI thread, a Progress posts each report back to it: the open kit page may show
        // the new preview, which must happen there.
        IProgress<string> renderedOnUiThread = new Progress<string>(fingerprint => _ = CurrentKit?.ShowRenderedAsync(fingerprint));
        PreviewRunReport report = await _previewWorker.RunAsync(progress, cancellationToken, coverParts, fingerprint =>
        {
            foreach (KitCardViewModel card in cardsByCoverPart[fingerprint])
            {
                _covers.LoadOne(card);
            }

            renderedOnUiThread.Report(fingerprint);
        });

        // The last progress report is posted and may arrive after the activity is finished; the report is final.
        run.PreviewsDone = report.Rendered;
    }

    /// <summary>Scans one root; what could not be read goes into the activity's warnings.</summary>
    private async Task ScanAsync(ScanRoot root, int index, int count, ActivityRun run, CancellationToken cancellationToken)
    {
        var progress = new Progress<ScanProgress>(scan =>
        {
            ShowReading(index, count, root.Directory, scan);
            Status = scan.Phase == ScanPhase.Reading
                ? Texts.ForCountOf(scan.FilesTotal, LibraryStrings.ScanningOne, LibraryStrings.Scanning, scan.FilesDone, scan.FilesTotal)
                : Activity.StepText ?? Status;
        });
        try
        {
            ScanReport report = await _scanner.ScanAsync(root, progress, cancellationToken);
            Log.Info("Scan", ScanSummary(root, report));
            if (report.LibraryLooksEmpty)
            {
                run.Warnings.Add(Texts.Format(LibraryStrings.LibraryLooksEmpty, root.Directory));
                Log.Warning("Scan", $"{root.Directory}: no kits found where the catalog has some; the catalog keeps them");
            }

            if (report.UnreadableFolders > 0)
            {
                run.Warnings.Add(Texts.ForCount(report.UnreadableFolders, ActivityStrings.UnreadableFoldersOne, ActivityStrings.UnreadableFolders));
            }

            if (report.UnreadableFiles > 0)
            {
                run.Warnings.Add(Texts.ForCount(report.UnreadableFiles, ActivityStrings.UnreadableFilesOne, ActivityStrings.UnreadableFiles));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // A disconnected drive or a folder without permission: the catalog keeps what it had.
            run.Warnings.Add(Texts.Format(LibraryStrings.FolderUnavailable, root.Directory));
            Log.Warning("Scan", $"{root.Directory}: can't be read", e);
        }
    }

    private static string ScanSummary(ScanRoot root, ScanReport report)
    {
        string seconds = report.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture);
        return $"{root.Directory}: {report.Kits} kits, {report.Meshes} meshes, {report.Pictures} pictures, "
            + $"{report.Attachments} other files, {report.JunkFiles} junk files, {report.DuplicateGroups} sets of copies, "
            + $"{report.FilesRead} files read, {report.OfflineFiles} offline files, "
            + $"{report.UnreadableFiles} unreadable files, {report.UnreadableFolders} unreadable folders, in {seconds} s";
    }

    private KitCardViewModel CardFor(KitSummary summary)
    {
        if (_cards.TryGetValue(summary.Id, out KitCardViewModel? card))
        {
            card.Update(summary);
            return card;
        }

        card = new KitCardViewModel(summary, ToggleTag, UserTagTone);
        _cards[summary.Id] = card;
        return card;
    }

    private string? EmptyTextFor(int count)
    {
        if (count > 0)
        {
            return null;
        }

        if (!string.IsNullOrWhiteSpace(SearchText))
        {
            return Texts.Format(LibraryStrings.NoMatches, SearchText.Trim());
        }

        return IsFiltering ? LibraryStrings.NoFilterMatches : LibraryStrings.NoKits;
    }

    private string CountText()
    {
        return IsFiltering
            ? Texts.ForCount(Kits.Count, LibraryStrings.MatchCount, LibraryStrings.MatchesCount)
            : Texts.ForCount(Kits.Count, LibraryStrings.KitCount, LibraryStrings.KitsCount);
    }
}
