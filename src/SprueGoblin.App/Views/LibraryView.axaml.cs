using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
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

    private LibraryViewModel? _viewModel;

    public LibraryView()
    {
        InitializeComponent();
        // Tunnel, so Ctrl+wheel resizes the cards before the list's scroll viewer scrolls with it.
        KitList.AddHandler(PointerWheelChangedEvent, OnKitListWheel, RoutingStrategies.Tunnel);
        Header.SizeChanged += (_, e) => Header.Classes.Set("narrow", e.NewSize.Width < NarrowHeaderWidth);
        KitArea.SizeChanged += (_, e) => UpdateColumnClasses(e.NewSize.Width);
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
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LibraryViewModel.CardWidth))
        {
            FitCards(KitList.Bounds.Width);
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
    }
}
