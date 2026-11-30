using Avalonia;
using Avalonia.Controls;

namespace SprueGoblin.App.Views;

public partial class KitPageView : UserControl
{
    /// <summary>
    /// Below this width the AI card's buttons move above the answer: beside it they would leave the text a column
    /// of three words. The section is measured, not the card, because the card's width follows its content.
    /// </summary>
    private const double NarrowAiCardWidth = 760;

    /// <summary>Below this width the action bar puts its selection buttons under the selection count.</summary>
    private const double NarrowActionBarWidth = 720;

    public KitPageView()
    {
        InitializeComponent();
        TitleBox.PropertyChanged += OnTitleBoxPropertyChanged;
        AiSection.SizeChanged += OnAiSectionSizeChanged;
        ActionBar.SizeChanged += OnActionBarSizeChanged;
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

    private void OnAiSectionSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        AiCard.Classes.Set("narrow", e.NewSize.Width < NarrowAiCardWidth);
    }

    private void OnActionBarSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        ActionBar.Classes.Set("narrow", e.NewSize.Width < NarrowActionBarWidth);
    }
}
