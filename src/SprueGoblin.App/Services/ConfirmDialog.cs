using Avalonia.Controls;
using SprueGoblin.App.Views;

namespace SprueGoblin.App.Services;

/// <summary>Asks the user to confirm something before it happens, e.g. deleting a tag from every kit.</summary>
public interface IConfirmDialog
{
    /// <param name="title">What is about to happen, as a short question: "Delete the tag „to paint“?"</param>
    /// <param name="message">What it means for the user, in a sentence or two.</param>
    /// <param name="confirmText">The confirming button, named after the action ("Delete"), never just "OK".</param>
    /// <param name="isDestructive">Red confirming button, for actions that remove something.</param>
    /// <returns>True when the user confirmed; false when they cancelled or closed the dialog.</returns>
    Task<bool> ConfirmAsync(string title, string message, string confirmText, bool isDestructive = false);
}

/// <summary>A small window over the main one, so the question can't be missed or answered by accident.</summary>
public sealed class ConfirmDialog(Func<Window?> owner) : IConfirmDialog
{
    public async Task<bool> ConfirmAsync(string title, string message, string confirmText, bool isDestructive = false)
    {
        if (owner() is not { } window)
        {
            return false;
        }

        var dialog = new ConfirmDialogWindow();
        dialog.Ask(title, message, confirmText, isDestructive);
        return await dialog.ShowDialog<bool>(window);
    }
}
