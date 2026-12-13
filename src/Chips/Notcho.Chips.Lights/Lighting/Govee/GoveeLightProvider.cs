using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Notcho.Lighting.Govee;

public sealed class GoveeOptions
{
    /// <summary>How long a scan listens for devices to answer.</summary>
    public TimeSpan ScanTimeout { get; set; } = TimeSpan.FromSeconds(2.5);

    /// <summary>How long to wait for a device to answer a status request.</summary>
    public TimeSpan StatusTimeout { get; set; } = TimeSpan.FromSeconds(1.2);

    /// <summary>Minimum gap between datagrams to one device; Govee firmware drops packets sent faster.</summary>
    public TimeSpan MinPacketInterval { get; set; } = TimeSpan.FromMilliseconds(40);

    /// <summary>
    /// When the multicast scan is blocked or misses devices, probe every address on
    /// the local subnet directly. Unicast needs no special entitlement on iOS, only
    /// local network permission.
    /// </summary>
    public bool SubnetSweep { get; set; } = true;

    /// <summary>
    /// Device IPs to probe directly, in addition to the scans. Covers lights on
    /// another subnet, or networks where the sweep can't reach them.
    /// </summary>
    public List<string> ManualAddresses { get; set; } = [];

    /// <summary>
    /// Optional Govee developer API key. Only used to look up the names devices
    /// were given in the Govee app, and to report account lights the LAN scan
    /// missed — all control stays on the LAN.
    /// </summary>
    public string? ApiKey { get; set; }

    /// <summary>
    /// How long to wait for the reply port (UDP 4002) when another app on this machine has it.
    /// Devices always reply to that port, so only one process can hear them at a time; each
    /// holds it just for the length of a scan or status read.
    /// </summary>
    public TimeSpan ReplyPortWait { get; set; } = TimeSpan.FromSeconds(12);
}

/// <summary>Thrown when a Govee device can't be reached or didn't apply a command.</summary>
public sealed class GoveeException(string message) : Exception(message);

/// <summary>
/// From ShinyTV's light control, without its streaming.
/// Govee lights over the LAN UDP API ("LAN Control" must be switched on per
/// device in the Govee Home app). The cloud API's rate limits make it useless
/// for effects; the LAN API has none and answers in milliseconds.
/// </summary>
public sealed class GoveeLightProvider : ILightProvider, IDisposable
{
    public const string ProviderId = "govee";

    const string MulticastAddress = "239.255.255.250";
    const int ScanPort = 4001;     // devices listen for scans here
    const int ListenPort = 4002;   // devices always reply to this port
    const int CommandPort = 4003;  // devices listen for commands here
    const string CloudDevicesUrl = "https://openapi.api.govee.com/router/api/v1/user/devices";

    const LightCapabilities Capabilities =
        LightCapabilities.OnOff | LightCapabilities.Brightness | LightCapabilities.Color | LightCapabilities.ColorTemperature;

    readonly ConcurrentDictionary<string, GoveeDevice> devices = new(StringComparer.OrdinalIgnoreCase);
    readonly ConcurrentDictionary<string, TaskCompletionSource<GoveeStatusData>> pendingStatus = new();
    readonly ConcurrentDictionary<string, DeviceChannel> channels = new();
    readonly HttpClient http;
    readonly bool ownsHttp;
    readonly ILogger logger;
    readonly TimeProvider time;
    readonly Lock socketLock = new();
    readonly SemaphoreSlim listenGate = new(1, 1);
    readonly CancellationTokenSource lifetime = new();
    UdpClient? sender;      // commands: any local port, held for the provider's life
    UdpClient? listener;    // the reply port, held only while replies are awaited
    int listeners;
    readonly ConcurrentDictionary<string, DateTimeOffset> statusReplies = new();
    (string Key, List<GoveeCloudDevice> Devices)? cloudDevices;

    public GoveeLightProvider(GoveeOptions? options = null, HttpClient? httpClient = null, ILogger<GoveeLightProvider>? logger = null, TimeProvider? time = null)
    {
        Options = options ?? new GoveeOptions();
        ownsHttp = httpClient is null;
        http = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        this.logger = logger ?? NullLogger<GoveeLightProvider>.Instance;
        this.time = time ?? TimeProvider.System;
    }

