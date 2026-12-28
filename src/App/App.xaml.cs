using System.Windows;

namespace FujiDesktop.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        string? Option(string name)
        {
            var at = Array.IndexOf(e.Args, name);
            return at >= 0 && at + 1 < e.Args.Length ? e.Args[at + 1] : null;
        }

        var data = new AppData(Option("--data"));
        DispatcherUnhandledException += (_, error) =>
        {
            data.Log(error.Exception.ToString());
            MessageBox.Show($"Something went wrong, and the details are in:\n{data.Folder}\\log.txt\n\n{error.Exception.Message}", "Fuji Desktop");
            error.Handled = true;
        };
        var window = new MainWindow(data);
        MainWindow = window;
        window.Show();
        if (Updater.IsInstalled(AppContext.BaseDirectory))
        {
            var updater = new Updater(typeof(App).Assembly.GetName().Version!);
            _ = Task.Run(updater.ClearLeftovers);
            _ = window.WatchForUpdates(updater);
        }
        if (Option("--folder") is string folder) window.OpenFolder(folder);
    }
}
