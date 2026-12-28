using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace FujiDesktop.App;

/// <summary>The large view: one shot at a time, which slides over to the next, and plays if it is a video on this PC.</summary>
public partial class MainWindow
{
    private const int TiltMessage = 0x020E;
    private const int KeptPreviews = 5;
    // How many times larger: a double click, the most there is, and one notch of the mouse wheel.
    private const double Closer = 3, Closest = 8, Notch = 1.25;

    // The newest first. Holds the shots on both sides, so that sliding shows them sharp right away.
    private readonly LinkedList<(Shot Shot, ImageSource Picture, Original? Original)> _previews = [];
    private readonly DispatcherTimer _filmClock = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private Film? _film;
    private string? _filmPath;
    private bool _filmGone, _filmBroken, _placing;

    private int _slide;
    private long _steppedAt;
    // Where the photo is heading while it still glides there.
    private double _size = 1;
    private Point _spot, _spotFrom;
    private int _sharpening;
    private (Shot? Shot, int Width) _sharpened;
    private Point? _holdFrom;
    private bool _dragging;
    private (double At, long Time) _trail;
    private double _pace;
    private int _tilt;
    private long _tiltAt;
    private bool _tiltDone;

    /// <summary>Set in tests, which shouldn't be heard.</summary>
    internal bool MuteFilms { get; set; }

    private bool IsZoomed => _size > 1;

    private bool IsLarge => Large.Visibility == Visibility.Visible;

    public void ShowLarge()
    {
        if (_current is null || IsLarge) return;
        Large.Visibility = Visibility.Visible;
        _ = LoadPreview(_current);
        ShowSteps();
        LargeButton.Content = "Close preview";
        _ = FindFilm(_current);
        FocusSheet();
    }

    /// <summary>Back to the sheet: the cross, Esc, Enter, a click beside the picture, or a mouse's back button.</summary>
    public void CloseLarge()
    {
        if (!IsLarge) return;
        (_holdFrom, _dragging) = (null, false);
        CloseFilm();
        StopSlide();
        Unzoom(glide: false);
        Large.Visibility = Visibility.Collapsed;
        LargeButton.Content = "View large";
        if (_current is not null) ShowDetails(_current, loading: false);
        FocusSheet();
    }

    // The same button, in the same place, opens and closes it.
    private void OnViewLarge(object sender, RoutedEventArgs e) { if (IsLarge) CloseLarge(); else ShowLarge(); }

    private void OnCloseLarge(object sender, RoutedEventArgs e) => CloseLarge();

    private void OnLargeSelect(object sender, RoutedEventArgs e)
    {
        if (_current is not null) Toggle(_current);
        FocusSheet();
    }

    // ---- Pictures ----

    private void ShowPicture(ImageSource? picture)
    {
        InfoPicture.Source = picture;
        // A video that is playing has its own.
        if (_film?.Picture is null) LargePicture.Source = picture;
        _sharpened = default;
        if (IsZoomed && _current is not null) _ = Sharpen(_current);
    }

    private ImageSource? Kept(Shot shot) => _previews.FirstOrDefault(kept => kept.Shot == shot).Picture;

    private void Keep(Shot shot, ImageSource picture, Original? original)
    {
        if (Kept(shot) is not null) return;
        _previews.AddFirst((shot, picture, original));
        while (_previews.Count > KeptPreviews) _previews.RemoveLast();
    }

    private Shot? Beside(int by) =>
        _current is not null && _visible.IndexOf(_current) is >= 0 and var at && at + by >= 0 && at + by < _visible.Count ? _visible[at + by] : null;

    private async Task<(ImageSource? Picture, ShotInfo? Info, Original? Original)> ReadPicture(Session session, Shot shot, int priority, Func<bool> wanted, Action<double>? progress = null)
    {
        var cancel = session.Closing.Token;
        if (!shot.IsVideo)
            return await session.Worker.Run(priority, () => wanted() ? Pictures.LoadPicture(session.Source, shot.Main, 2000, progress) : default, cancel: cancel);
        if (await OnThisPc(session, shot) is { } path) return (await VideoStill.Read(path), null, null);
        if (session.Source.IsWireless || !session.LookInVideos) return default;
        var start = await session.Worker.Run(priority, () => wanted() ? Pictures.ReadStart(session.Source, shot.Main, VideoStill.Enough) : null, cancel: cancel);
        return (start is null ? null : await VideoStill.Read(start), null, null);
    }