    public string Id => ProviderId;
    public string DisplayName => "Govee";

    /// <summary>Mutable at runtime, e.g. when the user adds a device IP.</summary>
    public GoveeOptions Options { get; }

    /// <summary>LAN control needs no pairing.</summary>
    public bool IsConfigured => true;

    /// <summary>
    /// True when the last scan couldn't send to the multicast group — on iOS
    /// that means the app lacks the multicast entitlement, so devices must be
    /// added by IP via <see cref="GoveeOptions.ManualAddresses"/>.
    /// </summary>
    public bool MulticastBlocked { get; private set; }

    /// <summary>
    /// Names of lights in the Govee account (needs <see cref="GoveeOptions.ApiKey"/>)
    /// that the last scan didn't find on the network — usually LAN Control is off.
    /// </summary>
    public IReadOnlyList<string> MissingFromNetwork { get; private set; } = [];

    /// <summary>
    /// True when the last subnet sweep couldn't send to a single address. On iOS
    /// that means Local Network access is denied (or the prompt is still unanswered).
    /// </summary>
    public bool LocalNetworkBlocked { get; private set; }

    /// <summary>
    /// Sends one datagram on the LAN so iOS asks for Local Network access now,
    /// rather than mid-scan where the first sweep would be dropped.
    /// </summary>
    public void RequestLocalNetworkAccess()
    {
        var host = LocalSubnetHosts().FirstOrDefault();
        if (host is null)
            return;

        try
        {
            Sender().Send(ScanMessage(), new IPEndPoint(host, ScanPort));
        }
        catch (Exception ex) when (ex is SocketException or GoveeException)
        {
            logger.LogDebug(ex, "Govee local network probe failed");
        }
    }

    // ---- ILightProvider ----

    public async Task<IReadOnlyList<Light>> GetLightsAsync(CancellationToken ct = default)
    {
        using var listening = await ListenAsync(ct).ConfigureAwait(false);
        var since = time.GetUtcNow();
        LocalNetworkBlocked = false;
        var cloudTask = GetCloudDevicesAsync(ct);

        // UDP is lossy; ask twice.
        await SendScanAsync(ct).ConfigureAwait(false);
        await Task.Delay(Options.ScanTimeout / 2, ct).ConfigureAwait(false);
        await SendScanAsync(ct).ConfigureAwait(false);
        await Task.Delay(Options.ScanTimeout / 2, ct).ConfigureAwait(false);

        var cloud = await cloudTask.ConfigureAwait(false);
        var cloudLights = cloud.Where(IsLight).ToList();

        var foundIds = FoundSince(since).Select(d => NormalizeId(d.Id)).ToHashSet();
        if (Options.SubnetSweep && (MulticastBlocked || cloudLights.Any(c => !foundIds.Contains(NormalizeId(c.Device!)))))
            await SweepSubnetAsync(since, ct).ConfigureAwait(false);

        var found = FoundSince(since);

        // Some firmware ignores unicast scans; a device that answers a status
        // request is still controllable, we just don't learn its id/model.
        foreach (var ip in Options.ManualAddresses.Where(ip => found.All(d => d.Ip != ip)))
        {
            try
            {
                await GetStatusAsync(ip, ct).ConfigureAwait(false);
                var device = Answered(ip, time.GetUtcNow());
                devices[device.Id] = device;
                found.Add(device);
            }
            catch (GoveeException)
            {
                logger.LogInformation("Govee device at {Ip} did not answer", ip);
            }
        }

        var names = cloud
            .Where(d => !string.IsNullOrWhiteSpace(d.DeviceName))
            .GroupBy(d => NormalizeId(d.Device!))
            .ToDictionary(g => g.Key, g => g.First().DeviceName!);

        var foundNow = found.Select(d => NormalizeId(d.Id)).ToHashSet();
        MissingFromNetwork = cloudLights
            .Where(c => !foundNow.Contains(NormalizeId(c.Device!)))
            .Select(c => c.DeviceName ?? c.Sku ?? c.Device!)
            .ToList();

        return found
            .Select(d => new Light(
                ProviderId,
                d.Id,
                names.GetValueOrDefault(NormalizeId(d.Id)) ?? DefaultName(d),
                Capabilities,
                d.Sku,
                Address: d.Ip))
            .OrderBy(l => l.Name)
            .ToList();
    }

