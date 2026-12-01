using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SprueGoblin.App.Resources;
using SprueGoblin.Meshes;

namespace SprueGoblin.App.ViewModels;

/// <summary>What the library is busy with, for the card's icon.</summary>
public enum ActivityKind
{
    Add,
    Remove,
    Update,
}

public enum ActivityResultKind
{
    Added,
    Removed,
    Warning,
    Info,
}

/// <summary>One line of what came of an activity: "+12 kits · 340 parts".</summary>
public sealed record ActivityResultViewModel(string Text, ActivityResultKind Kind);

/// <summary>
/// The card over the library while folders or files are added, removed or read again: what is happening, how far it
/// got, and afterwards what changed. It stays until dismissed or until the next activity.
/// </summary>
public sealed partial class ActivityViewModel(Action stop, Action showAdded, TimeProvider? time = null) : ObservableObject
{
    // An estimate from the first few previews jumps about; it shows once there is enough to go on.
    private const int PreviewsBeforeEstimate = 5;
    private static readonly TimeSpan s_timeBeforeEstimate = TimeSpan.FromSeconds(3);

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private long _stepStarted;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDone))]
    public partial bool IsVisible { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDone))]
    [NotifyCanExecuteChangedFor(nameof(StopCommand))]
    public partial bool IsRunning { get; private set; }

    /// <summary>Finished, with results to read.</summary>
    public bool IsDone => IsVisible && !IsRunning;

    [ObservableProperty]
    public partial ActivityKind Kind { get; private set; }

    /// <summary>"Adding “war”…", and once done "“war” added".</summary>
    [ObservableProperty]
    public partial string Title { get; private set; } = "";

    /// <summary>"Step 1 of 2 · Reading files".</summary>
    [ObservableProperty]
    public partial string? StepText { get; private set; }

    /// <summary>"1,234 of 5,000 files · cinder_soldier_generic/Brass Behemoth".</summary>
    [ObservableProperty]
    public partial string? Detail { get; private set; }

    /// <summary>From 0 to 1.</summary>
    [ObservableProperty]
    public partial double Progress { get; private set; }

    /// <summary>While the files are still being counted.</summary>
    [ObservableProperty]
    public partial bool IsIndeterminate { get; private set; }

    /// <summary>"About 3 min left"; null while there is no good estimate.</summary>
    [ObservableProperty]
    public partial string? RemainingText { get; private set; }

    public ObservableCollection<ActivityResultViewModel> Results { get; } = [];

    [ObservableProperty]
    public partial bool HasWarnings { get; private set; }

    /// <summary>Kits came in that the user may want to see on their own.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ShowAddedCommand))]
    public partial bool CanShowAdded { get; private set; }

    /// <summary>The card the user had dismissed comes back for the next activity.</summary>
    public void Begin(ActivityKind kind, string title)
    {
        Kind = kind;
        Title = title;
        Results.Clear();
        HasWarnings = false;
        CanShowAdded = false;
        StepText = null;
        Detail = null;
        RemainingText = null;
        Progress = 0;
        IsIndeterminate = true;
        IsRunning = true;
        IsVisible = true;
    }

    /// <summary>Step 1: reading the files of one source after the other.</summary>
    public void ShowReading(int filesDone, int filesTotal, string? where)
    {
        StepText = ActivityStrings.StepReading;
        IsIndeterminate = filesTotal == 0;
        Progress = filesTotal == 0 ? 0 : (double)filesDone / filesTotal;
        string files = Texts.ForCountOf(filesTotal, ActivityStrings.FilesOfOne, ActivityStrings.FilesOf, filesDone, filesTotal);
        Detail = where is null ? files : $"{files} · {where}";
    }

    /// <summary>Still step 1: the files are read, the kits are put together and saved.</summary>
    public void ShowSorting(string? where)
    {
        StepText = ActivityStrings.StepSorting;
        IsIndeterminate = true;
        Detail = where;
    }

    /// <summary>Still step 1: meshes that look alike are read in full to tell copies from look-alikes.</summary>
    public void ShowCheckingDuplicates(int done, int total)
    {
        StepText = ActivityStrings.StepDuplicates;
        IsIndeterminate = total == 0;
        Progress = total == 0 ? 0 : (double)done / total;
        Detail = Texts.ForCountOf(total, ActivityStrings.FilesOfOne, ActivityStrings.FilesOf, done, total);
    }

    /// <summary>Step 2 starts: which previews are missing is not known yet.</summary>
    public void ShowPreparingPreviews()
    {
        StepText = ActivityStrings.StepPreviews;
        _stepStarted = _time.GetTimestamp();
        IsIndeterminate = true;
        Detail = null;
        RemainingText = null;
    }

    /// <summary>Step 2: rendering the previews that are missing, with the time left once it can be told.</summary>
    public void ShowRendering(PreviewProgress preview)
    {
        if (StepText != ActivityStrings.StepPreviews)
        {
            StepText = ActivityStrings.StepPreviews;
            _stepStarted = _time.GetTimestamp();
        }

        IsIndeterminate = false;
        // The bar and the estimate follow the work, the text the count people can check.
        double fraction = preview.Fraction;
        Progress = fraction;
        Detail = Texts.ForCountOf(preview.Total, ActivityStrings.PreviewsOfOne, ActivityStrings.PreviewsOf, preview.Done, preview.Total);
        TimeSpan elapsed = _time.GetElapsedTime(_stepStarted);
        RemainingText = preview.Done >= PreviewsBeforeEstimate && elapsed >= s_timeBeforeEstimate && fraction is > 0 and < 1
            ? RemainingFor(elapsed / fraction * (1 - fraction))
            : null;
    }

    public void Finish(string title, IReadOnlyList<ActivityResultViewModel> results, bool canShowAdded)
    {
        Title = title;
        foreach (ActivityResultViewModel result in results)
        {
            Results.Add(result);
        }

        HasWarnings = results.Any(result => result.Kind == ActivityResultKind.Warning);
        CanShowAdded = canShowAdded;
        StepText = null;
        Detail = null;
        RemainingText = null;
        Progress = 1;
        IsIndeterminate = false;
        IsRunning = false;
    }

    /// <summary>A read that changed nothing leaves no card behind.</summary>
    public void Hide()
    {
        IsRunning = false;
        IsVisible = false;
    }

    [RelayCommand]
    private void Dismiss()
    {
        Hide();
    }

    [RelayCommand(CanExecute = nameof(IsRunning))]
    private void Stop()
    {
        stop();
    }

    [RelayCommand(CanExecute = nameof(CanShowAdded))]
    private void ShowAdded()
    {
        showAdded();
    }

    private static string RemainingFor(TimeSpan left)
    {
        return left < TimeSpan.FromMinutes(1)
            ? ActivityStrings.LessThanAMinuteLeft
            : Texts.Format(ActivityStrings.MinutesLeft, (int)Math.Ceiling(left.TotalMinutes));
    }
}
