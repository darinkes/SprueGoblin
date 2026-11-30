using Avalonia.Threading;

namespace SprueGoblin.App.Services;

/// <summary>Runs work on the UI thread, so view models and services don't need Avalonia's dispatcher.</summary>
public interface IUiDispatcher
{
    void Post(Action action);
}

public sealed class AvaloniaUiDispatcher : IUiDispatcher
{
    public void Post(Action action)
    {
        Dispatcher.UIThread.Post(action);
    }
}
