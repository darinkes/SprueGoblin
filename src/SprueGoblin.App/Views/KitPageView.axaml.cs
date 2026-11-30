using Avalonia;
using Avalonia.Controls;

namespace SprueGoblin.App.Views;

public partial class KitPageView : UserControl
{
    public KitPageView()
    {
        InitializeComponent();
        TitleBox.PropertyChanged += OnTitleBoxPropertyChanged;
    }

    /// <summary>When renaming starts, the box takes the keyboard with the old title selected, ready to be typed over.</summary>
    private void OnTitleBoxPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == IsVisibleProperty && TitleBox.IsVisible)
        {
            TitleBox.Focus();
            TitleBox.SelectAll();
        }
    }
}
