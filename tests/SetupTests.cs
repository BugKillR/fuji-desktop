using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using FujiDesktop.Setup;
using Microsoft.Win32;

static partial class Program
{
    /// <summary>A PC of its own: folders inside the test's folder and a registry key nobody else uses.</summary>
    sealed class TestPc : IDisposable
    {
        private const string Keys = @"Software\FujiDesktop.Tests";
        private readonly string _name = Guid.NewGuid().ToString("N");
        public readonly Places Places;
        public readonly Installation Setup;

        public TestPc(string work, string name)
        {
            // People's folders have names in every language.
            var root = Path.Combine(work, $"{name} ışık 写真");
            if (Directory.Exists(root)) Directory.Delete(root, true);
            Places = new Places
            {
                Folder = Path.Combine(root, "Programs", "Fuji Desktop"), Desktop = Path.Combine(root, "Desktop"),
                StartMenu = Path.Combine(root, "Start"), Data = Path.Combine(root, "Data"), Key = $@"{Keys}\{_name}",
            };
            foreach (var folder in new[] { Places.Desktop, Places.Data }) Directory.CreateDirectory(folder);
            foreach (var file in new[] { "settings.json", "imported.json", "log.txt", "mine.txt" }) File.WriteAllText(Path.Combine(Places.Data, file), file);
            Setup = new Installation(Places);
        }

        public string File_(string name) => Path.Combine(Places.Folder, name);
        public string OnDesktop => Path.Combine(Places.Desktop, Installation.ShortcutFile);
        public string InStartMenu => Path.Combine(Places.StartMenu, Installation.ShortcutFile);
        public string Files => Directory.Exists(Places.Folder) ? string.Join(" ", Directory.GetFiles(Places.Folder).Select(Path.GetFileName).Order(StringComparer.Ordinal)) : "none";
        public object? Entry(string value) { using var key = Registry.CurrentUser.OpenSubKey(Places.Key); return key?.GetValue(value); }

        public void Dispose()
        {
            Registry.CurrentUser.DeleteSubKeyTree(Places.Key, false);
            using (var keys = Registry.CurrentUser.OpenSubKey(Keys)) if (keys is null || keys.SubKeyCount > 0) return;
            Registry.CurrentUser.DeleteSubKeyTree(Keys, false);
        }
    }

