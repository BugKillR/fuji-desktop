using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using FujiDesktop;
using FujiDesktop.App;
using FujiDesktop.Wpd;

static partial class Program
{
    static int _failed, _passed;

    static void Check(bool ok, string what)
    {
        if (ok) { _passed++; return; }
        _failed++;
        Console.WriteLine($"FAIL  {what}");
    }

    static void Same<T>(T expected, T actual, string what) =>
        Check(EqualityComparer<T>.Default.Equals(expected, actual), $"{what}: expected '{expected}', got '{actual}'");

    [STAThread]
    static int Main(string[] args)
    {
        var work = Path.GetFullPath(args[1]);
        Directory.CreateDirectory(work);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        switch (args[0])
        {
            case "unit": Metadata(); Interop(); Imports(work); Finding(work); StillSizes(); Worker(); Data(work); Appearance(work); Videos(); Queue(); break;
            case "wireless": WirelessParts(); WirelessCore(work); break;
            case "radios": Radios(); break;
            case "ui": Interface(work); break;
            case "wireless-ui": WirelessWindow(work); break;
            case "large-ui": LargeView(work); break;
            case "update": UpdateParts(work); UpdatePages(work); break;
            case "setup": SetupParts(work); SetupPages(work); break;
            default: Console.WriteLine("Choose unit, wireless, radios, ui, wireless-ui, large-ui, update or setup."); return 2;
        }
        Console.WriteLine($"{args[0]}: {_passed} passed, {_failed} failed, {clock.Elapsed.TotalSeconds:0.0} s");
        return _failed == 0 ? 0 : 1;
    }

    static void Metadata()
    {
        var jpeg = Samples.Picture(1, 60, 40);
        var taken = new DateTime(2026, 12, 24, 16, 5, 9);
        ShotInfo Info(int recipe) => PhotoMetadata.Read(Samples.WithExif(jpeg, Samples.Exif(Samples.MakerNote(Samples.Recipes[recipe].Tags), taken, 6)))!;
        string? Line(ShotInfo info, string label) => info.Recipe!.Lines.FirstOrDefault(line => line.Label == label)?.Value;

        var chrome = Info(0);
        Same("X-E5", chrome.Model, "model");
        Same(6, chrome.Orientation, "orientation");
        Same(taken, chrome.Taken, "taken");
        Same("1/250 s|f/2.8|ISO 400|23 mm", string.Join("|", chrome.ExposureParts()), "exposure");
        Same("XF23mmF2.8 R WR", chrome.Lens, "lens");
        Same("Classic Chrome", chrome.Recipe!.FilmName, "film");
        Same("DR400", Line(chrome, "Dynamic range"), "dynamic range");
        Same("Weak, small", Line(chrome, "Grain"), "grain");
        Same("Strong", Line(chrome, "Color Chrome"), "color chrome");
        Same("Weak", Line(chrome, "Color Chrome FX Blue"), "fx blue");
        Same("Daylight, R +2 B -5", Line(chrome, "White balance"), "white balance");
        Same("+1", Line(chrome, "Highlight"), "highlight");
        Same("-1.5", Line(chrome, "Shadow"), "shadow");
        Same("+2", Line(chrome, "Color"), "color");
        Same("-1", Line(chrome, "Sharpness"), "sharpness");
        Same("-4", Line(chrome, "High ISO NR"), "noise reduction");
        Same("-2", Line(chrome, "Clarity"), "clarity");

        var acros = Info(2);
        Same("Acros + R filter", acros.Recipe!.FilmName, "mono film comes from the saturation tag");
        Same("D-Range Priority strong", Line(acros, "Dynamic range"), "d-range priority");
        Same("5200 K", Line(acros, "White balance"), "kelvin");
        Same("-2", Line(acros, "Mono warm/cool"), "warm/cool");
        Same(null, Line(acros, "Color"), "mono has no color line");
        Same("Auto (DR200)", Line(Info(1), "Dynamic range"), "auto dynamic range");
        for (var i = 0; i < Samples.Recipes.Length; i++) Same(Samples.Recipes[i].Name, Info(i).Recipe!.FilmName, $"film {i}");

        var withExif = Samples.WithExif(jpeg, Samples.Exif(Samples.MakerNote(Samples.Recipes[0].Tags), taken));
        var raf = Samples.Raf(withExif, 5000);
        Same("Classic Chrome", PhotoMetadata.Read(raf)?.Recipe?.FilmName, "RAF");
        Same((148, withExif.Length), PhotoMetadata.RafPreview(raf), "RAF preview position");
        byte[] heif = [0, 0, 0, 24, .. "ftypheic"u8, .. new byte[300], .. "Exif\0\0"u8, .. Samples.Exif(Samples.MakerNote(Samples.Recipes[4].Tags), taken)];
        Same("Velvia", PhotoMetadata.Read(heif)?.Recipe?.FilmName, "HEIF");
        Same(null, PhotoMetadata.Read(jpeg), "JPEG without Exif");
        Same(null, PhotoMetadata.Read(Samples.WithExif(jpeg, Samples.Exif(null, taken)))!.Recipe, "photo from another camera");

        // Damaged files must never crash the app.
        var random = new Random(42);
        var crashes = 0;
        for (var i = 0; i < 60000; i++)
        {
            var whole = i % 2 == 0 ? raf : withExif;
            var bytes = whole[..random.Next(0, Math.Min(1400, whole.Length))];
            for (var hit = random.Next(8); hit > 0 && bytes.Length > 0; hit--) bytes[random.Next(bytes.Length)] = (byte)random.Next(256);
            try { PhotoMetadata.Read(bytes)?.ExposureParts().ToList(); }
            catch (Exception error) { if (crashes++ == 0) Console.WriteLine($"      {error.GetType().Name}: {error.StackTrace?.Split('\n')[0]}"); }
        }
        Same(0, crashes, "crashes over 60,000 damaged headers");
    }

