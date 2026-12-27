using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace FujiDesktop.App;

/// <summary>
/// Scrolling as in a browser: click the middle mouse button, then move away from that spot. The further, the faster.
/// Any click or key ends it. So does letting go of the button, if it was held down while moving.
/// The mouse pointer shows the direction. Unlike in a browser, there is no sign at the starting point.
/// </summary>
internal sealed class AutoScroll
{
    private const double StillWithin = 12, Fastest = 9000;

    private ScrollViewer? _viewer;
    private Point _from;
    private TimeSpan? _last;
    private double _rest;
    private bool _held, _moved;

    public AutoScroll(Window window)
    {
        window.PreviewMouseDown += OnDown;
        window.PreviewMouseUp += OnUp;
        window.PreviewMouseWheel += (_, _) => Stop();
        window.PreviewKeyDown += (_, e) => { if (IsOn) { Stop(); e.Handled = e.Key == Key.Escape; } };
        window.Closed += (_, _) => Stop();
    }

    public bool IsOn => _viewer is not null;

    /// <summary>Set in tests, which have no mouse of their own.</summary>
    internal Func<Point>? Pointer { get; set; }

    /// <summary>Pixels per second for a distance from the starting point. Slow and exact nearby, then quickly faster.</summary>
    internal static double Speed(double distance)
    {
        var away = Math.Abs(distance);
        return away <= StillWithin ? 0 : Math.Sign(distance) * Math.Min(Math.Pow(away, 2.2) * 0.008, Fastest);
    }

    private void OnDown(object sender, MouseButtonEventArgs e)
    {
        if (IsOn) { Stop(); e.Handled = true; return; }
        if (e.ChangedButton != MouseButton.Middle || Scrollable(e.OriginalSource as DependencyObject) is not { } viewer) return;
        e.Handled = true;
        Start(viewer);
    }

    private void OnUp(object sender, MouseButtonEventArgs e)
    {
        if (!IsOn || e.ChangedButton != MouseButton.Middle) return;
        e.Handled = true;
        _held = false;
        if (_moved) Stop();
    }

    private void Start(ScrollViewer viewer)
    {
        // Holding on to the mouse keeps the scrolling going outside the window, and keeps clicks from reaching a photo.
        if (Pointer is null && !Mouse.Capture(viewer)) return;
        _viewer = viewer;
        _from = Position(viewer);
        (_last, _rest, _held, _moved) = (null, 0, true, false);
        viewer.Cursor = Cursors.ScrollNS;
        viewer.LostMouseCapture += OnLost;
        CompositionTarget.Rendering += OnFrame;
    }

    public void Stop()
    {
        if (_viewer is not { } viewer) return;
        _viewer = null;
        CompositionTarget.Rendering -= OnFrame;
        viewer.LostMouseCapture -= OnLost;
        viewer.ClearValue(FrameworkElement.CursorProperty);
        if (viewer.IsMouseCaptured) viewer.ReleaseMouseCapture();
    }

    private void OnLost(object sender, MouseEventArgs e) => Stop();

    private void OnFrame(object? sender, EventArgs e)
    {
        if (_viewer is not { } viewer) return;
        if (!viewer.IsVisible || viewer.ScrollableHeight <= 0) { Stop(); return; }
        // Windows may announce the same frame twice.
        var now = ((RenderingEventArgs)e).RenderingTime;
        if (_last == now) return;
        var seconds = _last is { } last ? Math.Min((now - last).TotalSeconds, 0.1) : 0;
        _last = now;

        var way = Position(viewer) - _from;
        if (_held && way.Length > StillWithin) _moved = true;
        var speed = Speed(way.Y);
        viewer.Cursor = speed switch { < 0 => Cursors.ScrollN, > 0 => Cursors.ScrollS, _ => Cursors.ScrollNS };

        // Only whole pixels are scrolled, which keeps the pictures sharp. The rest counts toward the next frame.
        _rest = speed == 0 ? 0 : _rest + speed * seconds;
        var step = Math.Truncate(_rest);
        if (step == 0) return;
        _rest -= step;
        viewer.ScrollToVerticalOffset(viewer.VerticalOffset + step);
    }

    private Point Position(ScrollViewer viewer) => Pointer?.Invoke() ?? Mouse.GetPosition(viewer);

    /// <summary>The closest part of the page around the mouse that has more to show.</summary>
    private static ScrollViewer? Scrollable(DependencyObject? at)
    {
        for (; at is not null; at = at is Visual ? VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at))
            if (at is ScrollViewer { ScrollableHeight: > 0 } viewer) return viewer;
        return null;
    }
}