    /// <summary>Loads the shots on both sides while nothing else is asked of the camera.</summary>
    private async Task LoadNeighbors(Session session, int request)
    {
        foreach (var by in new[] { 1, -1 })
        {
            if (request != _previewRequest || !IsLarge || Beside(by) is not { } shot) continue;
            if (Kept(shot) is not null || !session.Source.IsQuick(shot.Main)) continue;
            try
            {
                var (picture, info, original) = await ReadPicture(session, shot, Details, () => request == _previewRequest);
                if (_session != session) return;
                if (info is not null) ApplyInfo(shot, info);
                if (picture is not null) Keep(shot, picture, original);
            }
            catch (Exception error)
            {
                // It is loaded again, with a proper message, once it is the one shown.
                if (error is not (OperationCanceledException or CameraBusyException)) _data.Log($"Loading {shot.Name} ahead failed: {error.Message}");
                return;
            }
        }
    }

    // ---- Sliding ----

    private void ShowSteps()
    {
        PreviousButton.Visibility = Beside(-1) is null ? Visibility.Collapsed : Visibility.Visible;
        NextButton.Visibility = Beside(1) is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnPrevious(object sender, RoutedEventArgs e) => Step(-1);

    private void OnNext(object sender, RoutedEventArgs e) => Step(1);

    private void OnStageResized(object sender, SizeChangedEventArgs e)
    {
        LargeBeforeAt.X = -e.NewSize.Width;
        LargeAfterAt.X = e.NewSize.Width;
        Unzoom(glide: false);
    }

    /// <summary>Called when the next shot is already in the middle: moves everything back by one width and lets it glide in.</summary>
    private void Slide(int way, ImageSource? leaving)
    {
        // With an arrow key held down, shots follow each other too quickly to slide.
        var quick = Environment.TickCount64 - _steppedAt < 250;
        _steppedAt = Environment.TickCount64;
        if (way == 0 || (quick && !_dragging)) { StopSlide(); return; }
        (way > 0 ? LargeBefore : LargeAfter).Source = leaving;
        (way > 0 ? LargeAfter : LargeBefore).Source = null;
        GlideHome(LargeAt.X + way * LargeStage.ActualWidth);
    }

    private void GlideHome(double from)
    {
        var slide = ++_slide;
        LargeAt.BeginAnimation(TranslateTransform.XProperty, null);
        LargeAt.X = 0;
        if (!SystemParameters.ClientAreaAnimation || from == 0) { StopSlide(); return; }
        var glide = new DoubleAnimation(from, 0, TimeSpan.FromMilliseconds(320)) { EasingFunction = Settle, FillBehavior = FillBehavior.Stop };
        glide.Completed += (_, _) => { if (slide == _slide) StopSlide(); };
        LargeAt.BeginAnimation(TranslateTransform.XProperty, glide);
    }

    private void StopSlide()
    {
        _slide++;
        LargeAt.BeginAnimation(TranslateTransform.XProperty, null);
        LargeAt.X = 0;
        LargeBefore.Source = LargeAfter.Source = null;
    }

    // Touch arrives here too, because Windows turns it into mouse movements.
    private void OnStageDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        FocusSheet();
        var at = e.GetPosition(LargeStage);
        // The third and later clicks in a row only count in pairs, or on an arrow.
        if (e.ClickCount % 2 == 0 && !IsNearArrow(at)) Zoom(at);
        else if ((e.ClickCount == 1 || IsNearArrow(at)) && LargeStage.CaptureMouse()) TakeHold(at);
    }

    // The controls of a video aren't part of the picture behind them.
    private void OnFilmBarDown(object sender, MouseButtonEventArgs e) => e.Handled = true;

    private void OnStageMove(object sender, MouseEventArgs e) => DragTo(e.GetPosition(LargeStage));