    /// <summary>Devices seen since a scan began, one per IP (a scan reply beats a bare status reply).</summary>
    List<GoveeDevice> FoundSince(DateTimeOffset since) => devices.Values
        .Where(d => d.LastSeen >= since)
        .GroupBy(d => d.Ip)
        .Select(g => g.OrderBy(d => d.Id.StartsWith("ip-", StringComparison.Ordinal)).First())
        .ToList();

    public async Task SetAsync(Light light, LightCommand command, CancellationToken ct = default)
    {
        var ip = AddressFor(light);
        var ch = Channel(ip);

        await ch.Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            // Send only what changed — every datagram costs ~40ms of device time.
            if (command.On == true && ch.On != true)
            {
                await SendPacedAsync(ch, ip, TurnMessage(true), ct).ConfigureAwait(false);
                ch.On = true;
            }

            if (command.Brightness is { } b && ch.Brightness != ToGoveeBrightness(b))
            {
                ch.Brightness = ToGoveeBrightness(b);
                await SendPacedAsync(ch, ip, BrightnessMessage(ch.Brightness.Value), ct).ConfigureAwait(false);
            }

            if (command.Color is { } color)
            {
                if (ch.Color != color || ch.Kelvin is not (null or 0))
                {
                    await SendPacedAsync(ch, ip, ColorMessage(color, 0), ct).ConfigureAwait(false);
                    (ch.Color, ch.Kelvin) = (color, 0);
                }
            }
            else if (command.ColorTemperatureKelvin is { } k && ch.Kelvin != ClampKelvin(k))
            {
                await SendPacedAsync(ch, ip, ColorMessage(RgbColor.FromKelvin(k), ClampKelvin(k)), ct).ConfigureAwait(false);
                (ch.Color, ch.Kelvin) = (null, ClampKelvin(k));
            }

            if (command.On == false && ch.On != false)
            {
                await SendPacedAsync(ch, ip, TurnMessage(false), ct).ConfigureAwait(false);
                ch.On = false;
            }
        }
        finally
        {
            ch.Gate.Release();
        }
    }

    public async Task<LightSnapshot> CaptureAsync(Light light, CancellationToken ct = default)
    {
        string ip;
        GoveeStatusData status;
        try
        {
            ip = AddressFor(light);
            status = await GetStatusAsync(ip, ct).ConfigureAwait(false);
        }
        catch (GoveeException)
        {
            // DHCP may have moved it; rescan once before giving up.
            if (!await TryRelocateAsync(light, ct).ConfigureAwait(false))
                return new LightSnapshot(light, new LightState(false, 0, Reachable: false), null, time.GetUtcNow());

            ip = AddressFor(light);
            status = await GetStatusAsync(ip, ct).ConfigureAwait(false);
        }

        var rgb = status.Color is { } c ? new RgbColor((byte)c.R, (byte)c.G, (byte)c.B) : RgbColor.White;
        var usesKelvin = status.ColorTemInKelvin > 0;

        var ch = Channel(ip);
        (ch.On, ch.Brightness, ch.Color, ch.Kelvin) =
            (status.OnOff == 1, status.Brightness, usesKelvin ? null : rgb, status.ColorTemInKelvin);

        var data = new Dictionary<string, string>
        {
            ["ip"] = ip,
            ["on"] = status.OnOff == 1 ? "1" : "0",
            ["brightness"] = Str(status.Brightness),
            ["color"] = rgb.ToHex(),
            ["kelvin"] = Str(status.ColorTemInKelvin)
        };

        var state = new LightState(
            status.OnOff == 1,
            status.Brightness / 100.0,
            usesKelvin ? null : rgb,
            usesKelvin ? status.ColorTemInKelvin : null);

        return new LightSnapshot(light, state, data, time.GetUtcNow());
    }

    public async Task RestoreAsync(LightSnapshot snapshot, CancellationToken ct = default)
    {
        var data = snapshot.ProviderData ?? [];
        var ip = devices.TryGetValue(snapshot.Light.Id, out var known)
            ? known.Ip
            : data.GetValueOrDefault("ip") ?? AddressFor(snapshot.Light);

        var wasOn = data.GetValueOrDefault("on") != "0";
        var brightness = Math.Clamp(ParseInt(data.GetValueOrDefault("brightness")) ?? 100, 1, 100);
        var kelvin = ParseInt(data.GetValueOrDefault("kelvin")) ?? 0;
        var color = RgbColor.TryFromHex(data.GetValueOrDefault("color"), out var c) ? c : RgbColor.White;

        var ch = Channel(ip);
        await ch.Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            // No de-duplication here: restores must land even if our cache is wrong.
            if (wasOn)
                await SendPacedAsync(ch, ip, TurnMessage(true), ct).ConfigureAwait(false);
            await SendPacedAsync(ch, ip, BrightnessMessage(brightness), ct).ConfigureAwait(false);
            await SendPacedAsync(ch, ip, ColorMessage(kelvin > 0 ? RgbColor.FromKelvin(kelvin) : color, kelvin), ct).ConfigureAwait(false);
            if (!wasOn)
                await SendPacedAsync(ch, ip, TurnMessage(false), ct).ConfigureAwait(false);

            (ch.On, ch.Brightness, ch.Color, ch.Kelvin) = (wasOn, brightness, kelvin > 0 ? null : color, kelvin);
        }
        finally
        {
            ch.Gate.Release();
        }

        // Fire-and-forget UDP gives no ack, so read the state back to confirm.
        await Task.Delay(TimeSpan.FromMilliseconds(250), ct).ConfigureAwait(false);
        var status = await GetStatusAsync(ip, ct).ConfigureAwait(false);
        if ((status.OnOff == 1) != wasOn || (wasOn && Math.Abs(status.Brightness - brightness) > 2))
        {
            ch.Forget();
            throw new GoveeException($"{snapshot.Light.Name} did not return to its previous state");
        }
    }

    public void Dispose()
    {
        lifetime.Cancel();
        lock (socketLock)
        {
            sender?.Dispose();
            sender = null;
            listener?.Dispose();
            listener = null;
            listeners = 0;
        }
        if (ownsHttp)
            http.Dispose();
    }

    // ---- LAN protocol ----

    internal static byte[] Message(string cmd, JsonObject data) =>
        Encoding.UTF8.GetBytes(new JsonObject { ["msg"] = new JsonObject { ["cmd"] = cmd, ["data"] = data } }.ToJsonString());

    internal static byte[] ScanMessage() => Message("scan", new JsonObject { ["account_topic"] = "reserve" });

    internal static byte[] StatusMessage() => Message("devStatus", new JsonObject());

    internal static byte[] TurnMessage(bool on) => Message("turn", new JsonObject { ["value"] = on ? 1 : 0 });

    internal static byte[] BrightnessMessage(int value) => Message("brightness", new JsonObject { ["value"] = value });

    /// <summary>A non-zero kelvin puts the device in white mode and the RGB is ignored.</summary>
    internal static byte[] ColorMessage(RgbColor color, int kelvin) => Message("colorwc", new JsonObject
    {
        ["color"] = new JsonObject { ["r"] = color.R, ["g"] = color.G, ["b"] = color.B },
        ["colorTemInKelvin"] = kelvin
    });

    internal static int ToGoveeBrightness(double brightness) => Math.Clamp((int)Math.Round(brightness * 100), 1, 100);

    static int ClampKelvin(int kelvin) => Math.Clamp(kelvin, 2000, 9000);

    /// <summary>
    /// Holds the reply port until disposed. Devices reply only to UDP 4002, and when two processes
    /// share a port the OS hands each unicast datagram to just one of them - so another app on the
    /// machine silently took every reply. The port is now bound
    /// exclusively, and only while replies are awaited, so apps take turns instead.
    /// </summary>
    async Task<IDisposable> ListenAsync(CancellationToken ct)
    {
        await listenGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            lock (socketLock)
            {
                if (listener is not null)
                {
                    listeners++;
                    return new Listening(this);
                }
            }

            var client = await BindReplyPortAsync(ct).ConfigureAwait(false);
            lock (socketLock)
            {
                listener = client;
                listeners = 1;
            }
            _ = ReceiveLoopAsync(client, lifetime.Token);
            return new Listening(this);
        }
        finally
        {
            listenGate.Release();
        }
    }

    void StopListening()
    {
        UdpClient? closing = null;
        lock (socketLock)
        {
            if (listeners > 0 && --listeners == 0)
                (closing, listener) = (listener, null);
        }
        closing?.Dispose();
    }

    async Task<UdpClient> BindReplyPortAsync(CancellationToken ct)
    {
        var deadline = time.GetUtcNow() + Options.ReplyPortWait;
        while (true)
        {
            ObjectDisposedException.ThrowIf(lifetime.IsCancellationRequested, this);

            // No ReuseAddress: a shared port loses replies to whichever socket the OS picks.
            var client = new UdpClient(AddressFamily.InterNetwork);
            try
            {
                client.Client.Bind(new IPEndPoint(IPAddress.Any, ListenPort));
                return client;
            }
            catch (SocketException ex) when (ex.SocketErrorCode == SocketError.AddressAlreadyInUse)
            {
                client.Dispose();
                if (time.GetUtcNow() >= deadline)
                    throw new GoveeException(
                        $"Another app on this device is talking to Govee lights (UDP port {ListenPort} is busy). Try again in a moment, or close the other app.");
                await Task.Delay(TimeSpan.FromMilliseconds(250), ct).ConfigureAwait(false);
            }
            catch (SocketException ex)
            {
                client.Dispose();
                throw new GoveeException($"Could not listen on UDP {ListenPort} for Govee replies: {ex.Message}");
            }
        }
    }

    sealed class Listening(GoveeLightProvider provider) : IDisposable
    {
        int disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) == 0)
                provider.StopListening();
        }
    }

    async Task ReceiveLoopAsync(UdpClient client, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            UdpReceiveResult? result = null;
            try
            {
                result = await client.ReceiveAsync(ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
            {
                return;
            }
            catch (SocketException ex)
            {
                // closing the reply port mid-receive can surface as OperationAborted
                lock (socketLock)
                {
                    if (!ReferenceEquals(listener, client))
                        return;
                }
                logger.LogDebug(ex, "Govee receive error");
            }

            if (result is { } datagram)
            {
                try
                {
                    Handle(datagram.Buffer, datagram.RemoteEndPoint.Address.ToString());
                }
                catch (Exception ex)
                {
                    logger.LogDebug(ex, "Ignoring malformed Govee datagram from {Ip}", datagram.RemoteEndPoint.Address);
                }
            }
        }
    }

    void Handle(byte[] buffer, string remoteIp)
    {
        var envelope = JsonSerializer.Deserialize(buffer, GoveeJsonContext.Default.GoveeEnvelope);
        if (envelope?.Msg is not { } msg)
            return;

        switch (msg.Cmd)
        {
            case "scan":
                var scan = msg.Data.Deserialize(GoveeJsonContext.Default.GoveeScanData);
                var ip = scan?.Ip ?? remoteIp;
                var id = scan?.Device ?? $"ip-{ip}";
                devices[id] = new GoveeDevice(id, ip, scan?.Sku ?? "Govee", time.GetUtcNow());
                break;

            case "devStatus":
                var status = msg.Data.Deserialize(GoveeJsonContext.Default.GoveeStatusData);
                if (status is null)
                    break;
                if (pendingStatus.TryGetValue(remoteIp, out var tcs))
                    tcs.TrySetResult(status);
                else
                    statusReplies[remoteIp] = time.GetUtcNow();   // answered a subnet sweep
                break;
        }
    }

    async Task SendScanAsync(CancellationToken ct)
    {
        var payload = ScanMessage();
        try
        {
            await Listener().SendAsync(payload, new IPEndPoint(IPAddress.Parse(MulticastAddress), ScanPort), ct).ConfigureAwait(false);
            MulticastBlocked = false;
        }
        catch (SocketException ex)
        {
            MulticastBlocked = true;
            logger.LogInformation(ex, "Govee multicast scan blocked; relying on manual addresses");
        }

        foreach (var ip in Options.ManualAddresses)
        {
            if (IPAddress.TryParse(ip, out var address))
            {
                try
                {
                    await Listener().SendAsync(payload, new IPEndPoint(address, ScanPort), ct).ConfigureAwait(false);
                }
                catch (SocketException ex)
                {
                    logger.LogDebug(ex, "Govee unicast scan to {Ip} failed", ip);
                }
            }
        }
    }

    /// <summary>
    /// Asks every address on the local subnet directly: a scan (answered with id
    /// and model) and a status request (answered by firmware that ignores unicast
    /// scans). This is what finds lights on iOS, where multicast needs an entitlement.
    /// </summary>
    async Task SweepSubnetAsync(DateTimeOffset since, CancellationToken ct)
    {
        var hosts = LocalSubnetHosts();
        if (hosts.Count == 0)
            return;

        logger.LogDebug("Govee subnet sweep of {Count} addresses", hosts.Count);
        var scan = ScanMessage();
        var status = StatusMessage();
        var sent = 0;

        for (var round = 0; round < 2; round++)
        {
            for (var i = 0; i < hosts.Count; i++)
            {
                try
                {
                    await Listener().SendAsync(scan, new IPEndPoint(hosts[i], ScanPort), ct).ConfigureAwait(false);
                    await Listener().SendAsync(status, new IPEndPoint(hosts[i], CommandPort), ct).ConfigureAwait(false);
                    sent++;
                }
                catch (SocketException)
                {
                    // host unreachable etc. — expected for most addresses
                }

                // Don't overrun the socket's send buffer.
                if (i % 32 == 31)
                    await Task.Delay(5, ct).ConfigureAwait(false);
            }
            await Task.Delay(Options.ScanTimeout / 2, ct).ConfigureAwait(false);
        }

        // Absent hosts still accept the datagram; only a denied permission rejects every one.
        LocalNetworkBlocked = sent == 0;
        if (LocalNetworkBlocked)
            logger.LogInformation("Govee subnet sweep could not send to any address; local network access is likely denied");

        foreach (var (ip, seen) in statusReplies)
        {
            if (seen >= since && !devices.Values.Any(d => d.Ip == ip && d.LastSeen >= since))
            {
                var device = Answered(ip, seen);
                devices[device.Id] = device;
            }
        }
    }

    // A device that answered a status request: by the id a scan gave it at that address before (this run, or a light
    // remembered from the last scan), so its key doesn't flip to "ip-<address>" and back between scans
    GoveeDevice Answered(string ip, DateTimeOffset seen)
    {
        var known = devices.Values
            .Where(d => d.Ip == ip && !d.Id.StartsWith("ip-", StringComparison.Ordinal))
            .MaxBy(d => d.LastSeen);
        return known == null ? new GoveeDevice($"ip-{ip}", ip, "Govee", seen) : known with { LastSeen = seen };
    }

    /// <summary>Lights from an earlier scan, so a light that only answers a status request keeps the id it had.</summary>
    public void Remember(IEnumerable<Light> lights)
    {
        foreach (var light in lights.Where(l => l.ProviderId == ProviderId && l.Address != null && !l.Id.StartsWith("ip-", StringComparison.Ordinal)))
            devices.TryAdd(light.Id, new GoveeDevice(light.Id, light.Address!, light.Model ?? "Govee", DateTimeOffset.MinValue));
    }

    /// <summary>Every host address on the device's Wi-Fi/Ethernet IPv4 subnets (capped at a /22).</summary>
    internal static List<IPAddress> LocalSubnetHosts()
    {
        var hosts = new List<IPAddress>();
        var seen = new HashSet<uint>();
        NetworkInterface[] nics;
        try
        {
            nics = NetworkInterface.GetAllNetworkInterfaces();
        }
        catch (Exception)
        {
            return hosts;
        }

        var lan = nics.Where(nic =>
            nic.OperationalStatus == OperationalStatus.Up
            && nic.NetworkInterfaceType != NetworkInterfaceType.Loopback
            && !IsCellularOrVpn(nic.Name));

        foreach (var nic in lan)
        {
            var addresses = UnicastAddresses(nic)
                .Where(ua => ua.Address.AddressFamily == AddressFamily.InterNetwork && IsPrivate(ua.Address))
                .Select(ua => (Info: ua, Prefix: PrefixLength(ua)))
                .Where(x => x.Prefix <= 30);

            foreach (var (ua, subnetPrefix) in addresses)
            {
                var prefix = subnetPrefix < 22 ? 24 : subnetPrefix;   // big network: just sweep our own /24

                var self = ToUInt(ua.Address);
                var mask = uint.MaxValue << (32 - prefix);
                var network = self & mask;
                var broadcast = network | ~mask;
                for (var h = network + 1; h < broadcast; h++)
                {
                    if (h != self && seen.Add(h))
                        hosts.Add(new IPAddress(new[] { (byte)(h >> 24), (byte)(h >> 16), (byte)(h >> 8), (byte)h }));
                }
            }
        }
        return hosts;
    }

    static IEnumerable<UnicastIPAddressInformation> UnicastAddresses(NetworkInterface nic)
    {
        try
        {
            return nic.GetIPProperties().UnicastAddresses;
        }
        catch (Exception)
        {
            return [];
        }
    }

    static int PrefixLength(UnicastIPAddressInformation address)
    {
        try
        {
            return address.PrefixLength;
        }
        catch (Exception)
        {
            return 24;
        }
    }

    static bool IsCellularOrVpn(string name) =>
        name.StartsWith("pdp_ip", StringComparison.Ordinal)
        || name.StartsWith("rmnet", StringComparison.Ordinal)
        || name.StartsWith("ccmni", StringComparison.Ordinal)
        || name.StartsWith("utun", StringComparison.Ordinal)
        || name.StartsWith("ipsec", StringComparison.Ordinal)
        || name.StartsWith("tun", StringComparison.Ordinal);

    static bool IsPrivate(IPAddress address)
    {
        var b = address.GetAddressBytes();
        return b[0] == 10
            || (b[0] == 172 && b[1] is >= 16 and <= 31)
            || (b[0] == 192 && b[1] == 168);
    }

    static uint ToUInt(IPAddress address)
    {
        var b = address.GetAddressBytes();
        return (uint)(b[0] << 24 | b[1] << 16 | b[2] << 8 | b[3]);
    }

    async Task<GoveeStatusData> GetStatusAsync(string ip, CancellationToken ct)
    {
        using var listening = await ListenAsync(ct).ConfigureAwait(false);
        var endpoint = new IPEndPoint(IPAddress.Parse(ip), CommandPort);

        for (var attempt = 0; attempt < 2; attempt++)
        {
            var tcs = pendingStatus.GetOrAdd(ip, _ => new TaskCompletionSource<GoveeStatusData>(TaskCreationOptions.RunContinuationsAsynchronously));
            try
            {
                await Listener().SendAsync(StatusMessage(), endpoint, ct).ConfigureAwait(false);
                return await tcs.Task.WaitAsync(Options.StatusTimeout, ct).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                // lost datagram — retry once
            }
            catch (SocketException ex)
            {
                throw new GoveeException($"Could not reach Govee device at {ip}: {ex.Message}");
            }
            finally
            {
                pendingStatus.TryRemove(new KeyValuePair<string, TaskCompletionSource<GoveeStatusData>>(ip, tcs));
            }
        }
        throw new GoveeException($"Govee device at {ip} did not respond");
    }

    async Task SendPacedAsync(DeviceChannel ch, string ip, byte[] payload, CancellationToken ct)
    {
        var wait = ch.LastSend + Options.MinPacketInterval - time.GetUtcNow();
        if (wait > TimeSpan.Zero)
            await Task.Delay(wait, ct).ConfigureAwait(false);

        await Sender().SendAsync(payload, new IPEndPoint(IPAddress.Parse(ip), CommandPort), ct).ConfigureAwait(false);
        ch.LastSend = time.GetUtcNow();
    }

    async Task<bool> TryRelocateAsync(Light light, CancellationToken ct)
    {
        if (light.Id.StartsWith("ip-", StringComparison.Ordinal))
            return false;

        var before = devices.TryGetValue(light.Id, out var d) ? d.Ip : light.Address;
        using var listening = await ListenAsync(ct).ConfigureAwait(false);
        await SendScanAsync(ct).ConfigureAwait(false);
        await Task.Delay(Options.ScanTimeout / 2, ct).ConfigureAwait(false);
        return devices.TryGetValue(light.Id, out var now) && now.Ip != before;
    }

    /// <summary>
    /// Checks a Govee developer API key against the cloud API. Returns how many
    /// devices the account has; throws <see cref="GoveeException"/> if the key is rejected.
    /// </summary>
    public async Task<int> TestApiKeyAsync(string apiKey, CancellationToken ct = default)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, CloudDevicesUrl);
        req.Headers.Add("Govee-API-Key", apiKey.Trim());
        using var resp = await http.SendAsync(req, ct).ConfigureAwait(false);

        if (resp.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            throw new GoveeException("Govee rejected this API key");
        resp.EnsureSuccessStatusCode();

        var body = await resp.Content.ReadFromJsonAsync(GoveeJsonContext.Default.GoveeCloudDevices, ct).ConfigureAwait(false);
        return body?.Data.Count ?? 0;
    }

    async Task<List<GoveeCloudDevice>> GetCloudDevicesAsync(CancellationToken ct)
    {
        var key = Options.ApiKey;
        if (string.IsNullOrWhiteSpace(key))
            return [];
        if (cloudDevices is { } cached && cached.Key == key)
            return cached.Devices;

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, CloudDevicesUrl);
            req.Headers.Add("Govee-API-Key", key);
            using var resp = await http.SendAsync(req, ct).ConfigureAwait(false);
            resp.EnsureSuccessStatusCode();

            var body = await resp.Content.ReadFromJsonAsync(GoveeJsonContext.Default.GoveeCloudDevices, ct).ConfigureAwait(false);
            var list = (body?.Data ?? []).Where(d => !string.IsNullOrWhiteSpace(d.Device)).ToList();
            cloudDevices = (key, list);
            return list;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Could not fetch Govee devices from the cloud API");
            return [];
        }
    }

    // The account also lists sensors, purifiers, plugs, etc.
    static bool IsLight(GoveeCloudDevice d) => d.Type is null || d.Type == "devices.types.light";

    string AddressFor(Light light) =>
        devices.TryGetValue(light.Id, out var d) ? d.Ip
        : light.Address ?? throw new GoveeException($"No known address for {light.Name}; scan for lights first");

    /// <summary>The socket commands go out on. Devices don't answer commands, so it needs no particular port.</summary>
    UdpClient Sender()
    {
        lock (socketLock)
        {
            ObjectDisposedException.ThrowIf(lifetime.IsCancellationRequested, this);
            return sender ??= new UdpClient(AddressFamily.InterNetwork);
        }
    }

    /// <summary>The reply port's socket; only valid inside <see cref="ListenAsync"/>.</summary>
    UdpClient Listener()
    {
        lock (socketLock)
            return listener ?? throw new InvalidOperationException("Not listening for Govee replies");
    }

    DeviceChannel Channel(string ip) => channels.GetOrAdd(ip, _ => new DeviceChannel());

    static string NormalizeId(string id) => id.Replace(":", "").ToUpperInvariant();

    static string DefaultName(GoveeDevice d) =>
        d.Id.StartsWith("ip-", StringComparison.Ordinal)
            ? $"Govee ({d.Ip})"
            : $"Govee {d.Sku} ({NormalizeId(d.Id)[^4..]})";

    static string Str(int v) => v.ToString(CultureInfo.InvariantCulture);

    static int? ParseInt(string? s) => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : null;

    sealed record GoveeDevice(string Id, string Ip, string Sku, DateTimeOffset LastSeen);

    /// <summary>Per-device send ordering, pacing, and a cache of what we last sent.</summary>
    sealed class DeviceChannel
    {
        public SemaphoreSlim Gate { get; } = new(1, 1);
        public DateTimeOffset LastSend { get; set; }
        public bool? On { get; set; }
        public int? Brightness { get; set; }
        public RgbColor? Color { get; set; }
        public int? Kelvin { get; set; }

        public void Forget() => (On, Brightness, Color, Kelvin) = (null, null, null, null);
    }
}
