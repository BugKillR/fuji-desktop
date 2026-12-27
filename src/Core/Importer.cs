using System.Globalization;
using System.Text.Json;
using FujiDesktop.Wireless;

namespace FujiDesktop;

public enum ImportOutcome { Copied, AlreadyThere }

public sealed record ImportResult(ImportOutcome Outcome, string Path, ShotInfo? Info);

/// <summary>Copies files into dated folders. It never overwrites or removes a file that was there before.</summary>
public static class Importer
{
    public static ImportResult Import(IPhotoSource source, PhotoFile file, string destination, Action<long>? progress, CancellationToken cancel)
    {
        Directory.CreateDirectory(destination);
        var partial = Path.Combine(destination, $".{Guid.NewGuid():N}.part");
        try
        {
            long copied = 0;
            using (var input = source.OpenRead(file))
            using (var output = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                var buffer = new byte[1 << 20];
                int read;
                while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                {
                    cancel.ThrowIfCancellationRequested();
                    output.Write(buffer, 0, read);
                    copied += read;
                    progress?.Invoke(read);
                }
            }
            if (copied == 0 || (file.Size > 0 && copied != file.Size))
                throw new IOException($"Only {copied:N0} of {file.Size:N0} bytes arrived.");

            ShotInfo? info = null;
            if (file.Kind is FileKind.Jpeg or FileKind.Raw or FileKind.Heif)
            {
                using var check = File.OpenRead(partial);
                info = PhotoMetadata.Read(check);
            }
            var taken = info?.Taken ?? file.Taken;
            var folder = Path.Combine(destination, taken?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "Undated");
            Directory.CreateDirectory(folder);
            if (taken is DateTime time) File.SetLastWriteTime(partial, time);

            var name = SafeName(file.Name);
            for (var copy = 0; ; copy++)
            {
                var target = Path.Combine(folder, copy == 0
                    ? name
                    : $"{Path.GetFileNameWithoutExtension(name)} ({copy + 1}){Path.GetExtension(name)}");
                if (File.Exists(target))
                {
                    if (SameContent(partial, target)) return new ImportResult(ImportOutcome.AlreadyThere, target, info);
                    continue;
                }
                File.Move(partial, target, overwrite: false);
                return new ImportResult(ImportOutcome.Copied, target, info);
            }
        }
        finally
        {
            try { File.Delete(partial); }
            catch (IOException) { /* leaves a hidden-style .part file behind, never a damaged photo */ }
        }
    }

    /// <summary>The copy of a file that was imported earlier, if it is still somewhere in the import folder.</summary>
    public static string? Find(PhotoFile file, string destination)
    {
        if (file.Size <= 0 || !Directory.Exists(destination)) return null;
        string name = SafeName(file.Name), stem = Path.GetFileNameWithoutExtension(name), extension = Path.GetExtension(name);
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
        return new DirectoryInfo(destination).EnumerateFiles($"{stem}*{extension}", options)
            .FirstOrDefault(found => found.Length == file.Size && (found.Name.Equals(name, StringComparison.OrdinalIgnoreCase) || found.Name.StartsWith(stem + " (", StringComparison.OrdinalIgnoreCase)))?.FullName;
    }

    // Names come from the camera, so strip anything that could point outside the chosen folder.
    private static string SafeName(string name)
    {
        var clean = string.Join("_", name.Split(Path.GetInvalidFileNameChars())).Trim(' ', '.');
        return clean.Length > 0 ? clean : "Untitled";
    }

    private static bool SameContent(string first, string second)
    {
        if (new FileInfo(first).Length != new FileInfo(second).Length) return false;
        using var a = File.OpenRead(first);
        using var b = File.OpenRead(second);
        var bufferA = new byte[1 << 18];
        var bufferB = new byte[1 << 18];
        while (true)
        {
            var read = a.ReadAtLeast(bufferA, bufferA.Length, throwOnEndOfStream: false);
            b.ReadAtLeast(bufferB, bufferB.Length, throwOnEndOfStream: false);
            if (read == 0) return true;
            if (!bufferA.AsSpan(0, read).SequenceEqual(bufferB.AsSpan(0, read))) return false;
        }
    }
}

public enum PairChoice { Both, JpegOnly, RawOnly }

/// <summary>Choices and import history, kept in small JSON files on this PC.</summary>
public sealed class AppData
{
    public sealed class Settings
    {
        public string Destination { get; set; } =
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Fuji Desktop");
        public PairChoice Pairs { get; set; } = PairChoice.Both;
        public PairedCamera? WirelessCamera { get; set; }
    }

    private readonly string _settingsPath;
    private readonly string _historyPath;
    private readonly HashSet<string> _imported;

    public string Folder { get; }
    public Settings Current { get; }

    public AppData(string? folder = null)
    {
        Folder = folder ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FujiDesktop");
        Directory.CreateDirectory(Folder);
        _settingsPath = Path.Combine(Folder, "settings.json");
        _historyPath = Path.Combine(Folder, "imported.json");
        Current = Load<Settings>(_settingsPath) ?? new Settings();
        _imported = [.. (Load<HashSet<string>>(_historyPath) ?? []).Select(Shorten)];
    }

    public bool WasImported(PhotoFile file) => _imported.Contains(Key(file));

    public void MarkImported(PhotoFile file) => _imported.Add(Key(file));

    public void SaveHistory() => Save(_historyPath, _imported);

    public void SaveSettings() => Save(_settingsPath, Current);

    private static string Key(PhotoFile file) => Shorten(string.Create(CultureInfo.InvariantCulture, $"{file.Name}|{file.Size}|{file.Taken:yyyyMMddHHmmss}"));

    /// <summary>
    /// The camera can report another date over Wi-Fi than over USB, so a photo is known by its name and exact size.
    /// Uncompressed RAW files all have the same size, so those keep the date.
    /// </summary>
    private static string Shorten(string key) =>
        key.Split('|') is [var name, var size, _] && size != "0" && FileKinds.Of(name) != FileKind.Raw ? $"{name}|{size}" : key;

    private static T? Load<T>(string path) where T : class
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path)) : null; }
        catch (Exception error) when (error is JsonException or IOException) { return null; }
    }

    private static void Save<T>(string path, T value)
    {
        var temporary = path + ".new";
        File.WriteAllText(temporary, JsonSerializer.Serialize(value));
        File.Move(temporary, path, overwrite: true);
    }

    public void Log(string message)
    {
        try { File.AppendAllText(Path.Combine(Folder, "log.txt"), $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}{Environment.NewLine}"); }
        catch (IOException) { /* logging must not stop the app */ }
    }
}
