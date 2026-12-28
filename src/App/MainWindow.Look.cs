using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace FujiDesktop.App;

/// <summary>The window's frame, its narrow layout and its few movements.</summary>
public partial class MainWindow
{
    private const double WideSideBar = 248, NarrowSideBar = 64, NarrowBelow = 1100;

    private static readonly IEasingFunction Settle = new QuinticEase { EasingMode = EasingMode.EaseOut };

    private void OnWindowResized(object sender, SizeChangedEventArgs e)
    {
        var narrow = ActualWidth < NarrowBelow;
        SideBar.Width = narrow ? NarrowSideBar : WideSideBar;
        Brand.Visibility = DestinationCard.Visibility = NewBadge.Visibility = PairLabel.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
        PlaceQueue(narrow);
        ShowAll.ToolTip = narrow ? "All shots" : null;
        ShowNew.ToolTip = narrow ? "Not imported" : null;
        foreach (var button in new[] { CameraButton, WirelessButton, FolderButton }) button.ToolTip = narrow ? button.Content : null;
        // Without the card below it, the button is the last thing in the side bar.
        UpdateButton.Margin = new Thickness(12, 12, 11, narrow ? 12 : 0);
        ExplainUpdateButton();
    }

    /// <summary>An import is never cut off by an update.</summary>
    private void ExplainUpdateButton()
    {
        UpdateButton.IsEnabled = _import is null;
        UpdateButton.ToolTip = _import is not null ? "You can update once the import is done" : ActualWidth < NarrowBelow ? "New update" : null;
    }

    /// <summary>Slides the side bar's highlight to the chosen filter.</summary>
    private void MoveHighlight()
    {
        var to = ShowNew.IsChecked == true ? ShowAll.Height + ShowAll.Margin.Bottom : 0;
        Glide(NavPillAt, TranslateTransform.YProperty, null, to, 220);
    }

    /// <summary>A new page comes up from slightly below. Words that change on the same page stay put.</summary>
    private void RaisePage()
    {
        Glide((Animatable)Welcome.RenderTransform, TranslateTransform.YProperty, 8, 0, 320);
        if (SystemParameters.ClientAreaAnimation) Welcome.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)));
    }

    private static void Glide(Animatable target, DependencyProperty property, double? from, double to, int milliseconds) =>
        target.BeginAnimation(property, new DoubleAnimation { From = from, To = to, EasingFunction = Settle, Duration = TimeSpan.FromMilliseconds(SystemParameters.ClientAreaAnimation ? milliseconds : 0) });
}
