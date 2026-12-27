using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace FujiDesktop.Wireless;

/// <summary>The wireless connection to the camera failed or was lost. The message is meant for the user.</summary>
public sealed class CameraLinkException(string message, Exception? inner = null) : IOException(message, inner);

/// <summary>The PC's side of the camera's Wi-Fi: which adapter, and its address there.</summary>
public sealed record WifiLink(int InterfaceIndex, IPAddress LocalAddress);

internal readonly record struct PtpReply(ushort Code, byte[] Data)
{
    public bool Ok => Code == Ptp.Ok;
}

/// <summary>Codes used over Wi-Fi. Deleting (0x100B), sending files and formatting are left out on purpose.</summary>
internal static class Ptp
{
    public const ushort OpenSession = 0x1002, CloseSession = 0x1003, GetObjectHandles = 0x1007, GetObjectInfo = 0x1008,
        GetThumb = 0x100A, GetPropValue = 0x1015, SetPropValue = 0x1016, GetPartialObject = 0x101B,
        FujiImportFolders = 0x9050, FujiImportDates = 0x9053, FujiExtensionInfo = 0x9054, FujiExtensionThumb = 0x9055;

    public const ushort Ok = 0x2001, Busy = 0x2019, SessionAlreadyOpen = 0x201E;

    // Values that only steer this connection. None of them is a camera setting.
    public const ushort Events = 0xD212, ForceSize = 0xD226, RealSizes = 0xD227, UnknownD22B = 0xD22B,
        ImportCount = 0xD620, ImportHandles = 0xD621, CameraState = 0xDF00, ClientState = 0xDF01,
        ImageVersion = 0xDF21, ObjectVersion = 0xDF22, RemoteVersion = 0xDF24, RemoteObjectVersion = 0xDF25, PhotoViewVersion = 0xDF28;
}

/// <summary>
/// Fujifilm's variant of PTP/IP. One request at a time, from one thread.
/// Follows the protocol notes of maam00/fujikit, with facts from petabyt/libfuji and Th0rgal/fuji-bridge (all MIT).
/// </summary>
internal sealed class PtpIpClient : IDisposable
{
    public static readonly IPEndPoint CameraAddress = new(IPAddress.Parse("192.168.0.1"), 55740);

    private const int LargestPacket = 0x900000;
    private static readonly TimeSpan Answer = TimeSpan.FromSeconds(10);
    private static ReadOnlySpan<byte> CameraMarker => [0x08, 0x70, 0xB0, 0x61, 0x0A, 0x8B, 0x45, 0x93, 0xB2, 0xE7, 0x93, 0x57, 0xDD, 0x36, 0xE0, 0x50];

    private readonly Action<string> _log;
    private Socket? _socket;
    private uint _transaction;
    private long _lastExchange;

    public string? CameraName { get; private set; }

    /// <summary>Writes every answer to the log. On while connecting, where cameras differ most.</summary>
    public bool Trace { get; set; } = true;
    public bool Broken => _socket is null;
    public TimeSpan Idle => TimeSpan.FromMilliseconds(Environment.TickCount64 - _lastExchange);

    private PtpIpClient(Action<string> log) => _log = log;

    public static PtpIpClient Connect(IPEndPoint camera, WifiLink? link, string clientName, Action<string> log, CancellationToken cancel)
    {
        var client = new PtpIpClient(log);
        using var abort = cancel.Register(client.Abort);
        try
        {
            client.Greet(camera, link, clientName, cancel);
            // A session request in the first 50 ms gets no answer.
            Thread.Sleep(80);
            client._transaction = 0;
            var opened = client.Send(Ptp.OpenSession, [1]);
            if (!opened.Ok && opened.Code != Ptp.SessionAlreadyOpen)
                throw new CameraLinkException($"The camera refused the connection (code {opened.Code:X4}).");
            return client;
        }
        catch
        {
            client.Drop();
            throw;
        }
    }