    private void OnStageWheel(object sender, MouseWheelEventArgs e)
    {
        e.Handled = true;
        Wheel(e.GetPosition(LargeStage), e.Delta);
    }

    private void OnStageUp(object sender, MouseButtonEventArgs e)
    {
        LetGoOfPicture();
        LargeStage.ReleaseMouseCapture();
    }

    private void OnStageLost(object sender, MouseEventArgs e)
    {
        if (_holdFrom is null) return;
        (_holdFrom, _dragging) = (null, false);
        if (!IsZoomed) GlideHome(LargeAt.X);
    }

    internal void TakeHold(Point at)
    {
        StopSlide();
        (_holdFrom, _dragging, _pace, _trail) = (at, false, 0, (at.X, Environment.TickCount64));
        _spotFrom = _spot;
    }

    internal void DragTo(Point at)
    {
        if (_holdFrom is not { } from) return;
        if (IsZoomed)
        {
            // Up close, dragging looks around in the photo and never leaves it.
            if (!_dragging && (at - from).Length < 4) return;
            _dragging = true;
            MoveSpot(_spotFrom + (at - from));
            return;
        }
        var (x, by) = (at.X, at.X - from.X);
        if (!_dragging)
        {
            if (Math.Abs(by) < 6) return;
            _dragging = true;
            foreach (var (picture, side) in new[] { (LargeBefore, -1), (LargeAfter, 1) })
                picture.Source = Beside(side) is { } shot ? Kept(shot) ?? shot.Thumbnail : null;
        }
        var now = Environment.TickCount64;
        if (now - _trail.Time >= 15) { _pace = (x - _trail.At) / (now - _trail.Time); _trail = (x, now); }
        // With nothing further on that side, the picture only gives a little.
        LargeAt.X = Beside(by > 0 ? -1 : 1) is null ? by * 0.25 : by;
    }

    internal void LetGoOfPicture()
    {
        if (_holdFrom is not { } at) return;
        _holdFrom = null;
        if (!_dragging) { ClickAt(at); return; }
        if (IsZoomed) { _dragging = false; return; }
        var way = LargeAt.X < 0 ? 1 : -1;
        var flicked = Environment.TickCount64 - _trail.Time < 80 && _pace * way < -0.5;
        if (Beside(way) is not null && (flicked || Math.Abs(LargeAt.X) > LargeStage.ActualWidth * 0.18)) Step(way);
        else GlideHome(LargeAt.X);
        _dragging = false;
    }

    private bool IsOnPicture(Point at) =>
        LargePicture.TransformToAncestor(LargeStage).TransformBounds(new Rect(LargePicture.RenderSize)).Contains(at);

    // Narrowly missing an arrow counts as hitting it, and shouldn't close anything.
    private bool IsNearArrow(Point at) =>
        Math.Min(at.X, LargeStage.ActualWidth - at.X) < 84 && Math.Abs(at.Y - LargeStage.ActualHeight / 2) < 70;

    private void ClickAt(Point at)
    {
        if (IsNearArrow(at)) Step(at.X < LargeStage.ActualWidth / 2 ? -1 : 1);
        else if (IsOnPicture(at)) PlayOrPause();
        else CloseLarge();
    }

    /// <summary>Two fingers sideways on a touchpad, or a tilted wheel. One movement is one shot, however long it rolls on.</summary>
    internal void Tilt(int delta)
    {
        var now = Environment.TickCount64;
        if (now - _tiltAt > 200) (_tilt, _tiltDone) = (0, false);
        _tiltAt = now;
        if (IsZoomed) { MoveSpot(new Point(_spot.X - delta, _spot.Y)); return; }
        if (_tiltDone) return;
        _tilt += delta;
        if (Math.Abs(_tilt) < 90) return;
        _tiltDone = true;
        Step(Math.Sign(_tilt));
    }

    // ---- Looking closer ----

    /// <summary>A double click on a photo brings that spot closer, and another one shows the whole photo again.</summary>
    internal void Zoom(Point at)
    {
        if (IsZoomed) { Unzoom(glide: true); return; }
        if (CanZoom && IsOnPicture(at)) ZoomTo(Closer, at);
    }

