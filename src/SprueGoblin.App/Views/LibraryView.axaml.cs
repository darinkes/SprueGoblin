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

    private void OpenSelectedKit()
    {
        if (KitList.SelectedItem is KitCardViewModel card)
        {
            ViewModel?.OpenKitCommand.Execute(card);
        }
    }
}
