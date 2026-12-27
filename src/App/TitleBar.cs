using System;
using System.Runtime.InteropServices;

namespace FujiDesktop.App;

internal static class TitleBar
{
    /// <summary>Paints Windows' title bar in the page's black. The app's name is in the window itself, so it isn't repeated above.</summary>
    public static void Blend(IntPtr window)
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

    [StructLayout(LayoutKind.Sequential)]
    private struct ThemeOptions { public uint Flags, Mask; }

    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
    [DllImport("uxtheme.dll")] private static extern int SetWindowThemeAttribute(IntPtr window, int kind, ref ThemeOptions options, uint size);
}
