using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace FujiDesktop.App;

/// <summary>Offers a new version when the app opens. One that appears later, or was put off, waits as a button in the side bar.</summary>
public partial class MainWindow
{
    private readonly DispatcherTimer _updateTimer = new() { Interval = TimeSpan.FromMinutes(5) };
    private readonly CancellationTokenSource _updatesEnd = new();
    private Updater? _updater;
    private Update? _update;
    private string? _lastProblem;
    private CancellationTokenSource? _fetching;

    /// <summary>Replaced in tests, which install nothing.</summary>
    internal Action<string> StartSetup { get; set; } = setup =>
        Process.Start(new ProcessStartInfo(setup, $"/update {Environment.ProcessId}") { UseShellExecute = false, WorkingDirectory = Path.GetTempPath() })?.Dispose();

    private bool IsUpdateShown => UpdatePage.Visibility == Visibility.Visible;

    /// <summary>Looks for a new version now, and then every five minutes. GitHub answers 60 questions an hour from one address.</summary>
    internal async Task WatchForUpdates(Updater updater)
    {
        _updater = updater;
        _updateTimer.Tick += async (_, _) => await LookForUpdate(ask: false);
        Closed += (_, _) => { _updateTimer.Stop(); _updatesEnd.Cancel(); };
        _updateTimer.Start();
        await LookForUpdate(ask: true);
    }

    internal async Task LookForUpdate(bool ask)
    {
        if (IsUpdateShown) return;
        try { _update = await Task.Run(() => _updater!.Find(_updatesEnd.Token)) ?? _update; }
        catch (OperationCanceledException) { return; }
        // Being offline is nothing to bother anybody with.
        catch (Exception error)
        {
            // Once is enough for the log, however long it lasts.
            if (error.Message != _lastProblem) _data.Log($"Looking for an update failed: {_lastProblem = error.Message}");
            return;
        }
        _lastProblem = null;
        if (_update is null || _updatesEnd.IsCancellationRequested || IsUpdateShown) return;
        UpdateVersion.Text = $"{_update.Version}";
        UpdateButton.Visibility = Visibility.Visible;
        // Whoever has begun something in the meantime isn't interrupted.
        if (ask && _import is null && _connecting is null && !IsLarge) AskToUpdate(_update);
    }

    private void AskToUpdate(Update update) => ShowUpdatePage("Update available",
        $"Fuji Desktop {update.Version} is here. You have {_updater!.Current}.\n\nThe app closes for a moment and opens again by itself. Your settings and import history stay.",
        "Update", "Later");

    private void ShowUpdatePage(string heading, string detail, string? main, string side)
    {
        AutoScroll.Stop();
        UpdateHeading.Text = heading;
        UpdateDetail.Text = detail;
        UpdateMain.Content = main;
        UpdateSide.Content = side;
        UpdateMain.Visibility = main is null ? Visibility.Collapsed : Visibility.Visible;
        UpdateProgress.Visibility = main is null ? Visibility.Visible : Visibility.Collapsed;
        UpdateSide.Margin = new Thickness(main is null ? 0 : 8, 0, 0, 0);
        if (!IsUpdateShown)
        {
            UpdatePage.Visibility = Visibility.Visible;
            // Only fades in. The ring around the chosen button wouldn't follow a page that moves.
            if (SystemParameters.ClientAreaAnimation) UpdatePage.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)));
        }
        UpdateLayout();
        (main is null ? UpdateSide : UpdateMain).Focus();
    }

    private void HideUpdatePage()
    {
        UpdatePage.Visibility = Visibility.Collapsed;
        if (_session is not null) FocusSheet();
    }

    private async void OnUpdate(object sender, RoutedEventArgs e) => await InstallUpdate();

    internal async Task InstallUpdate()
    {
        if (_update is not { } update || _fetching is not null || _import is not null) return;
        var cancel = _fetching = CancellationTokenSource.CreateLinkedTokenSource(_updatesEnd.Token);
        ShowUpdateProgress(0);
        ShowUpdatePage("Updating", $"Getting version {update.Version}. The app then closes for a moment and opens again by itself.", null, "Cancel");
        try
        {
            var shown = 0;
            var progress = new Progress<double>(part => { if (_fetching == cancel) ShowUpdateProgress(part); });
            var setup = await Task.Run(() => _updater!.Download(update, part =>
            {
                // Once for every percent is enough.
                if ((int)(part * 100) is var percent && percent > shown) ((IProgress<double>)progress).Report((shown = percent) / 100.0);
            }, cancel.Token));
            cancel.Token.ThrowIfCancellationRequested();
            StartSetup(setup);
            // The setup waits for this and then takes over.
            Close();
        }
        catch (OperationCanceledException) { HideUpdatePage(); }
        catch (Exception error)
        {
            _data.Log($"Updating to {update.Version} failed: {error}");
            ShowUpdatePage("The update didn't work", error switch
            {
                System.ComponentModel.Win32Exception => "Windows didn't let the update start. You can also download the setup from the app's page on GitHub.",
                InvalidDataException => "The download arrived damaged. Nothing was changed.",
                _ when _session is { Source.IsWireless: true } => "This PC is on the camera's Wi-Fi, which has no internet. Disconnect the camera first, then try again.",
                _ => "The new version couldn't be downloaded. Check the internet connection, then try again.",
            }, "Try again", "Later");
        }
        finally { _fetching = null; cancel.Dispose(); }
    }

    private void ShowUpdateProgress(double part)
    {
        UpdateMeter.Value = part;
        UpdatePercent.Text = $"Downloading, {part * 100:0}%";
    }

    private void OnUpdateSide(object sender, RoutedEventArgs e)
    {
        if (_fetching is not null) _fetching.Cancel(); else HideUpdatePage();
    }

    /// <summary>While the page is up, the keyboard belongs to it.</summary>
    private void OnUpdateKey(KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        OnUpdateSide(this, e);
        e.Handled = true;
    }
}
