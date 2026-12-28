using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using FujiDesktop;
using FujiDesktop.App;
using Windows.Media.Editing;
using Windows.Storage;

static partial class Program
{
    /// <summary>A real video, so that Windows' own parts are tried as well: two seconds of green, then two of orange.</summary>
    static byte[] Video(string folder)
    {
        var path = Path.Combine(folder, "made.mp4");
        Task.Run(async () =>
        {
            var film = new MediaComposition();
            film.Clips.Add(MediaClip.CreateFromColor(Windows.UI.Color.FromArgb(255, 60, 120, 80), TimeSpan.FromSeconds(2)));
            film.Clips.Add(MediaClip.CreateFromColor(Windows.UI.Color.FromArgb(255, 220, 130, 50), TimeSpan.FromSeconds(2)));
            var to = await (await StorageFolder.GetFolderFromPathAsync(folder)).CreateFileAsync("made.mp4", CreationCollisionOption.ReplaceExisting);
            await film.RenderToFileAsync(to);
        }).GetAwaiter().GetResult();
        return File.ReadAllBytes(path);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint SendMessage(nint window, uint message, nint wParam, nint lParam);

    /// <summary>Asking for any other size than these brings the green filler of a video into its picture.</summary>
    static void StillSizes()
    {
        Same((1920, 1080), VideoStill.Fit(1920, 1080, false), "a full HD video keeps its size");
        Same((1920, 1080), VideoStill.Fit(6240, 3510, false), "6.2K is made smaller");
        Same((608, 1080), VideoStill.Fit(1920, 1080, true), "an upright video is asked for upright, and not higher than Windows can draw");
        Same((608, 1080), VideoStill.Fit(3840, 2160, true), "also in 4K");
        Same((640, 480), VideoStill.Fit(640, 480, false), "a small one isn't blown up");
        Same((1920, 1080), VideoStill.Fit(0, 0, false), "an unknown size gets the usual one");
    }

    static void LargeView(string work)
    {
        var app = StartApp();
        app.DispatcherUnhandledException += (_, e) => { Check(false, $"window error: {e.Exception}"); e.Handled = true; };
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        var data = new AppData(Path.Combine(work, "large-data"));
        data.Current.Destination = Path.Combine(work, "large-import");
        var window = new MainWindow(data) { FindCameras = () => [], MuteFilms = true, WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = 0, ShowInTaskbar = false, ShowActivated = false };
        window.Show();
        T Part<T>(string name) where T : class => (T)window.FindName(name);
        bool Until(Func<bool> done) { for (var i = 0; i < 160 && !done(); i++) Wait(0.05); return done(); }
        void Click(string name) => Part<Button>(name).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        bool Seen(string name) => Part<FrameworkElement>(name).Visibility == Visibility.Visible;

        var video = Video(work);
        var before = Directory.GetFiles(Path.GetTempPath(), "FujiDesktop-*.mov").Length;
        var files = new List<(PhotoFile, byte[], byte[]?)>();
        for (var i = 0; i < 4; i++)
        {
            var taken = new DateTime(2026, 12, 26, 17, 0, 0).AddMinutes(-i);
            var small = Samples.Picture(i + 3, 160, 107);
            var jpeg = Samples.WithExif(Samples.Picture(i + 3), Samples.Exif(Samples.MakerNote(Samples.Recipes[i].Tags), taken));
            files.Add(i == 1 ? (new("v", "/DCIM", "DSCF0002.MP4", video.Length, taken), video, small) : (new($"{i}", "/DCIM", $"DSCF000{i + 1}.JPG", jpeg.Length, taken), jpeg, small));
        }
        // The window looks for cameras once when it opens.
        Wait(0.6);
        var camera = new FakeCamera(files);
        _ = window.OpenSource(camera, 1);
        List<Shot> Shots() => (List<Shot>)typeof(MainWindow).GetField("_shots", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(window)!;
        Check(Until(() => Shots().Count == 4 && Shots().All(shot => shot.Thumbnail is not null)), "shots are listed");
        var shots = Shots();
        var at = (TranslateTransform)window.FindName("LargeAt");
        int Wide() => (Part<Image>("LargePicture").Source as BitmapSource)?.PixelWidth ?? 0;

        // Sliding with the buttons.
        window.ShowLarge();
        Check(!Seen("PreviousButton") && Seen("NextButton"), "the first shot only leads on");
        Check(Until(() => Wide() > 1000), "the full photo is loaded");
        var ahead = (System.Collections.ICollection)typeof(MainWindow).GetField("_previews", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(window)!;
        Check(Until(() => ahead.Count == 2), "and the next shot ahead of time");
        Shoot(window, work, "1-photo");
        Click("NextButton");
        Wait(0.05);
        Check(shots[1].IsCurrent && at.X > 50, $"the next one slides in from the right: {at.X:0}");
        Check(Part<Image>("LargeBefore").Source is not null, "while the last one leaves to the left");
        Check(Wide() > 1000, "a video is there in full quality, loaded ahead");
        Shoot(window, work, "2-sliding");
        Check(Until(() => at.X == 0), "and comes to rest");
        Check(Part<Image>("LargeBefore").Source is null, "with only one picture left");
        Check(Until(() => Directory.GetFiles(Path.GetTempPath(), "FujiDesktop-*.mov").Length <= before), "no temporary file stays behind");
        Check(Part<TextBlock>("LargeText").Text.Contains("Import this video to watch it"), "a video that isn't on this PC says so");
        Check(!Seen("PlayButton"), "and can't be played");
        Shoot(window, work, "3-video-on-camera");
        Click("PreviousButton");
        Wait(0.4);
        Click("NextButton");
        Click("NextButton");
        Check(shots[2].IsCurrent && at.X == 0, "quick steps don't slide");

        // Dragging the picture.
        Wait(0.5);
        window.TakeHold(new Point(500, 300));
        window.DragTo(new Point(497, 300));
        Same(0.0, at.X, "a shaky click isn't a drag");
        window.DragTo(new Point(480, 300));
        window.DragTo(new Point(200, 300));
        Same(-300.0, at.X, "the picture follows the mouse");
        Check(Part<Image>("LargeAfter").Source is not null && Part<Image>("LargeBefore").Source is not null, "with its neighbors next to it");
        Wait(0.05);
        var next = Part<Image>("LargeAfter");
        var edge = next.TranslatePoint(new Point(0, 0), Part<Grid>("LargeStage")).X;
        Check(next.ActualWidth > 100 && edge > 0 && edge < Part<Grid>("LargeStage").ActualWidth, $"the next one is in sight: {next.ActualWidth:0} wide from {edge:0} of {Part<Grid>("LargeStage").ActualWidth:0}");
        Shoot(window, work, "4-dragging");
        Wait(0.1);
        window.LetGoOfPicture();
        Check(shots[3].IsCurrent, "letting go far enough moves on");
        Check(Until(() => at.X == 0), "smoothly");
        Check(Seen("PreviousButton") && !Seen("NextButton"), "the last shot only leads back");
        window.TakeHold(new Point(500, 300));
        window.DragTo(new Point(300, 300));
        Same(-50.0, at.X, "past the end it only gives a little");
        Wait(0.1);
        window.LetGoOfPicture();
        Check(shots[3].IsCurrent && Until(() => at.X == 0), "and springs back");
        window.TakeHold(new Point(500, 300));
        window.DragTo(new Point(550, 300));
        Wait(0.15);
        window.LetGoOfPicture();
        Check(shots[3].IsCurrent && Until(() => at.X == 0), "a short drag springs back too");

        // Two fingers on a touchpad roll on after the movement.
        for (var i = 0; i < 12; i++) window.Tilt(-30);
        Check(shots[2].IsCurrent, "one movement on a touchpad is one shot");
        Wait(0.5);
        window.Tilt(-120);
        Check(shots[1].IsCurrent, "and the next movement another");
        Click("CloseLargeButton");

        // Watching a video that has been imported.
        window.Toggle(shots[1]);
        var import = window.ImportSelected();
        Check(Until(() => import.IsCompleted) && shots[1].IsImported, "the video is imported");
        Same("View large to watch this video.", Part<TextBlock>("InfoNote").Text, "the side panel says how to watch it");
        window.ShowLarge();
        Check(Until(() => Seen("PlayButton")), "now it can be played");
        Check(!Seen("FilmBar"), "but doesn't start by itself");
        Shoot(window, work, "5-ready");
        var slider = Part<Slider>("FilmSlider");
        window.TakeHold(new Point(500, 300));
        window.LetGoOfPicture();
        Check(Until(() => slider.Value > 0.5), $"a click on the picture plays it: {slider.Value:0.00}");
        Check(!Seen("PlayButton") && Seen("FilmBar"), "with its controls");
        Check(Part<Image>("LargePicture").Source is WriteableBitmap, "in the picture itself");
        Same("4", $"{slider.Maximum:0}", "the length is known");
        Check(Middle() is { G: > 90, R: < 90 }, $"the picture is right: {Middle()}");
        Shoot(window, work, "6-playing");
        window.PlayOrPause();
        Wait(0.2);
        var still = slider.Value;
        Wait(0.4);
        Same(still, slider.Value, "it can be paused");
        Check(Seen("PlayButton"), "and offers to go on");
        slider.Value = 3;
        Check(Until(() => Middle() is { R: > 180 }), $"another place can be chosen: {Middle()}");
        Check(Part<TextBlock>("FilmTime").Text.StartsWith("0:03 / 0:04"), Part<TextBlock>("FilmTime").Text);
        window.PlayOrPause();
        Check(Until(() => Seen("PlayButton")), "it stops at the end");
        window.PlayOrPause();
        Check(Until(() => slider.Value is > 0.1 and < 2), "and starts over");
        Click("NextButton");
        Check(!Seen("FilmBar") && !Seen("PlayButton"), "moving on closes it");
        Wait(0.6);
        Check(Part<Image>("LargePicture").Source is not WriteableBitmap && Wide() > 1000, "and shows the photo");

        // The imported file is gone.
        File.Delete(Directory.GetFiles(data.Current.Destination, "*.MP4", SearchOption.AllDirectories).Single());
        Click("PreviousButton");
        Check(Until(() => Part<TextBlock>("LargeText").Text.Contains("No longer in the import folder")), $"a missing file is explained: {Part<TextBlock>("LargeText").Text}");
        window.Width = 860; window.Height = 600;
        Wait(0.5);
        Shoot(window, work, "7-small");
        Click("CloseLargeButton");
        Check(!Seen("Large"), "the cross closes it");
        window.Width = 1440; window.Height = 860;

        // Other ways back to the sheet.
        var stage = Part<Grid>("LargeStage");
        void ClickOn(Point point) { window.TakeHold(point); window.LetGoOfPicture(); }
        void Open() { window.ShowLarge(); Wait(0.5); }
        // Pressed the way a screen reader does it, which goes through the button itself.
        window.SetCurrent(shots[0]);
        Open();
        for (var i = 1; i < 4; i++)
        {
            ((System.Windows.Automation.Provider.IInvokeProvider)new System.Windows.Automation.Peers.ButtonAutomationPeer(Part<Button>("NextButton"))).Invoke();
            Wait(0.4);
            Check(shots[i].IsCurrent, $"each press moves by exactly one: {shots.FindIndex(shot => shot.IsCurrent)} of {i}");
        }
        window.CloseLarge();

        // Looking closer.
        var stage0 = Part<Grid>("LargeStage");
        var picture = Part<Image>("LargePicture");
        Rect Where() => picture.TransformToAncestor(stage0).TransformBounds(new Rect(picture.RenderSize));
        double Across(Point point) => (point.X - Where().X) / Where().Width;
        window.SetCurrent(shots[0]);
        Open();
        var whole = Where();
        var spot = new Point(whole.X + whole.Width * 0.7, whole.Y + whole.Height * 0.4);
        window.Zoom(spot);
        Wait(0.08);
        Check(Where().Width > whole.Width * 1.05 && Where().Width < whole.Width * 2.95, $"it comes closer smoothly: {Where().Width / whole.Width:0.00}");
        Check(Math.Abs(Across(spot) - 0.7) < 0.01, $"what is under the mouse stays there: {Across(spot):0.000}");
        Wait(0.7);
        Check(Math.Abs(Where().Width / whole.Width - 3) < 0.01 && Math.Abs(Across(spot) - 0.7) < 0.01, "three times as large in the end");
        Shoot(window, work, "9-zoomed");
        window.TakeHold(new Point(500, 300));
        window.DragTo(new Point(440, 280));
        window.LetGoOfPicture();
        Check(shots[0].IsCurrent && Math.Abs(Across(new Point(spot.X - 60, spot.Y - 20)) - 0.7) < 0.01, "dragging looks around instead of moving on");
        window.TakeHold(new Point(500, 300));
        window.DragTo(new Point(9000, 9000));
        window.LetGoOfPicture();
        Check(Math.Abs(Where().X) < 0.5 && Math.Abs(Where().Y) < 0.5, $"but not past the photo's edge: {Where().TopLeft}");
        window.Tilt(-120);
        Check(shots[0].IsCurrent, "two fingers look around too");
        window.Zoom(spot);
        Wait(0.5);
        Check(Math.Abs(Where().Width - whole.Width) < 0.5 && Math.Abs(Where().X - whole.X) < 0.5, "a second double click shows all of it again");
        window.Zoom(new Point(whole.X + 30, whole.Y - 20));
        Wait(0.4);
        Check(Math.Abs(Where().Width - whole.Width) < 0.5, "a double click beside the photo doesn't zoom");

        // The mouse wheel.
        window.Wheel(spot, -120);
        Wait(0.4);
        Check(Math.Abs(Where().Width - whole.Width) < 0.5, "the wheel never makes the photo smaller than the view");
        window.Wheel(spot, 120);
        Wait(0.4);
        Check(Math.Abs(Where().Width / whole.Width - 1.25) < 0.01, $"one notch comes a little closer: {Where().Width / whole.Width:0.00}");
        for (var i = 0; i < 3; i++) window.Wheel(spot, 120);
        Wait(0.1);
        Check(Math.Abs(Across(spot) - 0.7) < 0.01, $"what is under the mouse stays there while it rolls: {Across(spot):0.000}");
        Wait(0.5);
        Check(Math.Abs(Where().Width / whole.Width - Math.Pow(1.25, 4)) < 0.01 && Math.Abs(Across(spot) - 0.7) < 0.01, $"quick notches add up: {Where().Width / whole.Width:0.00}");
        Shoot(window, work, "10-wheel");
        for (var i = 0; i < 4; i++) window.Wheel(spot, -120);
        Wait(0.5);
        Check(Math.Abs(Where().Width - whole.Width) < 0.5 && Math.Abs(Where().X - whole.X) < 0.5, "as many back show all of it again");
        for (var i = 0; i < 40; i++) window.Wheel(spot, 3);
        Wait(0.4);
        Check(Math.Abs(Where().Width / whole.Width - 1.25) < 0.01, "the small steps of a touchpad add up too");
        for (var i = 0; i < 30; i++) window.Wheel(spot, 120);
        Wait(0.6);
        Check(Math.Abs(Where().Width / whole.Width - 8) < 0.01, $"it ends at eight times: {Where().Width / whole.Width:0.00}");
        var under = Across(spot);
        window.TakeHold(new Point(500, 300));
        window.DragTo(new Point(440, 280));
        window.Wheel(spot, -120);
        window.LetGoOfPicture();
        Check(Math.Abs(Where().Width / whole.Width - 8) < 0.01 && Math.Abs(Across(new Point(spot.X - 60, spot.Y - 20)) - under) < 0.001, $"dragging works there, and the wheel waits for it: {under:0.000}");
        window.Zoom(spot);
        Wait(0.5);
        Check(Math.Abs(Where().Width - whole.Width) < 0.5, "a double click shows all of it from any size");
        stage0.RaiseEvent(new System.Windows.Input.MouseWheelEventArgs(System.Windows.Input.Mouse.PrimaryDevice, Environment.TickCount, 120) { RoutedEvent = UIElement.MouseWheelEvent });
        Wait(0.4);
        Check(Math.Abs(Where().Width / whole.Width - 1.25) < 0.01, "a real turn of the wheel arrives");
        window.Zoom(spot);
        Wait(0.5);

        window.Zoom(spot);
        Click("NextButton");
        Wait(0.5);
        Check(shots[1].IsCurrent && Where().Width <= stage0.ActualWidth, "the next shot is shown whole");
        window.Zoom(new Point(stage0.ActualWidth / 2, stage0.ActualHeight / 2));
        Wait(0.4);
        Check(Where().Width <= stage0.ActualWidth, "a video isn't enlarged");
        window.Wheel(new Point(stage0.ActualWidth / 2, stage0.ActualHeight / 2), 120);
        Wait(0.4);
        Check(Where().Width <= stage0.ActualWidth, "not by the wheel either");
        window.CloseLarge();
        var original = new Original(Samples.Picture(5, 1500, 1000), 0, Samples.Picture(5, 1500, 1000).Length, 1);
        Same(1200, ((BitmapSource)original.Decode(1200)!).PixelWidth, "a photo is read again in the detail that is needed");
        Same(1500, ((BitmapSource)original.Decode(4000)!).PixelWidth, "but never blown up");
        Same(1000, ((BitmapSource)(original with { Orientation = 6 }).Decode(4000)!).PixelWidth, "and stays upright");
        Check((original with { Length = 200 }).Decode(4000) is null, "a damaged one is left alone");
        window.SetCurrent(shots[2]);
        Open();
        Shoot(window, work, "8-closing");
        Same("Close preview", Part<Button>("LargeButton").Content, "the button that opened it can close it");
        ClickOn(new Point(stage.ActualWidth / 2, stage.ActualHeight / 2 + 40));
        Check(Seen("Large") && shots[2].IsCurrent, "a click on a photo does nothing");
        ClickOn(new Point(stage.ActualWidth - 6, stage.ActualHeight / 2 + 30));
        Check(Seen("Large") && shots[3].IsCurrent, "a click next to an arrow counts as one on it");
        ClickOn(new Point(stage.ActualWidth - 6, stage.ActualHeight / 2 + 30));
        Check(Seen("Large") && shots[3].IsCurrent, "and never closes, not even at the last shot");
        ClickOn(new Point(stage.ActualWidth / 2, 6));
        Check(!Seen("Large"), "a click beside the picture closes it");
        Same("View large", Part<Button>("LargeButton").Content, "and the button opens it again");
        Click("LargeButton"); Check(Seen("Large"), "once more");
        Click("LargeButton"); Check(!Seen("Large"), "and closes it");
        Open();
        System.Windows.Input.NavigationCommands.BrowseBack.Execute(null, window);
        Check(!Seen("Large"), "going back closes it");
        Check(!System.Windows.Input.NavigationCommands.BrowseBack.CanExecute(null, window), "and does nothing on the sheet");
        Open();
        // What Windows sends for the back button of a mouse.
        SendMessage(new System.Windows.Interop.WindowInteropHelper(window).Handle, 0x0319, 0, unchecked((nint)0x80010000L));
        Wait(0.1);
        Check(!Seen("Large"), "so does the back button of a mouse");
        if (Seen("Large")) Click("CloseLargeButton");
        Same(0, camera.Overlaps, "the camera never gets two requests at once");
        window.Close();

        Color Middle()
        {
            if (Part<Image>("LargePicture").Source is not WriteableBitmap picture) return default;
            var pixel = new byte[4];
            picture.CopyPixels(new Int32Rect(picture.PixelWidth / 2, picture.PixelHeight / 2, 1, 1), pixel, 4, 0);
            return Color.FromRgb(pixel[2], pixel[1], pixel[0]);
        }
    }
}
