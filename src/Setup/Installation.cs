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
public sealed class Installation(Places places)
{
    public const string AppFile = "FujiDesktop.exe", RemoverFile = "Uninstall.exe", ListFile = "installed-files.txt", ShortcutFile = "Fuji Desktop.lnk";
    private const string Leftover = "FujiDesktop-removed-", About = "Photos and videos from your Fujifilm camera";
    private static readonly string[] DataFiles = ["settings.json", "imported.json", "log.txt"];

    public string App => Path.Combine(places.Folder, AppFile);
    private string DesktopShortcut => Path.Combine(places.Desktop, ShortcutFile);
    private string StartMenuShortcut => Path.Combine(places.StartMenu, ShortcutFile);

    /// <summary>The version on this PC, or null if the app isn't installed.</summary>
    public string? Installed
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(places.Key);
            return File.Exists(App) ? key?.GetValue("DisplayVersion") as string : null;
        }
    }

    public bool IsOnDesktop => IsOurs(DesktopShortcut);

    /// <summary>A new app comes with a shortcut on the desktop. Someone who took it away doesn't get it back with an update.</summary>
    public bool BelongsOnDesktop => Installed is null || IsOnDesktop;

    /// <param name="package">The app's files, as a zip file.</param>
    /// <param name="progress">Told how much is done, from 0 to 1.</param>
    public void Install(Stream package, string version, Action<double>? progress = null)
    {
        RequireClosed();
        ClearLeftovers();
        // Unpacked beside the old version first. If the disk is full or the setup is damaged, the old one is still whole.
        var fresh = places.Folder + ".new";
        DeleteFolder(fresh);
        try
        {
            var names = Unpack(package, fresh, progress);
            RequireClosed();
            Directory.CreateDirectory(places.Folder);
            var before = Listed();
            // Names the old files and the new ones until all are in place, so that nothing is forgotten if this is cut short.
            WriteList(before.Union(names, StringComparer.OrdinalIgnoreCase));
            foreach (var name in before.Except(names, StringComparer.OrdinalIgnoreCase)) Discard(Path.Combine(places.Folder, name));
            foreach (var name in names)
            {
                var target = Path.Combine(places.Folder, name);
                Discard(target);
                Patiently(() => File.Move(Path.Combine(fresh, name), target));
            }
            WriteList(names);
        }
        finally { DeleteFolder(fresh); }

        Directory.CreateDirectory(places.StartMenu);
        Shortcut.Create(StartMenuShortcut, App, About);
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
        RequireClosed();
        ClearLeftovers();
        var last = new[] { RemoverFile, ListFile };
        foreach (var name in Listed().Except(last, StringComparer.OrdinalIgnoreCase)) Discard(Path.Combine(places.Folder, name));
        foreach (var shortcut in new[] { StartMenuShortcut, DesktopShortcut }) if (IsOurs(shortcut)) Discard(shortcut);
        if (withData)
        {
            foreach (var name in DataFiles) Discard(Path.Combine(places.Data, name));
            DeleteIfEmpty(places.Data);
        }
        // Until here Windows still lists the app, so removing can be tried again if something went wrong.
        Registry.CurrentUser.DeleteSubKeyTree(places.Key, throwOnMissingSubKey: false);
        foreach (var name in last) Discard(Path.Combine(places.Folder, name));
        DeleteIfEmpty(places.Folder);
    }

    /// <summary>A program that runs can't be opened for writing.</summary>
    private void RequireClosed()
    {
        if (!File.Exists(App)) return;
        try { using (File.Open(App, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite)) { } }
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
        var remover = Path.Combine(places.Folder, RemoverFile);
        using var key = Registry.CurrentUser.CreateSubKey(places.Key);
        key.SetValue("DisplayName", "Fuji Desktop");
        key.SetValue("DisplayVersion", version);
        key.SetValue("Publisher", "Fuji Desktop contributors");
        key.SetValue("DisplayIcon", App);
        key.SetValue("InstallLocation", places.Folder);
        key.SetValue("UninstallString", $"\"{remover}\"");
        key.SetValue("QuietUninstallString", $"\"{remover}\" /quiet");
        key.SetValue("EstimatedSize", (int)(Listed().Sum(name => new FileInfo(Path.Combine(places.Folder, name)).Length) / 1024), RegistryValueKind.DWord);
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
    }

    /// <summary>The app's files are all in one folder, so a name that leads anywhere else is wrong.</summary>
    private static bool IsPlainName(string name) => name.Length > 0 && name != "." && name != ".." && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;

    private List<string> Listed()
    {
        var list = Path.Combine(places.Folder, ListFile);
        if (!File.Exists(list)) return [];
        return File.ReadAllLines(list).Where(IsPlainName).Where(name => File.Exists(Path.Combine(places.Folder, name))).ToList();
    }

    private void WriteList(IEnumerable<string> names) => File.WriteAllLines(Path.Combine(places.Folder, ListFile), names);

    /// <summary>A shortcut the user made, to another copy of the app for example, is left alone.</summary>
    private bool IsOurs(string shortcut) =>
        Shortcut.Target(shortcut) is { } target && string.Equals(Path.GetDirectoryName(target), places.Folder, StringComparison.OrdinalIgnoreCase);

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
