using System.Buffers.Binary;
using System.Globalization;
using System.Net;
using System.Text;

namespace FujiDesktop.Wireless;

/// <summary>
/// The camera's photos over its own Wi-Fi. The camera describes files slowly, so they are listed a page at a time, newest first.
/// </summary>
public sealed class WirelessSource : IPhotoSource
{
    /// <summary>Files listed per call. Small, so that opening a photo never waits long behind listing.</summary>
    public const int BatchSize = 4;
    private const int Window = 1 << 20;
    private const int LargestKept = 80 << 20;
    private const int PhotosKept = 4;
    private const long TooLarge = uint.MaxValue;
    private static readonly TimeSpan Transfer = TimeSpan.FromSeconds(30);

    private readonly PtpIpClient _client;
    private readonly Action<string> _log;
    private readonly Action _closed;
    private readonly Queue<uint> _waiting;
    private readonly CancellationToken _closing;
    private readonly Dictionary<string, byte[]?> _thumbnails = [];
    private readonly List<(string Id, byte[] Data)> _kept = [];
    private readonly bool _sizesAreReal;
    private uint _described;
    private bool _disposed;

    public string Id => "wireless";
    public string Name { get; }
    public int? BatteryPercent => null;
    public bool IsCamera => true;
    public bool IsWireless => true;
    public int Remaining => _waiting.Count;

    private WirelessSource(PtpIpClient client, string name, IEnumerable<uint> handles, bool sizesAreReal, Action<string> log, Action closed, CancellationToken closing)
    {
        (_client, Name, _sizesAreReal, _log, _closed, _closing) = (client, name, sizesAreReal, log, closed, closing);
        // Handles follow shooting order.
        _waiting = new Queue<uint>(handles.Distinct().OrderDescending());
    }

    /// <summary>
    /// Connects and asks the camera to share its photos. <paramref name="tell"/> receives progress for the user.
    /// Cancelling stops connecting, and later tells the source that it is about to be closed.
    /// </summary>
    internal static WirelessSource Open(IPEndPoint camera, WifiLink? link, string clientName, string name,
        Action<string> tell, Action<string> log, Action closed, CancellationToken cancel)
    {
        var client = PtpIpClient.Connect(camera, link, clientName, log, cancel);
        using var abort = cancel.Register(client.Abort);
        try
        {
            WaitForPermission(client, tell, cancel);
            foreach (var version in new[] { Ptp.ObjectVersion, Ptp.RemoteObjectVersion, Ptp.ImageVersion, Ptp.RemoteVersion })
                client.Send(Ptp.GetPropValue, [version]);

            const ushort viewImages = 20, viewAll = 2;
            tell("Asking the camera to share its photos. If it asks, press MENU/OK on the camera.");
            var gallery = Set(client, Ptp.ClientState, viewImages, TimeSpan.FromSeconds(90)).Ok;
            if (!gallery && !Set(client, Ptp.ClientState, viewAll, TimeSpan.FromSeconds(90)).Ok)
                throw new CameraLinkException("The camera didn't allow browsing its photos. Close XApp on your phone, then connect again.");
            if (gallery) PrepareGallery(client);

            var handles = ReadHandles(client, tell, cancel);
            if (!Set(client, Ptp.ForceSize, 2).Ok) throw new CameraLinkException("The camera wouldn't switch to sending full-size photos.");
            // Without this, the camera reports about 100 KB for every file.
            var real = Set(client, Ptp.RealSizes, 1).Ok;
            log($"Wireless session with {client.CameraName}: {handles.Count} files, real sizes {real}, gallery {gallery}");
            client.Trace = false;
            return new WirelessSource(client, name, handles, real, log, closed, cancel);
        }
        catch
        {
            client.Dispose();
            cancel.ThrowIfCancellationRequested();
            throw;
        }
    }

