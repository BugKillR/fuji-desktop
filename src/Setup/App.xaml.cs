using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;

namespace FujiDesktop.Setup;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // Windows starts the uninstaller in the app's folder, which couldn't be deleted while a program works in it.
        Environment.CurrentDirectory = Path.GetTempPath();
        var package = typeof(App).Assembly.GetManifestResourceStream("app.zip");
        // The uninstaller belongs to the app in whose folder it is, or was before it had to copy itself.
        string? own = null;
        if (package is null)
        {
            var from = Array.IndexOf(e.Args, "/from");
            if (from >= 0 && from + 2 < e.Args.Length)
            {
                own = e.Args[from + 1];
                WaitFor(e.Args[from + 2]);
            }
            else
            {
                own = AppDomain.CurrentDomain.BaseDirectory;
                if (RunCopy(own, e.Args)) { Shutdown(0); return; }
            }
        }
        var installation = new Installation(new Places(), own);
        var version = typeof(App).Assembly.GetName().Version.ToString(3);
        // For other programs: no window, and 0 means it worked.
        if (e.Args.Contains("/quiet", StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                if (package is null) installation.Remove(withData: false);
                else
                {
                    var onDesktop = installation.BelongsOnDesktop;
                    installation.Install(package, version);
                    if (onDesktop) installation.ShowOnDesktop(true);
                }
                Shutdown(0);
            }
            catch (Exception) { Shutdown(1); }
            return;
        }
        // The app started this to update itself. It is about to close, and is opened again afterwards.
        var update = Array.IndexOf(e.Args, "/update");
        Action? closed = package is not null && update >= 0 && update + 1 < e.Args.Length ? () => WaitFor(e.Args[update + 1]) : null;
        new SetupWindow(installation, package, version, closed).Show();
    }

    private static bool RunCopy(string folder, string[] args)
    {
        var self = typeof(App).Assembly.Location;
        if (Installation.CopyFor(self, Path.GetTempPath()) is not { } copy) return false;
        try
        {
            File.Copy(self, copy);
            var quiet = args.Contains("/quiet", StringComparer.OrdinalIgnoreCase) ? "/quiet " : "";
            using var me = Process.GetCurrentProcess();
            // Without the backslash at the end, which would swallow the quotation mark. That of a drive itself never comes up here.
            Process.Start(new ProcessStartInfo(copy, $"{quiet}/from \"{folder.TrimEnd('\\')}\" {me.Id}") { UseShellExecute = false });
            return true;
        }
        // Then this one does it, and at worst leaves itself behind.
        catch (Exception) { return false; }
    }

    /// <summary>A program can't be deleted or replaced until it has ended.</summary>
    private static void WaitFor(string id)
    {
        try { using var first = Process.GetProcessById(int.Parse(id)); first.WaitForExit(20000); }
        catch (Exception) { }
    }
}