    private void Greet(IPEndPoint camera, WifiLink? link, string clientName, CancellationToken cancel)
    {
        Exception? last = null;
        for (var attempt = 1; attempt <= 6; attempt++)
        {
            cancel.ThrowIfCancellationRequested();
            try
            {
                _socket ??= Dial(camera, link, cancel);
                var own = ((IPEndPoint)_socket.LocalEndPoint!).Address;
                _socket.SendTimeout = _socket.ReceiveTimeout = (int)Answer.TotalMilliseconds;
                SendAll(Hello(clientName, own));
                var reply = ReadPacket();
                var type = BinaryPrimitives.ReadUInt32LittleEndian(reply.AsSpan(4));
                if (type == 2 && reply.Length == 68 && reply.AsSpan(12, 16).SequenceEqual(CameraMarker))
                {
                    CameraName = Encoding.Unicode.GetString(reply, 28, reply.Length - 28).Split('\0')[0];
                    return;
                }
                if (type == 5 && reply.Length >= 12)
                {
                    var reason = BinaryPrimitives.ReadUInt32LittleEndian(reply.AsSpan(8));
                    if (reason != Ptp.Busy)
                        throw new CameraLinkException($"The camera refused this PC (code {reason:X4}). Close XApp on your phone, then connect again.");
                    _log($"Camera busy on greeting {attempt}");
                    cancel.WaitHandle.WaitOne(500);
                    continue;
                }
                throw new IOException($"Unexpected greeting, type {type}, {reply.Length} bytes");
            }
            catch (CameraLinkException) { throw; }
            catch (Exception error) when (!cancel.IsCancellationRequested && (error is IOException or SocketException or ObjectDisposedException or OperationCanceledException))
            {
                // A camera that was just woken can accept a connection and never answer on it, so use a fresh one.
                _log($"Greeting {attempt} failed: {error.Message}");
                last = error;
                Drop();
                cancel.WaitHandle.WaitOne(700);
            }
        }
        cancel.ThrowIfCancellationRequested();
        throw new CameraLinkException("The camera's Wi-Fi is up but the camera didn't answer. Close XApp on your phone, then connect again.", last);
    }

    private static Socket Dial(IPEndPoint camera, WifiLink? link, CancellationToken cancel)
    {
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            if (link is not null)
            {
                // Home routers often use 192.168.0.1 as well. Tie the connection to the Wi-Fi adapter so it can't reach one by mistake.
                const int UnicastInterface = 31;
                socket.SetSocketOption(SocketOptionLevel.IP, (SocketOptionName)UnicastInterface, IPAddress.HostToNetworkOrder(link.InterfaceIndex));
                socket.Bind(new IPEndPoint(link.LocalAddress, 0));
            }
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            limit.CancelAfter(TimeSpan.FromSeconds(8));
            socket.ConnectAsync(camera, limit.Token).AsTask().GetAwaiter().GetResult();
            return socket;
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    internal static byte[] Hello(string clientName, IPAddress own)
    {
        var packet = new byte[82];
        BinaryPrimitives.WriteUInt32LittleEndian(packet, 82);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(4), 1);
        ReadOnlySpan<byte> fixedPart = [0xF2, 0xE4, 0x53, 0x8F, 0xAD, 0xA5, 0x48, 0x5D, 0x87, 0xB2, 0x7F, 0x0B, 0xD3, 0xD5, 0xDE, 0xD0];
        fixedPart.CopyTo(packet.AsSpan(8));
        var address = own.GetAddressBytes();
        Array.Reverse(address);
        address.CopyTo(packet, 24);
        var name = Encoding.Unicode.GetBytes(clientName);
        name.AsSpan(0, Math.Min(name.Length, 52)).CopyTo(packet.AsSpan(28));
        return packet;
    }

