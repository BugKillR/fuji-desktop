using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using System.Threading.Channels;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Devices.Enumeration;
using Windows.Devices.Radios;
using Windows.Foundation;

namespace FujiDesktop.Wireless;

/// <summary>A camera this PC has been paired with. <paramref name="Key"/> is only used by older firmware.</summary>
public sealed record PairedCamera(string DeviceId, string Name, string? Key);

public interface ICameraBluetooth
{
    /// <summary>Pairs with a camera that is in pairing mode. <paramref name="confirm"/> shows a code and asks if it matches.</summary>
    Task<PairedCamera> Pair(Func<string, Task<bool>> confirm, Action<string> tell, Action<string> log, CancellationToken cancel);

    /// <summary>Has the camera start its Wi-Fi. Keep the result until done: the camera needs the Bluetooth link to stay up.</summary>
    Task<(WifiLogin Login, IDisposable Link)> StartWifi(PairedCamera camera, string clientName, Action<string> tell, Action<string> log, CancellationToken cancel);
}

public sealed class CameraBluetooth : ICameraBluetooth
{
    private const ushort Fujifilm = 0x04D8;
    private const byte SecureAdvert = 1, BasicAdvert = 2;

    private static readonly Guid
        BasicStandby = new("731893f9-744e-4899-b7e3-174106ff2b82"),
        PairingScreen = new("a9d2b304-e8d6-4902-8336-352b772d7597"),
        SecureStatus = new("f557d96b-8284-4667-8793-b971c1deca2a"),
        BasicKey = new("aba356eb-9633-4e60-b73f-f52516dbd671"),
        ClientName = new("85b9163e-62d1-49ff-a6f5-054b4630d4a1"),
        WifiName = new("bf6dc9cf-3606-4ec9-a4c8-d77576e93ea4"),
        WifiPassword = new("e809256a-915c-4967-92e8-53b7d4cad213"),
        WifiState = new("a68e3f66-0fcc-4395-8d4c-aa980b5877fa"),
        Launch = new("600655e6-3637-42f1-8fb2-44efc5c63b13");

    // The camera expects a companion to listen to these. Only WifiState matters here.
    private static readonly Guid[] Listened =
    [
        WifiState, new("bd17ba04-b76b-4892-a545-b73ba1f74dae"), new("f9150137-5d40-4801-a8dc-f7fc5b01da50"),
        new("ad06c7b7-f41a-46f4-a29a-712055319122"), new("7170fd5a-56d9-4c19-b043-7a7047d8e1a0"), WifiName,
        new("75823784-fbb7-4b71-abae-cd9a34072e3c"), new("e6692c5c-b7cd-44f4-95fc-eda07ce32560"),
        new("aab609c4-94dd-4d89-bc60-665d5090b828"), new("2a125640-706d-4dd1-b420-c0f4ab93c361"),
        new("82a9f452-c5ce-4ef5-8203-3fc9a47f8171"), new("deef7187-3f43-4364-9e22-11a8c8a15951"),
        new("c95d91ae-b247-4d6d-8661-7dd5d6a0f85b"),
    ];

    private bool _justPaired;

    /// <summary>A camera heard nearby. <paramref name="Ready"/> means it announced that it is waiting to be paired.</summary>
    internal sealed record Sighting(ulong Address, BluetoothAddressType AddressType, string Name, string? Key, short Signal, bool Ready);

    internal static async Task RequireBluetooth()
    {
        var adapter = await BluetoothAdapter.GetDefaultAsync();
        if (adapter is null || !adapter.IsLowEnergySupported) throw new CameraLinkException("This PC has no Bluetooth that can talk to the camera. Use USB instead.");
        var radio = await adapter.GetRadioAsync();
        if (radio is not null && radio.State != RadioState.On) throw new CameraLinkException("Bluetooth is off. Turn it on in Windows, then connect again.");
    }

