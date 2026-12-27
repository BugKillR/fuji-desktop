using System.Net;

namespace FujiDesktop.Wireless;

/// <summary>Goes from a paired camera to its open photo list: Bluetooth, then Wi-Fi, then the photo connection.</summary>
public sealed class WirelessConnector(ICameraBluetooth bluetooth, IWifiNetwork network, Action<string> log, IPEndPoint? address = null)
{
    /// <summary>The name the camera shows for this PC.</summary>
    public const string ClientName = "Fuji Desktop";

    public WirelessConnector(Action<string> log) : this(new CameraBluetooth(), new WifiNetwork(), log) { }

    // Both run away from the window's thread, so that closing the window can wait for them to clean up.
    public Task<PairedCamera> Pair(Func<string, Task<bool>> confirm, Action<string> tell, CancellationToken cancel) =>
        Task.Run(() => bluetooth.Pair(confirm, tell, log, cancel), cancel);

    /// <summary>
    /// Connects. The photo connection is opened and later closed on <paramref name="worker"/>, which also leaves the camera's Wi-Fi.
    /// Cancel <paramref name="cancel"/> later on, just before closing the source, to cut a running transfer short.
    /// </summary>
    public Task<WirelessSource> Connect(PairedCamera camera, DeviceWorker worker, Action<string> tell, CancellationToken cancel) =>
        Task.Run(() => ConnectNow(camera, worker, tell, cancel), cancel);

    private async Task<WirelessSource> ConnectNow(PairedCamera camera, DeviceWorker worker, Action<string> tell, CancellationToken cancel)
    {
        var (login, link) = await bluetooth.StartWifi(camera, ClientName, tell, log, cancel);
        IDisposable? membership = null;
        var left = false;
        void Leave()
        {
            if (left) return;
            left = true;
            membership?.Dispose();
            link.Dispose();
        }
        try
        {
            tell($"Joining the camera's Wi-Fi, {login.Ssid}.");
            (var wifi, membership) = await network.Join(login, log, cancel);
            tell("Connecting to the camera.");
            var source = await worker.Run(0, () => WirelessSource.Open(address ?? PtpIpClient.CameraAddress, wifi, ClientName, camera.Name, tell, log, Leave, cancel));
            if (cancel.IsCancellationRequested) await worker.Stop(source.Dispose);
            cancel.ThrowIfCancellationRequested();
            return source;
        }
        catch
        {
            Leave();
            throw;
        }
    }
}
