using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace FujiDesktop.App;

/// <summary>The window's frame, its narrow layout and its few movements.</summary>
public partial class MainWindow
{
    private const double WideSideBar = 248, NarrowSideBar = 64, NarrowBelow = 1100;

    private static readonly IEasingFunction Settle = new QuinticEase { EasingMode = EasingMode.EaseOut };

    /// <summary>Paints Windows' title bar in the page's black. The app's name is in the side bar, so it isn't repeated above.</summary>
    private static void BlendTitleBar(IntPtr window)
    {
        const int darkMode = 20, borderColor = 34, captionColor = 35, nonClient = 1;
        int on = 1, page = 0x000A0A0A, line = 0x002E2E2E;
        // Versions of Windows that don't know these simply keep their own title bar.
        _ = DwmSetWindowAttribute(window, darkMode, ref on, sizeof(int));
        _ = DwmSetWindowAttribute(window, captionColor, ref page, sizeof(int));
        _ = DwmSetWindowAttribute(window, borderColor, ref line, sizeof(int));
        var hideNameAndIcon = new ThemeOptions { Flags = 3, Mask = 3 };
        _ = SetWindowThemeAttribute(window, nonClient, ref hideNameAndIcon, (uint)Marshal.SizeOf<ThemeOptions>());
    }

    private void OnWindowResized(object sender, SizeChangedEventArgs e)
    {
        var narrow = ActualWidth < NarrowBelow;
        SideBar.Width = narrow ? NarrowSideBar : WideSideBar;
        Brand.Visibility = DestinationCard.Visibility = NewBadge.Visibility = PairLabel.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
        PlaceQueue(narrow);
        ShowAll.ToolTip = narrow ? "All shots" : null;
        ShowNew.ToolTip = narrow ? "Not imported" : null;
        foreach (var button in new[] { CameraButton, WirelessButton, FolderButton }) button.ToolTip = narrow ? button.Content : null;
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

    [StructLayout(LayoutKind.Sequential)]
    private struct ThemeOptions { public uint Flags, Mask; }

    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
    [DllImport("uxtheme.dll")] private static extern int SetWindowThemeAttribute(IntPtr window, int kind, ref ThemeOptions options, uint size);
}