    public async Task<PairedCamera> Pair(Func<string, Task<bool>> confirm, Action<string> tell, Action<string> log, CancellationToken cancel)
    {
        await RequireBluetooth();
        tell("Looking for a camera in pairing mode.");
        var found = await Look(TimeSpan.FromMinutes(2), tell, cancel)
            ?? throw new CameraLinkException("No camera in pairing mode was found. Start pairing on the camera, keep it close, then try again.");
        log($"Found {found.Name}, signal {found.Signal}, {(found.Key is null ? "secure" : "basic")} pairing, pairing screen {(found.Ready ? "open" : "not announced")}");

        using var device = await BluetoothLEDevice.FromBluetoothAddressAsync(found.Address, found.AddressType)
            ?? throw new CameraLinkException("The camera went away before pairing finished. Try again.");
        var name = found.Name.Length > 0 ? found.Name : device.Name;
        if (found.Key is not null) return new PairedCamera(device.DeviceId, name, found.Key);

        tell($"Pairing with {name}.");
        var pairing = device.DeviceInformation.Pairing;
        // A pairing Windows still remembers is useless once the camera is being paired afresh. Until the camera says that it is, it may be a working one.
        if (pairing.IsPaired && !found.Ready)
            throw new CameraLinkException($"{name} is already paired with this PC, and its pairing screen isn't open. Open that screen on the camera, then try again. If it is open, remove {name} in Windows' Bluetooth settings first.");
        if (pairing.IsPaired) log($"Old pairing removed: {(await pairing.UnpairAsync()).Status}");

        async void OnRequest(DeviceInformationCustomPairing sender, DevicePairingRequestedEventArgs request)
        {
            using var deferral = request.GetDeferral();
            try
            {
                if (request.PairingKind == DevicePairingKinds.ConfirmOnly || await confirm(request.Pin)) request.Accept();
            }
            catch (OperationCanceledException) { /* not accepting makes the pairing fail, which is reported below */ }
        }
        pairing.Custom.PairingRequested += OnRequest;
        try
        {
            var result = await pairing.Custom.PairAsync(DevicePairingKinds.ConfirmOnly | DevicePairingKinds.ConfirmPinMatch,
                DevicePairingProtectionLevel.Encryption).AsTask(cancel);
            log($"Pairing: {result.Status}");
            if (result.Status is not (DevicePairingResultStatus.Paired or DevicePairingResultStatus.AlreadyPaired))
                throw new CameraLinkException(result.Status switch
                {
                    DevicePairingResultStatus.RejectedByHandler or DevicePairingResultStatus.PairingCanceled => "Pairing was cancelled.",
                    DevicePairingResultStatus.AuthenticationTimeout => "The code wasn't confirmed in time. Start pairing on the camera again.",
                    _ => $"Pairing didn't work ({result.Status}). Start pairing on the camera again, then try once more.",
                });
        }
        finally { pairing.Custom.PairingRequested -= OnRequest; }
        _justPaired = true;
        return new PairedCamera(device.DeviceId, name, null);
    }

