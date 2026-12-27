using System;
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
        var installation = new Installation(new Places());
        var package = typeof(App).Assembly.GetManifestResourceStream("app.zip");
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
        new SetupWindow(installation, package, version).Show();
    }
}
