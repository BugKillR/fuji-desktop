using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using FujiDesktop.Wireless;

/// <summary>
/// A camera on a real local socket, with the habits written down for real ones: busy at first, silent when asked
/// things in the wrong order, and reporting wrong sizes until told otherwise.
/// </summary>
sealed class FakeWirelessCamera : IDisposable
{
    public sealed record Item(uint Handle, string Name, byte[] Data, byte[] Thumbnail, DateTime? Taken, bool IsFolder = false, long? ClaimedSize = null);

    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly List<Item> _items;
    private readonly Dictionary<ushort, ushort> _values = [];
    private Socket? _open;
    private int _greetings;
    private uint _described;

    public readonly ConcurrentQueue<string> Mistakes = new();
    public readonly ConcurrentQueue<ushort> Written = new();
    public int Connections, PollsBeforeOk = 2, ListsBeforeReady, DelayPerWindow;
    public bool SilentFirstConnection, RefusesGallery, RefusesRealSizes, NeverAllows, SendsReduced, SaidGoodbye;
    public string? GreetedBy;
    public IPAddress? GreetedFrom;
    public long DropAfterBytes = long.MaxValue;
    /// <summary>Answers with fewer bytes than asked for, once per file, at this offset.</summary>
    public long ShortAnswerAt = -1;
    public long Sent;

    public IPEndPoint Address => (IPEndPoint)_listener.LocalEndpoint;
    public ushort Value(ushort property) => _values.GetValueOrDefault(property);

    public FakeWirelessCamera(List<Item> items)
    {
        _items = items;
        _listener.Start();
        new Thread(Accept) { IsBackground = true }.Start();
    }

    private void Accept()
    {
        try
        {
            while (true)
            {
                var socket = _listener.AcceptSocket();
                var number = Interlocked.Increment(ref Connections);
                if (number == 1 && SilentFirstConnection) { new Thread(() => { try { socket.Receive(new byte[82]); Thread.Sleep(300); } catch (SocketException) { } socket.Dispose(); }) { IsBackground = true }.Start(); continue; }
                _open = socket;
                new Thread(() => { try { Serve(socket); } catch (Exception e) when (e is IOException or SocketException or ObjectDisposedException) { } socket.Dispose(); }) { IsBackground = true }.Start();
            }
        }
        catch (Exception e) when (e is SocketException or ObjectDisposedException) { }
    }

    public void Drop() => _open?.Dispose();

    private static byte[] Take(Socket socket, int count)
    {
        var data = new byte[count];
        for (var got = 0; got < count;)
        {
            var read = socket.Receive(data, got, count - got, SocketFlags.None);
            if (read == 0) throw new IOException();
            got += read;
        }
        return data;
    }

