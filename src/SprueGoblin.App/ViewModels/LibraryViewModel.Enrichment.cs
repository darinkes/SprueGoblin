using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SprueGoblin.App.Resources;
using SprueGoblin.Core.Enrichment;

namespace SprueGoblin.App.ViewModels;

/// <summary>Describing every kit the AI has not seen yet, one after the other, with the progress in the status line.</summary>
public sealed partial class LibraryViewModel
{
    /// <summary>Kits whose content has no answer yet.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanDescribeAll), nameof(DescribeAllText))]
    [NotifyCanExecuteChangedFor(nameof(DescribeAllCommand))]
    public partial int UndescribedCount { get; set; }

    /// <summary>Whether an AI server is set up; the settings may change it at any time.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanDescribeAll))]
    [NotifyCanExecuteChangedFor(nameof(DescribeAllCommand))]
    public partial bool HasAi { get; set; }

    public bool CanDescribeAll => HasAi && UndescribedCount > 0;

    public string DescribeAllText => Texts.ForCount(UndescribedCount, LibraryStrings.DescribeOneKit, LibraryStrings.DescribeKits);

    /// <summary>Kits finished in the running library run, answered or failed; 0 when none runs.</summary>
    [ObservableProperty]
    public partial int DescribeDone { get; set; }

    /// <summary>Kits the running library run works through; 0 when none runs.</summary>
    [ObservableProperty]
    public partial int DescribeTotal { get; set; }

    /// <summary>Why the last run stopped early, e.g. an unreachable server; null when it did not.</summary>
    [ObservableProperty]
    public partial string? DescribeProblem { get; set; }

    /// <summary>Looks again at what there is to describe and whether an AI server is set up.</summary>
    public void UpdateDescribeChoice()
    {
        HasAi = _createEnrichmentRunner?.Invoke() is not null;
        UndescribedCount = _catalog.GetKitsWithoutEnrichment().Count;
    }

    /// <summary>
    /// Asks the AI about every kit without an answer, saving each as it comes. Not while scanning: kits and
    /// previews are still changing then.
    /// </summary>
    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanStartDescribing))]
    private async Task DescribeAllAsync(CancellationToken cancellationToken)
    {
        if (_createEnrichmentRunner?.Invoke() is not { } runner)
        {
            return;
        }

        DescribeProblem = null;
        IReadOnlyList<long> kits = _catalog.GetKitsWithoutEnrichment();
        DescribeDone = 0;
        DescribeTotal = kits.Count;
        var progress = new Progress<EnrichmentProgress>(report =>
        {
            // Reports are posted; one may arrive after the run has ended and reset the numbers.
            if (DescribeTotal > 0)
            {
                DescribeDone = report.Done;
                Status = ProgressText(runner.ModelName, report);
            }
        });
        try
        {
            EnrichmentRunResult result = await runner.RunAsync(kits, progress, cancellationToken);
            Status = ResultText(result);
            DescribeProblem = result.StoppedBecause is { } reason ? Texts.Format(LibraryStrings.DescribeStopped, reason) : null;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Stopped by the user or by closing the window; every answer so far is saved.
            Status = LibraryStrings.DescribeCancelled;
        }

        DescribeTotal = 0;
        DescribeDone = 0;
        UpdateDescribeChoice();
        UpdateFilterChoices();
        ShowKitsKeepingStatus();
    }

    /// <summary>Scanning, rendering and AI work still going, which needs the catalog until it ends.</summary>
    public IReadOnlyList<Task> RunningWork()
    {
        Task?[] work = [RefreshCommand.ExecutionTask, DescribeAllCommand.ExecutionTask, CurrentKit?.DescribeCommand.ExecutionTask];
        return [.. work.OfType<Task>().Where(task => !task.IsCompleted)];
    }

    /// <summary>Cancels everything <see cref="RunningWork"/> lists; what is finished stays in the catalog.</summary>
    public void StopWork()
    {
        RefreshCancelCommand.Execute(null);
        DescribeAllCancelCommand.Execute(null);
        CurrentKit?.DescribeCancelCommand.Execute(null);
    }

    private bool CanStartDescribing()
    {
        return CanDescribeAll && !RefreshCommand.IsRunning;
    }

    private void ShowKitsKeepingStatus()
    {
        string status = Status;
        ShowKits();
        Status = status;
    }

    private static string ProgressText(string model, EnrichmentProgress report)
    {
        if (report.TimeLeft is not { } left || report.Done == 0)
        {
            return Texts.Format(LibraryStrings.DescribingKits, model, report.Done, report.Total);
        }

        int minutes = Math.Max(1, (int)Math.Ceiling(left.TotalMinutes));
        return Texts.Format(LibraryStrings.DescribingKitsTimeLeft, model, report.Done, report.Total, minutes);
    }

    private static string ResultText(EnrichmentRunResult result)
    {
        return result.Failed == 0
            ? Texts.ForCount(result.Enriched, LibraryStrings.DescribedOneKit, LibraryStrings.DescribedKits)
            : Texts.Format(LibraryStrings.DescribedKitsSomeFailed, result.Enriched, result.Failed);
    }
}
