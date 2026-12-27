using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Xml.Linq;
using FujiDesktop;
using FujiDesktop.App;
using FujiDesktop.Wireless;

static partial class Program
{
    static readonly PairedCamera Paired = new("fake-id", "X-E5", null);

    static List<FakeWirelessCamera.Item> WirelessItems(int count, int pictureWidth = 900)
    {
        var items = new List<FakeWirelessCamera.Item> { new(1, "100_FUJI", [], [], null, IsFolder: true) };
        for (var i = 0; i < count; i++)
        {
            var taken = new DateTime(2026, 12, 20, 9, 0, 0).AddHours(i * 3);
            var jpeg = Samples.WithExif(Samples.Picture(i + 60, pictureWidth, pictureWidth * 2 / 3), Samples.Exif(Samples.MakerNote(Samples.Recipes[i % 8].Tags), taken));
            items.Add(new((uint)(10 + i), $"DSCF{3000 + i}.JPG", jpeg, Samples.Picture(i + 60, 160, 107), taken));
        }
        return items;
    }

    static (WirelessSource Source, DeviceWorker Worker, FakeRadios Radios) Join(FakeWirelessCamera camera, CancellationToken cancel = default, List<string>? log = null)
    {
        var radios = new FakeRadios();
        var worker = new DeviceWorker("test", 1);
        var connector = new WirelessConnector(radios, radios, text => { lock (radios) log?.Add(text); }, camera.Address);
        return (connector.Connect(Paired, worker, _ => { }, cancel).GetAwaiter().GetResult(), worker, radios);
    }

    static Exception? Error(Action action)
    {
        try { action(); return null; }
        catch (Exception error) { return error; }
    }

    static List<PhotoFile> ListAll(IPhotoSource source)
    {
        var files = new List<PhotoFile>();
        while (source.Remaining > 0) files.AddRange(source.Enumerate(default));
        return files;
    }

