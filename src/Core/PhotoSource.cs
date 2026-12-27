namespace FujiDesktop;

/// <summary>One file on a camera, card or folder.</summary>
public sealed record PhotoFile(string Id, string Folder, string Name, long Size, DateTime? Taken, int? Orientation = null)
{
    public string Stem => Path.GetFileNameWithoutExtension(Name);
    public FileKind Kind => FileKinds.Of(Name);
}

public enum FileKind { Other, Jpeg, Heif, Raw, Video }

public static class FileKinds
{
    public static FileKind Of(string name) => Path.GetExtension(name).ToLowerInvariant() switch
    {
        ".jpg" or ".jpeg" => FileKind.Jpeg,
        ".hif" or ".heif" or ".heic" => FileKind.Heif,
        ".raf" => FileKind.Raw,
        ".mov" or ".mp4" => FileKind.Video,
        _ => FileKind.Other,
    };
}

/// <summary>A camera answers one program at a time. This passes once the other one is done.</summary>
public sealed class CameraBusyException() : IOException("Another program is using the camera.");

/// <summary>A place photos are read from. Nothing here can change or delete the originals.</summary>
public interface IPhotoSource : IDisposable
{
    string Id { get; }
    string Name { get; }
    int? BatteryPercent { get; }
    bool IsCamera { get; }
    bool IsWireless => false;

    /// <summary>Files not listed yet. While it is above zero, calling <see cref="Enumerate"/> again gives the next, older ones.</summary>
    int Remaining => 0;
    IEnumerable<PhotoFile> Enumerate(CancellationToken cancel);

    /// <summary>The small picture the camera stores, or null if this source has none ready.</summary>
    byte[]? ReadThumbnail(PhotoFile file);
    Stream OpenRead(PhotoFile file);

    /// <summary>Whether opening this file is fast enough to do without being asked.</summary>
    bool IsQuick(PhotoFile file) => true;

    /// <summary>Called now and then when nothing else is going on.</summary>
    void KeepAlive() { }
}

/// <summary>A folder or a memory card in a card reader.</summary>
public sealed class FolderSource(string root) : IPhotoSource
{
    public string Id => root;
    public string Name { get; } = Path.GetFileName(Path.TrimEndingDirectorySeparator(root)) is { Length: > 0 } name ? name : root;
    public int? BatteryPercent => null;
    public bool IsCamera => false;

    public IEnumerable<PhotoFile> Enumerate(CancellationToken cancel)
    {
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
        foreach (var file in new DirectoryInfo(root).EnumerateFiles("*", options))
        {
            cancel.ThrowIfCancellationRequested();
            if (FileKinds.Of(file.Name) == FileKind.Other) continue;
            yield return new PhotoFile(file.FullName, file.DirectoryName ?? root, file.Name, file.Length, file.LastWriteTime);
        }
    }

    public byte[]? ReadThumbnail(PhotoFile file) => null;

    public Stream OpenRead(PhotoFile file) =>
        new FileStream(file.Id, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 16, FileOptions.SequentialScan);

    public void Dispose() { }
}
