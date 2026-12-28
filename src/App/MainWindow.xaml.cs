using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using FujiDesktop.Wireless;
using FujiDesktop.Wpd;

namespace FujiDesktop.App;

public partial class MainWindow : Window
{
    private const int DeviceChangeMessage = 0x0219;
    private const double FrameWidth = 204;
    // Lower runs first on the camera's single thread.
    private const int Urgent = 0, Importing = 1, Thumbnails = 2, Details = 3, Idle = 4;

    /// <summary>One opened camera or folder with its worker thread.</summary>
    private sealed class Session(IPhotoSource source, DeviceWorker worker, CancellationTokenSource? closing = null)
    {
        public IPhotoSource Source { get; } = source;
        public DeviceWorker Worker { get; } = worker;
        public CancellationTokenSource Closing { get; } = closing ?? new();
        public bool ReadDetails { get; set; } = true;
        public bool LookInVideos { get; set; } = true;

        public Task Close()
        {
            Closing.Cancel();
            return Worker.Stop(Source.Dispose);
        }
    }

    private readonly AppData _data;
    private readonly DispatcherTimer _deviceTimer = new() { Interval = TimeSpan.FromMilliseconds(900) };
    private Session? _session;
    private CameraInfo? _camera;
    private List<Shot> _shots = [];
    private List<Shot> _visible = [];
    private ObservableCollection<object> _rows = [];
    private int _columns = 1;
    private Shot? _current;
    private CancellationTokenSource? _import;
    private string? _lastImportFolder;
    private int _previewRequest;
    private bool _opening;

    /// <summary>Replaced in tests, which must never touch a camera that happens to be plugged in.</summary>
    internal Func<IReadOnlyList<CameraInfo>> FindCameras { get; set; } = CameraSource.FindCameras;

    internal AutoScroll AutoScroll { get; }

