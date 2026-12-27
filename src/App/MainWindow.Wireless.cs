using System.Windows;
using System.Windows.Controls;
using FujiDesktop.Wireless;

namespace FujiDesktop.App;

/// <summary>Pairing, connecting without a cable, and what happens when that connection drops.</summary>
public partial class MainWindow
{
    private const int FirstShots = 100, MoreShots = 200;

    private Task _wirelessWork = Task.CompletedTask;
    private CancellationTokenSource? _connecting;
    private HashSet<string> _selectAgain = [];
    private bool _listing;
    private Action? _first, _second, _third;

    /// <summary>Replaced in tests, which have no camera.</summary>
    internal WirelessConnector Wireless { get; set; } = null!;

    // ---- The page shown when there are no photos on screen ----

    private void ShowPage(string title, string text, string? code = null,
        (string Label, Action Do)? first = null, (string Label, Action Do)? second = null, (string Label, Action Do)? third = null)
    {
        if (WelcomeTitle.Text != title || Welcome.Visibility != Visibility.Visible) RaisePage();
        WelcomeTitle.Text = title;
        WelcomeText.Text = text;
        WelcomeCode.Text = code;
        WelcomeCode.Visibility = code is null ? Visibility.Collapsed : Visibility.Visible;
        (_first, _second, _third) = (first?.Do, second?.Do, third?.Do);
        foreach (var (button, action) in new[] { (FirstButton, first), (SecondButton, second), (ThirdButton, third) })
        {
            button.Content = action?.Label;
            button.Visibility = action is null ? Visibility.Collapsed : Visibility.Visible;
        }
        Welcome.Visibility = Visibility.Visible;
    }

    private void OnPageButton(object sender, RoutedEventArgs e) => (sender == FirstButton ? _first : sender == SecondButton ? _second : _third)?.Invoke();

    // ---- Pairing and connecting ----

    private void OnWireless(object sender, RoutedEventArgs e) => StartWireless();

    private void StartWireless()
    {
        if (_data.Current.WirelessCamera is { } camera) _ = ConnectWirelessly(camera);
        else ShowPairingSteps();
    }

    private void ShowPairingSteps()
    {
        if (_import is not null) return;
        CloseSession();
        SourceTitle.Text = "Connect wirelessly";
        SourceDetail.Text = "Pairing is needed once.";
        ShowPage("Pair your camera",
            "1.  Turn the camera on and keep it near this PC, with no USB cable attached.\n" +
            "2.  Press and hold the camera's Bluetooth button. On cameras without one, open Network/USB setting, then Bluetooth/Smartphone setting.\n" +
            "3.  Choose Pairing (Pairing registration on some cameras) and press MENU/OK.\n\n" +
            "The camera will list this PC as \"Fuji Desktop\". Close XApp on your phone while you use this.",
            first: ("Start pairing", () => _ = PairCamera()), third: ("Back", GoBack));
    }

    internal async Task PairCamera()
    {
        if (StartConnecting() is not { } cancel) return;
        PairedCamera camera;
        try
        {
            Task<PairedCamera> work = Wireless.Pair(code => ConfirmCode(code, cancel), text => Tell("Pairing", text, cancel), cancel.Token);
            _wirelessWork = work;
            camera = await work;
        }
        catch (Exception error)
        {
            if (EndConnecting(cancel)) { GoBack(); return; }
            _data.Log($"Pairing failed: {error}");
            ShowPage("Pairing didn't work", Explain(error), first: ("Try again", () => _ = PairCamera()), second: ("Show the steps", ShowPairingSteps), third: ("Back", GoBack));
            return;
        }
        if (EndConnecting(cancel)) { GoBack(); return; }
        _data.Current.WirelessCamera = camera;
        _data.SaveSettings();
        // The camera only finishes pairing once the PC introduces itself, which is the first step of connecting.
        await ConnectWirelessly(camera);
    }

    internal async Task ConnectWirelessly(PairedCamera camera)
    {
        if (StartConnecting() is not { } cancel) return;
        var worker = new DeviceWorker("Wireless camera", 1);
        WirelessSource source;
        try
        {
            SourceTitle.Text = camera.Name;
            SourceDetail.Text = "Connecting without a cable";
            Task<WirelessSource> work = Wireless.Connect(camera, worker, text => Tell($"Connecting to {camera.Name}", text, cancel), cancel.Token);
            _wirelessWork = work;
            source = await work;
        }
        catch (Exception error)
        {
            worker.Dispose();
            if (EndConnecting(cancel)) { GoBack(); return; }
            _data.Log($"Connecting to {camera.Name} without a cable failed: {error}");
            SourceDetail.Text = "Not connected";
            ShowPage($"{camera.Name} didn't connect", Explain(error),
                first: ("Try again", () => _ = ConnectWirelessly(camera)), second: ("Pair again", ShowPairingSteps), third: ("Back", GoBack));
            return;
        }
        EndConnecting(cancel);
        var session = new Session(source, worker, cancel) { ReadDetails = false };
        _ = KeepAlive(session);
        await Open(session);
    }

