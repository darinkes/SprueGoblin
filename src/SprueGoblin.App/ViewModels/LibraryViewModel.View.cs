using System.Collections.ObjectModel;
using System.Collections.Specialized;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SprueGoblin.App.Resources;
using SprueGoblin.Core.Catalog;
using SprueGoblin.Core.Scanning;

namespace SprueGoblin.App.ViewModels;

/// <summary>The library's two views: a grid of cards or a details list.</summary>
public enum KitLayout
{
    Cards,
    Details,
}

/// <summary>A column of the details list whose header sorts the library.</summary>
public enum KitColumn
{
    Title,
    Collection,
    Faction,
    UnitType,
    Parts,
    AiState,
}

/// <summary>
/// How the kits are shown (grid or list, card size, order by column) and what is done with the chosen ones: describe
/// them with AI, take them out of the queue, show one in its folder, open one.
/// </summary>
public sealed partial class LibraryViewModel
{
    public const double MinCardWidth = 160;
    public const double MaxCardWidth = 360;
    public const double DefaultCardWidth = 220;

    // The sidebar is wide enough for the wordmark and the counts at its narrowest.
    public const double MinSidebarWidth = 200;
    public const double MaxSidebarWidth = 420;
    public const double DefaultSidebarWidth = 248;

    // The sort order behind each column; the ones that start with the biggest show ▼ the right way round.
    private static readonly Dictionary<KitColumn, KitSort> s_columnSorts = new()
    {
        [KitColumn.Title] = KitSort.Title,
        [KitColumn.Collection] = KitSort.Collection,
        [KitColumn.Faction] = KitSort.Faction,
        [KitColumn.UnitType] = KitSort.UnitType,
        [KitColumn.Parts] = KitSort.MostParts,
        [KitColumn.AiState] = KitSort.AiState,
    };

    private static readonly HashSet<KitSort> s_biggestFirst = [KitSort.MostParts, KitSort.AiState, KitSort.Newest];

    private bool _descending;

    /// <summary>The kits chosen in the grid or list; the view keeps it in step with the list's selection.</summary>
    public ObservableCollection<KitCardViewModel> SelectedKits { get; } = [];

    public bool HasSelection => SelectedKits.Count > 0;