    static void Interop()
    {
        // Exercises the real Windows components, so a wrong vtable order shows up here.
        Task.Run(() =>
        {
            var values = FujiDesktop.Wpd.Com.Create<IPortableDeviceValues>(FujiDesktop.Wpd.Com.PortableDeviceValues);
            values.SetStringValue(ref Keys.ObjectName, "DSCF0001.JPG");
            values.SetUnsignedIntegerValue(ref Keys.DevicePowerLevel, 82);
            values.SetUnsignedLargeIntegerValue(ref Keys.ObjectSize, 5_000_000_000);
            var folder = Keys.ContentFolder;
            values.SetGuidValue(ref Keys.ObjectContentType, ref folder);
            var date = new PropVariant { Type = PropVariant.VtDate, Double = new DateTime(2026, 12, 24, 16, 5, 9).ToOADate() };
            values.SetValue(ref Keys.ObjectDateCreated, ref date);
            uint count = 0;
            values.GetCount(ref count);
            Same(5u, count, "value count");
            Same("DSCF0001.JPG", values.Text(Keys.ObjectName), "text value");
            Same(82u, values.Number(Keys.DevicePowerLevel), "number value");
            Same(5_000_000_000ul, values.BigNumber(Keys.ObjectSize), "file size over 4 GB");
            Same<Guid?>(Keys.ContentFolder, values.Id(Keys.ObjectContentType), "content type");
            Same("2026-12-24 16:05:09", values.Date(Keys.ObjectDateCreated)?.ToString("yyyy-MM-dd HH:mm:ss"), "date value");
            Same(null, values.Text(Keys.ObjectFileName), "missing value");

            var keys = FujiDesktop.Wpd.Com.Create<IPortableDeviceKeyCollection>(FujiDesktop.Wpd.Com.PortableDeviceKeyCollection);
            keys.Add(ref Keys.ObjectSize);
            var read = default(PropertyKey);
            keys.GetAt(0, ref read);
            Same(Keys.ObjectSize, read, "property key");
            var cameras = CameraSource.FindCameras();
            Console.WriteLine($"      cameras connected now: {cameras.Count}");
            Check(true, "looking for cameras works");
            try { _ = new CameraSource(new CameraInfo(@"\\?\usb#vid_04cb&pid_0000#none#{6ac27878-a6fa-4155-ba85-f98f491d4f33}", "Gone")); Check(false, "opening a missing camera should fail"); }
            catch (Exception error) when (error is COMException or IOException or UnauthorizedAccessException or ArgumentException) { Check(true, "missing camera"); }
        }).GetAwaiter().GetResult();
    }

