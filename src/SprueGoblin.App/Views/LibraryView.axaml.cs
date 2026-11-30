using Avalonia.Controls;
using Avalonia.Input;
using SprueGoblin.App.ViewModels;

namespace SprueGoblin.App.Views;

public partial class LibraryView : UserControl
{
    public LibraryView()
    {
        InitializeComponent();
    }

    private LibraryViewModel? ViewModel => DataContext as LibraryViewModel;

    /// <summary>A double click opens the kit; a single click only selects it.</summary>
    private void OnKitDoubleTapped(object? sender, TappedEventArgs e)
    {
        OpenSelectedKit();
    }

    private void OnKitKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            OpenSelectedKit();
            e.Handled = true;
        }
    }

    // A card is at least 220 wide, plus the 7 of margin on each side of its list item.
    private const double MinimumCardWidth = 220;
    private const double CardMargin = 7;

    /// <summary>
    /// Fits as many columns as there is room for and widens the cards to share what is left,
    /// so the grid ends flush with the window instead of leaving a gap on the right. One width
    /// on the panel and one resource for the cover height keep this cheap: no style reaches into
    /// the cards (see the gotcha about slow lists in AGENTS.md).
    /// </summary>
    private void OnKitListSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        if (KitList.ItemsPanelRoot is not WrapPanel panel)
        {
            return;
        }
        double available = e.NewSize.Width - KitList.Padding.Left - KitList.Padding.Right;
        double minimumSlot = MinimumCardWidth + 2 * CardMargin;
        int columns = Math.Max(1, (int)(available / minimumSlot));
        double slot = Math.Floor(available / columns);
        if (slot < minimumSlot)
        {
            slot = minimumSlot;
        }
        panel.ItemWidth = slot;
        KitList.Resources["KitCoverHeight"] = slot - 2 * CardMargin;
    }

    private void OpenSelectedKit()
    {
        if (KitList.SelectedItem is KitCardViewModel card)
        {
            ViewModel?.OpenKitCommand.Execute(card);
        }
    }
}
