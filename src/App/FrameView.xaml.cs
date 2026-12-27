using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace FujiDesktop.App;

public partial class FrameView : UserControl
{
    public FrameView()
    {
        InitializeComponent();
        DataContextChanged += (_, change) => Follow(change.OldValue as Shot, change.NewValue as Shot);
        Loaded += (_, _) => Follow(null, DataContext as Shot);
        Unloaded += (_, _) => Follow(_followed, null);
    }

    private Shot? _followed;

    private void Follow(Shot? before, Shot? now)
    {
        if (before is not null && ReferenceEquals(_followed, before)) { before.Showing--; _followed = null; }
        if (now is null || !IsLoaded || ReferenceEquals(_followed, now)) return;
        _followed = now;
        now.Showing++;
        (Window.GetWindow(this) as MainWindow)?.NeedsThumbnail(now);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (DataContext is not Shot shot || Window.GetWindow(this) is not MainWindow window) return;
        var onTick = Tick.IsMouseOver;
        if (onTick || Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            window.Toggle(shot);
            if (shot.IsSelected) PopTick();
        }
        else if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) window.SelectThrough(shot);
        else if (e.ClickCount == 2) window.ShowLarge();
        else window.SetCurrent(shot);
        window.FocusSheet();
        e.Handled = true;
    }

    /// <summary>The tick pops when a shot is chosen by hand.</summary>
    private void PopTick()
    {
        if (!SystemParameters.ClientAreaAnimation) return;
        var pop = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(320) };
        foreach (var (size, at) in new[] { (0.6, 0.0), (1.2, 0.55), (1.0, 1.0) })
            pop.KeyFrames.Add(new EasingDoubleKeyFrame(size, KeyTime.FromPercent(at), new QuadraticEase { EasingMode = EasingMode.EaseOut }));
        TickSize.BeginAnimation(ScaleTransform.ScaleXProperty, pop);
        TickSize.BeginAnimation(ScaleTransform.ScaleYProperty, pop);
    }
}