    static void Finding(string work)
    {
        var root = Path.Combine(work, "found");
        Directory.CreateDirectory(Path.Combine(root, "2026-12-27"));
        foreach (var (name, size) in new[] { ("DSCF0001.MOV", 10), ("DSCF0001 (2).MOV", 20), ("DSCF00012.MOV", 30) }) File.WriteAllBytes(Path.Combine(root, "2026-12-27", name), new byte[size]);
        string? Find(string name, long size) => Path.GetFileName(Importer.Find(new PhotoFile("1", "/DCIM", name, size, null), root));
        Same("DSCF0001.MOV", Find("DSCF0001.MOV", 10), "an imported file is found again");
        Same("DSCF0001 (2).MOV", Find("DSCF0001.MOV", 20), "also under the name it got next to another one");
        Same(null, Find("DSCF0001.MOV", 30), "a longer name isn't taken for it");
        Same(null, Find("DSCF0001.MOV", 11), "nor is another size");
        Same(null, Importer.Find(new PhotoFile("1", "/DCIM", "DSCF0001.MOV", 10, null), Path.Combine(work, "nowhere")), "a missing folder is no problem");
    }

    static void Imports(string work)
    {
        var to = Path.Combine(work, "import");
        var taken = new DateTime(2026, 12, 24, 16, 5, 9);
        var photo = Samples.WithExif(Samples.Picture(2, 60, 40), Samples.Exif(Samples.MakerNote(Samples.Recipes[0].Tags), taken));
        PhotoFile File_(string name, byte[] data, DateTime? date = null) => new(name, "/DCIM", name, data.Length, date);
        ImportResult Run(PhotoFile file, byte[] data, Func<PhotoFile, Stream, Stream>? tamper = null, CancellationToken cancel = default) =>
            Importer.Import(new FakeCamera([(file, data, null)]) { Tamper = tamper }, file, to, null, cancel);

        var first = Run(File_("DSCF0001.JPG", photo, new DateTime(2020, 1, 1)), photo);
        Same(Path.Combine(to, "2026-12-24", "DSCF0001.JPG"), first.Path, "folder uses the photo's own date");
        Check(File.ReadAllBytes(first.Path).SequenceEqual(photo), "copy is identical");
        Same(taken, File.GetLastWriteTime(first.Path), "file time");
        Same(ImportOutcome.AlreadyThere, Run(File_("DSCF0001.JPG", photo), photo).Outcome, "same photo again");

        var other = (byte[])photo.Clone();
        other[^10] ^= 0x55;
        var second = Run(File_("DSCF0001.JPG", other), other);
        Same("DSCF0001 (2).JPG", Path.GetFileName(second.Path), "different photo with the same name");
        Check(File.ReadAllBytes(first.Path).SequenceEqual(photo), "the first photo is untouched");

        var video = new byte[3_000_000];
        Same("2026-12-20", Path.GetFileName(Path.GetDirectoryName(Run(File_("DSCF0002.MOV", video, new DateTime(2026, 12, 20)), video).Path)), "video uses the camera's date");
        Same("Undated", Path.GetFileName(Path.GetDirectoryName(Run(File_("DSCF0003.MOV", video), video).Path)), "no date");

        var before = Directory.GetFiles(to, "*", SearchOption.AllDirectories).Length;
        try { Run(File_("DSCF0004.JPG", photo), photo, (_, s) => new MemoryStream(photo, 0, photo.Length / 2)); Check(false, "a cut-off copy should fail"); }
        catch (IOException) { Check(true, "cut-off copy"); }
        try { Run(File_("DSCF0005.JPG", photo), photo, cancel: new CancellationToken(true)); Check(false, "cancel should stop the copy"); }
        catch (OperationCanceledException) { Check(true, "cancelled copy"); }
        Same(before, Directory.GetFiles(to, "*", SearchOption.AllDirectories).Length, "failed copies leave nothing behind");

        var sneaky = Run(File_(@"..\..\evil.JPG", photo), photo);
        Check(Path.GetFullPath(sneaky.Path).StartsWith(Path.GetFullPath(to) + Path.DirectorySeparatorChar), $"names can't leave the folder: {sneaky.Path}");
    }

    static void Worker()
    {
        var worker = new DeviceWorker("test", 1);
        var gate = new ManualResetEventSlim();
        var order = new List<string>();
        var tasks = new List<Task> { worker.Run(0, () => { gate.Wait(); return 0; }) };
        Task Add(string name, int priority, bool newest = false) => worker.Run(priority, () => { order.Add(name); return 0; }, newest);
        tasks.AddRange([Add("thumb1", 2, true), Add("thumb2", 2, true), Add("import1", 1), Add("import2", 1), Add("preview", 0)]);
        gate.Set();
        Task.WaitAll([.. tasks]);
        Same("preview import1 import2 thumb2 thumb1", string.Join(" ", order), "order of work");
        var closed = new ManualResetEventSlim();
        worker.Stop(closed.Set);
        Check(closed.Wait(2000), "source is closed on its own thread");
        Check(worker.Run(0, () => 1).IsCanceled, "no work after closing");
    }