    /// <summary>
    /// Listens for a camera to pair with. Only listens: nothing is sent to any camera. Some models may not announce their
    /// pairing screen, so a camera that keeps announcing itself without it is returned after a while, marked as not ready.
    /// </summary>
    internal static async Task<Sighting?> Look(TimeSpan time, Action<string> tell, CancellationToken cancel)
    {
        const int settle = 1_500, patience = 45_000;
        var heard = Channel.CreateUnbounded<Sighting>();
        var names = new Dictionary<ulong, string>();
        var watcher = new BluetoothLEAdvertisementWatcher { ScanningMode = BluetoothLEScanningMode.Active };
        watcher.Received += (_, advert) =>
        {
            lock (names)
            {
                if (advert.Advertisement.LocalName is { Length: > 0 } name) names[advert.BluetoothAddress] = name;
                foreach (var maker in advert.Advertisement.ManufacturerData)
                    if (maker.CompanyId == Fujifilm && ReadAdvert(maker.Data.ToArray(), advert.Advertisement.ServiceUuids) is { CanPair: true } camera)
                        heard.Writer.TryWrite(new Sighting(advert.BluetoothAddress, advert.BluetoothAddressType, "", camera.Key, advert.RawSignalStrengthInDBm, camera.Ready));
            }
        };
        watcher.Stopped += (_, stopped) => { if (stopped.Error != BluetoothError.Success) heard.Writer.TryComplete(new CameraLinkException($"Bluetooth stopped listening ({stopped.Error}).")); };
        watcher.Start();
        try
        {
            string NameOf(Sighting sighting) { lock (names) return CleanName(names.GetValueOrDefault(sighting.Address)); }
            Sighting? best = null;
            var asked = false;
            var limit = Environment.TickCount64 + (long)time.TotalMilliseconds;
            while (Environment.TickCount64 < limit)
            {
                using var pause = CancellationTokenSource.CreateLinkedTokenSource(cancel);
                pause.CancelAfter((int)Math.Max(1, limit - Environment.TickCount64));
                try
                {
                    var next = await heard.Reader.ReadAsync(pause.Token);
                    // Give other cameras, and this one's name, a moment to be heard.
                    if (best is null) limit = Math.Min(limit, Environment.TickCount64 + patience);
                    if (next.Ready && best is not { Ready: true }) limit = Math.Min(limit, Environment.TickCount64 + settle);
                    best = Better(best, next);
                    if (asked || best.Ready || Environment.TickCount64 < limit - patience + settle) continue;
                    asked = true;
                    tell($"{NameOf(best)} is nearby, but its pairing screen isn't open. Open it on the camera.");
                }
                catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { break; }
                catch (ChannelClosedException error) { throw error.InnerException ?? error; }
            }
            cancel.ThrowIfCancellationRequested();
            return best is null ? null : best with { Name = NameOf(best) };
        }
        finally { watcher.Stop(); }
    }

    /// <summary>A camera that waits to be paired goes first, then the one with the strongest signal.</summary>
    internal static Sighting Better(Sighting? best, Sighting next) =>
        best is null || (next.Ready, next.Signal).CompareTo((best.Ready, best.Signal)) > 0 ? next : best;

    /// <summary>Tells whether an advert comes from a camera that can be paired, its key on older firmware, and whether it says it is waiting for that.</summary>
    internal static (bool CanPair, string? Key, bool Ready) ReadAdvert(byte[] data, IEnumerable<Guid> services) => data switch
    {
        [SecureAdvert, ..] => (true, null, services.Contains(PairingScreen)),
        [BasicAdvert, _, _, _, _, ..] when !services.Contains(BasicStandby) => (true, Convert.ToHexString(data, 1, 4), true),
        _ => (false, null, false),
    };