    static MemoryStream Package(params (string Name, string Text)[] files)
    {
        var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (name, text) in files) using (var entry = zip.CreateEntry(name).Open()) entry.Write(System.Text.Encoding.UTF8.GetBytes(text));
        stream.Position = 0;
        return stream;
    }

    static Exception? Caught(Action action) { try { action(); return null; } catch (Exception error) { return error; } }

    /// <summary>Starts a harmless program of Windows under another name, for tests about files in use.</summary>
    static Process RunAs(string file)
    {
        File.Copy(Path.Combine(Environment.SystemDirectory, "ping.exe"), file, true);
        var process = Process.Start(new ProcessStartInfo(file, "-n 60 127.0.0.1") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, WorkingDirectory = Path.GetTempPath() })!;
        Thread.Sleep(200);
        return process;
    }

    static MemoryStream First() => Package(("FujiDesktop.exe", "app 1"), ("Uninstall.exe", "remover 1"), ("old.dll", "old"), ("same.dll", "same 1"));
    static MemoryStream Second() => Package(("FujiDesktop.exe", "app 2"), ("Uninstall.exe", "remover 2"), ("new.dll", "new"), ("same.dll", "same 2"));

    static void SetupParts(string work)
    {
        const string firstFiles = "FujiDesktop.exe Uninstall.exe installed-files.txt old.dll same.dll", secondFiles = "FujiDesktop.exe Uninstall.exe installed-files.txt new.dll same.dll";
        using (var pc = new TestPc(work, "first"))
        {
            Same(null, pc.Setup.Installed, "nothing is installed at first");
            var steps = new List<double>();
            pc.Setup.Install(First(), "1.0.0", steps.Add);
            Check(!pc.Setup.IsOnDesktop, "the desktop is left alone");
            pc.Setup.ShowOnDesktop(true);
            Same(firstFiles, pc.Files, "the app's files are in place");
            Check(steps.Count > 2 && steps.SequenceEqual(steps.Order()) && steps[^1] == 1, "progress only goes up, and ends at the end");
            Check(!Directory.Exists(pc.Places.Folder + ".new"), "nothing is left beside the folder");
            Same("1.0.0", pc.Setup.Installed, "the version is known afterwards");
            Same(pc.File_("FujiDesktop.exe"), Shortcut.Target(pc.InStartMenu), "the Start menu opens the app");
            Same(pc.File_("FujiDesktop.exe"), Shortcut.Target(pc.OnDesktop), "the desktop too, once asked");
            Same("Fuji Desktop", pc.Entry("DisplayName"), "Windows lists it by name");
            Same($"\"{pc.File_("Uninstall.exe")}\"", pc.Entry("UninstallString"), "and knows how to remove it");
            Check(pc.Entry("EstimatedSize") is int, "and how big it is");

            File.WriteAllText(pc.File_("mine.jpg"), "a photo somebody put here");
            pc.Setup.Install(Second(), "2.0.0");
            Check(pc.Setup.IsOnDesktop, "an update keeps the shortcut on the desktop");
            pc.Setup.ShowOnDesktop(false);
            Same(secondFiles.Replace("new.dll", "mine.jpg new.dll"), pc.Files, "an update takes its old files away and leaves others alone");
            Same("app 2", File.ReadAllText(pc.File_("FujiDesktop.exe")), "the app is the new one");
            Same("2.0.0", pc.Setup.Installed, "and so is the version");
            Check(!File.Exists(pc.OnDesktop) && File.Exists(pc.InStartMenu), "it goes away when asked, and the Start menu keeps its own");
            Same("settings.json", File.ReadAllText(Path.Combine(pc.Places.Data, "settings.json")), "settings survive an update");

            File.AppendAllText(pc.File_("installed-files.txt"), "..\\..\\Data\\mine.txt\r\n" + Path.Combine(pc.Places.Data, "mine.txt") + "\r\n..\r\n");
            Shortcut.Create(pc.OnDesktop, Path.Combine(Environment.SystemDirectory, "notepad.exe"), "");
            pc.Setup.ShowOnDesktop(false);
            pc.Setup.Remove(withData: false);
            Same("mine.jpg", pc.Files, "removing deletes the app and nothing else");
            Check(File.Exists(Path.Combine(pc.Places.Data, "mine.txt")), "a list that names files elsewhere is not followed");
            Check(!File.Exists(pc.InStartMenu), "it is gone from the Start menu");
            Check(File.Exists(pc.OnDesktop), "a shortcut to something else stays");
            Check(File.Exists(Path.Combine(pc.Places.Data, "settings.json")), "settings stay unless asked");
            Same(null, pc.Setup.Installed, "it isn't installed any more");
            Same(null, pc.Entry("DisplayName"), "and Windows doesn't list it");
        }

        using (var pc = new TestPc(work, "trouble"))
        {
            pc.Setup.Install(First(), "1.0.0");
            pc.Setup.ShowOnDesktop(true);
            var whole = Second().ToArray();
            Check(Caught(() => pc.Setup.Install(new MemoryStream(whole[..(whole.Length / 2)]), "2.0.0")) is InvalidDataException, "a damaged setup is refused");
            Check(Caught(() => pc.Setup.Install(Package(("other.txt", "")), "2.0.0")) is InvalidDataException, "and so is one without the app");
            Check(Caught(() => pc.Setup.Install(Package(("FujiDesktop.exe", ""), ("..\\out.txt", "")), "2.0.0")) is InvalidDataException, "and one that writes elsewhere");
            Check(!File.Exists(Path.Combine(pc.Places.Folder, "..", "out.txt")), "nothing is written outside the folder");
            Same(firstFiles, pc.Files, "the installed version stays whole");
            Same("app 1|1.0.0", $"{File.ReadAllText(pc.File_("FujiDesktop.exe"))}|{pc.Setup.Installed}", "and unchanged");

            // Something else holds on to one file halfway through.
            using (File.Open(pc.File_("same.dll"), FileMode.Open, FileAccess.Read, FileShare.Read))
                Check(Caught(() => pc.Setup.Install(Second(), "2.0.0")) is IOException or UnauthorizedAccessException, "a file in use stops an update");
            Check(!Directory.Exists(pc.Places.Folder + ".new"), "which cleans up after itself");
            pc.Setup.Install(Second(), "2.0.0");
            Same(secondFiles, pc.Files, "and works the next time, with no old file forgotten");

            using (var running = RunAs(pc.File_("FujiDesktop.exe")))
            {
                Check(Caught(() => pc.Setup.Install(First(), "1.0.0")) is SetupException, "an app that is open isn't replaced");
                Check(Caught(() => pc.Setup.Remove(true)) is SetupException, "or removed");
                running.Kill(); running.WaitForExit();
            }
            Same(secondFiles, pc.Files, "all of it is still there");

            // Windows runs the uninstaller from the folder it has to delete.
            using (var running = RunAs(pc.File_("Uninstall.exe")))
            {
                pc.Setup.Remove(withData: true);
                Check(!Directory.Exists(pc.Places.Folder), "the uninstaller removes the folder it runs from");
                Same("mine.txt", string.Join(" ", Directory.GetFiles(pc.Places.Data).Select(Path.GetFileName)), "asked to, it forgets the settings, and only those");
                Check(!File.Exists(pc.OnDesktop), "its desktop shortcut is gone too");
                Same(1, Directory.GetFiles(Path.GetTempPath(), "FujiDesktop-removed-*").Length, "the running uninstaller waits among the temporary files");
                running.Kill(); running.WaitForExit();
            }
            Thread.Sleep(200);
            pc.Setup.Install(First(), "1.0.0");
            Same(0, Directory.GetFiles(Path.GetTempPath(), "FujiDesktop-removed-*").Length, "until the next setup clears it away");
            pc.Setup.Remove(false);
        }
    }

    static void SetupPages(string work)
    {
        var app = StartApp();
        using var pc = new TestPc(work, "pages");
        SetupWindow Open(MemoryStream? package, string version)
        {
            var window = new SetupWindow(pc.Setup, package, version) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -4000, Top = 0, ShowInTaskbar = false, ShowActivated = false };
            window.Show();
            Wait(0.1);
            return window;
        }
        T Part<T>(Window window, string name) => (T)window.FindName(name);
        string Page(Window window) => string.Join("|", new[] { "Main", "Side" }.Select(name => Part<Button>(window, name)).Where(button => button.IsVisible).Select(button => button.Content));
        string Heading(Window window) => Part<TextBlock>(window, "Heading").Text;
        // Through the window's own queue, as a real click arrives, so that what follows comes back to the window.
        void Press(Window window, string name) => window.Dispatcher.Invoke(() => Part<Button>(window, name).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)));
        void Finish(Window window) { var clock = Stopwatch.StartNew(); do Wait(0.05); while (Part<FrameworkElement>(window, "Busy").IsVisible && clock.Elapsed.TotalSeconds < 20); }

        bool HasOption(Window window) => Part<CheckBox>(window, "Option").IsVisible;

        var first = Open(First(), "1.0.0");
        Same("Install|Cancel", Page(first), "a new PC is offered the app");
        Same("Add a shortcut to the desktop|True|True", $"{Part<CheckBox>(first, "Option").Content}|{HasOption(first)}|{Part<CheckBox>(first, "Option").IsChecked}", "with a shortcut on the desktop, unless somebody unticks it");
        Shoot(first, work, "s1-install");
        first.Close();
        Check(!File.Exists(pc.OnDesktop), "leaving without installing puts nothing on the desktop");
        // Many small files, so that the page in between can be seen.
        first = Open(Package([("FujiDesktop.exe", "app 1"), ("Uninstall.exe", "remover"), .. Enumerable.Range(0, 500).Select(i => ($"part{i}.dll", new string('x', 4000)))]), "1.0.0");
        Press(first, "Main");
        Wait(0.25);
        Check(Part<FrameworkElement>(first, "Busy").IsVisible && !Part<FrameworkElement>(first, "Buttons").IsVisible, "while it works there is nothing to press");
        first.Close();
        Check(first.IsVisible, "and the window can't be closed");
        Shoot(first, work, "s2-installing");
        Finish(first);
        Same("Fuji Desktop is ready|Open Fuji Desktop|Close", $"{Heading(first)}|{Page(first)}", "then the app can be opened");
        Check(!HasOption(first), "and nothing else is asked");
        Shoot(first, work, "s3-installed");
        Check(pc.Setup.IsOnDesktop, "the shortcut is there");
        Same("1.0.0", pc.Setup.Installed, "and the app really is installed");
        Press(first, "Side");
        Check(!first.IsVisible, "the window closes");

        var again = Open(First(), "1.0.0");
        Same("Install again|Cancel", Page(again), "the same version repairs");
        Same(true, Part<CheckBox>(again, "Option").IsChecked, "a shortcut that is there stays ticked");
        Shoot(again, work, "s4-again");
        Part<CheckBox>(again, "Option").IsChecked = false;
        Press(again, "Main");
        Finish(again);
        Check(!File.Exists(pc.OnDesktop), "without the tick it goes away");
        again.Close();

        again = Open(First(), "1.0.0");
        Same(false, Part<CheckBox>(again, "Option").IsChecked, "and doesn't come back by itself");
        // A folder in its place, as a stand-in for a desktop that Windows protects.
        Directory.CreateDirectory(pc.OnDesktop);
        Part<CheckBox>(again, "Option").IsChecked = true;
        Press(again, "Main");
        Finish(again);
        Same("Fuji Desktop is ready|Open Fuji Desktop|Close", $"{Heading(again)}|{Page(again)}", "a protected desktop doesn't stop the installation");
        Check(Part<TextBlock>(again, "Detail").Text.StartsWith("Windows didn't allow"), "and the page says so");
        Shoot(again, work, "s9-protected");
        again.Close();
        Directory.Delete(pc.OnDesktop);

        var update = Open(Second(), "2.0.0");
        Same("Update|Cancel", Page(update), "another version updates");
        Shoot(update, work, "s5-update");
        using (var running = RunAs(pc.File_("FujiDesktop.exe")))
        {
            Press(update, "Main");
            Finish(update);
            Same("Try again|Close", Page(update), "an open app has to be closed first");
            Check(Part<TextBlock>(update, "Detail").Text.StartsWith("Fuji Desktop is open"), "and the page says so");
            Shoot(update, work, "s6-open");
            running.Kill(); running.WaitForExit();
        }
        Thread.Sleep(200);
        Press(update, "Main");
        Finish(update);
        Same("2.0.0", pc.Setup.Installed, "trying again finishes the update");
        update.Close();

        var remove = Open(null, "2.0.0");
        Same("Remove Fuji Desktop?|Remove|Cancel", $"{Heading(remove)}|{Page(remove)}", "without a package it removes");
        Same(false, Part<CheckBox>(remove, "Option").IsChecked, "and keeps the settings by default");
        Shoot(remove, work, "s7-remove");
        Press(remove, "Main");
        Finish(remove);
        Same("Fuji Desktop is removed|Close", $"{Heading(remove)}|{Page(remove)}", "then only closing is left");
        Shoot(remove, work, "s8-removed");
        remove.Close();
        Check(!Directory.Exists(pc.Places.Folder), "it really is gone");
        app.Shutdown();
    }
}