    public MainWindow(AppData data)
    {
        _data = data;
        Wireless = new WirelessConnector(data.Log);
        InitializeComponent();
        Width = Math.Min(Width, SystemParameters.WorkArea.Width * 0.95);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height * 0.95);
        (_data.Current.Pairs switch { PairChoice.JpegOnly => PairJpeg, PairChoice.RawOnly => PairRaw, _ => PairBoth }).IsChecked = true;
        ShowDestination();
        ShowWelcome();
        _deviceTimer.Tick += async (_, _) => { _deviceTimer.Stop(); await CheckForCamera(); };
        SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(this).Handle;
            HwndSource.FromHwnd(handle)?.AddHook(OnWindowMessage);
            TitleBar.Blend(handle);
        };
        Loaded += async (_, _) => await CheckForCamera();
        _filmClock.Tick += (_, _) => ShowFilmTime();
        Closed += (_, _) => { CloseFilm(); LetGo(); };
        // Comes first, so that Esc ends the scrolling before it means anything else.
        AutoScroll = new AutoScroll(this);
        PreviewKeyDown += OnKey;
        // A mouse's back button, and Alt+Left.
        CommandBindings.Add(new CommandBinding(NavigationCommands.BrowseBack, (_, _) => CloseLarge(), (_, e) => e.CanExecute = IsLarge));
    }

    /// <summary>Gives the camera a moment to be closed properly, and this PC to go back to its own Wi-Fi, before the app ends.</summary>
    private void LetGo()
    {
        _import?.Cancel();
        _connecting?.Cancel();
        try { Task.WaitAll([_session?.Close() ?? Task.CompletedTask, _wirelessWork], TimeSpan.FromSeconds(8)); }
        catch (AggregateException) { /* connecting was cancelled */ }
    }

    // ---- Finding and opening sources ----

    private IntPtr OnWindowMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        // Windows sends a burst of these when something is plugged in, so wait until it settles.
        if (message == DeviceChangeMessage) { _deviceTimer.Stop(); _deviceTimer.Start(); }
        if (message == TiltMessage && IsLarge) { Tilt((short)(wParam.ToInt64() >> 16)); handled = true; }
        return IntPtr.Zero;
    }

    private async Task CheckForCamera()
    {
        try { _camera = (await Task.Run(FindCameras)).FirstOrDefault(); }
        catch (Exception error) { _camera = null; _data.Log($"Looking for cameras failed: {error}"); }

        if (_session is { Source: { IsCamera: true, IsWireless: false } } open && open.Source.Id != _camera?.DeviceId)
        {
            _import?.Cancel();
            CloseSession();
            ShowWelcome("The camera was disconnected", "Turn it on and plug it in again to carry on. Photos already imported are safe on this PC.");
        }
        if (_session is null && _connecting is null && _camera is not null) await OpenCamera();
        ShowCameraButton();
    }

    private void ShowCameraButton()
    {
        var wireless = _session is { Source.IsWireless: true };
        CameraButton.Visibility = _camera is not null && (wireless || _session is { Source.IsCamera: false }) ? Visibility.Visible : Visibility.Collapsed;
        CameraButton.Content = wireless ? "Use the cable" : $"Show {_camera?.Name}";
        DisconnectButton.Visibility = wireless ? Visibility.Visible : Visibility.Collapsed;
        WirelessButton.Visibility = _camera is null && _session is { Source.IsCamera: false } ? Visibility.Visible : Visibility.Collapsed;
        ReloadButton.Visibility = _session is null || wireless ? Visibility.Collapsed : Visibility.Visible;
    }

    private async Task OpenCamera()
    {
        if (_opening || _camera is not CameraInfo camera) return;
        _opening = true;
        try
        {
            SourceTitle.Text = camera.Name;
            SourceDetail.Text = "Connecting";
            var worker = new DeviceWorker("Camera", 1);
            for (var attempt = 1; ; attempt++)
            {
                CameraSource source;
                try { source = await worker.Run(Urgent, () => new CameraSource(camera)); }
                catch (Exception error)
                {
                    // Windows reports a camera that won't open in many ways, so none of them may slip through.
                    _data.Log($"Opening {camera.Name} failed, attempt {attempt}: {error}");
                    if (attempt < 3) { await Task.Delay(1200); continue; }
                    worker.Dispose();
                    CloseSession();
                    ShowPage($"{camera.Name} is connected but didn't answer",
                        "Close other programs that may be using the camera, such as FUJIFILM TETHER APP, X RAW STUDIO or Photos. Then turn the camera off and on.",
                        first: ("Try again", () => OnShowCamera(this, new RoutedEventArgs())));
                    SourceDetail.Text = "Not connected";
                    return;
                }
                _data.Log($"Opened {source.Name}, firmware {source.Firmware ?? "not reported"}");
                await Open(new Session(source, worker));
                if (_session?.Source == source && _shots.Count == 0) ShowNoPhotos(source.Name);
                return;
            }
        }
        finally { _opening = false; }
    }

    /// <summary>Most likely the camera is in another connection mode. It is let go of, so that it is opened afresh once that is changed.</summary>
    internal void ShowNoPhotos(string name)
    {
        CloseSession();
        ShowPage($"{name} is connected, but shows no photos",
            "Open the camera's menu and go to Network/USB setting, then Connection mode, and choose USB card reader.",
            first: ("Try again", () => _ = CheckForCamera()));
        SourceTitle.Text = name;
        SourceDetail.Text = "No photos found";
    }

    public void OpenFolder(string folder)
    {
        if (!Directory.Exists(folder))
        {
            MessageBox.Show(this, $"This folder can't be found:\n{folder}", "Fuji Desktop");
            return;
        }
        _ = OpenSource(new FolderSource(folder), 3);
    }

    internal Task OpenSource(IPhotoSource source, int threads) => Open(new Session(source, new DeviceWorker(source.Name, threads)));

    private async Task Open(Session session)
    {
        CloseSession();
        _session = session;
        Welcome.Visibility = Visibility.Collapsed;
        SourceTitle.Text = session.Source.Name;
        SourceDetail.Text = "Looking for photos";
        ShowCameraButton();

        var progress = new Progress<int>(count =>
        {
            if (_session == session && _shots.Count == 0) SourceDetail.Text = $"Looking for photos, {count:N0} files so far";
        });
        List<PhotoFile> files;
        try
        {
            files = await session.Worker.Run(Urgent, () =>
            {
                var found = new List<PhotoFile>();
                foreach (var file in session.Source.Enumerate(session.Closing.Token))
                {
                    found.Add(file);
                    if (found.Count % 25 == 0) ((IProgress<int>)progress).Report(found.Count);
                }
                return found;
            });
        }
        catch (OperationCanceledException) { return; }
        catch (Exception error)
        {
            _data.Log($"Listing files failed: {error}");
            if (_session != session || LostCamera(session, error)) return;
            CloseSession();
            ShowWelcome("The photos couldn't be listed", $"{error.Message}\nDisconnect the camera or card, connect it again, then try once more.");
            return;
        }
        if (_session != session) return;

        SheetPanel.Visibility = ImportBar.Visibility = Filters.Visibility = SelectNewButton.Visibility = Visibility.Visible;
        if (session.Source.IsWireless) AddShots(files);
        else
        {
            _shots = Group(files).OrderByDescending(shot => shot.Taken ?? DateTime.MinValue).ThenByDescending(shot => shot.Name).ToList();
            MarkImportedShots();
            DescribeSource(session);
            ApplyFilter();
            if (_visible.Count > 0) SetCurrent(_visible[0]);
        }
        PairPanel.Visibility = _shots.Any(shot => shot.Files.Count > 1) ? Visibility.Visible : Visibility.Collapsed;
        ShowSelection();
        FocusSheet();
        await ListOlder(session, FirstShots - _shots.Count);
    }

    private static IEnumerable<Shot> Group(IEnumerable<PhotoFile> files) => files
        .GroupBy(file => file.Kind == FileKind.Video ? file.Id : $"{file.Folder}/{file.Stem}", StringComparer.OrdinalIgnoreCase)
        .Select(group => new Shot(group.ToList()));

    private void DescribeSource(Session session) => SourceDetail.Text = Join(
        session.Source.Remaining > 0 ? $"{_shots.Count:N0} newest shots listed" : Count(_shots.Count, "shot"),
        session.Source.Remaining > 0 ? null : Size(_shots.Sum(shot => shot.Files.Sum(file => file.Size))),
        session.Source.BatteryPercent is int battery ? $"battery {battery}%" : null,
        session.Source.IsWireless ? "connected over Wi-Fi. RAW files need the cable." : null);

    private void CloseSession()
    {
        CloseLarge();
        _previews.Clear();
        _session?.Close();
        _session = null;
        _listing = false;
        _shots = [];
        _visible = [];
        _rows = [];
        _current = null;
        Sheet.ItemsSource = null;
        SheetPanel.Visibility = ImportBar.Visibility = Filters.Visibility = SelectNewButton.Visibility = InfoPanel.Visibility = Large.Visibility = Visibility.Collapsed;
        ShowCameraButton();
    }

    private void ShowWelcome(string title = "Connect your camera", string? text = null)
    {
        ShowPage(title, text ??
            "Plug the camera into this PC with a USB cable and turn it on. Your shots appear here by themselves.\n\n" +
            "If nothing appears, open the camera's menu and go to Network/USB setting, then Connection mode, and choose USB card reader.\n\n" +
            "Without a cable you can import JPEG, HEIF and video files over Bluetooth and Wi-Fi. RAW files need the cable.",
            first: ("Connect wirelessly", StartWireless),
            third: _data.Current.WirelessCamera is null ? null : ("Pair another camera", ShowPairingSteps));
        SourceTitle.Text = "No camera connected";
        SourceDetail.Text = "You can also open a folder or an SD card.";
    }

    private async void OnShowCamera(object sender, RoutedEventArgs e)
    {
        if (_import is not null || _connecting is not null) return;
        await OpenCamera();
        ShowCameraButton();
    }

    private async void OnReload(object sender, RoutedEventArgs e)
    {
        if (_import is not null || _session is null) return;
        if (_session.Source.IsCamera) { CloseSession(); await CheckForCamera(); }
        else OpenFolder(_session.Source.Id);
    }

    private void OnOpenFolder(object sender, RoutedEventArgs e)
    {
        if (_import is not null || _connecting is not null) return;
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Choose a folder or SD card with photos" };
        if (dialog.ShowDialog(this) == true) OpenFolder(dialog.FolderName);
    }

    // ---- Strips ----

    private void ApplyFilter(bool append = false)
    {
        _visible = ShowNew.IsChecked == true ? _shots.Where(shot => !shot.IsImported).ToList() : _shots;
        BuildRows(append);
        CountNew();
        NothingText.Visibility = _visible.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        NothingText.Text = _shots.Count > 0 ? "Everything here has been imported."
            : _session?.Source.IsWireless == true ? "No JPEG, HEIF or video files found on the camera. RAW files only come over the USB cable."
            : _session?.Source.IsCamera == true
                ? "No photos found on the camera. If the card has photos, set the camera's connection mode to USB card reader, then reload."
                : "No JPEG, HEIF, RAF or video files in this folder.";
    }

    private void BuildRows(bool append = false)
    {
        var rows = new List<object>();
        foreach (var day in _visible.GroupBy(shot => shot.Taken?.Date))
        {
            var shots = day.ToList();
            rows.Add(new DayHeading(day.Key?.ToString("dddd, d MMMM yyyy", CultureInfo.InvariantCulture) ?? "No date", shots));
            rows.AddRange(shots.Chunk(_columns).Select(part => new Strip(part)));
        }
        if (_session?.Source.Remaining is > 0 and var left)
            rows.Add(new OlderRow(_listing || _shots.Count == 0 ? "Listing photos" : $"Show older shots ({left:N0} more files on the camera)", !_listing && _shots.Count > 0));

        if (!append) { Sheet.ItemsSource = _rows = new(rows); return; }
        // Replacing only what changed at the end keeps the place the user has scrolled to.
        var same = 0;
        while (same < _rows.Count && same < rows.Count && SameRow(_rows[same], rows[same])) same++;
        while (_rows.Count > same) _rows.RemoveAt(_rows.Count - 1);
        foreach (var row in rows.Skip(same)) _rows.Add(row);
        Sheet.ItemsSource ??= _rows;
    }

    private static bool SameRow(object shown, object wanted)
    {
        if (shown is Strip a && wanted is Strip b) return a.Shots.SequenceEqual(b.Shots);
        if (shown is not DayHeading day || wanted is not DayHeading next || day.Title != next.Title) return shown.Equals(wanted);
        day.Shots = next.Shots;
        return true;
    }

    private int RowOf(Shot shot)
    {
        for (var i = 0; i < _rows.Count; i++) if (_rows[i] is Strip strip && strip.Shots.Contains(shot)) return i;
        return -1;
    }

    private void OnSheetResized(object sender, SizeChangedEventArgs e)
    {
        var columns = Math.Max(1, (int)((Sheet.ActualWidth - Sheet.Padding.Left - Sheet.Padding.Right - 10 - 2) / FrameWidth));
        if (columns == _columns) return;
        _columns = columns;
        BuildRows();
        if (_current is not null) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => ScrollTo(_current));
    }

    private void OnFilter(object sender, RoutedEventArgs e)
    {
        if (IsInitialized) MoveHighlight();
        if (_session is null) return;
        ApplyFilter();
        if (_current is null || !_visible.Contains(_current))
        {
            if (_visible.Count > 0) SetCurrent(_visible[0]);
        }
        else ScrollTo(_current);
    }

    private void ScrollTo(Shot? shot)
    {
        if (shot is null) return;
        var row = RowOf(shot);
        if (row < 0 || Find<VirtualizingStackPanel>(Sheet) is not { } panel) return;
        // Show the day's heading along with its first strip.
        if (row > 0 && _rows[row - 1] is DayHeading) panel.BringIndexIntoViewPublic(row - 1);
        panel.BringIndexIntoViewPublic(row);
    }

    private static T? Find<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T match) return match;
            if (Find<T>(child) is T deeper) return deeper;
        }
        return null;
    }

    public void FocusSheet() { if (!IsUpdateShown) Sheet.Focus(); }

    // ---- Thumbnails and details ----

    public async void NeedsThumbnail(Shot shot)
    {
        if (_session is not Session session || shot.ThumbnailRequested) return;
        shot.ThumbnailRequested = true;
        try
        {
            var loaded = await session.Worker.Run<(ImageSource? Picture, ShotInfo? Info)?>(Thumbnails,
                () =>
                {
                    if (shot.Showing == 0) return null;
                    var clock = Stopwatch.StartNew();
                    var result = Pictures.LoadThumbnail(session.Source, shot.Main, session.LookInVideos);
                    // Only the start of a video is needed. A camera that can't stop there would keep everything else waiting.
                    if (shot.IsVideo && clock.Elapsed > TimeSpan.FromSeconds(6)) session.LookInVideos = false;
                    return result;
                }, newestFirst: true, session.Closing.Token);
            if (loaded is null) { shot.ThumbnailRequested = false; return; }
            if (loaded.Value.Info is not null) shot.Info = loaded.Value.Info;
            if (loaded.Value.Picture is not null) shot.Thumbnail = loaded.Value.Picture;
            if (shot == _current && InfoPicture.Source is null) ShowPicture(shot.Thumbnail);
            if (loaded.Value.Picture is null) shot.Unreadable = true;
            // A video's details come along with its picture.
            if (shot == _current && shot.IsVideo && shot.Info is not null) ShowDetails(shot, loading: false);
            if (shot.Info is null && !shot.IsVideo) await ReadDetails(session, shot);
        }
        catch (OperationCanceledException) { }
        catch (CameraBusyException)
        {
            await Task.Delay(2000);
            shot.ThumbnailRequested = false;
            if (shot.Showing > 0) NeedsThumbnail(shot);
        }
        catch (Exception error)
        {
            shot.Unreadable = true;
            _data.Log($"Thumbnail for {shot.Name} failed: {error.Message}");
        }
    }

    /// <summary>Reads the film simulation from the start of a file on the camera.</summary>
    private async Task ReadDetails(Session session, Shot shot)
    {
        if (!session.ReadDetails) return;
        try
        {
            var info = await session.Worker.Run(Details, () =>
            {
                if (shot.Showing == 0 || !session.ReadDetails) return null;
                var clock = Stopwatch.StartNew();
                var result = Pictures.LoadInfo(session.Source, shot.Main);
                // Some cameras may send the whole file even when only its start is wanted.
                if (clock.Elapsed > TimeSpan.FromSeconds(3)) session.ReadDetails = false;
                return result;
            }, newestFirst: true, session.Closing.Token);
            if (info is not null) ApplyInfo(shot, info);
        }
        catch (Exception error) when (error is OperationCanceledException or CameraBusyException) { throw; }
        catch (Exception error)
        {
            session.ReadDetails = false;
            _data.Log($"Reading film details stopped at {shot.Name}: {error.Message}");
        }
    }

    private static void ApplyInfo(Shot shot, ShotInfo info)
    {
        if (shot.Info is not null) return;
        shot.Info = info;
        // Thumbnails are not turned upright yet, unless the camera said which way up they are.
        if (info.Orientation != 1 && shot.Main.Orientation is null && shot.Thumbnail is BitmapSource { PixelWidth: > 0 } small && small.PixelWidth > small.PixelHeight)
            shot.Thumbnail = Pictures.Turn(small, info.Orientation);
    }

    public void SetCurrent(Shot shot)
    {
        var way = IsLarge && _current is not null ? Math.Sign(_visible.IndexOf(shot) - _visible.IndexOf(_current)) : 0;
        var leaving = LargePicture.Source;
        if (shot != _current) { CloseFilm(); Unzoom(glide: false); }
        if (_current is not null) _current.IsCurrent = false;
        _current = shot;
        shot.IsCurrent = true;
        InfoPanel.Visibility = Visibility.Visible;
        ScrollTo(shot);
        ShowDetails(shot, loading: true);
        _ = LoadPreview(shot);
        if (!IsLarge) return;
        Slide(way, leaving);
        ShowSteps();
        _ = FindFilm(shot);
    }

    private async Task LoadPreview(Shot shot)
    {
        if (_session is not Session session) return;
        var request = ++_previewRequest;
        if (Kept(shot) is { } ready)
        {
            ShowPicture(ready);
            ShowDetails(shot, loading: false);
            if (IsLarge) _ = LoadNeighbors(session, request);
            return;
        }
        ShowPicture(shot.Thumbnail);
        // Over Wi-Fi a full photo takes seconds, so it's only fetched for the large view.
        if (!IsLarge && !session.Source.IsQuick(shot.Main)) { ShowDetails(shot, loading: false); return; }
        var progress = new Progress<double>(part =>
        {
            if (request == _previewRequest && part < 1 && session.Source.IsWireless) LargeText.Text = $"{shot.Name}     Loading, {part * 100:0}%";
        });
        // Holding an arrow key moves on quickly, so only load where it stops.
        await Task.Delay(120);
        if (request != _previewRequest) return;
        try
        {
            var (picture, info, original) = await ReadPicture(session, shot, Urgent, () => request == _previewRequest, ((IProgress<double>)progress).Report);
            if (_session != session) return;
            if (info is not null) ApplyInfo(shot, info);
            if (picture is not null) Keep(shot, picture, original);
            if (request != _previewRequest) return;
            if (picture is not null) ShowPicture(picture);
        }
        catch (OperationCanceledException) { return; }
        catch (CameraBusyException)
        {
            await Task.Delay(2000);
            if (request == _previewRequest && _session == session) await LoadPreview(shot);
            return;
        }
        catch (Exception error)
        {
            if (LostCamera(session, error)) return;
            _data.Log($"Preview of {shot.Name} failed: {error.Message}");
        }
        if (request != _previewRequest) return;
        ShowDetails(shot, loading: false);
        if (IsLarge) await LoadNeighbors(session, request);
    }

    private void ShowDetails(Shot shot, bool loading)
    {
        var info = shot.Info;
        InfoName.Text = shot.Name;
        InfoTaken.Text = Join((info?.Taken ?? shot.Taken)?.ToString("d MMMM yyyy, HH:mm", CultureInfo.InvariantCulture), shot.Format, Size(shot.Files.Sum(file => file.Size)).Replace(' ', '\u00A0'));
        InfoExposure.Text = string.Join("   ", info?.ExposureParts() ?? []);
        InfoLens.Text = info?.Lens ?? "";
        InfoExposure.Visibility = InfoExposure.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        InfoLens.Visibility = InfoLens.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        var recipe = info?.Recipe;
        RecipePanel.Visibility = recipe is null ? Visibility.Collapsed : Visibility.Visible;
        RecipeFilm.Text = recipe?.FilmName;
        RecipeLines.ItemsSource = recipe?.Lines;
        CopyButton.Content = "Copy recipe";
        InfoNote.Text = shot.IsVideo ? VideoNote(shot)
            : loading || recipe is not null ? ""
            : info is null && _session?.Source.IsQuick(shot.Main) == false ? "View large to load the full photo and its film recipe. Over Wi-Fi that takes a few seconds."
            : InfoPicture.Source is null ? "Windows can't show this file here. It can still be imported."
            : "This file has no Fujifilm film settings.";

        var parts = shot.IsVideo && InfoNote.Text.Length > 0 ? new string?[] { shot.Name, InfoNote.Text } : [shot.Name, recipe?.FilmName, InfoExposure.Text];
        LargeText.Text = string.Join("     ", parts.Where(text => !string.IsNullOrEmpty(text)));
        LargeSelectButton.Content = shot.IsSelected ? "Unselect" : "Select";
    }

    private void OnCopyRecipe(object sender, RoutedEventArgs e)
    {
        if (_current?.Info?.Recipe is not FilmRecipe recipe) return;
        try { Clipboard.SetText(recipe.ToText()); CopyButton.Content = "Copied"; }
        catch (COMException) { CopyButton.Content = "Clipboard is busy, try again"; }
    }

    // ---- Keyboard ----

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (IsUpdateShown) { OnUpdateKey(e); return; }
        if (e.Key == Key.Escape && IsLarge) { CloseLarge(); e.Handled = true; return; }
        if (!Sheet.IsKeyboardFocusWithin || _current is null) return;
        if (e.Key == Key.A && Keyboard.Modifiers == ModifierKeys.Control) { SelectAll(_visible); e.Handled = true; return; }
        switch (e.Key)
        {
            case Key.Left: Step(-1); break;
            case Key.Right: Step(1); break;
            case Key.Up: StepRow(-1); break;
            case Key.Down: StepRow(1); break;
            case Key.Space when IsLarge && _filmPath is not null: PlayOrPause(); break;
            case Key.Space: Toggle(_current); break;
            case Key.Enter when IsLarge: CloseLarge(); break;
            case Key.Enter: ShowLarge(); break;
            default: return;
        }
        e.Handled = true;
    }

    private void Step(int by)
    {
        var next = _visible.IndexOf(_current!) + by;
        if (next >= 0 && next < _visible.Count) SetCurrent(_visible[next]);
    }

    private void StepRow(int by)
    {
        var row = RowOf(_current!);
        if (row < 0) return;
        var column = ((Strip)_rows[row]).Shots.ToList().IndexOf(_current!);
        for (var next = row + by; next >= 0 && next < _rows.Count; next += by)
        {
            if (_rows[next] is not Strip strip) continue;
            SetCurrent(strip.Shots[Math.Min(column, strip.Shots.Count - 1)]);
            return;
        }
    }

    // ---- Selection ----

    public void Toggle(Shot shot)
    {
        if (_import is not null) return;
        shot.IsSelected = !shot.IsSelected;
        if (shot != _current) SetCurrent(shot);
        LargeSelectButton.Content = shot.IsSelected ? "Unselect" : "Select";
        ShowSelection();
    }

    public void SelectThrough(Shot shot)
    {
        var from = _current is null ? 0 : Math.Max(0, _visible.IndexOf(_current));
        var to = _visible.IndexOf(shot);
        SelectAll(_visible.GetRange(Math.Min(from, to), Math.Abs(to - from) + 1));
        SetCurrent(shot);
    }

    private void SelectAll(IEnumerable<Shot> shots, bool selected = true)
    {
        if (_import is not null) return;
        foreach (var shot in shots) shot.IsSelected = selected;
        if (_current is not null) LargeSelectButton.Content = _current.IsSelected ? "Unselect" : "Select";
        ShowSelection();
    }

    private void OnSelectDay(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is DayHeading day) SelectAll(day.Shots);
    }

    private void OnUnselectDay(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is DayHeading day) SelectAll(day.Shots, selected: false);
    }

    private void OnSelectNew(object sender, RoutedEventArgs e) => SelectAll(_shots.Where(shot => !shot.IsImported));

    private void OnClear(object sender, RoutedEventArgs e)
    {
        SelectAll(_shots, selected: false);
    }

    private void OnPairChoice(object sender, RoutedEventArgs e)
    {
        var choice = Enum.Parse<PairChoice>((string)((RadioButton)sender).Tag);
        if (choice == _data.Current.Pairs) return;
        _data.Current.Pairs = choice;
        _data.SaveSettings();
        MarkImportedShots();
        ApplyFilter();
        ShowSelection();
    }

    /// <summary>A shot counts as imported once every file wanted from it has been, so JPEG-only imports stay done.</summary>
    private bool IsImported(Shot shot) => shot.FilesFor(_data.Current.Pairs).All(_data.WasImported);

    private void CountNew() => NewCount.Text = $"{_shots.Count(shot => !shot.IsImported):N0}";

    private void MarkImportedShots()
    {
        foreach (var shot in _shots) shot.IsImported = IsImported(shot);
    }

    private List<(Shot Shot, PhotoFile File)> SelectedFiles() =>
        [.. _shots.Where(shot => shot.IsSelected).SelectMany(shot => shot.FilesFor(_data.Current.Pairs).Select(file => (shot, file)))];

    private void ShowSelection()
    {
        var shots = _shots.Count(shot => shot.IsSelected);
        var files = SelectedFiles();
        SelectionText.Text = shots == 0
            ? "Tick the shots you want to import"
            : $"{Count(shots, "shot")} selected, {Count(files.Count, "file")}, {Size(files.Sum(item => item.File.Size))}";
        ImportButton.Content = shots == 0 ? "Import" : $"Import {Count(shots, "shot")}";
        ImportButton.IsEnabled = shots > 0;
        ClearButton.Visibility = shots > 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var day in _rows.OfType<DayHeading>()) day.SelectionChanged();
    }

    // ---- Import ----

    private void ShowDestination()
    {
        // The folder's own name matters more than the way to it.
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + Path.DirectorySeparatorChar;
        var folder = _data.Current.Destination;
        DestinationText.Text = folder.StartsWith(home, StringComparison.OrdinalIgnoreCase) ? folder[home.Length..] : folder;
        DestinationText.ToolTip = _data.Current.Destination;
    }

    private void OnChangeDestination(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Choose where to save imported photos" };
        if (Directory.Exists(_data.Current.Destination)) dialog.InitialDirectory = _data.Current.Destination;
        if (dialog.ShowDialog(this) != true) return;
        _data.Current.Destination = dialog.FolderName;
        _data.SaveSettings();
        ShowDestination();
    }

    private async void OnImport(object sender, RoutedEventArgs e) => await ImportSelected();

    public async Task ImportSelected()
    {
        if (_session is not Session session || _import is not null) return;
        var files = SelectedFiles();
        if (files.Count == 0) return;
        var destination = _data.Current.Destination;
        var total = files.Sum(item => item.File.Size);

        ChoosePanel.Visibility = Visibility.Collapsed;
        ProgressPanel.Visibility = Visibility.Visible;
        OpenImportedButton.Visibility = Visibility.Collapsed;
        ProgressMeter.Visibility = Visibility.Visible;
        ProgressMeter.Value = 0;
        ProgressButton.Content = "Stop";

        if (FreeSpace(destination) is long free && free < total + (200L << 20))
        {
            FinishImport($"Not enough space: these files need {Size(total)} and the drive has {Size(free)} free. Choose another folder or fewer shots.");
            return;
        }

        var cancel = _import = CancellationTokenSource.CreateLinkedTokenSource(session.Closing.Token);
        ExplainUpdateButton();
        long done = 0, before = 0;
        var queue = new ImportQueue(files.Select(item => item.File).ToList());
        var meter = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        meter.Tick += (_, _) => ShowQueue(queue, Interlocked.Read(ref done));
        meter.Start();
        int copied = 0, already = 0;
        var failed = new List<string>();
        try
        {
            for (var i = 0; i < files.Count && !cancel.IsCancellationRequested; i++)
            {
                var (shot, file) = files[i];
                ProgressText.Text = $"Importing {i + 1:N0} of {files.Count:N0}, {file.Name}";
                // Counting from the listed sizes keeps the numbers right after a file that broke off.
                Interlocked.Exchange(ref done, before);
                queue.Start(i, before);
                ShowQueue(queue, before);
                before += file.Size;
                try
                {
                    ImportResult result;
                    while (true)
                    {
                        try
                        {
                            result = await session.Worker.Run(Importing,
                                () => Importer.Import(session.Source, file, destination, bytes => Interlocked.Add(ref done, bytes), cancel.Token), cancel: cancel.Token);
                            break;
                        }
                        catch (CameraBusyException)
                        {
                            Interlocked.Exchange(ref done, before - file.Size);
                            ProgressText.Text = $"Waiting for another program that is using the camera, {file.Name} is next";
                            await Task.Delay(1500, cancel.Token);
                        }
                    }
                    ProgressText.Text = $"Importing {i + 1:N0} of {files.Count:N0}, {file.Name}";
                    if (result.Outcome == ImportOutcome.Copied) copied++; else already++;
                    _lastImportFolder = Path.GetDirectoryName(result.Path);
                    _data.MarkImported(file);
                    if (result.Info is not null && file == shot.Main) ApplyInfo(shot, result.Info);
                    shot.IsImported = IsImported(shot);
                    if (shot.IsImported) shot.IsSelected = false;
                    if (shot == _current && shot.IsVideo) { ShowDetails(shot, loading: false); if (IsLarge) _ = FindFilm(shot); }
                    CountNew();
                }
                catch (OperationCanceledException) { break; }
                catch (Exception error)
                {
                    if (LostCamera(session, error)) break;
                    failed.Add(file.Name);
                    _data.Log($"Importing {file.Name} failed: {error}");
                }
            }
        }
        finally
        {
            meter.Stop();
            try { _data.SaveHistory(); }
            catch (IOException error) { _data.Log($"Saving the import history failed: {error.Message}"); }
        }

        var stopped = cancel.IsCancellationRequested;
        _import = null;
        ExplainUpdateButton();
        var summary = $"{(stopped ? "Stopped. " : "")}Imported {Count(copied, "file")}.";
        if (already > 0) summary += $" {Count(already, "file")} already there.";
        if (failed.Count > 0)
            summary += $" Couldn't import {string.Join(", ", failed.Take(3))}{(failed.Count > 3 ? $" and {failed.Count - 3} more" : "")}. {(failed.Count == 1 ? "It is" : "They are")} still selected, so you can try again.";
        FinishImport(summary);
        if (_session == session && ShowNew.IsChecked == true) ApplyFilter();
    }

    private void FinishImport(string message)
    {
        ProgressText.Text = message;
        ProgressMeter.Visibility = Visibility.Collapsed;
        HideQueue();
        ProgressButton.Content = "Done";
        OpenImportedButton.Visibility = _lastImportFolder is null ? Visibility.Collapsed : Visibility.Visible;
        ShowSelection();
    }

    private void OnProgressButton(object sender, RoutedEventArgs e)
    {
        if (_import is not null)
        {
            _import.Cancel();
            ProgressText.Text = "Stopping";
            return;
        }
        ProgressPanel.Visibility = Visibility.Collapsed;
        ChoosePanel.Visibility = Visibility.Visible;
    }

    private void OnOpenImported(object sender, RoutedEventArgs e)
    {
        if (_lastImportFolder is not null && Directory.Exists(_lastImportFolder))
            Process.Start(new ProcessStartInfo(_lastImportFolder) { UseShellExecute = true });
    }

    private static long? FreeSpace(string folder)
    {
        try { return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(folder))!).AvailableFreeSpace; }
        catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException) { return null; }
    }

    // ---- Words ----

    private static string Count(int number, string noun) => $"{number:N0} {noun}{(number == 1 ? "" : "s")}";

    private static string Join(params string?[] parts) => string.Join(", ", parts.Where(part => !string.IsNullOrEmpty(part)));

    private static string Size(long bytes) => Shot.SizeOf(bytes);
}
