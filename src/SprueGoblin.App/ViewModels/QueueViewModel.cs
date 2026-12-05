using System.Collections.ObjectModel;
using System.ComponentModel;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SprueGoblin.App.Resources;
using SprueGoblin.App.Services;
using SprueGoblin.Core.Catalog;
using SprueGoblin.Core.Enrichment;

namespace SprueGoblin.App.ViewModels;

/// <summary>The AI's queue: the kits waiting, the one running, progress, and pausing and resuming.</summary>
public sealed partial class QueueViewModel : ObservableObject
{
    private readonly EnrichmentQueue _queue;
    private readonly CatalogDatabase _catalog;
    private readonly Func<KitSummary, KitCardViewModel> _cardFor;
    private readonly ICoverLoader _covers;
    private readonly Action<long> _openKit;

    /// <param name="cardFor">The library's card for a kit, so a cover is loaded once for grid and queue.</param>
    /// <param name="openKit">Opens a kit's page.</param>
    public QueueViewModel(
        EnrichmentQueue queue,
        CatalogDatabase catalog,
        Func<KitSummary, KitCardViewModel> cardFor,
        ICoverLoader covers,
        Action<long> openKit)
    {
        _queue = queue;
        _catalog = catalog;
        _cardFor = cardFor;
        _covers = covers;
        _openKit = openKit;
        queue.Changed += Refresh;
        Refresh();
    }

    /// <summary>The rows were read anew from the queue; the library then updates its cards' badges.</summary>
    public event Action? Refreshed;

    public ObservableCollection<QueueItemViewModel> Items { get; } = [];

    public int Count => Items.Count;

    public bool HasItems => Items.Count > 0;

    /// <summary>"3 kits waiting", for the page header.</summary>
    public string CountText => Texts.ForCount(Count, LibraryStrings.QueueOneKit, LibraryStrings.QueueKits);

    public bool IsRunning => _queue.IsRunning;

    public bool IsPaused => _queue.IsPaused;

    public bool HasAi => _queue.HasAi;

    public string? ModelName => _queue.ModelName;

    public int Done => _queue.Done;

    public int Total => _queue.Total;

    /// <summary>"Describing with qwen3.5:35b-a3b: 12 of 40, about 30 min left", or why nothing runs; empty when idle.</summary>
    public string ProgressText
    {
        get
        {
            if (!HasAi)
            {
                return HasItems ? LibraryStrings.QueueNoAi : "";
            }

            if (IsRunning && ModelName is { } model)
            {
                if (_queue.IsStartingAi)
                {
                    return Texts.Format(LibraryStrings.QueueStartingAi, model);
                }

                if (_queue.IsWaitingForLimit)
                {
                    return Texts.Format(LibraryStrings.QueueWaitingForLimit, model, Done + _queue.Failed, Total);
                }

                return ProgressTextFor(model, Done + _queue.Failed, Total, _queue.TimeLeft);
            }

            return IsPaused && HasItems ? LibraryStrings.QueuePaused : "";
        }
    }

    /// <summary>Why the queue paused itself; null otherwise.</summary>
    public string? Problem => _queue.Problem is { } problem ? Texts.Format(LibraryStrings.QueuePausedByProblem, problem) : null;

    /// <summary>Adds kits to the end of the queue, e.g. from the library's selection.</summary>
    public void Add(IReadOnlyList<long> kitIds)
    {
        _queue.Add(kitIds);
    }

    /// <summary>The AI server in the settings may have changed: kits waiting for one can start.</summary>
    public void SettingsChanged()
    {
        _queue.SettingsChanged();
    }

    /// <summary>Puts a kit first and resumes a paused queue: the user asked for this one now.</summary>
    public void DescribeNow(long kitId)
    {
        _queue.Add([kitId], first: true);
    }

    public void Remove(IReadOnlyList<long> kitIds)
    {
        _queue.Remove(kitIds);
    }

    /// <summary>Completes when the queue has nothing more to do for now.</summary>
    public Task WhenIdle()
    {
        return _queue.Idle;
    }

    /// <summary>Whether any of these kits waits or runs in the queue.</summary>
    public bool ContainsAny(IEnumerable<long> kitIds)
    {
        return kitIds.Any(id => Items.Any(item => item.Id == id));
    }

    /// <summary>The kit's state in the queue, for its card: null when it is not in the queue.</summary>
    public QueueItemViewModel? ItemFor(long kitId)
    {
        return Items.FirstOrDefault(item => item.Id == kitId);
    }

    [RelayCommand(CanExecute = nameof(CanPause))]
    private void Pause()
    {
        _queue.Pause();
    }