    static byte[] ReadAll(IPhotoSource source, PhotoFile file)
    {
        using var stream = source.OpenRead(file);
        var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    static void WirelessCore(string work)
    {
        var items = WirelessItems(9);
        // Longer than one window, and not a multiple of 512.
        var big = new byte[2_600_123];
        new Random(5).NextBytes(big);
        items.Add(new(30, "DSCF3020.MOV", big, [], new DateTime(2026, 12, 22)));
        items.Add(new(31, "DSCF3021.MOV", [], [], null, ClaimedSize: 5_000_000_000));
        items.Add(new(32, "NOTES.TXT", [1, 2, 3], [], null));

        using (var camera = new FakeWirelessCamera(items) { ShortAnswerAt = 1_300_077, ListsBeforeReady = 2 })
        {
            var (source, worker, radios) = Join(camera);
            Same("Fuji Desktop", camera.GreetedBy, "name given to the camera");
            Same(IPAddress.Loopback, camera.GreetedFrom, "own address given to the camera");
            Same("X-E5", source.Name, "camera name");
            var files = ListAll(source);
            Same("DSCF3021.MOV DSCF3020.MOV DSCF3008.JPG", string.Join(" ", files.Take(3).Select(f => f.Name)), "newest first");
            Same(11, files.Count, "folders and unknown files are left out");
            Same(items[1].Data.Length, (int)files[^1].Size, "real sizes");
            Same(items[1].Taken, files[^1].Taken, "dates, given in universal time");
            Same("8 1", $"{files.Find(f => f.Name == "DSCF3005.JPG")?.Orientation} {files[^1].Orientation}", "which way up");
            Check(source.ReadThumbnail(files[^1])!.SequenceEqual(items[1].Thumbnail), "thumbnail");

            Check(ReadAll(source, files[1]).SequenceEqual(big), "a long file survives short answers");
            Check(!source.IsQuick(files[3]), "photos are slow at first");
            Check(ReadAll(source, files[3]).SequenceEqual(items[8].Data), "photo is identical");
            var sent = camera.Sent;
            Check(source.IsQuick(files[3]) && ReadAll(source, files[3]).SequenceEqual(items[8].Data) && camera.Sent == sent, "a photo just read isn't fetched twice");

            var to = Path.Combine(work, "wifi-import");
            var result = Importer.Import(source, files[4], to, null, default);
            Check(File.ReadAllBytes(result.Path).SequenceEqual(items[7].Data), "import is identical");
            Same(Samples.Recipes[6].Name, result.Info?.Recipe?.FilmName, "recipe comes along with the import");

            Check(Error(() => source.OpenRead(files[0])) is IOException { Message: var tooLarge } && tooLarge.Contains("USB"), "files over 4 GB are refused");
            using (var part = source.OpenRead(files[5])) part.ReadExactly(new byte[2000]);
            Check(source.IsQuick(files[5]), "a photo left half read is finished");
            using (source.OpenRead(files[6])) { }
            Check(!source.IsQuick(files[6]), "a photo not read at all isn't fetched");
            source.KeepAlive();

            worker.Stop(source.Dispose).Wait();
            Thread.Sleep(50);
            Check(camera.SaidGoodbye, "the connection is closed politely");
            Same(0, camera.Value(0xD226) + camera.Value(0xD227), "values are put back");
            Same("0 1 1", $"{radios.LinksOpen} {radios.NetworksJoined} {radios.NetworksLeft}", "Bluetooth and Wi-Fi are let go");
            Same("", string.Join(", ", camera.Mistakes), "nothing the camera objects to");
            Check(camera.Written.All(p => p is 0xDF01 or 0xDF28 or 0xD226 or 0xD227), "only connection values are written");
        }

        using (var camera = new FakeWirelessCamera(items) { RefusesGallery = true, RefusesRealSizes = true })
        {
            var (source, worker, _) = Join(camera);
            var files = ListAll(source);
            Same(0L, files[2].Size, "sizes that can't be trusted aren't used");
            Check(ReadAll(source, files[2]).SequenceEqual(items[9].Data), "photo of unknown size");
            Check(ReadAll(source, files[1]).SequenceEqual(big), "video of unknown size");
            Same("", string.Join(", ", camera.Mistakes), "nothing the camera objects to, older way");
            worker.Stop(source.Dispose).Wait();
        }

        using (var camera = new FakeWirelessCamera(items) { SilentFirstConnection = true })
        {
            var log = new List<string>();
            var (source, worker, _) = Join(camera, log: log);
            Same(2, camera.Connections, "a connection that stays silent is replaced");
            worker.Stop(source.Dispose).Wait();
        }

        using (var camera = new FakeWirelessCamera(items) { SendsReduced = true })
        {
            var (source, worker, _) = Join(camera);
            var to = Path.Combine(work, "wifi-reduced");
            var error = Error(() => Importer.Import(source, ListAll(source)[2], to, null, default));
            Check(error is IOException { Message: var text } && text.Contains("reduced"), $"a reduced copy isn't taken for the original: {error?.Message}");
            Same(0, Directory.GetFiles(to, "*", SearchOption.AllDirectories).Length, "and leaves nothing behind");
            worker.Stop(source.Dispose).Wait();
        }

        using (var camera = new FakeWirelessCamera(items) { DropAfterBytes = 1_500_000 })
        {
            var (source, worker, radios) = Join(camera);
            var files = ListAll(source);
            Check(Error(() => ReadAll(source, files[1])) is CameraLinkException, "a lost connection is reported");
            var clock = Stopwatch.StartNew();
            Check(Error(() => ReadAll(source, files[2])) is CameraLinkException, "and stays lost");
            worker.Stop(source.Dispose).Wait();
            Check(clock.ElapsedMilliseconds < 500 && radios is { LinksOpen: 0, NetworksLeft: 1 }, "closing after that is quick and complete");
        }

        using (var camera = new FakeWirelessCamera(items) { NeverAllows = true })
        {
            using var cancel = new CancellationTokenSource(700);
            var radios = new FakeRadios();
            var clock = Stopwatch.StartNew();
            var error = Error(() => new WirelessConnector(radios, radios, _ => { }, camera.Address).Connect(Paired, new DeviceWorker("test", 1), _ => { }, cancel.Token).GetAwaiter().GetResult());
            Check(error is OperationCanceledException && clock.ElapsedMilliseconds < 2500, $"cancelling while the camera waits for OK: {error?.GetType().Name}, {clock.ElapsedMilliseconds} ms");
            Same("0 1", $"{radios.LinksOpen} {radios.NetworksLeft}", "cancelling lets go of both radios");
        }

        using (var camera = new FakeWirelessCamera(items) { DelayPerWindow = 200 })
        {
            using var cancel = new CancellationTokenSource();
            var (source, worker, _) = Join(camera, cancel.Token);
            var files = ListAll(source);
            var reading = worker.Run(0, () => ReadAll(source, files[1]));
            Thread.Sleep(250);
            var clock = Stopwatch.StartNew();
            cancel.Cancel();
            worker.Stop(source.Dispose).Wait();
            Check(clock.ElapsedMilliseconds < 500 && reading.IsCanceled, $"closing cuts a transfer short: {clock.ElapsedMilliseconds} ms, {reading.Status}");
            Thread.Sleep(50);
            Check(camera.SaidGoodbye, "and still says goodbye");
        }
    }

    static void WirelessParts()
    {
        var off = new FakeRadios { BluetoothFails = new CameraLinkException("Bluetooth is off.") };
        Check(Error(() => new WirelessConnector(off, off, _ => { }).Connect(Paired, new DeviceWorker("test", 1), _ => { }, default).GetAwaiter().GetResult())
            is CameraLinkException && off.NetworksJoined == 0, "Wi-Fi isn't touched when Bluetooth fails");

        var random = new Random(3);
        var failures = 0;
        for (var i = 0; i < 40_000; i++)
        {
            var data = new byte[random.Next(0, 120)];
            random.NextBytes(data);
            if (i % 2 == 0 && data.Length > 4) { data[0] = (byte)random.Next(30); data[1] = data[2] = data[3] = 0; }
            if (Error(() => { WirelessSource.ParseEvents(data); WirelessSource.ParseHandles(data); WirelessSource.ParseObjectInfo(data); CameraBluetooth.ReadAdvert(data, []); CameraBluetooth.WifiIsUp(data); }) is not null) failures++;
        }
        Same(0, failures, "damaged answers never crash");

        Same((true, (string?)null, false), CameraBluetooth.ReadAdvert([1, .. "1234X"u8], [new Guid("123d8f06-62a1-4935-9322-833c531ee225")]), "secure camera");
        Same((true, (string?)null, true), CameraBluetooth.ReadAdvert([1, .. "1234X"u8], [new Guid("a9d2b304-e8d6-4902-8336-352b772d7597")]), "secure camera on its pairing screen");
        var near = new CameraBluetooth.Sighting(1, default, "", null, -40, false);
        var ready = new CameraBluetooth.Sighting(2, default, "", null, -80, true);
        Same("1 2 2 1", string.Join(" ", new[] { CameraBluetooth.Better(null, near), CameraBluetooth.Better(near, ready), CameraBluetooth.Better(ready, near), CameraBluetooth.Better(near with { Address = 3, Signal = -60 }, near) }.Select(camera => camera.Address)), "a camera waiting to be paired goes first, then the nearest");
        Same((true, "0A0B0C0D", true), CameraBluetooth.ReadAdvert([2, 10, 11, 12, 13], []), "older camera");
        Same((false, (string?)null, false), CameraBluetooth.ReadAdvert([2, 10, 11, 12, 13, 1], [new Guid("731893f9-744e-4899-b7e3-174106ff2b82")]), "older camera that is off");
        Same((false, (string?)null, false), CameraBluetooth.ReadAdvert([5, 0], []), "another Fujifilm device");
        Same("X-E5 X-E5-1234 Fujifilm camera", $"{CameraBluetooth.CleanName("1234X-E5-1234")} {CameraBluetooth.CleanName("X-E5-1234")} {CameraBluetooth.CleanName(null)}", "camera names");
        Same("True False  True", string.Join(" ", new byte[][] { [1, 0x80], [0, 0x80], [2, 0x80], [1] }.Select(state => CameraBluetooth.WifiIsUp(state))), "Wi-Fi states");

        var hello = PtpIpClient.Hello(new string('x', 40), IPAddress.Parse("192.168.0.150"));
        Same("82 9600A8C0 0000", $"{hello.Length} {Convert.ToHexString(hello, 24, 4)} {Convert.ToHexString(hello, 80, 2)}", "greeting");

        var profile = XDocument.Parse(WifiNetwork.Profile(new WifiLogin("FUJI<&>\"é", "p&<ss word")));
        string Value(string name) => profile.Descendants().First(item => item.Name.LocalName == name).Value;
        Same("FUJI<&>\"é p&<ss word WPA2PSK true", $"{Value("name")} {Value("keyMaterial")} {Value("authentication")} {Value("nonBroadcast")}", "network details");
        Same("open", XDocument.Parse(WifiNetwork.Profile(new WifiLogin("X", ""))).Descendants().First(item => item.Name.LocalName == "authentication").Value, "open network");

        var folder = Directory.CreateTempSubdirectory("fuji-desktop-test").FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, "imported.json"), "[\"DSCF1.JPG|500|20260101100000\",\"DSCF1.RAF|900|20260101100000\"]");
            var data = new AppData(folder);
            Check(data.WasImported(new("9", "Wireless", "DSCF1.JPG", 500, null)), "a photo imported over USB is known over Wi-Fi");
            Check(!data.WasImported(new("9", "", "DSCF1.RAF", 900, new DateTime(2026, 2, 2))), "same-sized RAW files are told apart by date");
            data.Current.WirelessCamera = new PairedCamera("id", "X-E5", "0A0B0C0D");
            data.SaveSettings();
            Same(new PairedCamera("id", "X-E5", "0A0B0C0D"), new AppData(folder).Current.WirelessCamera, "the paired camera is remembered");
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    // ---- This PC's own Bluetooth and Wi-Fi, without a camera ----

