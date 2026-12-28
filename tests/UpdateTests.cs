using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using FujiDesktop;
using FujiDesktop.App;

static partial class Program
{
    /// <summary>Stands in for GitHub, so that the tests stay off the internet.</summary>
    sealed class FakeGitHub(byte[] setup) : HttpMessageHandler
    {
        public string Tag = "v2.1.0";
        public string Sum = Convert.ToHexString(SHA256.HashData(setup)).ToLowerInvariant();
        public bool Offline, Silent;
        public int Pause;
        public readonly List<string> Asked = [];

        public string Answer => $$"""
            {"tag_name":"{{Tag}}","assets":[{"name":"THIRD-PARTY.txt","size":1},{"name":"FujiDesktopSetup.exe","size":{{setup.Length}},"digest":"sha256:{{Sum}}",
            "browser_download_url":"https://github.com/BugKillR/fuji-desktop/releases/download/{{Tag}}/FujiDesktopSetup.exe"}]}
            """;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            Asked.Add($"{request.RequestUri} {request.Headers}");
            if (Offline) throw new HttpRequestException("No such host is known.");
            if (Silent) await Task.Delay(Timeout.Infinite, cancel);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = request.RequestUri!.Host == "api.github.com" ? new StringContent(Answer) : new StreamContent(new OneWay(setup, setup.Length / 40, Pause)),
            };
        }
    }

    static byte[] FakeSetup() { var setup = new byte[400_000]; new Random(5).NextBytes(setup); return setup; }

    static void UpdateParts(string work)
    {
        var temporary = Path.Combine(work, "update-temp");
        if (Directory.Exists(temporary)) Directory.Delete(temporary, true);
        Directory.CreateDirectory(temporary);
        var setup = FakeSetup();
        var web = new FakeGitHub(setup);
        using var updater = new Updater(new Version(2, 0, 9, 0), web, temporary) { Patience = TimeSpan.FromSeconds(1) };
        T Run<T>(Func<Task<T>> work) => Task.Run(work).GetAwaiter().GetResult();
        Exception? Failure(Func<Task> work) { try { Task.Run(work).GetAwaiter().GetResult(); return null; } catch (Exception error) { return error; } }
        Update? Read(string answer) => Updater.Read(answer, new Version(2, 0, 9));
        int Left() => Directory.GetDirectories(temporary).Length;

        var update = Run(() => updater.Find(default))!;
        Same("2.1.0", update.Version.ToString(), "a newer version is found");
        Check(!web.Asked[0].Contains(Environment.UserName, StringComparison.OrdinalIgnoreCase) && web.Asked[0].Contains("User-Agent: FujiDesktop/2.0.9"), $"and only the app's own name is told: {web.Asked[0]}");
        foreach (var (tag, newer) in new[] { ("v2.0.9", false), ("v2.0.8", false), ("v1.9.9", false), ("v2.0.10", true), ("v2.1", true), ("v3.0.0", true), ("nightly", false) })
            Same(newer, Read(new FakeGitHub(setup) { Tag = tag }.Answer) is not null, $"{tag} after 2.0.9");
        Same(null, Read(web.Answer.Replace("github.com/BugKillR", "github.com/Somebody")), "a file from somewhere else isn't taken");
        Same(null, Read(web.Answer.Replace("sha256:", "md5:")), "nor one without a checksum");
        Same(null, Read(web.Answer.Replace("FujiDesktopSetup.exe\",\"size", "Other.exe\",\"size")), "a version without its setup isn't offered yet");

        var parts = new List<double>();
        var path = Run(() => updater.Download(update, parts.Add, default));
        Check(File.ReadAllBytes(path).SequenceEqual(setup) && Path.GetFileName(path) == "FujiDesktopSetup.exe", "the setup arrives whole");
        Check(parts.Count > 10 && parts[^1] == 1 && parts.SequenceEqual(parts.Order()), "and tells how far it is");
        updater.ClearLeftovers();
        Same(0, Left(), "it is cleaned up later");

        Check(Failure(() => updater.Download(update with { Sha256 = new string('0', 64) }, null, default)) is InvalidDataException, "a changed file is refused");
        Check(Failure(() => updater.Download(update with { Size = setup.Length + 1 }, null, default)) is InvalidDataException, "one that broke off too");
        Check(Failure(() => updater.Download(update with { Size = 1000 }, null, default)) is InvalidDataException, "and one that is too long");
        Check(Failure(() => updater.Download(update, null, new CancellationToken(true))) is OperationCanceledException, "a download can be cancelled");
        web.Silent = true;
        Check(Failure(() => updater.Find(default)) is IOException && Failure(() => updater.Download(update, null, default)) is IOException, "nobody waits forever for an answer");
        Same(0, Left(), "failed downloads leave nothing behind");
        Check(!Updater.IsInstalled(work), "a copy the setup didn't install isn't updated");
    }

    static void UpdatePages(string work)
    {
        var app = StartApp();
        app.DispatcherUnhandledException += (_, e) => { Check(false, $"window error: {e.Exception}"); e.Handled = true; };
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        var web = new FakeGitHub(FakeSetup());
        var started = new List<string>();
        MainWindow Open()
        {
            var window = new MainWindow(new AppData(Path.Combine(work, "update-data"))) { FindCameras = () => [], StartSetup = started.Add, WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = 0, ShowInTaskbar = false, ShowActivated = false };
            window.Show();
            return window;
        }
        void Watch(MainWindow window) { _ = window.WatchForUpdates(new Updater(new Version(2, 0, 9), web, work)); Wait(0.8); }
        T Part<T>(MainWindow window, string name) => (T)window.FindName(name);
        string Page(MainWindow window) => !Part<Grid>(window, "UpdatePage").IsVisible ? "none"
            : string.Join("|", new[] { Part<TextBlock>(window, "UpdateHeading").Text }.Concat(new[] { "UpdateMain", "UpdateSide" }.Select(name => Part<Button>(window, name)).Where(button => button.IsVisible).Select(button => (string)button.Content)));
        void Press(MainWindow window, string name) { Part<Button>(window, name).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); Wait(0.1); }
        void Escape(MainWindow window) { window.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, 0, Key.Escape) { RoutedEvent = Keyboard.PreviewKeyDownEvent }); Wait(0.1); }
        bool Button_(MainWindow window) => Part<Button>(window, "UpdateButton").IsVisible;

        web.Tag = "v2.0.9";
        var window = Open();
        Watch(window);
        Same("none|False", $"{Page(window)}|{Button_(window)}", "the newest version has nothing to say");
        web.Offline = true;
        Wait(0.1);
        for (var i = 0; i < 3; i++) { _ = window.LookForUpdate(ask: true); Wait(0.3); }
        Same(1, File.ReadAllLines(Path.Combine(work, "update-data", "log.txt")).Count(line => line.Contains("No such host")), "and only noted once");
        Same("none|False", $"{Page(window)}|{Button_(window)}", "being offline isn't mentioned");
        web.Offline = false;
        web.Tag = "v2.1.0";
        _ = window.LookForUpdate(ask: false); Wait(0.5);
        Same("none|True", $"{Page(window)}|{Button_(window)}", "an update that comes out later only shows a button");
        window.Close();

        window = Open();
        Watch(window);
        Same("Update available|Update|Later", Page(window), "when the app opens, it asks");
        Check(Part<TextBlock>(window, "UpdateDetail").Text.StartsWith("Fuji Desktop 2.1.0 is here. You have 2.0.9."), "and names both versions");
        Wait(0.4);
        Shoot(window, work, "u1-ask");
        Escape(window);
        Same("none|True", $"{Page(window)}|{Button_(window)}", "Esc is as good as Later");
        Shoot(window, work, "u2-later");
        window.Width = 900; Wait(0.3);
        Shoot(window, work, "u3-narrow");
        window.Width = 1440; Wait(0.2);

        web.Pause = 60;
        Press(window, "UpdateButton");
        Wait(0.8);
        Same("Updating|Cancel", Page(window), "the button updates right away");
        Check(Part<ProgressBar>(window, "UpdateMeter").Value is > 0 and < 1 && Part<TextBlock>(window, "UpdatePercent").Text is not "Downloading, 0%", "and shows how far it is");
        Shoot(window, work, "u4-downloading");
        Press(window, "UpdateSide"); Wait(0.4);
        Same("none|0", $"{Page(window)}|{started.Count}", "Cancel stops it");

        web.Pause = 0;
        web.Offline = true;
        Press(window, "UpdateButton"); Wait(0.5);
        Same("The update didn't work|Try again|Later", Page(window), "a failed download is explained");
        Shoot(window, work, "u5-failed");
        Press(window, "UpdateSide");
        web.Offline = false;

        // An import comes first.
        var bytes = Samples.Picture(1, 60, 40);
        var file = new PhotoFile("1", "/DCIM", "DSCF0001.JPG", bytes.Length, new DateTime(2026, 12, 24));
        var data = Path.Combine(work, "update-import");
        ((AppData)typeof(MainWindow).GetField("_data", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(window)!).Current.Destination = data;
        _ = window.OpenSource(new FakeCamera([(file, bytes, null)]) { Tamper = (_, _) => new OneWay(bytes, Math.Max(1, bytes.Length / 10), 100) }, 1);
        List<Shot> Shots() => (List<Shot>)typeof(MainWindow).GetField("_shots", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(window)!;
        for (var i = 0; i < 60 && Shots().Count == 0; i++) Wait(0.1);
        var shots = Shots();
        window.Toggle(shots[0]);
        var import = window.ImportSelected();
        Wait(0.2);
        Check(!import.IsCompleted && !Part<Button>(window, "UpdateButton").IsEnabled, "nothing updates during an import");
        _ = window.InstallUpdate();
        Same("none", Page(window), "not even when asked to");
        for (var i = 0; i < 100 && !import.IsCompleted; i++) Wait(0.1);
        Check(import.IsCompletedSuccessfully && Part<Button>(window, "UpdateButton").IsEnabled, "afterwards it can");

        var closed = false;
        window.Closed += (_, _) => closed = true;
        Press(window, "UpdateButton");
        for (var i = 0; i < 40 && !closed; i++) Wait(0.1);
        Check(closed && started.Count == 1 && File.Exists(started[0]), "then the setup is started and the app closes");
        foreach (var setup in started) Directory.Delete(Path.GetDirectoryName(setup)!, true);
        app.Shutdown();
    }
}
