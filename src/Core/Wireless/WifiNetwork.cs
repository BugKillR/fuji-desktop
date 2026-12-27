using System.ComponentModel;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Xml.Linq;

namespace FujiDesktop.Wireless;

public sealed record WifiLogin(string Ssid, string Password);

public interface IWifiNetwork
{
    /// <summary>Joins the camera's network. Dispose the result to leave it and go back to the previous network.</summary>
    Task<(WifiLink Link, IDisposable Membership)> Join(WifiLogin login, Action<string> log, CancellationToken cancel);
}

/// <summary>Joins a network through Windows without saving it on the PC.</summary>
public sealed class WifiNetwork : IWifiNetwork
{
    private const int InterfaceSize = 532;
    private const uint Acm = 8, ConnectionComplete = 10, ConnectionFailed = 11;

    public async Task<(WifiLink Link, IDisposable Membership)> Join(WifiLogin login, Action<string> log, CancellationToken cancel)
    {
        var session = new Session();
        try
        {
            var adapter = session.Adapters().FirstOrDefault();
            if (adapter == Guid.Empty) throw new CameraLinkException("Windows found no Wi-Fi adapter. Turn Wi-Fi on in Windows, then connect again.");
            session.Remember(adapter);

            // The camera's network takes a moment to appear, and it is hidden, so failing at first is normal.
            var limit = Environment.TickCount64 + 45_000;
            while (true)
            {
                cancel.ThrowIfCancellationRequested();
                var reason = await session.Connect(adapter, Profile(login), cancel);
                if (reason == 0) break;
                log($"Joining the camera's Wi-Fi failed: {Explain(reason)} ({reason:X})");
                if (Environment.TickCount64 > limit)
                    throw new CameraLinkException($"Windows couldn't join the camera's Wi-Fi ({Explain(reason)}). Move the camera closer, check that Wi-Fi is on in Windows, then connect again.");
                await Task.Delay(1500, cancel);
            }
            var link = await WaitForAddress(adapter, cancel);
            log($"On the camera's Wi-Fi, adapter {link.InterfaceIndex}, steady link {session.KeepSteady(adapter)}");
            return (link, session);
        }
        catch
        {
            session.Dispose();
            throw;
        }
    }

    internal static string Profile(WifiLogin login)
    {
        XNamespace ns = "http://www.microsoft.com/networking/WLAN/profile/v1";
        var open = login.Password.Length == 0;
        var security = new XElement(ns + "security", new XElement(ns + "authEncryption",
            new XElement(ns + "authentication", open ? "open" : "WPA2PSK"),
            new XElement(ns + "encryption", open ? "none" : "AES"),
            new XElement(ns + "useOneX", "false")));
        if (!open)
            security.Add(new XElement(ns + "sharedKey", new XElement(ns + "keyType", "passPhrase"),
                new XElement(ns + "protected", "false"), new XElement(ns + "keyMaterial", login.Password)));
        return new XElement(ns + "WLANProfile",
            new XElement(ns + "name", login.Ssid),
            new XElement(ns + "SSIDConfig",
                new XElement(ns + "SSID", new XElement(ns + "hex", Convert.ToHexString(Encoding.UTF8.GetBytes(login.Ssid))), new XElement(ns + "name", login.Ssid)),
                new XElement(ns + "nonBroadcast", open ? "false" : "true")),
            new XElement(ns + "connectionType", "ESS"),
            new XElement(ns + "connectionMode", "manual"),
            new XElement(ns + "MSM", security)).ToString(SaveOptions.DisableFormatting);
    }

    private static async Task<WifiLink> WaitForAddress(Guid adapter, CancellationToken cancel)
    {
        IPAddress? previous = null;
        for (var limit = Environment.TickCount64 + 20_000; Environment.TickCount64 < limit;)
        {
            await Task.Delay(400, cancel);
            var card = NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(item => Guid.TryParse(item.Id, out var id) && id == adapter);
            if (card is not { OperationalStatus: OperationalStatus.Up }) continue;
            var settings = card.GetIPProperties();
            var address = settings.UnicastAddresses.FirstOrDefault(item =>
                item.Address.AddressFamily == AddressFamily.InterNetwork
                && item.DuplicateAddressDetectionState == DuplicateAddressDetectionState.Preferred
                && !item.Address.ToString().StartsWith("169.254.", StringComparison.Ordinal))?.Address;
            // Seeing it twice rules out an address left over from the previous network.
            if (address is not null && address.Equals(previous)) return new WifiLink(settings.GetIPv4Properties().Index, address);
            previous = address;
        }
        throw new CameraLinkException("The camera's Wi-Fi didn't give this PC an address. Turn the camera off and on, then connect again.");
    }

    internal static string Explain(uint reason)
    {
        var text = new StringBuilder(512);
        return WlanReasonCodeToString(reason, (uint)text.Capacity, text, IntPtr.Zero) == 0 && text.Length > 0 ? text.ToString().Trim().TrimEnd('.') : "unknown reason";
    }

    /// <summary>A connection to the Windows Wi-Fi service that knows which network to go back to.</summary>
    internal sealed class Session : IDisposable
    {
        private readonly IntPtr _handle;
        private readonly NotificationCallback _callback;
        private TaskCompletionSource<uint>? _waiting;
        private Guid _adapter;
        private string? _previousProfile;
        private bool _joined, _disposed;

        public Session()
        {
            Check(WlanOpenHandle(2, IntPtr.Zero, out _, out _handle));
            _callback = OnNotification;
            Check(WlanRegisterNotification(_handle, Acm, false, _callback, IntPtr.Zero, IntPtr.Zero, out _));
        }