    static void Radios()
    {
        var log = new List<string>();
        void Log(string text) { lock (log) log.Add(text); Console.WriteLine($"      {text}"); }

        // Which way would packets go? Connecting a UDP socket decides that without sending anything.
        var cards = NetworkInterface.GetAllNetworkInterfaces()
            .Where(card => card is { OperationalStatus: OperationalStatus.Up, NetworkInterfaceType: not NetworkInterfaceType.Loopback })
            .Select(card => (card.Name, Settings: card.GetIPProperties()))
            .Select(card => (card.Name, Address: card.Settings.UnicastAddresses.FirstOrDefault(a => a.Address.AddressFamily == AddressFamily.InterNetwork)?.Address, Index: card.Settings.GetIPv4Properties()?.Index ?? 0))
            .Where(card => card.Address is not null).ToList();
        foreach (var card in cards)
        {
            using var probe = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            probe.SetSocketOption(SocketOptionLevel.IP, (SocketOptionName)31, IPAddress.HostToNetworkOrder(card.Index));
            var error = Error(() => probe.Connect(PtpIpClient.CameraAddress.Address, 9));
            var from = error is null ? ((IPEndPoint)probe.LocalEndPoint!).Address : null;
            Console.WriteLine($"      to the camera's address, tied to {card.Name}: {from?.ToString() ?? error!.Message}");
            Check(from is null || from.Equals(card.Address), $"a tied connection leaves through {card.Name}");
        }

        Same(null, Error(() => CameraBluetooth.RequireBluetooth().GetAwaiter().GetResult())?.Message, "Bluetooth is ready");
        using (var cancel = new CancellationTokenSource(6000))
        {
            // Only listens. Pairing itself must never run here: a real camera may be nearby, and its pairing would be replaced.
            var error = Error(() => Log($"Nearby: {CameraBluetooth.Look(TimeSpan.FromMinutes(1), Log, cancel.Token).GetAwaiter().GetResult()?.Name}"));
            Check(error is null or OperationCanceledException, $"listening for cameras works, and stops when cancelled: {error?.GetType().Name} {error?.Message}");
        }
        Check(Error(() => new CameraBluetooth().StartWifi(new PairedCamera("BluetoothLE#BluetoothLE00:00:00:00:00:00-00:00:00:00:00:01", "No such camera", null), "x", Log, Log, default).GetAwaiter().GetResult())
            is CameraLinkException { Message: var gone } && gone.Contains("Pair it again"), "a camera this PC doesn't know");

        using (var session = new WifiNetwork.Session())
        {
            var adapters = session.Adapters();
            Same(1, adapters.Count, "Wi-Fi adapters");
            Check(NetworkInterface.GetAllNetworkInterfaces().Any(card => Guid.TryParse(card.Id, out var id) && id == adapters[0]), "the adapter is the one Windows lists");
            session.Remember(adapters[0]);
        }
        using (var cancel = new CancellationTokenSource(12_000))
        {
            // A made-up network, so Windows checks the details, tries, and reports back.
            var error = Error(() => new WifiNetwork().Join(new WifiLogin("fuji-desktop-test-none", "not-a-real-one"), Log, cancel.Token).GetAwaiter().GetResult());
            Check(error is OperationCanceledException, $"joining a missing network keeps trying: {error?.GetType().Name} {error?.Message}");
            Check(log.Any(text => text.StartsWith("Joining")) && !log.Any(text => text.Contains("unknown reason")), "and says why");
        }
    }

