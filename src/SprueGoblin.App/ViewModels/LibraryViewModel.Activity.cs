using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SprueGoblin.App.Resources;
using SprueGoblin.Core.Catalog;
using SprueGoblin.Core.Scanning;

namespace SprueGoblin.App.ViewModels;

/// <summary>
/// The activity card: every read of the sources shows what it does and, when done, what changed. Adding and removing
/// say what they are about before the read starts; a read on its own is an update.
/// </summary>
public sealed partial class LibraryViewModel
{
    private ActivityPlan? _nextActivity;
    private IReadOnlySet<long>? _kitsBeforeNextActivity;
    private HashSet<long> _addedKitIds = [];

    /// <summary>The card over the kits while folders and files are read, and what came of it.</summary>
    public ActivityViewModel Activity { get; }

    /// <summary>Only the kits the last activity brought in are shown; a chip clears it.</summary>
    [ObservableProperty]
    public partial bool IsShowingAdded { get; private set; }

    public string AddedFilterText => ActivityStrings.FilterNewlyAdded;

    /// <summary>Every kit in the catalog, to tell afterwards what an activity added or removed.</summary>
    public IReadOnlySet<long> KitIds()
    {
        return _catalog.Search(new KitQuery()).Select(kit => kit.Id).ToHashSet();
    }

    /// <summary>
    /// Tells the next read that the sources changed in the settings, and which kits there were before: the library
    /// is new then, and the kits of removed sources are already gone from the catalog.
    /// </summary>
    public void ExpectSourceChange(IReadOnlyList<string> sourcesBefore, IReadOnlySet<long> kitsBefore)
    {
        string[] added = [.. _sources.Except(sourcesBefore)];
        string[] removed = [.. sourcesBefore.Except(_sources)];
        // Both at once is an update: the title can't name one of them.
        ActivityKind kind = ActivityKind.Update;
        if (removed.Length == 0 && added.Length > 0)
        {
            kind = ActivityKind.Add;
        }
        else if (added.Length == 0 && removed.Length > 0)
        {
            kind = ActivityKind.Remove;
        }
        _nextActivity = new ActivityPlan(kind, kind == ActivityKind.Remove ? removed : added, []);
        _kitsBeforeNextActivity = kitsBefore;
    }

    [RelayCommand]
    private void ClearAddedFilter()
    {
        IsShowingAdded = false;
        ShowKits();
    }

    private void ShowAdded()
    {
        IsShowingAdded = true;
        SelectedCollection = Collections.FirstOrDefault(collection => collection.IsAll);
        ShowKits();
    }

    private ActivityRun BeginActivity()
    {
        ActivityPlan plan = _nextActivity ?? new ActivityPlan(ActivityKind.Update, [], []);
        IReadOnlySet<long> kitsBefore = _kitsBeforeNextActivity ?? KitIds();
        _nextActivity = null;
        _kitsBeforeNextActivity = null;
        Activity.Begin(plan.Kind, RunningTitle(plan));
        return new ActivityRun(plan, kitsBefore);
    }

    /// <summary>What changed, as the card's result lines; a plain update that changed nothing leaves no card.</summary>
    private void FinishActivity(ActivityRun run, bool stopped)
    {
        IReadOnlyList<KitSummary> kits = _catalog.Search(new KitQuery());
        KitSummary[] added = [.. kits.Where(kit => !run.KitsBefore.Contains(kit.Id))];
        HashSet<long> kitsAfter = [.. kits.Select(kit => kit.Id)];
        int removed = run.KitsBefore.Count(id => !kitsAfter.Contains(id));
        List<ActivityResultViewModel> results = [];
        if (added.Length > 0)
        {
            string kitsText = Texts.ForCount(added.Length, ActivityStrings.KitsAddedOne, ActivityStrings.KitsAdded);
            string partsText = Texts.ForCount(added.Sum(kit => kit.PartCount), ActivityStrings.PartsOne, ActivityStrings.Parts);
            results.Add(new ActivityResultViewModel($"{kitsText} · {partsText}", ActivityResultKind.Added));
        }
        else if (run.Plan.Kind == ActivityKind.Add && !stopped)
        {
            results.Add(new ActivityResultViewModel(ActivityStrings.NoNewKits, ActivityResultKind.Warning));
        }

        if (removed > 0)
        {
            results.Add(new ActivityResultViewModel(Texts.ForCount(removed, ActivityStrings.KitsRemovedOne, ActivityStrings.KitsRemoved), ActivityResultKind.Removed));
            if (run.Plan.Kind == ActivityKind.Remove)
            {
                results.Add(new ActivityResultViewModel(ActivityStrings.RemovedKeeps, ActivityResultKind.Info));
            }
        }

        results.AddRange(run.Plan.Notes);
        results.AddRange(run.Warnings.Select(warning => new ActivityResultViewModel(warning, ActivityResultKind.Warning)));
        if (stopped)
        {
            results.Add(new ActivityResultViewModel(StoppedText(run), ActivityResultKind.Warning));
        }

        if (run.PreviewsDone > 0)
        {
            results.Add(new ActivityResultViewModel(
                Texts.ForCount(run.PreviewsDone, ActivityStrings.PreviewsRenderedOne, ActivityStrings.PreviewsRendered), ActivityResultKind.Info));
        }

        _addedKitIds = [.. added.Select(kit => kit.Id)];
        if (IsShowingAdded)
        {
            ShowKits();
        }

        bool changedNothing = added.Length == 0 && removed == 0 && run.Warnings.Count == 0 && !stopped;
        if (run.Plan.Kind == ActivityKind.Update && changedNothing)
        {
            Activity.Hide();
            Status = ActivityStrings.UpToDate;
            return;
        }

        Activity.Finish(DoneTitle(run.Plan), results, canShowAdded: added.Length > 0 && run.KitsBefore.Count > 0);
        Status = CountText();
    }

