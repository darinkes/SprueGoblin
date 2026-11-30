using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using SprueGoblin.Core;

namespace SprueGoblin.App.Services;

/// <summary>
/// Opens the main window where the user left it and keeps track of its place for the next start. The
/// first start, or a place that is no longer on any screen (a monitor was unplugged), opens centred.
/// </summary>
public sealed class WindowPlacementKeeper
{
    /// <summary>Height of the strip at the top of the window that must be on a screen to grab and move it.</summary>
    private const int TitleBarHeight = 32;

    /// <summary>How much of that strip, in physical pixels, must be visible on one screen.</summary>
    private const int MinVisibleWidth = 120;
    private const int MinVisibleHeight = 24;

    private readonly Window _window;
    private PixelPoint _normalPosition;
    private Size _normalSize;
    private bool _isMaximized;

    /// <summary>A closed window reports an empty size and no position; the last open state counts.</summary>
    private bool _isClosed;

    public WindowPlacementKeeper(Window window)
    {
        _window = window;
        _window.Opened += (_, _) => RememberNormalBoundsLater();
        _window.Closed += (_, _) => _isClosed = true;
        _window.PositionChanged += (_, _) => RememberNormalBoundsLater();
        _window.PropertyChanged += OnWindowPropertyChanged;
    }

    /// <summary>The place to save at exit: the normal bounds, even while the window is maximised or minimised.</summary>
    public WindowPlacement Current => new()
    {
        X = _normalPosition.X,
        Y = _normalPosition.Y,
        Width = _normalSize.Width,
        Height = _normalSize.Height,
        IsMaximized = _isMaximized,
    };

    /// <summary>Applies a saved placement before the window is shown.</summary>
    public void Restore(WindowPlacement? saved)
    {
        if (saved is null || saved.Width <= 0 || saved.Height <= 0)
        {
            _window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            return;
        }

        double width = Math.Max(saved.Width, _window.MinWidth);
        double height = Math.Max(saved.Height, _window.MinHeight);
        _window.Width = width;
        _window.Height = height;
        _normalSize = new Size(width, height);
        _isMaximized = saved.IsMaximized;

        var position = new PixelPoint(saved.X, saved.Y);
        if (IsReachable(position, _normalSize))
        {
            _window.WindowStartupLocation = WindowStartupLocation.Manual;
            _window.Position = position;
            _normalPosition = position;
        }
        else
        {
            _window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        if (saved.IsMaximized)
        {
            _window.WindowState = WindowState.Maximized;
        }
    }

    /// <summary>
    /// True when enough of the window's title bar lies on one screen's working area to grab it with the
    /// mouse. Partly off-screen is fine: Windows itself places snapped windows a few pixels outside.
    /// </summary>
    public static bool IsReachable(PixelRect window, IEnumerable<PixelRect> workingAreas)
    {
        var titleBar = new PixelRect(window.X, window.Y, window.Width, Math.Min(TitleBarHeight, window.Height));
        foreach (PixelRect area in workingAreas)
        {
            PixelRect visible = area.Intersect(titleBar);
            if (visible.Width >= MinVisibleWidth && visible.Height >= MinVisibleHeight)
            {
                return true;
            }
        }

        return false;
    }

    private bool IsReachable(PixelPoint position, Size size)
    {
        Screens screens = _window.Screens;
        double scaling = screens.ScreenFromPoint(position)?.Scaling ?? screens.Primary?.Scaling ?? 1;
        var bounds = new PixelRect(position, PixelSize.FromSize(size, scaling));
        return IsReachable(bounds, screens.All.Select(screen => screen.WorkingArea));
    }

    private void OnWindowPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (_isClosed)
        {
            return;
        }

        if (e.Property == TopLevel.ClientSizeProperty)
        {
            RememberNormalBoundsLater();
        }
        else if (e.Property == Window.WindowStateProperty)
        {
            RememberState(_window.WindowState);
        }
    }

    /// <summary>Full screen and minimised are passing states; the next start uses the state before them.</summary>
    private void RememberState(WindowState state)
    {
        if (state == WindowState.Normal)
        {
            _isMaximized = false;
        }
        else if (state == WindowState.Maximized)
        {
            _isMaximized = true;
        }
    }

    /// <summary>
    /// Windows reports the new position of a window it maximises before its new state, so the bounds are
    /// read once the state has settled; otherwise the maximised bounds would count as the normal ones.
    /// </summary>
    private void RememberNormalBoundsLater()
    {
        Dispatcher.UIThread.Post(RememberNormalBounds, DispatcherPriority.Background);
    }

    private void RememberNormalBounds()
    {
        if (!_isClosed && _window.WindowState == WindowState.Normal)
        {
            _normalPosition = _window.Position;
            _normalSize = _window.ClientSize;
        }
    }
}
