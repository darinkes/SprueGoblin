using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using SprueGoblin.App.ViewModels;

namespace SprueGoblin.App.Views;

public partial class LibraryView : UserControl
{
    // The margin on each side of a card's list item.
    private const double CardMargin = 7;

    // Ctrl+mouse wheel changes the card width by this much per notch.
    private const double WheelStep = 20;

    // Below these widths the header tools move under the title and the details list drops columns.
    private const double NarrowHeaderWidth = 900;
    private const double HideUnitTypeWidth = 1000;
    private const double HideCollectionWidth = 820;
    private const double NarrowFactionWidth = 640;

    // Below this width the activity card and the update cards put their buttons under their text.
    private const double NarrowActivityWidth = 640;

    // Below this width the queue's card puts its buttons under the model's name.
    private const double NarrowQueueHeaderWidth = 860;

    // However wide the user dragged the sidebar, the kits keep at least this much room in a small window.
    private const double MinContentWidth = 540;

    private LibraryViewModel? _viewModel;
    private bool _sidebarDragged;

    public LibraryView()
    {
        InitializeComponent();
        // Tunnel, so Ctrl+wheel resizes the cards before the list's scroll viewer scrolls with it.
        KitList.AddHandler(PointerWheelChangedEvent, OnKitListWheel, RoutingStrategies.Tunnel);
        Header.SizeChanged += (_, e) => Header.Classes.Set("narrow", e.NewSize.Width < NarrowHeaderWidth);
        ActivityTop.SizeChanged += (_, e) => ActivityTop.Classes.Set("narrow", e.NewSize.Width < NarrowActivityWidth);
        QueueHeader.SizeChanged += (_, e) => QueueHeader.Classes.Set("narrow", e.NewSize.Width < NarrowQueueHeaderWidth);
        UpdateBanner.SizeChanged += (_, e) => UpdateBanner.Classes.Set("narrow", e.NewSize.Width < NarrowActivityWidth);
        KitArea.SizeChanged += (_, e) => UpdateColumnClasses(e.NewSize.Width);
        Shell.SizeChanged += (_, e) => LimitSidebar(e.NewSize.Width);
        // Only a drag that moved saves the width: a double click ends in a drag of nothing, which would save
        // the old width over the reset before the layout catches up.
        SidebarGrip.DragStarted += (_, _) => _sidebarDragged = false;
        SidebarGrip.DragDelta += (_, _) => _sidebarDragged = true;
        SidebarGrip.DragCompleted += (_, _) =>
        {
            if (_sidebarDragged)
            {
                KeepSidebarWidth();
            }
        };
        SidebarGrip.KeyUp += (_, e) =>
        {
            if (e.Key is Key.Left or Key.Right)
            {
                KeepSidebarWidth();
            }
        };
        // The grip handles the presses itself, so its double click has to be heard among handled events.
        SidebarGrip.AddHandler(DoubleTappedEvent, (_, _) => _viewModel?.ResetSidebarWidth(), handledEventsToo: true);
        AddHandler(DragDrop.DragEnterEvent, OnDragOver);
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DragLeaveEvent, OnDragLeave);
        AddHandler(DragDrop.DropEvent, OnDrop);
    }

    /// <summary>Shows what a drop would do: add the folders and model files, or refuse them.</summary>
    private void OnDragOver(object? sender, DragEventArgs e)
    {
        bool canAdd = _viewModel is not null && LibraryViewModel.CanAdd(DraggedPaths(e));
        e.DragEffects = canAdd ? DragDropEffects.Copy : DragDropEffects.None;
        ShowDropOverlay(canAdd ? "accept" : "refuse");
        e.Handled = true;
    }

    /// <summary>
    /// Moving from one element to the next raises a leave too, which bubbles up here; only leaving the whole
    /// view hides the overlay.
    /// </summary>
    private void OnDragLeave(object? sender, DragEventArgs e)
    {
        Point position = e.GetPosition(this);
        bool outside = position.X <= 0 || position.Y <= 0 || position.X >= Bounds.Width || position.Y >= Bounds.Height;
        if (outside)
        {
            ShowDropOverlay(null);
        }
    }

    private void OnDrop(object? sender, DragEventArgs e)
    {
        ShowDropOverlay(null);
        IReadOnlyList<string> paths = DraggedPaths(e);
        if (_viewModel is not null && LibraryViewModel.CanAdd(paths))
        {
            // The view model reports progress and problems in the status line itself.
            _ = _viewModel.AddSourcesAsync(paths);
        }

        e.Handled = true;
    }

    private void ShowDropOverlay(string? state)
    {
        DropOverlay.Classes.Set("accept", state == "accept");
        DropOverlay.Classes.Set("refuse", state == "refuse");
    }

    /// <summary>The dragged files and folders as local paths; items without one (e.g. from a browser) are left out.</summary>
    private static IReadOnlyList<string> DraggedPaths(DragEventArgs e)
    {
        IStorageItem[]? items = e.DataTransfer.TryGetFiles();
        if (items is null)
        {
            return [];
        }

        return [.. items.Select(item => item.TryGetLocalPath()).OfType<string>()];
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        }

        _viewModel = DataContext as LibraryViewModel;
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged += OnViewModelPropertyChanged;
            ApplySidebarWidth();
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LibraryViewModel.CardWidth))
        {
            FitCards(KitList.Bounds.Width);
        }
        else if (e.PropertyName == nameof(LibraryViewModel.SidebarWidth))
        {
            ApplySidebarWidth();
        }
    }

    private ColumnDefinition SidebarColumn => Shell.ColumnDefinitions[0];

    private void ApplySidebarWidth()
    {
        if (_viewModel is not null)
        {
            SidebarColumn.Width = new GridLength(_viewModel.SidebarWidth);
        }
    }

    /// <summary>
    /// A small window narrows the sidebar for as long as it stays small; the width the user chose is kept, so
    /// the sidebar grows back with the window.
    /// </summary>
    private void LimitSidebar(double width)
    {
        SidebarColumn.MinWidth = LibraryViewModel.MinSidebarWidth;
        SidebarColumn.MaxWidth = Math.Clamp(width - MinContentWidth, LibraryViewModel.MinSidebarWidth, LibraryViewModel.MaxSidebarWidth);
    }

    /// <summary>Hands the width the user dragged (or moved with the arrow keys) to the view model, which saves it.</summary>
    private void KeepSidebarWidth()
    {
        if (_viewModel is not null && SidebarColumn.ActualWidth > 0)
        {
            _viewModel.SidebarWidth = SidebarColumn.ActualWidth;
        }
    }

    /// <summary>A double click opens the kit under the pointer; a single click only selects it.</summary>
    private void OnKitDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (e.Source is StyledElement { DataContext: KitCardViewModel card })
        {
            _viewModel?.OpenKitCommand.Execute(card);
        }
    }

    /// <summary>
    /// Only factions can be merged; for any other tag the right click does nothing. Decided here, on the tag's own
    /// request, because the menu learns its tag only once it is open.
    /// </summary>
    private void OnTagContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (sender is Control { DataContext: TagViewModel { CanMerge: false } })
        {
            e.Handled = true;
        }
    }

    private void OnQueueRowDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (sender is StyledElement { DataContext: QueueItemViewModel item })
        {
            item.OpenCommand.Execute(null);
        }
    }

    /// <summary>Ctrl+mouse wheel over the cards makes them bigger or smaller, like zooming in a file manager.</summary>
    private void OnKitListWheel(object? sender, PointerWheelEventArgs e)
    {
        if (_viewModel is null || !e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            return;
        }

        _viewModel.CardWidth += Math.Sign(e.Delta.Y) * WheelStep;
        e.Handled = true;
    }

    private void OnKitListSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        FitCards(e.NewSize.Width);
    }

    /// <summary>
    /// Fits as many columns of at least the chosen card width as there is room for, and widens the cards to
    /// share what is left, so the grid ends flush with the window. One width on the panel and one resource
    /// for the cover height keep this cheap: no style reaches into the cards (see the gotcha about slow
    /// lists in AGENTS.md).
    /// </summary>
    private void FitCards(double listWidth)
    {
        if (_viewModel is null || KitList.ItemsPanelRoot is not WrapPanel panel || listWidth <= 0)
        {
            return;
        }

        double available = listWidth - KitList.Padding.Left - KitList.Padding.Right;
        double minimumSlot = _viewModel.CardWidth + 2 * CardMargin;
        int columns = Math.Max(1, (int)(available / minimumSlot));
        double slot = Math.Max(minimumSlot, Math.Floor(available / columns));
        panel.ItemWidth = slot;
        KitList.Resources["KitCoverHeight"] = slot - 2 * CardMargin;
    }

    private void UpdateColumnClasses(double width)
    {
        KitArea.Classes.Set("hideUnitType", width < HideUnitTypeWidth);
        KitArea.Classes.Set("hideCollection", width < HideCollectionWidth);
        KitArea.Classes.Set("narrowFaction", width < NarrowFactionWidth);
    }
}