    public PtpReply Send(ushort operation, uint[] parameters, byte[]? payload = null, TimeSpan? wait = null)
    {
        if (_socket is not { } socket) throw new CameraLinkException("The wireless connection to the camera was lost.");
        var transaction = ++_transaction;
        try
        {
            socket.ReceiveTimeout = socket.SendTimeout = (int)(wait ?? Answer).TotalMilliseconds;
            var command = Container(1, operation, transaction, 12 + parameters.Length * 4);
            for (var i = 0; i < parameters.Length; i++) BinaryPrimitives.WriteUInt32LittleEndian(command.AsSpan(12 + i * 4), parameters[i]);
            if (payload is not null)
            {
                // Both parts go out in one write, or the camera waits for the second.
                var data = Container(2, operation, transaction, 12 + payload.Length);
                payload.CopyTo(data, 12);
                command = [.. command, .. data];
            }
            SendAll(command);

            var received = new MemoryStream();
            while (true)
            {
                var packet = ReadPacket();
                if (packet.Length < 12) throw new IOException($"Short packet, {packet.Length} bytes");
                var type = BinaryPrimitives.ReadUInt16LittleEndian(packet.AsSpan(4));
                var code = BinaryPrimitives.ReadUInt16LittleEndian(packet.AsSpan(6));
                var owner = BinaryPrimitives.ReadUInt32LittleEndian(packet.AsSpan(8));
                if (type == 4) continue; // An event. Nothing here depends on them.
                if (owner != transaction || type is not (2 or 3) || (type == 2 && code != operation))
                    throw new IOException($"Answer doesn't belong to request {operation:X4}");
                if (type == 2) { received.Write(packet, 12, packet.Length - 12); continue; }
                _lastExchange = Environment.TickCount64;
                var data = received.ToArray();
                if (Trace) _log($"{operation:X4}({string.Join(",", parameters.Select(value => value.ToString("X")))}) gave {code:X4}, {data.Length} bytes {Convert.ToHexString(data, 0, Math.Min(data.Length, 28))}");
                return new PtpReply(code, data);
            }
        }
        catch (Exception error) when (error is IOException or SocketException or ObjectDisposedException)
        {
            // After one missed answer the next would be read as the wrong one, so this connection is finished.
            _log($"Request {operation:X4} failed: {error.Message}");
            Drop();
            throw new CameraLinkException("The wireless connection to the camera was lost.", error);
        }
    }

    private static byte[] Container(ushort type, ushort code, uint transaction, int length)
    {
        var packet = new byte[length];
        BinaryPrimitives.WriteInt32LittleEndian(packet, length);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(4), type);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(6), code);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(8), transaction);
        return packet;
    }

    private void SendAll(byte[] data)
    {
        for (var sent = 0; sent < data.Length;) sent += _socket!.Send(data, sent, data.Length - sent, SocketFlags.None);
    }

    private byte[] ReadPacket()
    {
        var head = new byte[4];
        Fill(head, 0);
        var length = BinaryPrimitives.ReadUInt32LittleEndian(head);
        if (length is < 8 or > LargestPacket) throw new IOException($"Bad packet length {length}");
        var packet = new byte[length];
        head.CopyTo(packet, 0);
        Fill(packet, 4);
        return packet;
    }

    private void Fill(byte[] target, int from)
    {
        while (from < target.Length)
        {
            var read = _socket!.Receive(target, from, target.Length - from, SocketFlags.None);
            if (read == 0) throw new IOException("The camera closed the connection");
            from += read;
        }
    }

    /// <summary>Makes a request that is waiting for the camera fail now. Safe from any thread.</summary>
    public void Abort() => _socket?.Dispose();

    private void Drop()
    {
        _socket?.Dispose();
        _socket = null;
    }

    public void Dispose()
    {
        if (_socket is null) return;
        try
        {
            Send(Ptp.CloseSession, [], wait: TimeSpan.FromSeconds(2));
            if (_socket is not null) SendAll([8, 0, 0, 0, 0xFF, 0xFF, 0xFF, 0xFF]);
        }
        catch (Exception error) when (error is IOException or SocketException or ObjectDisposedException) { /* already gone */ }
        Drop();
    }
}