    /// <summary>Rolling the mouse wheel forward brings the spot under the mouse closer, and rolling it back moves away again.</summary>
    internal void Wheel(Point at, int delta)
    {
        // Not while the photo is being dragged.
        if (delta == 0 || !CanZoom || _holdFrom is not null) return;
        // A touchpad sends many small parts of a notch.
        var size = Math.Min(_size * Math.Pow(Notch, delta / (double)Mouse.MouseWheelDeltaForOneLine), Closest);
        if (size == _size) return;
        if (delta < 0 && size < 1.01) Unzoom(glide: true);
        else ZoomTo(size, at);
    }

    private bool CanZoom => _current is { IsVideo: false } && LargePicture.Source is not null;

    private void ZoomTo(double size, Point at)
    {
        if (!IsZoomed) StopSlide();
        // What is under the mouse stays there. Next to the photo, that is its closest edge.
        var spot = at - VisualTreeHelper.GetOffset(LargePicture);
        var by = size / _size;
        var x = Math.Clamp(spot.X, _spot.X, _spot.X + LargePicture.ActualWidth * _size);
        var y = Math.Clamp(spot.Y, _spot.Y, _spot.Y + LargePicture.ActualHeight * _size);
        GlideZoom(size, Within(new Point(x + (_spot.X - x) * by, y + (_spot.Y - y) * by), size), glide: true);
        _ = Sharpen(_current!);
    }

    private void Unzoom(bool glide)
    {
        if (!IsZoomed) return;
        GlideZoom(1, default, glide);
    }

    /// <summary>The preview is made for the size of the window, so up close the photo is read again in more detail.</summary>
    private async Task Sharpen(Shot shot)
    {
        if (_previews.FirstOrDefault(kept => kept.Shot == shot).Original is not { } original) return;
        // The wheel comes closer in many steps, and only the last one counts.
        var request = ++_sharpening;
        await Task.Delay(150);
        if (request != _sharpening || shot != _current || !IsZoomed) return;
        var width = (int)Math.Ceiling(Math.Max(LargePicture.ActualWidth, LargePicture.ActualHeight) * _size * VisualTreeHelper.GetDpi(this).DpiScaleX);
        if (_sharpened.Shot == shot && _sharpened.Width >= width) return;
        if (LargePicture.Source is BitmapSource shown && Math.Max(shown.PixelWidth, shown.PixelHeight) >= width) return;
        var sharp = await Task.Run(() => original.Decode(width));
        if (sharp is null || request != _sharpening || shot != _current || !IsZoomed) return;
        LargePicture.Source = sharp;
        _sharpened = (shot, width);
    }

    /// <summary>Keeps the enlarged photo filling the view, or in its middle where it is smaller than that.</summary>
    private Point Within(Point spot, double size)
    {
        var from = VisualTreeHelper.GetOffset(LargePicture);
        static double Side(double at, double from, double size, double view) =>
            size <= view ? (view - size) / 2 - from : Math.Clamp(at, view - size - from, -from);
        return new Point(
            Side(spot.X, from.X, LargePicture.ActualWidth * size, LargeStage.ActualWidth),
            Side(spot.Y, from.Y, LargePicture.ActualHeight * size, LargeStage.ActualHeight));
    }

    private void MoveSpot(Point spot) => GlideZoom(_size, Within(spot, _size), glide: false);