    /// <summary>"3 kits selected".</summary>
    public string SelectionText => Texts.ForCount(SelectedKits.Count, LibraryStrings.SelectedOneKit, LibraryStrings.SelectedKits);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCardsLayout), nameof(IsDetailsLayout))]
    public partial KitLayout Layout { get; set; }

    public bool IsCardsLayout => Layout == KitLayout.Cards;

    public bool IsDetailsLayout => Layout == KitLayout.Details;

    /// <summary>The width the cards aim for, from <see cref="MinCardWidth"/> to <see cref="MaxCardWidth"/>.</summary>
    public double CardWidth
    {
        get;
        set
        {
            double clamped = Math.Clamp(Math.Round(value), MinCardWidth, MaxCardWidth);
            if (SetProperty(ref field, clamped) && _settings is not null)
            {
                _settings.CardWidth = clamped;
            }
        }
    } = DefaultCardWidth;

    /// <summary>
    /// The width the user dragged the sidebar to, from <see cref="MinSidebarWidth"/> to
    /// <see cref="MaxSidebarWidth"/>; long folder names and the user's own tags need more room than the default.
    /// </summary>
    public double SidebarWidth
    {
        get;
        set
        {
            double clamped = Math.Clamp(Math.Round(value), MinSidebarWidth, MaxSidebarWidth);
            if (SetProperty(ref field, clamped) && _settings is not null)
            {
                _settings.SidebarWidth = clamped;
            }
        }
    } = DefaultSidebarWidth;

    /// <summary>Goes back to the default width, and forgets the dragged one, so a later default applies too.</summary>
    public void ResetSidebarWidth()
    {
        SidebarWidth = DefaultSidebarWidth;
        if (_settings is not null)
        {
            _settings.SidebarWidth = null;
        }
    }

    public string TitleSortGlyph => SortGlyph(KitColumn.Title);

    public string CollectionSortGlyph => SortGlyph(KitColumn.Collection);

    public string FactionSortGlyph => SortGlyph(KitColumn.Faction);

    public string UnitTypeSortGlyph => SortGlyph(KitColumn.UnitType);

    public string PartsSortGlyph => SortGlyph(KitColumn.Parts);

    public string AiStateSortGlyph => SortGlyph(KitColumn.AiState);

    [RelayCommand]
    private void ShowCards()
    {
        Layout = KitLayout.Cards;
    }

    [RelayCommand]
    private void ShowDetails()
    {
        Layout = KitLayout.Details;
    }

    partial void OnLayoutChanged(KitLayout value)
    {
        if (_settings is not null)
        {
            _settings.LibraryShowsDetails = value == KitLayout.Details;
        }
    }

    /// <summary>Sorts by a column; the same column again turns the order round.</summary>
    [RelayCommand]
    private void SortByColumn(KitColumn column)
    {
        KitSort sort = s_columnSorts[column];
        if (CurrentSort == sort)
        {
            _descending = !_descending;
            ShowKits();
            NotifySortGlyphs();
            return;
        }

        // Choosing another order starts it the usual way round; see OnSelectedSortChanged.
        SelectedSort = SortChoices.First(choice => choice.Value is KitSort value && value == sort);
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void DescribeSelection()
    {
        Queue.Add([.. SelectedKits.Select(card => card.Id)]);
    }

    [RelayCommand(CanExecute = nameof(IsSelectionQueued))]
    private void RemoveSelectionFromQueue()
    {
        Queue.Remove([.. SelectedKits.Select(card => card.Id)]);
    }

    [RelayCommand(CanExecute = nameof(HasOneSelected))]
    private void ShowSelectionInFolder()
    {
        if (_system is not null && _catalog.GetKit(SelectedKits[0].Id) is { } kit)
        {
            _system.Reveal(LibraryLayout.FullPath(kit.RootPath, kit.RelativePath));
        }
    }

    [RelayCommand(CanExecute = nameof(HasOneSelected))]
    private void OpenSelection()
    {
        OpenKit(SelectedKits[0].Id);
    }

    [RelayCommand]
    private void ClearSelection()
    {
        SelectedKits.Clear();
    }

    private KitSort CurrentSort => SelectedSort?.Value as KitSort? ?? KitSort.BestMatch;

    private bool HasOneSelected()
    {
        return SelectedKits.Count == 1;
    }

    private bool IsSelectionQueued()
    {
        return Queue.ContainsAny(SelectedKits.Select(card => card.Id));
    }

    private void OnSelectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(SelectionText));
        UpdateSelectionTags();
        NotifySelectionCommands();
    }

    private void NotifySelectionCommands()
    {
        DescribeSelectionCommand.NotifyCanExecuteChanged();
        RemoveSelectionFromQueueCommand.NotifyCanExecuteChanged();
        ShowSelectionInFolderCommand.NotifyCanExecuteChanged();
        OpenSelectionCommand.NotifyCanExecuteChanged();
    }

    private string SortGlyph(KitColumn column)
    {
        KitSort sort = s_columnSorts[column];
        if (CurrentSort != sort)
        {
            return "";
        }

        bool biggestFirst = s_biggestFirst.Contains(sort) != _descending;
        return biggestFirst ? "▼" : "▲";
    }

    private void NotifySortGlyphs()
    {
        OnPropertyChanged(nameof(TitleSortGlyph));
        OnPropertyChanged(nameof(CollectionSortGlyph));
        OnPropertyChanged(nameof(FactionSortGlyph));
        OnPropertyChanged(nameof(UnitTypeSortGlyph));
        OnPropertyChanged(nameof(PartsSortGlyph));
        OnPropertyChanged(nameof(AiStateSortGlyph));
    }

    /// <summary>The cards' badges follow the queue: describing, failed, waiting, or described.</summary>
    private void OnQueueRefreshed()
    {
        // A kit that got its answer has a new faction and tags.
        UpdateCardsInPlace();
    }

    /// <summary>
    /// Reads the cards in view anew without replacing them, so the selection and the covers stay: after the AI
    /// answered, or after the user's tags changed.
    /// </summary>
    private void UpdateCardsInPlace()
    {
        var summaries = _catalog.Search(Query).ToDictionary(summary => summary.Id);
        foreach (KitCardViewModel card in Kits)
        {
            if (summaries.TryGetValue(card.Id, out KitSummary? summary))
            {
                card.Update(summary);
            }

            card.SetQueueItem(Queue.ItemFor(card.Id));
        }

        UpdateTags(Query);
        UpdateSelectionTags();
        NotifySelectionCommands();
    }
}