    /// <summary>Cameras call themselves something like "1234X-E5-1234". Keep the model.</summary>
    internal static string CleanName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "Fujifilm camera";
        var cut = name.LastIndexOf('-');
        if (cut <= 0) return name;
        var tag = name[(cut + 1)..];
        return tag.Length >= 4 && name.StartsWith(tag, StringComparison.Ordinal) ? name[tag.Length..cut] : name;
    }

    public async Task<(WifiLogin Login, IDisposable Link)> StartWifi(PairedCamera camera, string clientName, Action<string> tell, Action<string> log, CancellationToken cancel)
    {
        await RequireBluetooth();
        tell($"Looking for {camera.Name}. Turn it on and keep it close.");
        for (var attempt = 1; ; attempt++)
        {
            var link = new Link();
            try
            {
                // The first call after pairing has to come at once, while the camera's pairing screen is still open.
                // Later ones only get through right after the camera has announced itself.
                if (!_justPaired && camera.Key is null) await WaitUntilReady(camera, tell, log, cancel);
                _justPaired = false;
                await link.Open(camera, log, cancel);
                tell($"Asking {camera.Name} to start its Wi-Fi.");
                return (await Wake(link, camera, clientName, tell, log, cancel), link);
            }
            catch (Exception error)
            {
                link.Dispose();
                cancel.ThrowIfCancellationRequested();
                // Right after pairing, and when waking up, the camera hangs up once and expects a new call.
                // Windows reports that in many ways. A CameraLinkException already says what is wrong.
                log($"Bluetooth attempt {attempt} failed at {link.Step}: {error.GetType().Name} {error.HResult:X8} {error.Message}");
                if (error is CameraLinkException) throw;
                if (attempt == 6)
                    throw new CameraLinkException($"{camera.Name} didn't answer over Bluetooth. Check that it's on and that its Bluetooth is on. If you removed this PC from the camera, pair again.", error);
                if (attempt == 2) tell($"{camera.Name} isn't answering yet. Press the shutter button halfway to wake it, and check that its Bluetooth is on.");
                await Task.Delay(2500, cancel);
            }
        }
    }

    /// <summary>
    /// Waits until the camera announces itself. While its pairing screen is open, it waits for a new device and hangs up
    /// on ones it already knows, so this also waits for that screen to be closed. A camera that announces nothing is left
    /// for connecting to find out about.
    /// </summary>
    private static async Task WaitUntilReady(PairedCamera camera, Action<string> tell, Action<string> log, CancellationToken cancel)
    {
        var heard = Channel.CreateUnbounded<bool>();
        var watcher = new BluetoothLEAdvertisementWatcher { ScanningMode = BluetoothLEScanningMode.Active };
        string? last = null;
        watcher.Received += (_, advert) =>
        {
            if (!advert.Advertisement.ManufacturerData.Any(maker => maker.CompanyId == Fujifilm && maker.Data.ToArray() is [SecureAdvert, ..])) return;
            var services = string.Join(" ", advert.Advertisement.ServiceUuids.Select(id => id.ToString()[..8]));
            if (services != last) log($"Camera announces {last = services}");
            // Announcements come in two parts, and one of them may have no services.
            if (services.Length > 0) heard.Writer.TryWrite(advert.Advertisement.ServiceUuids.Contains(PairingScreen));
        };
        watcher.Start();
        try
        {
            var limit = Environment.TickCount64 + 8_000;
            var asked = false;
            while (Environment.TickCount64 < limit)
            {
                using var pause = CancellationTokenSource.CreateLinkedTokenSource(cancel);
                pause.CancelAfter((int)Math.Max(1, limit - Environment.TickCount64));
                bool pairing;
                try { pairing = await heard.Reader.ReadAsync(pause.Token); }
                catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { break; }
                if (!pairing) return;
                if (asked) continue;
                asked = true;
                limit = Environment.TickCount64 + 90_000;
                tell($"{camera.Name} is paired, but its pairing screen is still open. Leave it by pressing DISP/BACK or the shutter button halfway.");
            }
            if (asked) throw new CameraLinkException("The camera's pairing screen is still open. Leave it on the camera, then connect again.");
        }
        finally { watcher.Stop(); }
    }

    private static async Task<WifiLogin> Wake(Link link, PairedCamera camera, string clientName, Action<string> tell, Action<string> log, CancellationToken cancel)
    {
        if (link.Has(SecureStatus))
        {
            // The camera hands out a number and expects it back, marked as coming from a companion.
            var status = await link.Read(SecureStatus, cancel);
            if (status.Length != 4) throw new CameraLinkException("The camera answered in a way this app doesn't know yet.");
            log($"Camera status ends in {status[3]:X2}");
            status[3] = 0x20;
            await link.Write(SecureStatus, status, cancel);
        }
        else if (link.Has(BasicKey))
        {
            if (camera.Key is null) throw new CameraLinkException("This camera has to be paired again.");
            await link.Write(BasicKey, Convert.FromHexString(camera.Key), cancel);
        }
        else throw new CameraLinkException("This camera can't start its Wi-Fi for a computer.");

        await link.Write(ClientName, [.. Encoding.UTF8.GetBytes(clientName), 0], cancel);
        foreach (var id in Listened) await link.Listen(id, log, cancel);

        if (!link.Has(WifiName) || !link.Has(Launch)) throw new CameraLinkException("This camera can't start its Wi-Fi over Bluetooth.");
        var ssid = Text(await link.Read(WifiName, cancel));
        if (ssid.Length == 0) throw new CameraLinkException("The camera didn't give the name of its Wi-Fi. Turn it off and on, then connect again.");
        var password = link.Has(WifiPassword) ? Text(await link.Read(WifiPassword, cancel)) : "";

        while (link.States.TryRead(out _)) { }
        byte[] viewImages = [3, 0];
        await link.Write(Launch, viewImages, cancel);
        var patience = Environment.TickCount64 + 45_000;
        for (var busy = 0; ;)
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            limit.CancelAfter(TimeSpan.FromSeconds(12));
            byte[] state;
            try { state = await link.States.ReadAsync(limit.Token); }
            catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { log("No word on the camera's Wi-Fi, trying it anyway"); break; }
            log($"Camera Wi-Fi state {Convert.ToHexString(state)}");
            if (WifiIsUp(state) is not { } up) continue;
            if (up) break;
            // It says so while it shows a menu, such as the pairing screen it was just on.
            if (Environment.TickCount64 > patience) throw new CameraLinkException("The camera is busy and didn't start its Wi-Fi. Unplug the USB cable, leave any menu or playback on the camera, then connect again.");
            if (++busy == 5) tell($"{camera.Name} is busy. Leave its menus by pressing the shutter button halfway.");
            await Task.Delay(busy < 3 ? 300 : 1500, cancel);
            await link.Write(Launch, viewImages, cancel);
        }
        return new WifiLogin(ssid, password);
    }

    /// <summary>True when the Wi-Fi is up, false when the camera is busy, null while it is still starting.</summary>
    internal static bool? WifiIsUp(byte[] state) => state switch
    {
        [0x01 or 0x03, 0x80, ..] => true,
        [0x00, 0x80, ..] => false,
        [0x02, 0x80, ..] or [] => null,
        [var first, ..] => first != 0,
    };

    private static string Text(byte[] data) => Encoding.UTF8.GetString(data).Split('\0')[0].Trim();

    /// <summary>An open Bluetooth connection to one camera.</summary>
    private sealed class Link : IDisposable
    {
        private readonly Dictionary<Guid, GattCharacteristic> _parts = [];
        private readonly List<GattDeviceService> _services = [];
        private readonly Channel<byte[]> _states = Channel.CreateUnbounded<byte[]>();
        private BluetoothLEDevice? _device;
        private GattSession? _session;
        private TypedEventHandler<BluetoothLEDevice, object>? _linkChanged;

        public ChannelReader<byte[]> States => _states.Reader;

        /// <summary>What was being done last, for the log.</summary>
        public string Step { get; private set; } = "finding the camera";
        public bool Has(Guid id) => _parts.ContainsKey(id);

        public async Task Open(PairedCamera camera, Action<string> log, CancellationToken cancel)
        {
            try { _device = await BluetoothLEDevice.FromIdAsync(camera.DeviceId).AsTask(cancel); }
            catch (ArgumentException) { /* remembered from another Bluetooth adapter, or removed from Windows */ }
            if (camera.Key is null && _device is not { DeviceInformation.Pairing.IsPaired: true })
            {
                // Once paired, Windows can list the camera under a different address than it was found at.
                _device?.Dispose();
                var paired = await DeviceInformation.FindAllAsync(BluetoothLEDevice.GetDeviceSelectorFromPairingState(true)).AsTask(cancel);
                var match = paired.FirstOrDefault(item => item.Name.Contains(camera.Name, StringComparison.OrdinalIgnoreCase));
                _device = match is null ? null : await BluetoothLEDevice.FromIdAsync(match.Id).AsTask(cancel);
            }
            if (_device is null) throw new CameraLinkException($"{camera.Name} is no longer paired with this PC. Pair it again.");
            _linkChanged = (device, _) => log($"Bluetooth link: {device.ConnectionStatus}");
            _device.ConnectionStatusChanged += _linkChanged;
            Step = "opening the link";
            _session = await GattSession.FromDeviceIdAsync(_device.BluetoothDeviceId).AsTask(cancel);
            _session.MaintainConnection = true;

            Step = "listing services";
            var services = await _device.GetGattServicesAsync(BluetoothCacheMode.Uncached).AsTask(cancel);
            Check(services.Status, services.ProtocolError);
            foreach (var service in services.Services)
            {
                _services.Add(service);
                var parts = await service.GetCharacteristicsAsync(BluetoothCacheMode.Uncached).AsTask(cancel);
                if (parts.Status == GattCommunicationStatus.Unreachable) throw new IOException("Bluetooth: the camera hung up");
                if (parts.Status != GattCommunicationStatus.Success) continue; // Windows keeps a few standard services to itself.
                foreach (var part in parts.Characteristics) _parts.TryAdd(part.Uuid, part);
            }
            log($"Bluetooth connected, {_parts.Count} characteristics");
        }

        public async Task<byte[]> Read(Guid id, CancellationToken cancel)
        {
            Step = $"reading {id.ToString()[..8]}";
            var result = await _parts[id].ReadValueAsync(BluetoothCacheMode.Uncached).AsTask(cancel);
            Check(result.Status, result.ProtocolError);
            return result.Value.ToArray();
        }

        public async Task Write(Guid id, byte[] value, CancellationToken cancel)
        {
            if (!_parts.TryGetValue(id, out var part)) throw new CameraLinkException("This camera's Bluetooth works in a way this app doesn't know yet.");
            Step = $"writing {id.ToString()[..8]}";
            var result = await part.WriteValueWithResultAsync(value.AsBuffer(), GattWriteOption.WriteWithResponse).AsTask(cancel);
            Check(result.Status, result.ProtocolError);
        }

        public async Task Listen(Guid id, Action<string> log, CancellationToken cancel)
        {
            if (!_parts.TryGetValue(id, out var part)) return;
            var kind = part.CharacteristicProperties.HasFlag(GattCharacteristicProperties.Indicate) ? GattClientCharacteristicConfigurationDescriptorValue.Indicate
                : part.CharacteristicProperties.HasFlag(GattCharacteristicProperties.Notify) ? GattClientCharacteristicConfigurationDescriptorValue.Notify
                : GattClientCharacteristicConfigurationDescriptorValue.None;
            if (kind == GattClientCharacteristicConfigurationDescriptorValue.None) return;
            if (id == WifiState) part.ValueChanged += (_, change) => _states.Writer.TryWrite(change.CharacteristicValue.ToArray());
            Step = $"listening to {id.ToString()[..8]}";
            var status = await part.WriteClientCharacteristicConfigurationDescriptorAsync(kind).AsTask(cancel);
            if (status != GattCommunicationStatus.Success) log($"Not listening to {id}: {status}");
        }

        private static void Check(GattCommunicationStatus status, byte? error)
        {
            if (status == GattCommunicationStatus.Success) return;
            const byte notAuthenticated = 0x05, notEncrypted = 0x0F;
            if (status == GattCommunicationStatus.AccessDenied || error is notAuthenticated or notEncrypted)
                throw new CameraLinkException("The camera no longer accepts this PC. Pair it again.");
            throw new IOException($"Bluetooth: {status}{(error is null ? "" : $" {error:X2}")}");
        }

        public void Dispose()
        {
            _states.Writer.TryComplete();
            foreach (var service in _services) service.Dispose();
            _session?.Dispose();
            if (_device is not null) _device.ConnectionStatusChanged -= _linkChanged;
            _device?.Dispose();
        }
    }
}
