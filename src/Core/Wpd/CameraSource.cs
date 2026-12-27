using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace FujiDesktop.Wpd;

public sealed record CameraInfo(string DeviceId, string Name);

/// <summary>A Fujifilm camera on USB, reached through the camera support built into Windows.</summary>
public sealed class CameraSource : IPhotoSource
{
    private const string FujifilmVendor = "vid_04cb";
    private const uint GenericRead = 0x80000000;
    private const uint StorageRead = 0;
    internal const int Busy = unchecked((int)0x800700AA);

    private readonly IPortableDevice _device;
    private readonly IPortableDeviceContent _content;
    private readonly IPortableDeviceProperties _properties;
    private readonly IPortableDeviceResources _resources;
    private readonly IPortableDeviceKeyCollection _fileKeys;
    private bool _disposed;

    public string Id { get; }
    public string Name { get; }
    public int? BatteryPercent { get; }
    public string? Firmware { get; }
    public bool IsCamera => true;

    /// <summary>Lists connected Fujifilm cameras.</summary>
    public static IReadOnlyList<CameraInfo> FindCameras()
    {
        var manager = Com.Create<IPortableDeviceManager>(Com.PortableDeviceManager);
        try
        {
            manager.RefreshDeviceList();
            uint count = 0;
            manager.GetDevices(null, ref count);
            if (count == 0) return [];

            var pointers = new IntPtr[count];
            manager.GetDevices(pointers, ref count);
            var cameras = new List<CameraInfo>();
            foreach (var pointer in pointers)
            {
                if (pointer == IntPtr.Zero) continue;
                var id = Marshal.PtrToStringUni(pointer)!;
                Marshal.FreeCoTaskMem(pointer);
                if (id.Contains(FujifilmVendor, StringComparison.OrdinalIgnoreCase))
                    cameras.Add(new CameraInfo(id, ReadName(manager, id)));
            }
            return cameras;
        }
        finally { Com.Release(manager); }
    }

    private static string ReadName(IPortableDeviceManager manager, string id)
    {
        uint length = 256;
        var buffer = new char[length];
        if (manager.GetDeviceFriendlyName(id, buffer, ref length) < 0)
        {
            length = 256;
            if (manager.GetDeviceDescription(id, buffer, ref length) < 0) return "Fujifilm camera";
        }
        var name = new string(buffer).Split('\0')[0].Trim();
        return name.Length > 0 ? name : "Fujifilm camera";
    }

    public CameraSource(CameraInfo camera)
    {
        Id = camera.DeviceId;
        _device = Com.Open(camera.DeviceId, GenericRead);
        _device.Content(out _content);
        _content.Properties(out _properties);
        _content.Transfer(out _resources);

        _fileKeys = Com.Create<IPortableDeviceKeyCollection>(Com.PortableDeviceKeyCollection);
        _fileKeys.Add(ref Keys.ObjectName);
        _fileKeys.Add(ref Keys.ObjectContentType);
        _fileKeys.Add(ref Keys.ObjectSize);
        _fileKeys.Add(ref Keys.ObjectFileName);
        _fileKeys.Add(ref Keys.ObjectDateCreated);
        _fileKeys.Add(ref Keys.ObjectDateModified);
        _fileKeys.Add(ref Keys.ObjectDateAuthored);

        Name = camera.Name;
        if (_properties.GetValues("DEVICE", null, out var details) >= 0 && details is not null)
        {
            if (details.Text(Keys.DeviceModel) is { Length: > 0 } model) Name = model;
            Firmware = details.Text(Keys.DeviceFirmware);
            BatteryPercent = details.Number(Keys.DevicePowerLevel) is uint level and <= 100 ? (int)level : null;
            Com.Release(details);
        }
    }