    /// <summary>Adding nothing still answers the user: what was skipped, or that it is there already.</summary>
    private void ShowNothingAdded(IReadOnlyList<ActivityResultViewModel> notes)
    {
        Activity.Begin(ActivityKind.Add, ActivityStrings.NothingAdded);
        Activity.Finish(ActivityStrings.NothingAdded, notes, canShowAdded: false);
    }

    /// <summary>Where the read stopped: before the kits were saved nothing changed; after it, only previews are missing.</summary>
    private static string StoppedText(ActivityRun run)
    {
        if (!run.IsRendering)
        {
            return ActivityStrings.StoppedReading;
        }

        return run.PreviewsTotal > 0
            ? Texts.Format(ActivityStrings.StoppedRendering, run.PreviewsDone, run.PreviewsTotal)
            : ActivityStrings.StoppedBeforePreviews;
    }

    /// <summary>Step 1 on the card: reading, then saving the kits, then telling copies of meshes from look-alikes.</summary>
    private void ShowReading(int sourceIndex, int sourceCount, string sourcePath, ScanProgress scan)
    {
        string? source = sourceCount > 1 ? Texts.Format(ActivityStrings.SourceOf, sourceIndex + 1, sourceCount, SourceName(sourcePath)) : null;
        switch (scan.Phase)
        {
            case ScanPhase.Saving:
                Activity.ShowSorting(source);
                break;
            case ScanPhase.CheckingDuplicates:
                Activity.ShowCheckingDuplicates(scan.FilesDone, scan.FilesTotal);
                break;
            default:
                string? folder = scan.CurrentPath is { } path && path.LastIndexOf('/') is var slash and > 0 ? path[..slash] : null;
                string? where = source is null ? folder : source + (folder is null ? "" : $" · {folder}");
                Activity.ShowReading(scan.FilesDone, scan.FilesTotal, where);
                break;
        }
    }

    private static string RunningTitle(ActivityPlan plan)
    {
        return plan switch
        {
            { Kind: ActivityKind.Add, Sources.Count: 1 } => Texts.Format(ActivityStrings.Adding, SourceName(plan.Sources[0])),
            { Kind: ActivityKind.Add } => Texts.Format(ActivityStrings.AddingMany, plan.Sources.Count),
            { Kind: ActivityKind.Remove, Sources.Count: 1 } => Texts.Format(ActivityStrings.Removing, SourceName(plan.Sources[0])),
            { Kind: ActivityKind.Remove } => Texts.Format(ActivityStrings.RemovingMany, plan.Sources.Count),
            _ => ActivityStrings.Updating,
        };
    }

    private static string DoneTitle(ActivityPlan plan)
    {
        return plan switch
        {
            { Kind: ActivityKind.Add, Sources.Count: 1 } => Texts.Format(ActivityStrings.Added, SourceName(plan.Sources[0])),
            { Kind: ActivityKind.Add } => Texts.Format(ActivityStrings.AddedMany, plan.Sources.Count),
            { Kind: ActivityKind.Remove, Sources.Count: 1 } => Texts.Format(ActivityStrings.Removed, SourceName(plan.Sources[0])),
            { Kind: ActivityKind.Remove } => Texts.Format(ActivityStrings.RemovedMany, plan.Sources.Count),
            _ => ActivityStrings.Updated,
        };
    }

    /// <summary>"war" for "D:\Minis\war", "mutant.stl" for a file; a drive keeps its whole name.</summary>
    private static string SourceName(string path)
    {
        string name = Path.GetFileName(Path.TrimEndingDirectorySeparator(path));
        return name.Length > 0 ? name : path;
    }

    /// <param name="Sources">The sources added or removed, for the title.</param>
    /// <param name="Notes">Lines the caller already knows, such as dropped items that were skipped.</param>
    private sealed record ActivityPlan(ActivityKind Kind, IReadOnlyList<string> Sources, IReadOnlyList<ActivityResultViewModel> Notes);

    /// <summary>What one read ran into, gathered for the result lines.</summary>
    private sealed class ActivityRun(ActivityPlan plan, IReadOnlySet<long> kitsBefore)
    {
        public ActivityPlan Plan { get; } = plan;

        public IReadOnlySet<long> KitsBefore { get; } = kitsBefore;

        public List<string> Warnings { get; } = [];

        public bool IsRendering { get; set; }

        public int PreviewsDone { get; set; }

        public int PreviewsTotal { get; set; }
    }
}