    private bool CanPause()
    {
        return !IsPaused;
    }

    [RelayCommand(CanExecute = nameof(IsPaused))]
    private void Resume()
    {
        _queue.Resume();
    }

    [RelayCommand]
    private void AddAllUndescribed()
    {
        _queue.Add(_catalog.GetKitsWithoutEnrichment());
    }

    [RelayCommand]
    private void ClearFailed()
    {
        _queue.ClearFailed();
    }

    /// <summary>Empties the queue; "Add all undescribed" fills it again with one click, so no question first.</summary>
    [RelayCommand(CanExecute = nameof(HasItems))]
    private void Clear()
    {
        _queue.Clear();
    }

    private static string ProgressTextFor(string model, int done, int total, TimeSpan? left)
    {
        if (left is not { } time || done == 0)
        {
            return Texts.Format(LibraryStrings.QueueProgress, model, done, total);
        }

        int minutes = Math.Max(1, (int)Math.Ceiling(time.TotalMinutes));
        return Texts.Format(LibraryStrings.QueueProgressTimeLeft, model, done, total, minutes);
    }

    /// <summary>Rebuilds the rows from the catalog's queue; rows of kits still in it keep their objects.</summary>
    private void Refresh()
    {
        IReadOnlyList<QueueEntry> entries = _catalog.GetQueue();
        var running = _queue.CurrentKitIds.ToHashSet();
        var summaries = _catalog
            .Search(new KitQuery(Tags: [new KitTag(TagKind.Status, KitTags.Queued)]))
            .ToDictionary(summary => summary.Id);
        var existing = Items.ToDictionary(item => item.Id);

        Items.Clear();
        foreach (QueueEntry entry in entries)
        {
            if (!summaries.TryGetValue(entry.KitId, out KitSummary? summary))
            {
                continue;
            }

            KitCardViewModel card = _cardFor(summary);
            if (!existing.TryGetValue(entry.KitId, out QueueItemViewModel? item) || item.Card != card)
            {
                item = new QueueItemViewModel(card, () => _queue.Remove([entry.KitId]), () => _openKit(entry.KitId));
                if (card.Cover is null)
                {
                    _covers.LoadOne(card);
                }
            }

            item.Update(isRunning: running.Contains(entry.KitId), entry.Problem);
            Items.Add(item);
            existing.Remove(entry.KitId);
        }

        foreach (QueueItemViewModel gone in existing.Values)
        {
            gone.Detach();
        }

        OnPropertyChanged(string.Empty);
        PauseCommand.NotifyCanExecuteChanged();
        ClearCommand.NotifyCanExecuteChanged();
        ResumeCommand.NotifyCanExecuteChanged();
        Refreshed?.Invoke();
    }
}

/// <summary>One kit in the AI's queue.</summary>
public sealed partial class QueueItemViewModel : ObservableObject
{
    private readonly Action _remove;
    private readonly Action _open;

    public QueueItemViewModel(KitCardViewModel card, Action remove, Action open)
    {
        Card = card;
        _remove = remove;
        _open = open;
        card.PropertyChanged += OnCardChanged;
    }

    /// <summary>The kit's card in the library, which holds its cover.</summary>
    public KitCardViewModel Card { get; }

    public long Id => Card.Id;

    public string Title => Card.Title;

    /// <summary>The collection the kit is in.</summary>
    public string Subtitle => Card.Summary.Collection;

    public Bitmap? Cover => Card.Cover;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWaiting), nameof(StateText))]
    public partial bool IsRunning { get; private set; }

    /// <summary>Why the last try failed; null if it did not fail.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFailed), nameof(IsWaiting), nameof(StateText))]
    public partial string? Problem { get; private set; }

    public bool HasFailed => Problem is not null;

    public bool IsWaiting => !IsRunning && !HasFailed;

    public string StateText
    {
        get
        {
            if (IsRunning)
            {
                return LibraryStrings.QueueDescribing;
            }

            return HasFailed ? LibraryStrings.QueueFailed : LibraryStrings.QueueWaiting;
        }
    }

    /// <summary>Stops listening to the card once the row is gone; cards live as long as the library.</summary>
    public void Detach()
    {
        Card.PropertyChanged -= OnCardChanged;
    }

    public void Update(bool isRunning, string? problem)
    {
        IsRunning = isRunning;
        Problem = problem;
    }

    [RelayCommand]
    private void Remove()
    {
        _remove();
    }

    [RelayCommand]
    private void Open()
    {
        _open();
    }

    private void OnCardChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(KitCardViewModel.Cover))
        {
            OnPropertyChanged(nameof(Cover));
        }
    }
}