    static void Data(string work)
    {
        var folder = Path.Combine(work, "data");
        var file = new PhotoFile("1", "/", "DSCF0001.JPG", 10, new DateTime(2026, 1, 1));
        var data = new AppData(folder);
        data.MarkImported(file);
        data.SaveHistory();
        data.Current.Pairs = PairChoice.RawOnly;
        data.SaveSettings();
        var again = new AppData(folder);
        Check(again.WasImported(file), "history is kept");
        Check(!again.WasImported(file with { Size = 11 }), "another file isn't mistaken for it");
        Same(PairChoice.RawOnly, again.Current.Pairs, "settings are kept");
        File.WriteAllText(Path.Combine(folder, "settings.json"), "{ broken");
        Same(PairChoice.Both, new AppData(folder).Current.Pairs, "damaged settings fall back to defaults");
    }

    static void Appearance(string work)
    {
        // Thumbnails as cameras make them: a 3:2 photo between black bars.
        BitmapSource Thumb(byte bar)
        {
            var pixels = Enumerable.Range(0, 160 * 120).Select(i => i / 160 is < 7 or >= 113 ? bar : (byte)(90 + i % 100)).ToArray();
            return BitmapSource.Create(160, 120, 96, 96, PixelFormats.Gray8, null, pixels, 160);
        }
        var cut = Pictures.WithoutBars(Thumb(2));
        Same("160 x 106", $"{cut.PixelWidth} x {cut.PixelHeight}", "black bars are cut off");
        Same(120, Pictures.WithoutBars(Thumb(60)).PixelHeight, "a photo that fills its thumbnail stays whole");
    }