    private static uint U32(byte[] data, int at) => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(at));

    private void Serve(Socket socket)
    {
        socket.NoDelay = true;
        _values.Clear();
        _described = 0;
        while (true)
        {
            var hello = Take(socket, 82);
            if (U32(hello, 0) != 82 || U32(hello, 4) != 1 || U32(hello, 8) != 0x8F53E4F2) { Mistakes.Enqueue("greeting"); return; }
            GreetedBy = Encoding.Unicode.GetString(hello, 28, 54).TrimEnd('\0');
            GreetedFrom = new IPAddress([hello[27], hello[26], hello[25], hello[24]]);
            if (++_greetings > 1) break;
            socket.Send([12, 0, 0, 0, 5, 0, 0, 0, 0x19, 0x20, 0, 0]);
        }
        var ack = new byte[68];
        ack[0] = 68; ack[4] = 2;
        byte[] marker = [0x08, 0x70, 0xB0, 0x61, 0x0A, 0x8B, 0x45, 0x93, 0xB2, 0xE7, 0x93, 0x57, 0xDD, 0x36, 0xE0, 0x50];
        marker.CopyTo(ack, 12);
        Encoding.Unicode.GetBytes("FUJIFILM-X-E5-1234").CopyTo(ack, 28);
        socket.Send(ack);
        var greeted = Environment.TickCount64;

        uint last = 0;
        while (true)
        {
            var length = (int)U32(Take(socket, 4), 0);
            var rest = Take(socket, length - 4);
            if (length == 8) { SaidGoodbye = U32(rest, 0) == 0xFFFFFFFF; return; }
            var (type, code, id) = (BitConverter.ToUInt16(rest, 0), BitConverter.ToUInt16(rest, 2), U32(rest, 4));
            if (type != 1) { Mistakes.Enqueue($"container type {type}"); return; }
            if (id != last + 1) Mistakes.Enqueue($"transaction {id} after {last}");
            last = id;
            var p = Enumerable.Range(0, (length - 12) / 4).Select(i => U32(rest, 8 + i * 4)).ToArray();
            if (code == 0x1002 && Environment.TickCount64 - greeted < 45) { Mistakes.Enqueue("session asked for too early"); continue; }
            Answer(socket, code, id, p);
        }
    }

    private void Answer(Socket socket, ushort code, uint id, uint[] p)
    {
        void Reply(ushort result, byte[]? data = null)
        {
            var packet = new MemoryStream();
            void Part(ushort type, ushort what, byte[] body)
            {
                packet.Write(BitConverter.GetBytes(12 + body.Length));
                packet.Write(BitConverter.GetBytes(type));
                packet.Write(BitConverter.GetBytes(what));
                packet.Write(BitConverter.GetBytes(id));
                packet.Write(body);
            }
            if (id % 7 == 0) Part(4, 0xC001, [1, 2, 3, 4]); // Events may turn up between answers.
            if (data is not null) Part(2, code, data);
            Part(3, result, []);
            socket.Send(packet.ToArray());
        }
        Item? Find(uint handle) => _items.Find(item => item.Handle == handle);

        switch (code)
        {
            case 0x1002 or 0x1003 or 0x9050 or 0x9053 or 0x9054 or 0x9055: Reply(code == 0x9053 ? (ushort)0x2005 : (ushort)0x2001); break;
            case 0x1015 when p[0] == 0xD621 && ListsBeforeReady > 0: ListsBeforeReady--; Reply(0x2019); break;
            case 0x1015: Reply(0x2001, Read((ushort)p[0])); break;
            case 0x1016:
                var head = Take(socket, 12);
                var value = Take(socket, (int)U32(head, 0) - 12);
                var property = (ushort)p[0];
                Written.Enqueue(property);
                if (property == 0xDF01 && RefusesGallery && value[0] == 20) { Reply(0x201C); break; }
                if (property == 0xD227 && RefusesRealSizes && value[0] == 1) { Reply(0x200A); break; }
                if (property == 0xD226 && value[0] == 2 && !_values.ContainsKey(0xFFFF)) { _values[0xFFFF] = 1; Reply(0x2019); break; }
                _values[property] = BitConverter.ToUInt16(value);
                Reply(0x2001);
                break;
            case 0x1007: Reply(0x2001, ListsBeforeReady > 0 ? new byte[4] : Handles()); break;
            case 0x1008:
                _described = p[0];
                if (Find(p[0]) is Item item) Reply(0x2001, Describe(item)); else Reply(0x2009);
                break;
            case 0x100A:
                if (_described != p[0]) { Mistakes.Enqueue("thumbnail of a file not just described"); break; }
                Reply(0x2001, Find(p[0])!.Thumbnail);
                break;
            case 0x101B:
                if (_described != p[0]) { Mistakes.Enqueue("reading a file not just described"); break; }
                if (p[1] % 512 != 0) Mistakes.Enqueue($"offset {p[1]}");
                if (p[2] > 1 << 20) Mistakes.Enqueue($"window {p[2]}");
                var data = Find(p[0])!.Data;
                if (_values.GetValueOrDefault((ushort)0xD226) != 2) { Mistakes.Enqueue("original not asked for"); data = data[..(data.Length / 3)]; }
                if (SendsReduced) data = [.. data[..(data.Length / 3)], 0xFF, 0xD9];
                if (p[1] > data.Length) { Reply(0x201D); break; }
                var count = (int)Math.Min(p[2], data.Length - p[1]);
                if (ShortAnswerAt >= 0 && p[1] <= ShortAnswerAt && p[1] + count > ShortAnswerAt) { count = (int)(ShortAnswerAt - p[1]); ShortAnswerAt = -1; }
                if (DelayPerWindow > 0) Thread.Sleep(DelayPerWindow);
                if ((Sent += count) > DropAfterBytes) { DropAfterBytes = long.MaxValue; throw new IOException(); }
                Reply(0x2001, data.AsSpan((int)p[1], count).ToArray());
                break;
            default: Mistakes.Enqueue($"request {code:X4}"); Reply(0x2005); break;
        }
    }

    private byte[] Handles() => [.. BitConverter.GetBytes(_items.Count), .. _items.OrderBy(item => item.Handle % 5).SelectMany(item => BitConverter.GetBytes(item.Handle))];

    private byte[] Read(ushort property)
    {
        switch (property)
        {
            case 0xD212:
                var state = NeverAllows || PollsBeforeOk-- > 0 ? 0u : 6u;
                return [2, 0, 0x42, 0xD2, .. BitConverter.GetBytes(80u), 0x00, 0xDF, .. BitConverter.GetBytes(state)];
            case 0xD620: return BitConverter.GetBytes(_items.Count);
            case 0xD621: return Handles();
            case 0xDF28: return BitConverter.GetBytes(3);
            default: return BitConverter.GetBytes(4);
        }
    }

    private byte[] Describe(Item item)
    {
        var info = new byte[52];
        BitConverter.GetBytes((ushort)(item.IsFolder ? 0x3001 : 0x3801)).CopyTo(info, 4);
        var size = _values.GetValueOrDefault((ushort)0xD227) == 1 ? item.ClaimedSize ?? item.Data.Length : 100_000;
        BitConverter.GetBytes((uint)Math.Min(size, uint.MaxValue)).CopyTo(info, 8);
        static byte[] Text(string text) => text.Length == 0 ? [0] : [(byte)(text.Length + 1), .. Encoding.Unicode.GetBytes(text + "\0")];
        return [.. info, .. Text(item.Name), .. Text(item.Taken?.ToUniversalTime().ToString("yyyyMMdd'T'HHmmss") ?? ""), .. Text(""), .. Text(item.Name.EndsWith("5.JPG") ? "Orientation:8" : "Orientation:1")];
    }

    public void Dispose()
    {
        _listener.Stop();
        _open?.Dispose();
    }
}