    private static void WaitForPermission(PtpIpClient client, Action<string> tell, CancellationToken cancel)
    {
        var limit = Environment.TickCount64 + 120_000;
        for (var asked = false; ; asked = true)
        {
            cancel.ThrowIfCancellationRequested();
            var reply = client.Send(Ptp.GetPropValue, [Ptp.Events]);
            if (reply.Ok && ParseEvents(reply.Data).GetValueOrDefault(Ptp.CameraState) != 0) return;
            if (!asked) tell("Press MENU/OK on the camera to allow the connection.");
            if (Environment.TickCount64 > limit) throw new CameraLinkException("The connection wasn't allowed on the camera in time. Connect again, and press MENU/OK when the camera asks.");
            cancel.WaitHandle.WaitOne(400);
        }
    }

    private static void PrepareGallery(PtpIpClient client)
    {
        var version = client.Send(Ptp.GetPropValue, [Ptp.PhotoViewVersion]);
        if (version is { Ok: true, Data.Length: 4 })
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(version.Data) > 3)
                throw new CameraLinkException("This camera uses a newer wireless photo version that this app doesn't know yet. Use USB instead.");
            client.Send(Ptp.SetPropValue, [Ptp.PhotoViewVersion], version.Data);
        }
        Set(client, Ptp.ForceSize, 0);
        Set(client, Ptp.RealSizes, 0);
        client.Send(Ptp.FujiExtensionInfo, [0x10000001]);
        client.Send(Ptp.FujiExtensionThumb, [0x10000001]);
        client.Send(Ptp.FujiImportFolders, []);
        client.Send(Ptp.GetPropValue, [Ptp.UnknownD22B]);
        client.Send(Ptp.FujiImportDates, [0, 30000]);
    }

    private static List<uint> ReadHandles(PtpIpClient client, Action<string> tell, CancellationToken cancel)
    {
        // A camera that has just woken up can still be reading its card. Until then it refuses, or says the card is empty.
        for (var attempt = 1; ; attempt++)
        {
            var count = client.Send(Ptp.GetPropValue, [Ptp.ImportCount]);
            var listed = client.Send(Ptp.GetPropValue, [Ptp.ImportHandles]);
            if (listed.Ok && ParseHandles(listed.Data) is { Count: > 0 } handles) return handles;
            var all = client.Send(Ptp.GetObjectHandles, [0xFFFFFFFF, 0, 0]);
            if (all.Ok && ParseHandles(all.Data) is { Count: > 0 } others) return others;

            var empty = (listed.Ok && ParseHandles(listed.Data) is not null) || (all.Ok && ParseHandles(all.Data) is not null);
            if (empty && attempt >= 6 && (!count.Ok || count.Data.All(part => part == 0))) return [];
            if (attempt == 20) throw new CameraLinkException("The camera didn't send its list of photos. Turn it off and on, then connect again.");
            if (attempt == 2) tell("Waiting for the camera to read its card.");
            cancel.WaitHandle.WaitOne(1000);
            cancel.ThrowIfCancellationRequested();
        }
    }

    private static PtpReply Set(PtpIpClient client, ushort property, ushort value, TimeSpan? wait = null)
    {
        for (var attempt = 1; ; attempt++)
        {
            var reply = client.Send(Ptp.SetPropValue, [property], BitConverter.GetBytes(value), wait);
            if (reply.Code != Ptp.Busy || attempt == 5) return reply;
            Thread.Sleep(100);
        }
    }

    internal static Dictionary<ushort, uint> ParseEvents(byte[] data)
    {
        var events = new Dictionary<ushort, uint>();
        for (var at = 2; at + 6 <= data.Length && events.Count < BinaryPrimitives.ReadUInt16LittleEndian(data); at += 6)
            events[BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(at))] = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(at + 2));
        return events;
    }

    internal static List<uint>? ParseHandles(byte[] data)
    {
        if (data.Length < 4) return null;
        var count = BinaryPrimitives.ReadUInt32LittleEndian(data);
        if (count > 200_000 || data.Length != 4 + count * 4) return null;
        return [.. Enumerable.Range(0, (int)count).Select(i => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(4 + i * 4)))];
    }

    internal static (string Name, long Size, DateTime? Taken, bool IsFolder, int? Orientation)? ParseObjectInfo(byte[] data)
    {
        if (data.Length <= 52) return null;
        var at = 52;
        var name = Path.GetFileName(PtpText(data, ref at));
        if (name.Length == 0) return null;
        // Over Wi-Fi the X-E5 gives universal time, though its photos and its USB connection use the time on its clock.
        DateTime? taken = DateTime.TryParseExact(PtpText(data, ref at).Split('.')[0], "yyyyMMdd'T'HHmmss",
            CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed) && parsed.Year > 1990
            ? DateTime.SpecifyKind(parsed, DateTimeKind.Unspecified) : null;
        PtpText(data, ref at); // when it was changed, left empty
        int? orientation = PtpText(data, ref at) is ['O', 'r', 'i', 'e', 'n', 't', 'a', 't', 'i', 'o', 'n', ':', >= '1' and <= '8' and var turn] ? turn - '0' : null;
        var size = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(8));
        return (name, size, taken, BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(4)) == 0x3001, orientation);
    }

    private static string PtpText(byte[] data, ref int at)
    {
        if (at >= data.Length) return "";
        var length = Math.Min(data[at] * 2, data.Length - at - 1);
        var text = Encoding.Unicode.GetString(data, at + 1, length).Split('\0')[0];
        at += 1 + length;
        return text;
    }

    public IEnumerable<PhotoFile> Enumerate(CancellationToken cancel)
    {
        for (var given = 0; given < BatchSize && _waiting.Count > 0;)
        {
            cancel.ThrowIfCancellationRequested();
            var handle = _waiting.Peek();
            var reply = Describe(handle);
            _waiting.Dequeue();
            if (!reply.Ok || ParseObjectInfo(reply.Data) is not { IsFolder: false } info || FileKinds.Of(info.Name) == FileKind.Other) continue;
            var file = new PhotoFile(handle.ToString(CultureInfo.InvariantCulture), "Wireless", info.Name, _sizesAreReal ? info.Size : 0, info.Taken, info.Orientation);
            // The camera has just been asked about this file, which it needs before it gives a thumbnail.
            var small = _client.Send(Ptp.GetThumb, [handle]);
            _thumbnails[file.Id] = small.Ok && small.Data.Length > 100 ? small.Data : null;
            given++;
            yield return file;
        }
    }

    private PtpReply Describe(uint handle)
    {
        var reply = _client.Send(Ptp.GetObjectInfo, [handle]);
        _described = handle;
        return reply;
    }

    public byte[]? ReadThumbnail(PhotoFile file) => _thumbnails.GetValueOrDefault(file.Id);

    public Stream OpenRead(PhotoFile file)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (Kept(file) is byte[] kept) return new MemoryStream(kept, writable: false);
        if (file.Size >= TooLarge) throw new IOException($"{file.Name} is too large to send over Wi-Fi. Import it over USB.");
        var handle = uint.Parse(file.Id, CultureInfo.InvariantCulture);
        // Reading a file the camera wasn't just asked about can make it stop answering.
        if (_described != handle) Describe(handle);
        return new FileReader(this, file, handle);
    }

    private byte[]? Kept(PhotoFile file)
    {
        lock (_kept) return _kept.Find(item => item.Id == file.Id).Data;
    }

    private void Keep(PhotoFile file, byte[] data)
    {
        lock (_kept)
        {
            if (_kept.Count == PhotosKept) _kept.RemoveAt(0);
            _kept.Add((file.Id, data));
        }
    }

    /// <summary>A photo takes several seconds over Wi-Fi, so only ones already fetched are quick.</summary>
    public bool IsQuick(PhotoFile file) => Kept(file) is not null;

    /// <summary>The camera drops the connection when it hears nothing for a while.</summary>
    public void KeepAlive()
    {
        if (!_disposed && !_client.Broken && _client.Idle > TimeSpan.FromSeconds(3)) _client.Send(Ptp.GetPropValue, [Ptp.Events], wait: TimeSpan.FromSeconds(5));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try
        {
            if (!_client.Broken)
            {
                Set(_client, Ptp.ForceSize, 0, TimeSpan.FromSeconds(2));
                Set(_client, Ptp.RealSizes, 0, TimeSpan.FromSeconds(2));
            }
        }
        catch (CameraLinkException) { /* the camera is gone, so there is nothing to put back */ }
        _client.Dispose();
        _closed();
    }

    /// <summary>
    /// Reads one file front to back. A photo is read to its end even when the rest isn't wanted, because at least one
    /// camera was seen to stop answering after a file was left half read.
    /// </summary>
    private sealed class FileReader(WirelessSource owner, PhotoFile file, uint handle) : Stream
    {
        private const long WorthFinishing = 64 << 20;
        private readonly MemoryStream? _keep = file.Kind == FileKind.Jpeg && file.Size <= LargestKept ? new MemoryStream() : null;
        private byte[] _buffer = [];
        private int _bufferAt;
        private long _offset;
        private long _shortAt = -1;
        private byte _last, _beforeLast;
        private bool _finished, _failed;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => file.Size;
        public override long Position { get => _offset - (_buffer.Length - _bufferAt); set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_bufferAt == _buffer.Length && !Next()) return 0;
            var read = Math.Min(count, _buffer.Length - _bufferAt);
            Array.Copy(_buffer, _bufferAt, buffer, offset, read);
            _bufferAt += read;
            return read;
        }

        private bool Next()
        {
            if (_finished) return false;
            if (_failed) throw new CameraLinkException("The wireless connection to the camera was lost.");
            try
            {
                while (true)
                {
                    owner._closing.ThrowIfCancellationRequested();
                    if (file.Size > 0 && _offset >= file.Size) return Finish();
                    var ask = (int)(file.Size > 0 ? Math.Min(Window, file.Size - _offset) : Window);
                    if (_offset + ask > TooLarge) throw new IOException($"{file.Name} is too large to send over Wi-Fi. Import it over USB.");
                    var reply = owner._client.Send(Ptp.GetPartialObject, [handle, (uint)_offset, (uint)ask], wait: Transfer);
                    if (!reply.Ok)
                    {
                        if (file.Size == 0 && _offset > 0) return Finish();
                        throw new IOException($"The camera refused to send {file.Name} (code {reply.Code:X4}).");
                    }
                    var data = reply.Data;
                    if (data.Length > ask) throw new IOException($"The camera sent too much data for {file.Name}.");
                    if (data.Length == 0) return Finish();

                    if (data.Length < ask)
                    {
                        // The same short answer twice in one place means the file really ends here.
                        var end = _offset + data.Length;
                        if (_shortAt == end) { Take(data); _offset = end; Finish(); return true; }
                        _shortAt = end;
                        // Windows that don't start on a multiple of 512 are far slower, so go back to one.
                        var extra = (int)(end % 512);
                        if (extra > 0) data = data[..^extra];
                        if (data.Length == 0) continue;
                    }
                    Take(data);
                    _offset += data.Length;
                    return true;
                }
            }
            catch { _failed = true; throw; }
        }

        private void Take(byte[] data)
        {
            _buffer = data;
            _bufferAt = 0;
            _keep?.Write(data);
            _beforeLast = data.Length > 1 ? data[^2] : _last;
            _last = data[^1];
        }

        private bool Finish()
        {
            _finished = true;
            var wholeJpeg = _beforeLast == 0xFF && _last == 0xD9;
            if (file.Size > 0 && _offset < file.Size && wholeJpeg)
                throw new IOException("The camera sent a reduced copy. On the camera, turn off Resize image for smartphone in Bluetooth/Smartphone setting.");
            if (file.Kind == FileKind.Jpeg && !wholeJpeg) throw new IOException($"{file.Name} arrived incomplete.");
            if (_keep is not null) owner.Keep(file, _keep.ToArray());
            return false;
        }

        protected override void Dispose(bool disposing)
        {
            var rest = file.Size > 0 ? file.Size - _offset : 0;
            if (disposing && !_finished && !_failed && _offset > 0 && rest < WorthFinishing && !owner._closing.IsCancellationRequested)
            {
                try { while (Next()) { } }
                catch (Exception error) when (error is IOException or OperationCanceledException) { owner._log($"Finishing {file.Name} failed: {error.Message}"); }
            }
            _finished = true;
            base.Dispose(disposing);
        }

        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
