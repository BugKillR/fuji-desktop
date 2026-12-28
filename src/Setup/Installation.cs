using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using Microsoft.Win32;

namespace FujiDesktop.Setup;

/// <summary>Where the app and its shortcuts go. All of it belongs to the user, so no administrator is needed.</summary>
public sealed class Places
{
    private static string Special(Environment.SpecialFolder folder) => Environment.GetFolderPath(folder);

    /// <summary>The suggested place for the app. People can choose another one.</summary>
    public string Folder { get; set; } = Path.Combine(Special(Environment.SpecialFolder.LocalApplicationData), "Programs", "Fuji Desktop");
    public string Desktop { get; set; } = Special(Environment.SpecialFolder.DesktopDirectory);
    public string StartMenu { get; set; } = Special(Environment.SpecialFolder.Programs);
    /// <summary>What the app itself remembers: settings, import history and log.</summary>
    public string Data { get; set; } = Path.Combine(Special(Environment.SpecialFolder.LocalApplicationData), "FujiDesktop");
    /// <summary>The entry in Windows' list of installed apps.</summary>
    public string Key { get; set; } = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\FujiDesktop";
}

/// <summary>A reason not to go on that the user can do something about.</summary>
public sealed class SetupException(string message) : Exception(message);

/// <summary>Puts the app on this PC and takes it off again. It only ever deletes files it installed itself.</summary>
public sealed class Installation
{
    /// <summary>The app always gets a folder of this name to itself, so that its files don't end up among others.</summary>
    public const string FolderName = "Fuji Desktop";
    public const string AppFile = "FujiDesktop.exe", RemoverFile = "Uninstall.exe", ListFile = "installed-files.txt", ShortcutFile = "Fuji Desktop.lnk";
    private const string Leftover = "FujiDesktop-removed-", Unpacking = ".setup-unpacking", About = "Photos and videos from your Fujifilm camera";
    private static readonly string[] DataFiles = ["settings.json", "imported.json", "log.txt"];
    private readonly Places _places;
    private readonly string _first;

    /// <param name="own">The folder the uninstaller is in. Without it, the app stays where it is, or goes to the suggested place.</param>
    public Installation(Places places, string? own = null)
    {
        _places = places;
        Folder = own is not null && File.Exists(Path.Combine(own, ListFile)) ? Path.GetFullPath(own).TrimEnd('\\') : Home ?? places.Folder;
        _first = Folder;
    }

    /// <summary>Where the app goes.</summary>
    public string Folder { get; private set; }

    /// <summary>Somebody chose another folder than the one that was offered.</summary>
    public bool IsChosen => !IsSame(Folder, _first);

    public bool IsSuggested => IsSame(Folder, _places.Folder);

    public string App => Path.Combine(Folder, AppFile);

