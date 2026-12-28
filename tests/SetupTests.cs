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
            Check(!Directory.Exists(pc.Places.Folder + ".setup-unpacking"), "nothing is left beside the folder");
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

        using (var pc = new TestPc(work, "places"))
        {
            string Files(string folder) => Directory.Exists(folder) ? string.Join(" ", Directory.GetFiles(folder).Select(Path.GetFileName).Order(StringComparer.Ordinal)) : "none";
            var root = Path.GetDirectoryName(pc.Places.Desktop)!;
            string apps = Path.Combine(root, "My apps"), chosen = Path.Combine(apps, "Fuji Desktop"), other = Path.Combine(root, "Other", "fuji desktop");
            Directory.CreateDirectory(apps);
            Directory.CreateDirectory(other);
            File.WriteAllText(Path.Combine(apps, "same.dll"), "not ours");
            Same($"{pc.Places.Folder}|True|False", $"{pc.Setup.Folder}|{pc.Setup.IsSuggested}|{pc.Setup.IsChosen}", "one place is suggested");
            pc.Setup.Choose(apps);
            Same($"{chosen}|False|True", $"{pc.Setup.Folder}|{pc.Setup.IsSuggested}|{pc.Setup.IsChosen}", "in another one the app gets a folder of its own");
            Same("same.dll", Files(apps), "and choosing leaves nothing behind");
            pc.Setup.Choose(chosen + "\\");
            Same(chosen, pc.Setup.Folder, "but not a second one inside its own");
            pc.Setup.Unchoose();
            Same(pc.Places.Folder, pc.Setup.Folder, "the suggestion can be taken after all");
            Check(Caught(() => pc.Setup.Choose(Path.Combine(apps, "same.dll", "x"))) is SetupException, "a folder that can't be made is refused");
            Same(pc.Places.Folder, pc.Setup.Folder, "and not remembered");

            pc.Setup.Choose(apps);
            pc.Setup.Install(First(), "1.0.0");
            pc.Setup.ShowOnDesktop(true);
            Same(firstFiles, Files(chosen), "the app goes where somebody chose");
            Same("none", pc.Files, "and not to the suggested place");
            Same($"{chosen}|\"{Path.Combine(chosen, "Uninstall.exe")}\"", $"{pc.Entry("InstallLocation")}|{pc.Entry("UninstallString")}", "Windows knows where that is");
            Same(Path.Combine(chosen, "FujiDesktop.exe"), Shortcut.Target(pc.InStartMenu), "and so does the Start menu");

            var next = new Installation(pc.Places);
            Same($"{chosen}|1.0.0|False|True", $"{next.Folder}|{next.Installed}|{next.Moves}|{next.IsOnDesktop}", "the next setup finds it there");
            next.Install(Second(), "2.0.0");
            Same(secondFiles, Files(chosen), "and updates it in place");
            Same("none", pc.Files, "without a second copy");

            File.WriteAllText(Path.Combine(chosen, "mine.jpg"), "a photo somebody put here");
            File.WriteAllText(Path.Combine(other, "same.dll"), "not ours");
            next.Choose(other);
            Check(next.Moves && next.Installed == "2.0.0", "an installed app can move");
            Check(Caught(() => next.Install(First(), "3.0.0")) is SetupException, "but never over somebody's files");
            Same("not ours|same.dll", $"{File.ReadAllText(Path.Combine(other, "same.dll"))}|{Files(other)}", "which stay as they were");
            Same(secondFiles.Replace("new.dll", "mine.jpg new.dll"), Files(chosen), "and so does the app");
            File.Delete(Path.Combine(other, "same.dll"));
            File.WriteAllText(Path.Combine(other, "note.txt"), "not ours");
            using (var running = RunAs(Path.Combine(chosen, "FujiDesktop.exe")))
            {
                Check(Caught(() => next.Install(First(), "3.0.0")) is SetupException, "an app that is open doesn't move");
                running.Kill(); running.WaitForExit();
            }
            Thread.Sleep(200);
            next.Install(First(), "3.0.0");
            Same("mine.jpg", Files(chosen), "moving takes the app out of the old folder and nothing else");
            Same(firstFiles.Replace("old.dll", "note.txt old.dll"), Files(other), "into the new one");
            Check(!next.Moves && next.IsOnDesktop, "the shortcut on the desktop comes along");
            Same(Path.Combine(other, "FujiDesktop.exe"), Shortcut.Target(pc.OnDesktop), "and opens the app in its new place");
            Same($"{other}|3.0.0", $"{pc.Entry("InstallLocation")}|{next.Installed}", "Windows knows the new place");

            // A removal that was cut short after the app itself was gone.
            File.Delete(Path.Combine(other, "FujiDesktop.exe"));
            Same($"{other}|", $"{new Installation(pc.Places).Folder}|{new Installation(pc.Places).Installed}", "half an app is still found");
            new Installation(pc.Places).Install(First(), "3.0.0");
            new Installation(pc.Places, other + "\\").Remove(withData: false);
            Same("note.txt", Files(other), "removing empties only what the app brought");
            Same("same.dll|not ours", $"{Files(apps)}|{File.ReadAllText(Path.Combine(apps, "same.dll"))}", "and never touches the folder around it");
            Check(!File.Exists(pc.InStartMenu) && !File.Exists(pc.OnDesktop) && pc.Entry("InstallLocation") is null, "no trace of the app is left");
            Same(pc.Places.Folder, new Installation(pc.Places).Folder, "and the suggested place is suggested again");
        }

        Same(null, Installation.CopyFor(@"C:\Apps\Uninstall.exe", @"c:\Temp\"), "on one drive the uninstaller can step aside");
        Check(Installation.CopyFor(@"D:\Apps\Uninstall.exe", @"C:\Temp\") is { } copy && Path.GetDirectoryName(copy) == @"C:\Temp" && Path.GetFileName(copy).StartsWith("FujiDesktop-removed-"), "from another one it sends a copy, which the next setup clears away");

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
            Check(!Directory.Exists(pc.Places.Folder + ".setup-unpacking"), "which cleans up after itself");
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

        string Shown(Window window) => Part<TextBlock>(window, "PlacePath").Text.Replace('\u00A0', ' ');
        bool HasOption(Window window) => Part<CheckBox>(window, "Option").IsVisible;

        var first = Open(First(), "1.0.0");
        Same("Install|Cancel", Page(first), "a new PC is offered the app");
        Same("Add a shortcut to the desktop|True|True", $"{Part<CheckBox>(first, "Option").Content}|{HasOption(first)}|{Part<CheckBox>(first, "Option").IsChecked}", "with a shortcut on the desktop, unless somebody unticks it");
        Same($"Install to (recommended)|{pc.Places.Folder}|True", $"{Part<TextBlock>(first, "PlaceLabel").Text}|{Shown(first)}|{Part<FrameworkElement>(first, "Place").IsVisible}", "and a recommended folder");
        Check(!Part<Button>(first, "Reset").IsVisible, "with nothing to take back yet");
        Shoot(first, work, "s1-install");
        var apps = Path.Combine(Path.GetDirectoryName(pc.Places.Desktop)!, "My apps");
        Directory.CreateDirectory(apps);
        string? begun = null;
        first.Pick = start => { begun = start; return null; };
        Press(first, "Change");
        Same($"{Path.GetDirectoryName(pc.Places.Desktop)}|{pc.Places.Folder}", $"{begun}|{Shown(first)}", "changing one's mind changes nothing");
        Part<CheckBox>(first, "Option").IsChecked = false;
        first.Pick = _ => apps;
        Press(first, "Change");
        Same($"Install to|{Path.Combine(apps, "Fuji Desktop")}|Install|Cancel", $"{Part<TextBlock>(first, "PlaceLabel").Text}|{Shown(first)}|{Page(first)}", "another folder can be chosen");
        Same(false, Part<CheckBox>(first, "Option").IsChecked, "which leaves the box as it was");
        Shoot(first, work, "s10-chosen");
        var file = Path.Combine(apps, "file");
        File.WriteAllText(file, "");
        first.Pick = _ => Path.Combine(file, "x");
        Press(first, "Change");
        Check(Part<TextBlock>(first, "Detail").Text.StartsWith("Windows doesn't allow") && Shown(first) == Path.Combine(apps, "Fuji Desktop"), "a folder that doesn't work is explained, and the last one stays");
        Shoot(first, work, "s11-refused");
        Press(first, "Reset");
        Same($"{pc.Places.Folder}|False", $"{Shown(first)}|{Part<Button>(first, "Reset").IsVisible}", "and the recommended one is a click away");
        first.Close();
        Check(!File.Exists(pc.OnDesktop), "leaving without installing puts nothing on the desktop");
        // Many small files, so that the page in between can be seen.
        first = Open(Package([("FujiDesktop.exe", "app 1"), ("Uninstall.exe", "remover"), .. Enumerable.Range(0, 500).Select(i => ($"part{i}.dll", new string('x', 4000)))]), "1.0.0");
        Press(first, "Main");
        Wait(0.25);
        Check(Part<FrameworkElement>(first, "Busy").IsVisible && !Part<FrameworkElement>(first, "Buttons").IsVisible, "while it works there is nothing to press");
        first.Close();
        Check(first.IsVisible, "and the window can't be closed");
        Check(!Part<FrameworkElement>(first, "Place").IsVisible, "or the folder changed");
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

        // Started by the app itself: it waits for the app to close, asks nothing and opens it again.
        var (waited, onDesktop) = (false, pc.Setup.IsOnDesktop);
        string? opened = null;
        var unasked = new SetupWindow(pc.Setup, Package([("FujiDesktop.exe", "app 3"), ("Uninstall.exe", "remover"), .. Enumerable.Range(0, 300).Select(i => ($"part{i}.dll", new string('x', 4000)))]), "3.0.0", () => { Thread.Sleep(300); waited = true; })
            { WindowStartupLocation = WindowStartupLocation.Manual, Left = -4000, Top = 0, ShowInTaskbar = false, ShowActivated = false, Launch = app => opened = app };
        unasked.Show();
        Wait(0.25);
        Check(Part<FrameworkElement>(unasked, "Busy").IsVisible && !waited && pc.Setup.Installed == "2.0.0", "an update from within the app waits for the app to close");
        Shoot(unasked, work, "s13-unasked");
        for (var i = 0; i < 100 && unasked.IsVisible; i++) Wait(0.1);
        Same($"3.0.0|{pc.Setup.App}|False", $"{pc.Setup.Installed}|{opened}|{unasked.IsVisible}", "then installs and opens it by itself");
        Same(onDesktop, pc.Setup.IsOnDesktop, "and leaves the desktop as it was");

        update = Open(First(), "3.0.0");
        update.Pick = _ => apps;
        Press(update, "Change");
        Same("Move|Cancel", Page(update), "an installed app can move to another folder");
        Shoot(update, work, "s12-move");
        Press(update, "Main");
        Finish(update);
        Same($"Fuji Desktop is ready|{Path.Combine(apps, "Fuji Desktop")}|none", $"{Heading(update)}|{pc.Entry("InstallLocation")}|{pc.Files}", "and really does");
        update.Close();

        var remove = Open(null, "2.0.0");
        Same("Remove Fuji Desktop?|Remove|Cancel", $"{Heading(remove)}|{Page(remove)}", "without a package it removes");
        Same(false, Part<CheckBox>(remove, "Option").IsChecked, "and keeps the settings by default");
        Check(!Part<FrameworkElement>(remove, "Place").IsVisible, "and has no folder to choose");
        Shoot(remove, work, "s7-remove");
        Press(remove, "Main");
        Finish(remove);
        Same("Fuji Desktop is removed|Close", $"{Heading(remove)}|{Page(remove)}", "then only closing is left");
        Shoot(remove, work, "s8-removed");
        remove.Close();
        Check(!Directory.Exists(Path.Combine(apps, "Fuji Desktop")) && File.Exists(file), "it really is gone, and nothing else");
        app.Shutdown();
    }
}