    // ---- The window without a cable ----

    static void WirelessWindow(string work)
    {
        var app = StartApp();
        app.DispatcherUnhandledException += (_, e) => { Check(false, $"window error: {e.Exception}"); e.Handled = true; };
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));

        var data = new AppData(Path.Combine(work, "data"));
        data.Current.Destination = Path.Combine(work, "import");
        var radios = new FakeRadios();
        using var camera = new FakeWirelessCamera(WirelessItems(155, 600)) { DelayPerWindow = 500, PollsBeforeOk = 4 };
        var window = new MainWindow(data) { FindCameras = () => [], WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = 0, ShowInTaskbar = false, ShowActivated = false };
        window.Wireless = new WirelessConnector(radios, radios, data.Log, camera.Address);
        window.Show();
        T Part<T>(string name) where T : class => (T)window.FindName(name);
        string Title() => Part<TextBlock>("WelcomeTitle").Text;
        List<Shot> Shots() => (List<Shot>)typeof(MainWindow).GetField("_shots", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(window)!;
        void Press(string name) => Part<Button>(name).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        bool Until(Func<bool> done, double seconds = 6)
        {
            for (var clock = Stopwatch.StartNew(); clock.Elapsed.TotalSeconds < seconds;) { if (done()) return true; Wait(0.05); }
            return done();
        }
        bool Connected() => Part<DockPanel>("SheetPanel").Visibility == Visibility.Visible;

        Wait(0.6);
        Shoot(window, work, "w1-welcome");
        Press("FirstButton");
        Same("Pair your camera", Title(), "pairing steps come first");
        Wait(0.2);
        Shoot(window, work, "w2-steps");
        Press("FirstButton");
        Check(Until(() => Title().StartsWith("Does the camera")), "the code is shown");
        Same("042 517", Part<TextBlock>("WelcomeCode").Text, "code");
        Wait(0.2);
        Shoot(window, work, "w3-code");
        Press("SecondButton");
        Check(Until(() => Title() == "Pairing didn't work"), "a wrong code stops pairing");
        Same(null, data.Current.WirelessCamera, "and nothing is remembered");
        Press("FirstButton");
        Until(() => Title().StartsWith("Does the camera"));
        Press("FirstButton");
        Check(Until(() => Part<TextBlock>("WelcomeText").Text.Contains("MENU/OK")), "the user is told to press MENU/OK");
        Wait(0.1);
        Shoot(window, work, "w4-connecting");

        Check(Until(Connected), "the photos appear after pairing");
        Same("X-E5", data.Current.WirelessCamera?.Name, "the camera is remembered");
        Check(Until(() => Shots().Count == 100 && ((OlderRow)Part<ItemsControl>("Sheet").Items[^1]).CanAsk), $"the newest shots are listed: {Shots().Count}");
        Wait(0.5);
        Same("DSCF3154", Shots()[0].Name, "newest first");
        Check(Part<Image>("InfoPicture").Source is not null, "the side panel shows the small picture");
        Check(Part<TextBlock>("SourceDetail").Text.StartsWith("100 newest shots listed"), Part<TextBlock>("SourceDetail").Text);
        Check(Shots()[0].Thumbnail is not null, "thumbnails");
        Check(Part<TextBlock>("InfoNote").Text.StartsWith("View large"), "full photos aren't fetched unasked");
        Same(0L, camera.Sent, "nothing was fetched");
        Shoot(window, work, "w5-sheet");

        window.ShowLarge();
        Check(Until(() => Shots()[0].FilmName is not null), "the large view fetches the photo and its recipe");
        Wait(0.2);
        Shoot(window, work, "w6-large");
        Press("CloseLargeButton");
        Same("", Part<TextBlock>("InfoNote").Text, "the recipe replaces the note");

        window.Toggle(Shots()[1]); window.Toggle(Shots()[2]);
        var before = Shots().Count;
        ((MainWindow)window).GetType().GetMethod("OnShowOlder", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(window, [window, new RoutedEventArgs()]);
        Check(Until(() => Shots().Count == 155), $"older shots on request: {Shots().Count}");
        Wait(0.2);
        Check(!Part<ItemsControl>("Sheet").Items.OfType<OlderRow>().Any(), "the button goes away at the end");
        Check(Shots()[1].IsSelected && Shots()[0].FilmName is not null, "listing more keeps the selection and details");

        var import = window.ImportSelected();
        while (!import.IsCompleted) Wait(0.05);
        Same(2, Directory.GetFiles(data.Current.Destination, "*", SearchOption.AllDirectories).Length, "imported");
        Check(Shots()[1] is { IsImported: true, IsSelected: false } && Shots()[2].FilmName is not null, "marked, with recipes read from the copies");
        Press("ProgressButton");

        // The connection drops during the second of three photos.
        foreach (var i in new[] { 4, 5, 6 }) window.Toggle(Shots()[i]);
        camera.DropAfterBytes = camera.Sent + Shots()[4].Files[0].Size + 10;
        import = window.ImportSelected();
        while (!import.IsCompleted) Wait(0.05);
        Check(Until(() => Title() == "The wireless connection was lost"), "a dropped connection is explained");
        Same(3, Directory.GetFiles(data.Current.Destination, "*", SearchOption.AllDirectories).Length, "the finished photo is kept, the broken one isn't");
        Check(Until(() => radios is { LinksOpen: 0, NetworksLeft: 1 }), "both radios are let go");
        Wait(0.2);
        Shoot(window, work, "w7-lost");
        Press("FirstButton");
        Check(Until(() => Connected() && Shots().Count >= 8, 8), "connecting again works");
        Same("DSCF3148 DSCF3149", string.Join(" ", Shots().Where(shot => shot.IsSelected).Select(shot => shot.Name).Order()), "the rest is still selected");
        Check(Shots()[4].IsImported, "the finished one is marked");

        Press("DisconnectButton");
        Check(Until(() => Title() == "Connect your camera" && radios.NetworksLeft == 2), "disconnecting returns to the start");
        Same(Visibility.Visible, Part<Button>("ThirdButton").Visibility, "another camera can be paired");

        radios.WifiFails = new CameraLinkException("Windows couldn't join the camera's Wi-Fi (the network is not available).");
        Press("FirstButton");
        Check(Until(() => Title() == "X-E5 didn't connect"), "a failure is explained");
        Same(0, radios.LinksOpen, "Bluetooth is let go after a failure");
        Same("Not connected", Part<TextBlock>("SourceDetail").Text, "the header agrees");
        Check(Part<Button>("FolderButton").IsEnabled, "folders can be opened again");
        Wait(0.2);
        Shoot(window, work, "w8-failed");
        radios.WifiFails = null;
        radios.Hangs = true;
        Press("FirstButton");
        Until(() => Part<TextBlock>("WelcomeText").Text.StartsWith("Looking for"));
        Press("SecondButton");
        Check(Until(() => Title() == "Connect your camera", 2), "connecting can be cancelled");

        // Closing the window mid-connection must still hang up properly.
        radios.Hangs = false;
        Press("FirstButton");
        Check(Until(Connected), "connected once more");
        var clock = Stopwatch.StartNew();
        window.Close();
        Check(radios is { LinksOpen: 0, NetworksLeft: 3 } && camera.SaidGoodbye, $"closing the window lets go of the camera: {radios.LinksOpen} {radios.NetworksLeft} {camera.SaidGoodbye}, {clock.ElapsedMilliseconds} ms");
        Same("", string.Join(", ", camera.Mistakes), "nothing the camera objects to");
    }
}
