using Avalonia.Controls;
using Avalonia.Interactivity;

namespace SprueGoblin.App.Views;

/// <summary>The window behind <see cref="Services.ConfirmDialog"/>: closes with true when confirmed.</summary>
public partial class ConfirmDialogWindow : Window
{
    public ConfirmDialogWindow()
    {
        InitializeComponent();
    }

    /// <summary>Fills in the question; a destructive action gets the red confirming button.</summary>
    public void Ask(string title, string message, string confirmText, bool isDestructive)
    {
        Title = title;
        TitleText.Text = title;
        MessageText.Text = message;
        MessageText.IsVisible = message.Length > 0;
        ConfirmButton.Content = confirmText;
        ConfirmButton.Classes.Set("accent", !isDestructive);
        ConfirmButton.Classes.Set("dangerFilled", isDestructive);
    }

    private void OnConfirmClick(object? sender, RoutedEventArgs e)
    {
        Close(true);
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e)
    {
        Close(false);
    }
}