    /// <summary>The app's look without the app itself, which would open its own window with the settings and camera of whoever runs the tests.</summary>
    static Application StartApp()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        foreach (var part in new[] { "Theme", "Logo" })
            app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri($"/FujiDesktop;component/{part}.xaml", UriKind.Relative) });
        return app;
    }

    /// <summary>Like a camera's stream: front to back only, and it counts what is taken from it.</summary>
    sealed class OneWay(byte[] data, int most = int.MaxValue, int pause = 0) : MemoryStream(data, writable: false)
    {
        public long Taken;
        public override bool CanSeek => false;
        public override int Read(byte[] buffer, int offset, int count) { if (pause > 0) Thread.Sleep(pause); var read = base.Read(buffer, offset, Math.Min(count, most)); Taken += read; return read; }
        public override int Read(Span<byte> buffer) { if (pause > 0) Thread.Sleep(pause); var read = base.Read(buffer[..Math.Min(buffer.Length, most)]); Taken += read; return read; }
    }

    static void Videos()
    {
        var still = Samples.Picture(3, 160, 120);
        var note = Samples.MakerNote(Samples.Recipes[1].Tags);
        var movie = Samples.Movie(still, note, new DateTime(2026, 12, 27, 16, 12, 12));
        var stream = new OneWay(movie);
        var (picture, info) = VideoHeader.Read(stream);
        Check(picture is not null && picture.SequenceEqual(still), "the picture inside a video is found");
        Check(stream.Taken < 330_000, $"without reading the film itself: {stream.Taken:N0} of {movie.Length:N0} bytes");
        Check(info?.Recipe is { Lines.Count: > 5 }, "with its film simulation");
        Same("1/50 s f/2.8 ISO 320", string.Join(' ', info!.ExposureParts()), "and its exposure");
        Same(new DateTime(2026, 12, 27, 16, 12, 12), info.Taken, "and its time");

        var late = Samples.Movie(still, note, DateTime.Now, film: 40 << 20, filmFirst: true);
        stream = new OneWay(late);
        Check(VideoHeader.Read(stream).Picture is null && stream.Taken < 1000, "a camera isn't made to send the whole film for a picture at its end");
        Check(VideoHeader.Read(new MemoryStream(late)).Picture is not null, "a file on this PC is searched to its end");
        var random = new Random(9);
        for (var i = 0; i < 300; i++)
        {
            var broken = movie[..random.Next(movie.Length)];
            for (var j = 0; j < 12 && broken.Length > 0; j++) broken[random.Next(Math.Min(broken.Length, random.Next(2) == 0 ? 200 : broken.Length))] = (byte)random.Next(256);
            _ = VideoHeader.Read(new OneWay(broken));
            _ = VideoHeader.Read(new MemoryStream(broken));
        }
        Check(true, "damaged videos are survived");
    }

    static void Queue()
    {
        var files = Enumerable.Range(1, 6).Select(i => new PhotoFile($"{i}", "/", $"DSCF000{i}.MOV", i * 100L << 20, null)).ToList();
        var queue = new ImportQueue(files);
        queue.Start(2, 300L << 20);
        Same("DSCF0003.MOV", queue.Current.Name, "the file being imported");
        Same("DSCF0004.MOV 400 MB, DSCF0005.MOV 500 MB", string.Join(", ", queue.Next(2).Select(row => $"{row.Name} {row.Size}")), "the files after it");
        Same(null, queue.Speed(0, TimeSpan.Zero), "no speed is claimed at the start");
        for (var second = 1; second <= 30; second++) queue.Speed((second <= 15 ? second * 10L : 150 + (second - 15) * 20L) << 20, TimeSpan.FromSeconds(second));
        Same(20.0, Math.Round(queue.Speed(470L << 20, TimeSpan.FromSeconds(31))!.Value / (1 << 20)), "the speed follows the last seconds");
        Same("Less than a minute left|About a minute left|About 6 minutes left|About 2 hours left", string.Join("|", new[] { 20.0, 70, 355, 7200 }.Select(ImportQueue.TimeLeft)), "time left in words");
        Same("900 KB|4.1 MB|34 MB|2.7 GB", string.Join("|", new long[] { 921_600, 4_304_099, 35_651_584, 2_895_000_000 }.Select(Shot.SizeOf)).Replace(',', '.'), "sizes in words");
    }

    // ---- The real window, driven off screen ----

    static void Interface(string work)
    {
        var app = StartApp();
        app.DispatcherUnhandledException += (_, e) => { Check(false, $"window error: {e.Exception}"); e.Handled = true; };

        // App.Run does this for the real app.
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));

        var files = new List<(PhotoFile, byte[], byte[]?)>();
        for (var i = 0; i < 46; i++)
        {
            var taken = new DateTime(2026, 12, 26, 17, 0, 0).AddMinutes(-i * 7).AddDays(i < 11 ? 0 : i < 30 ? -2 : -6);
            var tall = i % 9 == 4;
            var jpeg = Samples.WithExif(Samples.Picture(i + 3), Samples.Exif(Samples.MakerNote(Samples.Recipes[(i * 5 + i / 4) % 8].Tags), taken, tall ? 6 : 1, 125 << i % 5));
            var small = Samples.Picture(i + 3, 160, 107);
            var name = $"DSCF{2146 - i:0000}";
            if (i == 7) { files.Add((new(name, "/DCIM/102_FUJI", name + ".MOV", 48_000_000, taken), Samples.Movie(Samples.Picture(i + 3, 160, 107), Samples.MakerNote(Samples.Recipes[2].Tags), taken), null)); continue; }
            if (i % 5 != 3) files.Add((new(name + "j", "/DCIM/102_FUJI", name + ".JPG", jpeg.Length, taken), jpeg, small));
            if (i % 3 == 0 || i % 5 == 3) { var raf = Samples.Raf(jpeg, 400_000); files.Add((new(name + "r", "/DCIM/102_FUJI", name + ".RAF", raf.Length, taken), raf, small)); }
        }

        var data = new AppData(Path.Combine(work, "ui-data"));
        data.Current.Destination = Path.Combine(work, "ui-import");
        var window = new MainWindow(data) { FindCameras = () => [], WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = 0, ShowInTaskbar = false, ShowActivated = false };
        window.Show();
        T Part<T>(string name) where T : class => (T)window.FindName(name);
        Wait(0.6);
        Shoot(window, work, "1-welcome");
        Same(Visibility.Visible, Part<StackPanel>("Welcome").Visibility, "welcome is shown without a camera");

        var camera = new FakeCamera(files) { Busy = 5 };
        _ = window.OpenSource(camera, 1);
        var shotsField = typeof(MainWindow).GetField("_shots", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        var shots = (List<Shot>)shotsField.GetValue(window)!;
        // Other test groups may be keeping the PC busy.
        for (var i = 0; i < 60 && !(shots.Count == 46 && shots.Take(11).All(shot => shot.Thumbnail is not null && shot.FilmName is not null)); i++)
        {
            Wait(0.25);
            shots = (List<Shot>)shotsField.GetValue(window)!;
        }
        Same(46, shots.Count, "JPEG and RAW pairs are grouped");
        Check(shots.Take(11).All(shot => shot.Thumbnail is not null), "visible thumbnails are loaded, even when another program had the camera first");
        Check(shots.Take(11).All(shot => shot.FilmName is not null), "film names are loaded");
        Check(shots.Take(11).Count(shot => shot.IsVideo) == 1, "a video is among them");
        Check(shots[^1].Thumbnail is null, "shots out of sight aren't loaded");
        var tallThumb = (BitmapSource)shots[4].Thumbnail!;
        Check(tallThumb.PixelHeight > tallThumb.PixelWidth, "portrait shots are turned upright");

        window.SetCurrent(shots.First(shot => shot.IsVideo));
        Wait(0.3);
        Same(Visibility.Visible, Part<Border>("RecipePanel").Visibility, "a video shows its film simulation");
        Same("Import this video to watch it.", Part<TextBlock>("InfoNote").Text, "and what to do to watch it");
        foreach (var pick in new[] { 1, 2, 5, 6 }) window.Toggle(shots[pick]);
        window.SetCurrent(shots[0]);
        Wait(1);
        Shoot(window, work, "2-sheet");
        Scrolling(window, work);
        Days(window);
        Check(Part<TextBlock>("SelectionText").Text.StartsWith("4 shots selected"), Part<TextBlock>("SelectionText").Text);

        void Press(Key key)
        {
            window.FocusSheet();
            var e = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            Part<ItemsControl>("Sheet").RaiseEvent(e);
            Wait(0.05);
        }
        window.FocusSheet();
        if (Part<ItemsControl>("Sheet").IsKeyboardFocusWithin)
        {
            Press(Key.Right); Check(shots[1].IsCurrent, "right arrow");
            Press(Key.Space); Check(!shots[1].IsSelected, "space unselects");
            Press(Key.Space); Check(shots[1].IsSelected, "space selects");
            Press(Key.Down); Check(!shots[1].IsCurrent, "down arrow");
            Press(Key.Enter); Same(Visibility.Visible, Part<Grid>("Large").Visibility, "enter opens the large view");
            Wait(0.6);
            Shoot(window, work, "3-large");
            Press(Key.Escape); Same(Visibility.Collapsed, Part<Grid>("Large").Visibility, "escape closes it");
        }
        else Console.WriteLine("      keyboard checks skipped: the hidden window can't take focus");

        // One photo breaks off part-way; everything else must still arrive.
        var broken = shots[2].Files[0];
        camera.Tamper = (file, stream) =>
        {
            var data = files.First(item => item.Item1 == file).Item2;
            stream.Dispose();
            return file == broken ? new MemoryStream(new byte[100]) : new OneWay(data, data.Length / 40, 25);
        };
        camera.Busy = 1;
        var import = window.ImportSelected();
        Wait(0.5);
        Check(Part<TextBlock>("ProgressText").Text.StartsWith("Waiting for another program"), "a busy camera is waited for");
        Wait(3.2);
        Shoot(window, work, "3b-queue");
        Same(Visibility.Visible, Part<Border>("QueueCard").Visibility, "the queue is shown while importing");
        Check(Part<TextBlock>("QueuePercent").Text is ['1' or '2' or '3' or '4' or '5' or '6' or '7' or '8' or '9', .., '%'], $"with a percentage: {Part<TextBlock>("QueuePercent").Text}");
        Check(Part<ItemsControl>("QueueNext").Items.Count > 0, "and what comes next");
        while (!import.IsCompleted) Wait(0.05);
        Shoot(window, work, "4-imported");
        Same(Visibility.Collapsed, Part<Border>("QueueCard").Visibility, "the queue goes away afterwards");
        var arrived = Directory.GetFiles(data.Current.Destination, "*", SearchOption.AllDirectories);
        var wanted = new[] { 1, 2, 5, 6 }.SelectMany(i => shots[i].Files).ToList();
        Same(wanted.Count - 1, arrived.Length, "imported files");
        Check(Part<TextBlock>("ProgressText").Text.Contains(broken.Name), "the failed file is named");
        Check(shots[2].IsSelected && !shots[2].IsImported, "the failed shot stays selected");
        Check(shots[1].IsImported && !shots[1].IsSelected, "an imported shot is marked");
        Same(0, camera.Overlaps, "the camera never gets two requests at once");

        camera.Tamper = null;
        import = window.ImportSelected();
        while (!import.IsCompleted) Wait(0.05);
        Check(shots[2].IsImported, "trying again works");

        window.Width = 860; window.Height = 600;
        Wait(0.8);
        Shoot(window, work, "5-small");

        // A folder on disk, with full-size pictures decoded for the strips.
        var folder = Path.Combine(work, "ui-import");
        window.OpenFolder(folder);
        Wait(1.5);
        Check(camera.Disposed, "the camera is released when another source opens");
        shots = (List<Shot>)typeof(MainWindow).GetField("_shots", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(window)!;
        Same(4, shots.Count, "folder shots");
        Check(shots.All(shot => shot.Thumbnail is not null && shot.FilmName is not null), "folder thumbnails and film names");

        // A camera that is listed but refuses to open.
        var hidden = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        typeof(MainWindow).GetField("_camera", hidden)!.SetValue(window, new CameraInfo(@"\\?\usb#vid_04cb&pid_0000#none", "X-E5"));
        var opening = (Task)typeof(MainWindow).GetMethod("OpenCamera", hidden)!.Invoke(window, null)!;
        while (!opening.IsCompleted) Wait(0.1);
        Check(opening.IsCompletedSuccessfully, $"a refused connection is handled: {opening.Exception?.InnerException?.Message}");
        Same("X-E5 is connected but didn't answer", Part<TextBlock>("WelcomeTitle").Text, "a refused connection is explained");
        Same("X-E5", Part<TextBlock>("SourceTitle").Text, "the header agrees");
        Same("Try again", Part<Button>("FirstButton").Content, "and can be tried again");
        Wait(0.2);
        Shoot(window, work, "6-refused");

        window.ShowNoPhotos("X-E5");
        Same("X-E5 is connected, but shows no photos", Part<TextBlock>("WelcomeTitle").Text, "a camera in another connection mode is explained");
        Check(Part<TextBlock>("WelcomeText").Text.Contains("USB card reader"), "with the mode to choose");
        Wait(0.2);
        Shoot(window, work, "7-no-photos");
        window.Close();
    }

    static void Scrolling(MainWindow window, string work)
    {
        Check(AutoScroll.Speed(5) == 0 && AutoScroll.Speed(-5) == 0, "small movements don't scroll");
        Check(AutoScroll.Speed(40) is > 0 and < 60, "scrolling starts slowly");
        Check(AutoScroll.Speed(200) > 4 * AutoScroll.Speed(100) && AutoScroll.Speed(-200) == -AutoScroll.Speed(200), "and gets faster with the distance, both ways");

        var viewer = Descendant<ScrollViewer>((DependencyObject)window.FindName("Sheet"));
        var scroll = window.AutoScroll;
        var mouse = new Point(500, 300);
        scroll.Pointer = () => mouse;
        // Between two tiles, where only the page itself is hit.
        var between = (DependencyObject)viewer.InputHitTest(new Point(viewer.ActualWidth - 60, 8))!;
        void Press(DependencyObject at, MouseButton button, bool down = true) => ((UIElement)at).RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, button) { RoutedEvent = down ? Mouse.PreviewMouseDownEvent : Mouse.PreviewMouseUpEvent });
        double Moved(double seconds) { var before = viewer.VerticalOffset; Wait(seconds); return viewer.VerticalOffset - before; }

        viewer.ScrollToTop();
        Wait(0.2);
        Press(between, MouseButton.Left);
        Check(!scroll.IsOn, "other buttons don't start it");
        Press(between, MouseButton.Middle);
        Press(between, MouseButton.Middle, down: false);
        Check(scroll.IsOn, "a middle click starts it, also between the tiles");
        Same(0.0, Moved(0.3), "nothing moves until the mouse does");
        mouse.Y = 400;
        var slow = Moved(0.6);
        Check(System.Windows.Documents.AdornerLayer.GetAdornerLayer(viewer)?.GetAdorners(viewer) is null, "without a sign on the page");
        Check(viewer.Cursor == Cursors.ScrollS, "the pointer shows the way down");
        Shoot(window, work, "2b-scrolling");
        mouse.Y = 460;
        var fast = Moved(0.6);
        Check(slow > 0 && fast > slow * 1.5, $"further away is faster: {slow:0} then {fast:0}");
        mouse.Y = 180;
        Check(Moved(0.4) < 0, "above the starting point it goes up");
        var selected = ((List<Shot>)typeof(MainWindow).GetField("_shots", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(window)!).Count(shot => shot.IsSelected);
        // While it is on, the list holds on to the mouse and gets every click.
        Press(viewer, MouseButton.Left);
        Check(!scroll.IsOn, "a click ends it");
        Check(viewer.Cursor is null, "and brings the usual pointer back");
        Wait(0.1);
        Same(0.0, Moved(0.3), "and the page stays where it is");
        Same(4, selected, "without choosing a photo");

        mouse.Y = 300;
        Press(Descendant<FrameView>(viewer), MouseButton.Middle);
        Check(scroll.IsOn, "it starts on a photo too");
        mouse.Y = 380;
        Wait(0.2);
        Press(viewer, MouseButton.Middle, down: false);
        Check(!scroll.IsOn, "letting go after dragging ends it");

        mouse.Y = 300;
        Press(viewer, MouseButton.Middle);
        Press(viewer, MouseButton.Middle, down: false);
        mouse.Y = 1200;
        for (var i = 0; i < 40 && viewer.VerticalOffset < viewer.ScrollableHeight; i++) Wait(0.1);
        Wait(0.3);
        Check(Math.Abs(viewer.VerticalOffset - viewer.ScrollableHeight) < 1, "it runs to the end and rests there");
        window.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window), Environment.TickCount, Key.Escape) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
        Check(!scroll.IsOn, "Esc ends it");
        scroll.Pointer = null;
        viewer.ScrollToTop();
        Wait(0.6);
    }

    static void Days(MainWindow window)
    {
        var shots = (List<Shot>)typeof(MainWindow).GetField("_shots", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(window)!;
        var before = shots.Where(shot => shot.IsSelected).ToList();
        var other = shots.First(shot => shot.Taken!.Value.Date != shots[0].Taken!.Value.Date);
        other.IsSelected = true;
        Button Find(string words) => Descendant<Button>((DependencyObject)window.FindName("Sheet"), button => button.Content as string == words);
        void Click(string words) { Find(words).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); Wait(0.1); }

        Check(Find("Unselect day").IsEnabled, "a day with selected shots can be unselected");
        Click("Unselect day");
        Same(1, shots.Count(shot => shot.IsSelected), "which leaves the other days alone");
        Check(!Find("Unselect day").IsEnabled, "and then has nothing left to do");
        Click("Select day");
        Same(12, shots.Count(shot => shot.IsSelected), "the whole day can be selected again");
        Check(Find("Unselect day").IsEnabled, "and unselected");
        Click("Unselect day");
        other.IsSelected = false;
        foreach (var shot in before) window.Toggle(shot);
        window.SetCurrent(shots[0]);
        Wait(0.5);
    }

    static T Descendant<T>(DependencyObject from, Func<T, bool>? wanted = null) where T : DependencyObject
    {
        var waiting = new Queue<DependencyObject>([from]);
        while (waiting.TryDequeue(out var next))
        {
            if (next is T found && next != from && wanted?.Invoke(found) != false) return found;
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(next); i++) waiting.Enqueue(VisualTreeHelper.GetChild(next, i));
        }
        throw new InvalidOperationException($"No {typeof(T).Name} here");
    }

    static void Wait(double seconds)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(TimeSpan.FromSeconds(seconds), DispatcherPriority.Background, (_, _) => frame.Continue = false, Dispatcher.CurrentDispatcher);
        Dispatcher.PushFrame(frame);
        timer.Stop();
    }

    static void Shoot(Window window, string folder, string name)
    {
        // The pictures may be shown to others, so they don't name a folder of this PC.
        if (window.FindName("DestinationText") is TextBlock destination) destination.Text = @"Pictures\Fuji Desktop";
        window.UpdateLayout();
        // One level above the page itself, so that signs drawn on top of it are in the picture.
        var content = (FrameworkElement)VisualTreeHelper.GetChild(window, 0);
        const double scale = 1.25;
        var bitmap = new RenderTargetBitmap((int)(content.ActualWidth * scale), (int)(content.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        var backing = new DrawingVisual();
        using (var draw = backing.RenderOpen()) draw.DrawRectangle(window.Background, null, new Rect(0, 0, content.ActualWidth, content.ActualHeight));
        bitmap.Render(backing);
        bitmap.Render(content);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(Path.Combine(folder, name + ".png"));
        encoder.Save(file);
    }
}