    public IEnumerable<PhotoFile> Enumerate(CancellationToken cancel)
    {
        var folders = new Stack<(string Id, string Path)>();
        folders.Push(("DEVICE", ""));
        while (folders.Count > 0)
        {
            var folder = folders.Pop();
            foreach (var id in ChildIds(folder.Id, cancel))
            {
                cancel.ThrowIfCancellationRequested();
                IPortableDeviceValues? values = null;
                if (Patiently(() => _properties.GetValues(id, _fileKeys, out values), cancel) < 0 || values is null) continue;
                PhotoFile? file = null;
                try
                {
                    var name = values.Text(Keys.ObjectFileName) ?? values.Text(Keys.ObjectName) ?? "";
                    var type = values.Id(Keys.ObjectContentType);
                    if (type == Keys.ContentFolder || type == Keys.ContentFunctionalObject)
                    {
                        folders.Push((id, $"{folder.Path}/{name}"));
                    }
                    else if (FileKinds.Of(name) != FileKind.Other)
                    {
                        var taken = values.Date(Keys.ObjectDateCreated)
                            ?? values.Date(Keys.ObjectDateAuthored)
                            ?? values.Date(Keys.ObjectDateModified);
                        file = new PhotoFile(id, folder.Path, name, (long)(values.BigNumber(Keys.ObjectSize) ?? 0), taken);
                    }
                }
                finally { Com.Release(values); }
                if (file is not null) yield return file;
            }
        }
    }

    /// <summary>Asks again while another program keeps the camera busy, so no photo is left out of the list.</summary>
    private static int Patiently(Func<int> ask, CancellationToken cancel)
    {
        while (true)
        {
            int result;
            try { result = ask(); }
            catch (COMException error) when (error.HResult == Busy) { result = Busy; }
            if (result != Busy) return result;
            cancel.WaitHandle.WaitOne(700);
            cancel.ThrowIfCancellationRequested();
        }
    }

    private List<string> ChildIds(string parent, CancellationToken cancel)
    {
        var ids = new List<string>();
        IEnumPortableDeviceObjectIDs objects = null!;
        Patiently(() => { _content.EnumObjects(0, parent, null, out objects); return 0; }, cancel);
        try
        {
            var batch = new IntPtr[64];
            while (true)
            {
                uint fetched = 0;
                Array.Clear(batch);
                var result = Patiently(() => objects.Next((uint)batch.Length, batch, ref fetched), cancel);
                for (var i = 0; i < fetched; i++)
                {
                    if (batch[i] == IntPtr.Zero) continue;
                    ids.Add(Marshal.PtrToStringUni(batch[i])!);
                    Marshal.FreeCoTaskMem(batch[i]);
                }
                Marshal.ThrowExceptionForHR(result);
                if (result != 0 || fetched == 0) return ids;
            }
        }
        finally { Com.Release(objects); }
    }

    public byte[]? ReadThumbnail(PhotoFile file)
    {
        using var stream = Open(file, Keys.ResourceThumbnail, required: false);
        if (stream is null) return null;
        var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.Length > 0 ? memory.ToArray() : null;
    }

    public Stream OpenRead(PhotoFile file) => Open(file, Keys.ResourceDefault, required: true)!;

    private Stream? Open(PhotoFile file, PropertyKey resource, bool required)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        uint bufferSize = 0;
        var result = _resources.GetStream(file.Id, ref resource, StorageRead, ref bufferSize, out var stream);
        if (result == Busy) throw new CameraBusyException();
        if (result >= 0 && stream is not null) return new ComReadStream(stream, file.Size);
        if (required) Marshal.ThrowExceptionForHR(result < 0 ? result : unchecked((int)0x80004005));
        return null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { _device.Close(); }
        catch (COMException) { /* already unplugged */ }
        Com.Release(_fileKeys);
        Com.Release(_resources);
        Com.Release(_properties);
        Com.Release(_content);
        Com.Release(_device);
    }
}

/// <summary>Reads a COM stream front to back.</summary>
internal sealed class ComReadStream(IStream inner, long length) : Stream
{
    private readonly IntPtr _readCount = Marshal.AllocCoTaskMem(sizeof(int));
    private long _position;
    private bool _closed;

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => length;
    public override long Position { get => _position; set => throw new NotSupportedException(); }

    public override int Read(byte[] buffer, int offset, int count)
    {
        ObjectDisposedException.ThrowIf(_closed, this);
        if (count == 0) return 0;
        var target = offset == 0 ? buffer : new byte[count];
        Marshal.WriteInt32(_readCount, 0);
        try { inner.Read(target, count, _readCount); }
        catch (COMException error) when (error.HResult == CameraSource.Busy) { throw new CameraBusyException(); }
        var read = Marshal.ReadInt32(_readCount);
        if (offset != 0) Array.Copy(target, 0, buffer, offset, read);
        _position += read;
        return read;
    }

    protected override void Dispose(bool disposing)
    {
        if (!_closed)
        {
            _closed = true;
            Com.Release(inner);
            Marshal.FreeCoTaskMem(_readCount);
        }
        base.Dispose(disposing);
    }

    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
