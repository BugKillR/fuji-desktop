using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using FujiDesktop.App;

namespace FujiDesktop.Setup;

/// <summary>One window for installing, updating and removing. Without a package there is nothing to install, so it removes.</summary>
public partial class SetupWindow : Window
{
    private readonly Installation _installation;
    private readonly Stream? _package;
    private readonly string _version;
    private Func<Task>? _main;
    private bool _working;

    /// <summary>Asks for a folder, beginning in the given one. The tests answer by themselves.</summary>
    internal Func<string?, string?> Pick { get; set; }

    /// <summary>Opens the installed app. The tests only take note.</summary>
    internal Action<string> Launch { get; set; } =
        app => Process.Start(new ProcessStartInfo(app) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(app) });

    /// <param name="closed">Waits for the app that started this to update itself. Nothing is asked then, and the app opens again afterwards.</param>
    public SetupWindow(Installation installation, Stream? package, string version, Action? closed = null)
    {
        InitializeComponent();
        (_installation, _package, _version) = (installation, package, version);
        Pick = start => FolderPicker.Ask(new WindowInteropHelper(this).Handle, "Choose where to install Fuji Desktop", start);
        SourceInitialized += (_, _) => TitleBar.Blend(new WindowInteropHelper(this).Handle);
        Loaded += (_, _) => Main.Focus();
        Option.IsChecked = package is not null && installation.BelongsOnDesktop;
        if (package is null) AskToRemove(); else AskToInstall();
        if (package is not null && closed is not null) Loaded += async (_, _) => await Update(closed);
    }

    private void AskToInstall()
    {
        var installed = _installation.Installed;
        Option.Content = "Add a shortcut to the desktop";
        if (!Environment.Is64BitOperatingSystem || Environment.OSVersion.Version < new Version(10, 0, 19041))
            Show("Fuji Desktop", "Fuji Desktop needs a 64-bit PC with Windows 10 version 2004 or later.", null, null, "Close");
        else if (installed is null)
            Show("Fuji Desktop", "Browse, preview and import photos and videos from your Fujifilm camera.", "Install", Install, "Cancel", option: true, place: true);
        else if (_installation.Moves)
            Show("Fuji Desktop", $"Version {_version} goes to the new folder, and the app leaves the old one. Your settings stay as they are.",
                installed == _version ? "Move" : "Update", Install, "Cancel", option: true, place: true);
        else if (installed == _version)
            Show("Fuji Desktop", $"Version {_version} is already on this PC. Installing it again repairs it and keeps your settings.", "Install again", Install, "Cancel", option: true, place: true);
        else
            Show("Fuji Desktop", $"You have version {installed}. This one is {_version}. Your settings stay as they are.", "Update", Install, "Cancel", option: true, place: true);
    }

    private void AskToRemove()
    {
        Option.Content = "Also delete settings and import history";
        Show("Remove Fuji Desktop?", "Your photos and videos stay where they are.", "Remove", Remove, "Cancel", option: true);
    }

    private Task Install()
    {
        var onDesktop = Option.IsChecked == true;
        var refused = false;
        return Work("Installing", Install, () =>
        {
            _package!.Position = 0;
            _installation.Install(_package, _version, done => Dispatcher.BeginInvoke(new Action(() => Bar.Value = done)));
            // Protection against ransomware, for one, keeps unknown programs off the desktop. The app is installed all the same.
            try { _installation.ShowOnDesktop(onDesktop); }
            catch (Exception) { refused = onDesktop; }
        }, () => Show("Fuji Desktop is ready",
            refused ? "Windows didn't allow a shortcut on the desktop. You'll find the app in the Start menu."
            : onDesktop ? "You'll find it on the desktop and in the Start menu." : "You'll find it in the Start menu.",
            "Open Fuji Desktop", Open, "Close"));
    }

    private async Task Update(Action closed)
    {
        var done = false;
        Detail.Text = $"Version {_version} is on its way. The app opens again by itself.";
        await Work("Updating", () => Update(closed), () =>
        {
            closed();
            _package!.Position = 0;
            _installation.Install(_package, _version, part => Dispatcher.BeginInvoke(new Action(() => Bar.Value = part)));
        }, () =>
        {
            done = true;
            Show("Fuji Desktop is ready", $"This is version {_version} now.", "Open Fuji Desktop", Open, "Close");
        });
        // If Windows refuses, the button is still there.
        try { if (done) await Open(); }
        catch (Exception) { }
    }

    private async Task Remove()
    {
        var withData = Option.IsChecked == true;
        await Work("Removing", Remove, () => _installation.Remove(withData),
            () => Show("Fuji Desktop is removed", "Your photos and videos are still where you saved them.", null, null, "Close"));
    }

    private Task Open()
    {
        Launch(_installation.App);
        Close();
        return Task.CompletedTask;
    }

    private async Task Work(string doing, Func<Task> again, Action work, Action done)
    {
        _working = true;
        Doing.Text = doing;
        Bar.Value = 0;
        Bar.IsIndeterminate = false;
        Busy.Visibility = Visibility.Visible;
        Option.Visibility = Place.Visibility = Buttons.Visibility = Visibility.Collapsed;
        try
        {
            await OnOwnThread(work);
            done();
        }
        catch (SetupException error) { Show(Heading.Text, error.Message, "Try again", again, "Close", place: _package is not null); }
        catch (Exception error) { Show("That didn't work", error.Message, "Try again", again, "Close", place: _package is not null); }
        finally { _working = false; }
    }

    private void Show(string heading, string detail, string? main, Func<Task>? action, string side, bool option = false, bool place = false)
    {
        Heading.Text = heading;
        Detail.Text = detail;
        _main = action;
        Main.Content = main;
        Side.Content = side;
        Main.Visibility = main is null ? Visibility.Collapsed : Visibility.Visible;
        Option.Visibility = option ? Visibility.Visible : Visibility.Collapsed;
        Place.Visibility = place ? Visibility.Visible : Visibility.Collapsed;
        PlaceLabel.Text = _installation.IsSuggested ? "Install to (recommended)" : "Install to";
        // Breaks between folders rather than inside their names.
        PlacePath.Text = _installation.Folder.Replace(' ', '\u00A0');
        PlacePath.ToolTip = _installation.Folder;
        Reset.Visibility = _installation.IsChosen ? Visibility.Visible : Visibility.Collapsed;
        Busy.Visibility = Visibility.Collapsed;
        Buttons.Visibility = Visibility.Visible;
        // Alone, the way out is the main button.
        Side.Style = (Style)FindResource(main is null ? "Primary" : "Ghost");
        Side.Margin = new Thickness(main is null ? 0 : 8, 0, 0, 0);
        Side.MinWidth = main is null ? Main.MinWidth : 0;
        (main is null ? Side : Main).Focus();
    }

    /// <summary>Windows' shortcuts want a thread of the kind that windows have.</summary>
    private static Task OnOwnThread(Action work)
    {
        var result = new TaskCompletionSource<bool>();
        var thread = new Thread(() =>
        {
            try { work(); result.SetResult(true); }
            catch (Exception error) { result.SetException(error); }
        }) { IsBackground = false };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return result.Task;
    }

    private async void OnMain(object sender, RoutedEventArgs e) { if (!_working && _main is { } main) await main(); }

    private void OnChange(object sender, RoutedEventArgs e)
    {
        // The nearest folder that is there already. The app's own usually isn't yet.
        var start = Path.GetDirectoryName(_installation.Folder);
        while (start is not null && !Directory.Exists(start)) start = Path.GetDirectoryName(start);
        try
        {
            if (Pick(start) is not { } picked) return;
            _installation.Choose(picked);
            AskToInstall();
        }
        catch (Exception error) { Detail.Text = error.Message; }
    }

    private void OnReset(object sender, RoutedEventArgs e)
    {
        _installation.Unchoose();
        AskToInstall();
    }

    private void OnSide(object sender, RoutedEventArgs e) => Close();

    /// <summary>Installing takes seconds, and stopping halfway would leave the app broken.</summary>
    protected override void OnClosing(CancelEventArgs e)
    {
        e.Cancel = _working;
        base.OnClosing(e);
    }
}