/// <summary>Bluetooth and Wi-Fi without the radios. They remember whether they were let go of.</summary>
sealed class FakeRadios : ICameraBluetooth, IWifiNetwork
{
    public string Code = "042517";
    public Exception? BluetoothFails, WifiFails;
    public int Woken, LinksOpen, NetworksJoined, NetworksLeft;
    public bool Hangs;

    private sealed class Undo(Action action) : IDisposable { public void Dispose() => action(); }

    public async Task<PairedCamera> Pair(Func<string, Task<bool>> confirm, Action<string> tell, Action<string> log, CancellationToken cancel)
    {
        tell("Looking for a camera in pairing mode.");
        await Task.Delay(500, cancel);
        if (!await confirm(Code)) { cancel.ThrowIfCancellationRequested(); throw new CameraLinkException("Pairing was cancelled."); }
        return new PairedCamera("fake-id", "X-E5", null);
    }

    public async Task<(WifiLogin Login, IDisposable Link)> StartWifi(PairedCamera camera, string clientName, Action<string> tell, Action<string> log, CancellationToken cancel)
    {
        tell($"Looking for {camera.Name}. Turn it on and keep it close.");
        await Task.Delay(Hangs ? 60_000 : 150, cancel);
        if (BluetoothFails is not null) throw BluetoothFails;
        Interlocked.Increment(ref Woken);
        Interlocked.Increment(ref LinksOpen);
        return (new WifiLogin("FUJIFILM-X-E5-1234", "secret"), new Undo(() => Interlocked.Decrement(ref LinksOpen)));
    }

    public async Task<(WifiLink Link, IDisposable Membership)> Join(WifiLogin login, Action<string> log, CancellationToken cancel)
    {
        await Task.Delay(100, cancel);
        if (WifiFails is not null) throw WifiFails;
        Interlocked.Increment(ref NetworksJoined);
        var loopback = System.Net.NetworkInformation.NetworkInterface.LoopbackInterfaceIndex;
        return (new WifiLink(loopback, IPAddress.Loopback), new Undo(() => Interlocked.Increment(ref NetworksLeft)));
    }
}