    private CancellationTokenSource? StartConnecting()
    {
        if (_import is not null || _connecting is not null || _opening) return null;
        CloseSession();
        FolderButton.IsEnabled = false;
        return _connecting = new CancellationTokenSource();
    }

    /// <summary>True when the user, not a problem, ended it.</summary>
    private bool EndConnecting(CancellationTokenSource cancel)
    {
        _connecting = null;
        FolderButton.IsEnabled = true;
        return cancel.IsCancellationRequested;
    }

    private void Tell(string title, string text, CancellationTokenSource cancel) => Dispatcher.InvokeAsync(() =>
    {
        if (_connecting != cancel || cancel.IsCancellationRequested) return;
        ShowPage(title, $"{text}\n\nConnecting can take half a minute. Until you disconnect, this PC is on the camera's own Wi-Fi.", second: ("Cancel", () =>
        {
            cancel.Cancel();
            ShowPage("Cancelling", "Letting go of the camera.");
        }));
    });

    private Task<bool> ConfirmCode(string code, CancellationTokenSource cancel) => Dispatcher.InvokeAsync(() =>
    {
        var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        cancel.Token.Register(() => answer.TrySetResult(false));
        void Reply(bool same)
        {
            answer.TrySetResult(same);
            Tell("Pairing", same ? "Confirm on the camera too, if it still asks." : "Stopping.", cancel);
        }
        ShowPage("Does the camera show this code?", "Both must show the same number.", code.Length == 6 ? $"{code[..3]} {code[3..]}" : code,
            first: ("Yes, it matches", () => Reply(true)), second: ("No", () => Reply(false)));
        return answer.Task;
    }).Task.Unwrap();

    private static string Explain(Exception error) => error is CameraLinkException
        ? error.Message
        : $"Something unexpected happened: {error.Message}\nTurn the camera off and on, then try again.";

    private async void GoBack()
    {
        ShowWelcome();
        await CheckForCamera();
    }

    // ---- While connected ----

    private async Task KeepAlive(Session session)
    {
        try
        {
            while (true)
            {
                await Task.Delay(3000, session.Closing.Token);
                await session.Worker.Run(Idle, () => { session.Source.KeepAlive(); return 0; }, cancel: session.Closing.Token);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception error) { LostCamera(session, error); }
    }

    private void OnDisconnect(object sender, RoutedEventArgs e)
    {
        if (_import is not null) return;
        CloseSession();
        GoBack();
    }

    /// <summary>Handles a dropped wireless connection. False when the error was something else.</summary>
    private bool LostCamera(Session session, Exception error)
    {
        if (!session.Source.IsWireless || error is not CameraLinkException) return false;
        if (_session != session) return true;
        _data.Log($"Wireless connection lost: {error}");
        _selectAgain = [.. _shots.Where(shot => shot.IsSelected).Select(shot => shot.Name)];
        _import?.Cancel();
        CloseSession();
        SourceTitle.Text = session.Source.Name;
        SourceDetail.Text = "Not connected";
        var camera = _data.Current.WirelessCamera;
        ShowPage("The wireless connection was lost",
            "Photos already imported are safe on this PC, and your selection is kept. Check that the camera is on and close by.",
            first: camera is null ? null : ("Connect again", () => _ = ConnectWirelessly(camera)), third: ("Back", GoBack));
        return true;
    }

    // ---- Listing in steps ----

    private void OnShowOlder(object sender, RoutedEventArgs e)
    {
        if (_session is Session session) _ = ListOlder(session, MoreShots);
    }

    private async Task ListOlder(Session session, int count)
    {
        if (_listing || session.Source.Remaining == 0) return;
        _listing = true;
        try
        {
            for (var target = _shots.Count + count; _shots.Count < target && session.Source.Remaining > 0;)
            {
                var files = await session.Worker.Run(Thumbnails, () => session.Source.Enumerate(session.Closing.Token).ToList(), cancel: session.Closing.Token);
                if (_session != session) return;
                AddShots(files);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception error)
        {
            if (!LostCamera(session, error)) _data.Log($"Listing older photos failed: {error}");
        }
        if (_session != session) return;
        _listing = false;
        ShowListed(session);
    }

    private void AddShots(List<PhotoFile> files)
    {
        // Keep the camera's order, newest first. Its dates can be missing over Wi-Fi.
        var added = Group(files).ToList();
        foreach (var shot in added)
        {
            shot.IsImported = IsImported(shot);
            shot.IsSelected = !shot.IsImported && _selectAgain.Remove(shot.Name);
        }
        _shots.AddRange(added);
        ShowListed(_session!);
        if (added.Any(shot => shot.IsSelected)) ShowSelection();
    }

    private void ShowListed(Session session)
    {
        DescribeSource(session);
        ApplyFilter(append: true);
        if (_current is null && _visible.Count > 0) SetCurrent(_visible[0]);
    }
}

/// <summary>The last row, while the camera has older files that aren't listed yet.</summary>
public sealed record OlderRow(string Text, bool CanAsk);