        public List<Guid> Adapters()
        {
            Check(WlanEnumInterfaces(_handle, IntPtr.Zero, out var list));
            try
            {
                return [.. Enumerable.Range(0, Marshal.ReadInt32(list)).Select(i => Marshal.PtrToStructure<Guid>(list + 8 + i * InterfaceSize))];
            }
            finally { WlanFreeMemory(list); }
        }

        public void Remember(Guid adapter)
        {
            _adapter = adapter;
            const int currentConnection = 7;
            // Windows may refuse this when location access is off. Then it picks the network to go back to by itself.
            if (WlanQueryInterface(_handle, ref adapter, currentConnection, IntPtr.Zero, out _, out var data, IntPtr.Zero) != 0) return;
            if (Marshal.ReadInt32(data) == 1) _previousProfile = Marshal.PtrToStringUni(data + 8);
            WlanFreeMemory(data);
        }

        /// <summary>Asks Windows not to look for other networks meanwhile, which interrupts transfers. Lasts until this is disposed.</summary>
        public bool KeepSteady(Guid adapter)
        {
            const int backgroundScan = 2, streaming = 3;
            int off = 0, on = 1;
            return (WlanSetInterface(_handle, ref adapter, backgroundScan, sizeof(int), ref off, IntPtr.Zero)
                | WlanSetInterface(_handle, ref adapter, streaming, sizeof(int), ref on, IntPtr.Zero)) == 0;
        }

        /// <summary>Tries once. Returns 0, or Windows' reason for failing.</summary>
        public async Task<uint> Connect(Guid adapter, string profile, CancellationToken cancel)
        {
            var waiting = _waiting = new TaskCompletionSource<uint>(TaskCreationOptions.RunContinuationsAsynchronously);
            _adapter = adapter;
            var request = new ConnectionParameters { Mode = 1, Profile = profile, BssType = 1 };
            Check(WlanConnect(_handle, ref adapter, ref request, IntPtr.Zero));
            // Until Windows reports a failure, it may still be joining, and leaving has to undo that.
            _joined = true;
            const uint noAnswer = 0x00028002;
            try
            {
                var reason = await waiting.Task.WaitAsync(TimeSpan.FromSeconds(20), cancel);
                _joined = reason == 0;
                return reason;
            }
            catch (TimeoutException) { return noAnswer; }
        }

        private void OnNotification(ref NotificationData data, IntPtr context)
        {
            if (data.Source != Acm || data.Code is not (ConnectionComplete or ConnectionFailed) || data.Adapter != _adapter) return;
            const int reasonAt = 560;
            var reason = data.Size >= reasonAt + 4 ? (uint)Marshal.ReadInt32(data.Data + reasonAt) : 1;
            _waiting?.TrySetResult(data.Code == ConnectionFailed && reason == 0 ? 1 : reason);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_joined)
            {
                if (_previousProfile is not null)
                {
                    var back = new ConnectionParameters { Mode = 0, Profile = _previousProfile, BssType = 3 };
                    if (WlanConnect(_handle, ref _adapter, ref back, IntPtr.Zero) != 0) WlanDisconnect(_handle, ref _adapter, IntPtr.Zero);
                }
                else WlanDisconnect(_handle, ref _adapter, IntPtr.Zero);
            }
            WlanCloseHandle(_handle, IntPtr.Zero);
            GC.KeepAlive(_callback);
        }

        private static void Check(uint error)
        {
            if (error == 0) return;
            const uint serviceNotActive = 1062;
            throw new CameraLinkException(error == serviceNotActive
                ? "Windows' Wi-Fi service isn't running."
                : $"Windows' Wi-Fi reported a problem: {new Win32Exception((int)error).Message}");
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ConnectionParameters
    {
        public uint Mode;
        [MarshalAs(UnmanagedType.LPWStr)] public string Profile;
        public IntPtr Ssid;
        public IntPtr DesiredStations;
        public uint BssType;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct NotificationData
    {
        public uint Source;
        public uint Code;
        public Guid Adapter;
        public uint Size;
        public IntPtr Data;
    }

    internal delegate void NotificationCallback(ref NotificationData data, IntPtr context);

    [DllImport("wlanapi.dll")] private static extern uint WlanOpenHandle(uint version, IntPtr reserved, out uint negotiated, out IntPtr handle);
    [DllImport("wlanapi.dll")] private static extern uint WlanCloseHandle(IntPtr handle, IntPtr reserved);
    [DllImport("wlanapi.dll")] private static extern uint WlanEnumInterfaces(IntPtr handle, IntPtr reserved, out IntPtr list);
    [DllImport("wlanapi.dll")] private static extern uint WlanQueryInterface(IntPtr handle, ref Guid adapter, int code, IntPtr reserved, out uint size, out IntPtr data, IntPtr type);
    [DllImport("wlanapi.dll")] private static extern uint WlanConnect(IntPtr handle, ref Guid adapter, ref ConnectionParameters request, IntPtr reserved);
    [DllImport("wlanapi.dll")] private static extern uint WlanSetInterface(IntPtr handle, ref Guid adapter, int code, uint size, ref int value, IntPtr reserved);
    [DllImport("wlanapi.dll")] private static extern uint WlanDisconnect(IntPtr handle, ref Guid adapter, IntPtr reserved);
    [DllImport("wlanapi.dll")] private static extern uint WlanRegisterNotification(IntPtr handle, uint source, [MarshalAs(UnmanagedType.Bool)] bool ignoreDuplicates, NotificationCallback callback, IntPtr context, IntPtr reserved, out uint previous);
    [DllImport("wlanapi.dll")] private static extern void WlanFreeMemory(IntPtr memory);
    [DllImport("wlanapi.dll", CharSet = CharSet.Unicode)] private static extern uint WlanReasonCodeToString(uint reason, uint size, StringBuilder text, IntPtr reserved);
}