    /// <summary>Where the app is now, even if an installation or removal was cut short there. Null if it isn't on this PC.</summary>
    private string? Home
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(_places.Key);
            return key?.GetValue("InstallLocation") is string { Length: > 0 } folder
                && (File.Exists(Path.Combine(folder, AppFile)) || File.Exists(Path.Combine(folder, ListFile))) ? folder : null;
        }
    }

    /// <summary>The app is on this PC, and installing takes it to another folder.</summary>
    public bool Moves => Home is { } home && !IsSame(home, Folder);

    private string DesktopShortcut => Path.Combine(_places.Desktop, ShortcutFile);
    private string StartMenuShortcut => Path.Combine(_places.StartMenu, ShortcutFile);

    /// <summary>The version on this PC, or null if the app isn't installed.</summary>
    public string? Installed
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(_places.Key);
            return Home is { } home && File.Exists(Path.Combine(home, AppFile)) ? key?.GetValue("DisplayVersion") as string : null;
        }
    }

    public bool IsOnDesktop => IsOurs(DesktopShortcut);

    /// <summary>A new app comes with a shortcut on the desktop. Someone who took it away doesn't get it back with an update.</summary>
    public bool BelongsOnDesktop => Installed is null || IsOnDesktop;

    /// <summary>Sends the app to a folder of its own inside the one somebody picked.</summary>
    public void Choose(string picked)
    {
        var folder = Path.GetFullPath(picked);
        folder = IsSame(Path.GetFileName(folder.TrimEnd('\\')), FolderName) ? folder.TrimEnd('\\') : Path.Combine(folder, FolderName);
        RequireAllowed(folder);
        Folder = folder;
    }

    /// <summary>Goes back to the folder that was offered.</summary>
    public void Unchoose() => Folder = _first;

    /// <param name="package">The app's files, as a zip file.</param>
    /// <param name="progress">Told how much is done, from 0 to 1.</param>
    public void Install(Stream package, string version, Action<double>? progress = null)
    {
        var home = Home;
        var moves = Moves;
        RequireClosed(home);
        RequireClosed(Folder);
        ClearLeftovers();
        // Unpacked beside the old version first. If the disk is full or the setup is damaged, the old one is still whole.
        var fresh = Folder + Unpacking;
        DeleteFolder(fresh);
        try
        {
            var names = Unpack(package, fresh, progress);
            RequireClosed(home);
            RequireClosed(Folder);
            var before = Listed(Folder);
            if (home is null || moves) RequireFree(names.Except(before, StringComparer.OrdinalIgnoreCase));
            Directory.CreateDirectory(Folder);
            // Names the old files and the new ones until all are in place, so that nothing is forgotten if this is cut short.
            WriteList(before.Union(names, StringComparer.OrdinalIgnoreCase));
            foreach (var name in before.Except(names, StringComparer.OrdinalIgnoreCase)) Discard(Path.Combine(Folder, name));
            foreach (var name in names)
            {
                var target = Path.Combine(Folder, name);
                Discard(target);
                Patiently(() => File.Move(Path.Combine(fresh, name), target));
            }
            WriteList(names);
        }
        finally { DeleteFolder(fresh); }

        Directory.CreateDirectory(_places.StartMenu);
        Shortcut.Create(StartMenuShortcut, App, About);
        if (moves)
        {
            // The window decides about the desktop afterwards. Until then a shortcut that was there keeps working.
            try { if (IsOnDesktop) Shortcut.Create(DesktopShortcut, App, About); }
            catch (Exception) { }
            // Windows learns the new place last. If this is cut short, the next try still knows the old one.
            TakeOut(home!);
        }
        Register(version);
        progress?.Invoke(1);
    }

    /// <summary>Puts a shortcut on the desktop, or takes it away.</summary>
    public void ShowOnDesktop(bool show)
    {
        if (show) Shortcut.Create(DesktopShortcut, App, About);
        else if (IsOnDesktop) Discard(DesktopShortcut);
    }

    /// <param name="withData">Also forget the settings, the import history and the log. Photos and videos always stay.</param>
    public void Remove(bool withData)
    {
        RequireClosed(Folder);
        ClearLeftovers();
        TakeOut(Folder, () =>
        {
            foreach (var shortcut in new[] { StartMenuShortcut, DesktopShortcut }) if (IsOurs(shortcut)) Discard(shortcut);
            if (withData)
            {
                foreach (var name in DataFiles) Discard(Path.Combine(_places.Data, name));
                DeleteIfEmpty(_places.Data);
            }
            // Until here Windows still lists the app, so removing can be tried again if something went wrong.
            Registry.CurrentUser.DeleteSubKeyTree(_places.Key, throwOnMissingSubKey: false);
        });
    }

    /// <summary>Deletes the app's own files from a folder, and the folder if nothing else is in it.</summary>
    /// <param name="meanwhile">Done while the uninstaller and the list of files are still there.</param>
    private static void TakeOut(string folder, Action? meanwhile = null)
    {
        var last = new[] { RemoverFile, ListFile };
        foreach (var name in Listed(folder).Except(last, StringComparer.OrdinalIgnoreCase)) Discard(Path.Combine(folder, name));
        meanwhile?.Invoke();
        foreach (var name in last) Discard(Path.Combine(folder, name));
        DeleteIfEmpty(folder);
    }

    /// <summary>A program that runs can be moved out of its folder, but only within its own drive. From another one, a copy has to do the removing.</summary>
    /// <returns>Where to put that copy, or null if none is needed.</returns>
    public static string? CopyFor(string remover, string temporary) =>
        IsSame(Path.GetPathRoot(Path.GetFullPath(remover)), Path.GetPathRoot(Path.GetFullPath(temporary))) ? null
        : Path.Combine(temporary, $"{Leftover}{Guid.NewGuid():N}.exe");

    /// <summary>Tries it out where the folder would go, because Windows has many reasons to refuse.</summary>
    private static void RequireAllowed(string folder)
    {
        var place = folder;
        while (!Directory.Exists(place) && !File.Exists(place))
            place = Path.GetDirectoryName(place) ?? throw new SetupException("That folder can't be found. Choose another one.");
        var trial = Path.Combine(place, $"FujiDesktop-{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(trial);
            DeleteFolder(trial);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new SetupException("Windows doesn't allow installing in that folder. Choose another one.");
        }
    }

    /// <summary>Somebody else's files are never replaced, whatever they are called.</summary>
    private void RequireFree(IEnumerable<string> names)
    {
        if (names.Select(name => Path.Combine(Folder, name)).Any(path => File.Exists(path) || Directory.Exists(path)))
            throw new SetupException("That folder already has other files with the same names. Choose another one.");
    }

    /// <summary>A program that runs can't be opened for writing.</summary>
    private static void RequireClosed(string? folder)
    {
        if (folder is null || Path.Combine(folder, AppFile) is var app && !File.Exists(app)) return;
        try { using (File.Open(app, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite)) { } }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new SetupException("Fuji Desktop is open. Close it, then try again.");
        }
    }

    private static List<string> Unpack(Stream package, string folder, Action<double>? progress)
    {
        using var zip = new ZipArchive(package, ZipArchiveMode.Read, leaveOpen: true);
        var total = Math.Max(1, zip.Entries.Sum(entry => entry.Length));
        long done = 0;
        var names = new List<string>();
        var buffer = new byte[1 << 17];
        Directory.CreateDirectory(folder);
        foreach (var entry in zip.Entries)
        {
            if (!IsPlainName(entry.FullName)) throw new InvalidDataException($"Unexpected name in the setup: {entry.FullName}");
            using (var from = entry.Open())
            using (var to = File.Create(Path.Combine(folder, entry.FullName)))
            {
                int read;
                while ((read = from.Read(buffer, 0, buffer.Length)) > 0)
                {
                    to.Write(buffer, 0, read);
                    done += read;
                    // The rest is moving the files into place.
                    progress?.Invoke(0.97 * done / total);
                }
                if (to.Length != entry.Length) throw new InvalidDataException("The setup file is damaged. Please download it again.");
            }
            names.Add(entry.FullName);
        }
        if (!names.Contains(AppFile)) throw new InvalidDataException("The setup file is damaged. Please download it again.");
        return names;
    }

    private void Register(string version)
    {
        var remover = Path.Combine(Folder, RemoverFile);
        using var key = Registry.CurrentUser.CreateSubKey(_places.Key);
        key.SetValue("DisplayName", "Fuji Desktop");
        key.SetValue("DisplayVersion", version);
        key.SetValue("Publisher", "Fuji Desktop contributors");
        key.SetValue("DisplayIcon", App);
        key.SetValue("InstallLocation", Folder);
        key.SetValue("UninstallString", $"\"{remover}\"");
        key.SetValue("QuietUninstallString", $"\"{remover}\" /quiet");
        key.SetValue("EstimatedSize", (int)(Listed(Folder).Sum(name => new FileInfo(Path.Combine(Folder, name)).Length) / 1024), RegistryValueKind.DWord);
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
    }

    /// <summary>The app's files are all in one folder, so a name that leads anywhere else is wrong.</summary>
    private static bool IsPlainName(string name) => name.Length > 0 && name != "." && name != ".." && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;

    private static List<string> Listed(string folder)
    {
        var list = Path.Combine(folder, ListFile);
        if (!File.Exists(list)) return [];
        return File.ReadAllLines(list).Where(IsPlainName).Where(name => File.Exists(Path.Combine(folder, name))).ToList();
    }

    private void WriteList(IEnumerable<string> names) => File.WriteAllLines(Path.Combine(Folder, ListFile), names);

    /// <summary>A shortcut the user made, to another copy of the app for example, is left alone.</summary>
    private bool IsOurs(string shortcut) =>
        Shortcut.Target(shortcut) is { } target && Path.GetDirectoryName(target) is { } folder && (IsSame(folder, Folder) || Home is { } home && IsSame(folder, home));

    private static bool IsSame(string? one, string? other) => string.Equals(one, other, StringComparison.OrdinalIgnoreCase);

    /// <summary>Deletes a file. The uninstaller itself is running then and can't be deleted, but it can be moved out of the way.</summary>
    private static void Discard(string file)
    {
        if (!File.Exists(file)) return;
        try { Patiently(() => File.Delete(file)); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            File.Move(file, Path.Combine(Path.GetTempPath(), $"{Leftover}{Guid.NewGuid():N}{Path.GetExtension(file)}"));
        }
    }

    private static void ClearLeftovers()
    {
        foreach (var file in Directory.EnumerateFiles(Path.GetTempPath(), Leftover + "*"))
            try { File.Delete(file); } catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    private static void DeleteFolder(string folder)
    {
        if (Directory.Exists(folder)) Patiently(() => Directory.Delete(folder, recursive: true));
    }

    private static void DeleteIfEmpty(string folder)
    {
        if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) Patiently(() => Directory.Delete(folder));
    }

    /// <summary>Virus scanners like to hold on to a new file for a moment.</summary>
    private static void Patiently(Action action)
    {
        for (var attempt = 1; ; attempt++)
        {
            try { action(); return; }
            catch (Exception error) when (attempt < 6 && (error is IOException or UnauthorizedAccessException)) { Thread.Sleep(60 * attempt); }
        }
    }
}