    private void GlideZoom(double size, Point spot, bool glide)
    {
        (_size, _spot) = (size, spot);
        foreach (var (part, property, to) in new (Animatable, DependencyProperty, double)[]
        {
            (LargeSize, ScaleTransform.ScaleXProperty, size), (LargeSize, ScaleTransform.ScaleYProperty, size),
            (LargeSpot, TranslateTransform.XProperty, spot.X), (LargeSpot, TranslateTransform.YProperty, spot.Y),
        })
        {
            var from = (double)part.GetValue(property);
            part.BeginAnimation(property, null);
            part.SetValue(property, to);
            if (glide && SystemParameters.ClientAreaAnimation)
                part.BeginAnimation(property, new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(260)) { EasingFunction = Settle, FillBehavior = FillBehavior.Stop });
        }
    }

    // ---- Videos ----

    /// <summary>Where a shot can be opened as a file, if it is on this PC.</summary>
    private Task<string?> OnThisPc(Session session, Shot shot)
    {
        if (!session.Source.IsCamera) return Task.FromResult<string?>(shot.Main.Id);
        if (!shot.IsImported) return Task.FromResult<string?>(null);
        var destination = _data.Current.Destination;
        return Task.Run(() => Importer.Find(shot.Main, destination));
    }

    private async Task FindFilm(Shot shot)
    {
        if (!shot.IsVideo || _session is not { } session) return;
        string? path = null;
        try { path = await OnThisPc(session, shot); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { _data.Log($"Looking for {shot.Name} on this PC failed: {error.Message}"); }
        if (shot != _current || !IsLarge || _film is not null) return;
        _filmPath = path;
        _filmGone = path is null && shot.IsImported;
        ShowFilm();
        ShowDetails(shot, loading: false);
    }

    /// <summary>What to say about a video, next to it and in the large view.</summary>
    private string VideoNote(Shot shot) =>
        _filmBroken ? "Windows can't play this video here."
        : _filmGone ? "No longer in the import folder. Import it again to watch it."
        : _session?.Source.IsCamera == true && !shot.IsImported ? "Import this video to watch it."
        : IsLarge ? "" : "View large to watch this video.";

    private void OnPlay(object sender, RoutedEventArgs e) => PlayOrPause();

    internal void PlayOrPause()
    {
        if (_filmPath is null) return;
        if (_film is null)
        {
            var film = _film = new Film(_filmPath, MuteFilms, Dispatcher);
            film.Changed += () => { if (_film == film) ShowFilm(); };
            film.Failed += why =>
            {
                if (_film != film) return;
                _data.Log($"Playing {_current?.Name} failed: {why}");
                CloseFilm();
                _filmBroken = true;
                if (_current is not null) { ShowDetails(_current, loading: false); ShowPicture(Kept(_current) ?? _current.Thumbnail); }
            };
        }
        if (_film.IsPlaying) _film.Pause(); else _film.Play();
        ShowFilm();
    }

    private void CloseFilm()
    {
        _film?.Dispose();
        _film = null;
        _filmPath = null;
        _filmGone = _filmBroken = false;
        ShowFilm();
    }

    private void ShowFilm()
    {
        if (_film?.Picture is { } picture && LargePicture.Source != picture) LargePicture.Source = picture;
        var playing = _film?.IsPlaying == true;
        PlayButton.Visibility = _filmPath is not null && !playing ? Visibility.Visible : Visibility.Collapsed;
        FilmBar.Visibility = _film is null ? Visibility.Collapsed : Visibility.Visible;
        FilmButton.Tag = FindResource(playing ? "PauseIcon" : "PlayIcon");
        System.Windows.Automation.AutomationProperties.SetName(FilmButton, playing ? "Pause" : "Play");
        _filmClock.IsEnabled = playing;
        ShowFilmTime();
    }

    private void ShowFilmTime()
    {
        if (_film is null) return;
        _placing = true;
        FilmSlider.Maximum = Math.Max(0.1, _film.Length.TotalSeconds);
        if (!FilmSlider.IsMouseCaptureWithin) FilmSlider.Value = _film.Position.TotalSeconds;
        _placing = false;
        FilmTime.Text = $"{Clock(_film.Position)} / {Clock(_film.Length)}";
    }

    private static string Clock(TimeSpan time) => time.ToString(time.TotalHours >= 1 ? @"h\:mm\:ss" : @"m\:ss", CultureInfo.InvariantCulture);

    private void OnFilmPlace(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_placing || _film is null) return;
        _film.Position = TimeSpan.FromSeconds(e.NewValue);
        FilmTime.Text = $"{Clock(TimeSpan.FromSeconds(e.NewValue))} / {Clock(_film.Length)}";
    }
}
