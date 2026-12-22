using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Shiny;

namespace Notcho.Services;

/// <summary>A local network address of this computer, and the interface it's on ("en0", "Wi-Fi").</summary>
public sealed record LocalAddress(IPAddress Address, string Interface);

/// <summary>
/// The addresses the internet sees this computer at, over IPv4 and IPv6; either is null when that way doesn't reach it.
/// Behind a VPN they're the VPN's, as every site sees.
/// </summary>
public sealed record InternetAddresses(IPAddress? V4, IPAddress? V6, DateTimeOffset Fetched);

/// <summary>
/// Who this computer is on the network, for the System tab: its host name, its local addresses and the one the internet
/// sees. The local ones are read from the interfaces whenever an address changes; the internet's is asked of Cloudflare
/// (the speed test's server, which hands back the address a request came from), only while the tab shows, and again
/// after ten minutes or when the network changes.
/// </summary>
[Singleton]
public sealed class NetworkIdentity : IDisposable
{
    /// <summary>How long the internet's address is believed: it changes rarely, and a change of network asks again anyway.</summary>
    public static readonly TimeSpan KeepFor = TimeSpan.FromMinutes(10);

    /// <summary>How soon to ask again after neither way answered.</summary>
    public static readonly TimeSpan RetryAfter = TimeSpan.FromMinutes(1);

    /// <summary>Cloudflare's resolver by its IPv4 and IPv6 addresses, so each answer comes over the one way.</summary>
    static readonly Uri V4Trace = new("https://1.1.1.1/cdn-cgi/trace");
    static readonly Uri V6Trace = new("https://[2606:4700:4700::1111]/cdn-cgi/trace");

    /// <summary>Interfaces that are never the local network: VPNs, virtual machines, containers, Apple's peer links.</summary>
    static readonly string[] Skipped = ["utun", "awdl", "llw", "bridge", "vEthernet", "docker", "veth", "vmnet", "vboxnet", "virbr", "tailscale", "zt", "anpi", "ap1"];

    readonly TimeProvider time;
    readonly HttpClient http = new(new HttpClientHandler { UseCookies = false }) { Timeout = TimeSpan.FromSeconds(6) };
    IReadOnlyList<LocalAddress>? local;
    DateTimeOffset askedAt = DateTimeOffset.MinValue;
    bool asking;

    public NetworkIdentity(TimeProvider time)
    {
        this.time = time;
        NetworkChange.NetworkAddressChanged += this.OnAddressChanged;
    }

    /// <summary>This computer's name on the network, as it calls itself.</summary>
    public static string HostName
    {
        get
        {
            try
            {
                return Dns.GetHostName();
            }
            catch (SocketException)
            {
                return Environment.MachineName;
            }
        }
    }

    /// <summary>The local IPv4 addresses, the private ones first: read again after any address changes.</summary>
    public IReadOnlyList<LocalAddress> Local => this.local ??= ReadLocal();

    /// <summary>The internet's view of this computer, once asked; null before the first answer.</summary>
    public InternetAddresses? Internet { get; private set; }

    /// <summary>The last ask got no answer either way: there's no internet, or Cloudflare can't be reached.</summary>
    public bool InternetFailed { get; private set; }

    /// <summary>An address changed or an answer came in. Raised on any thread.</summary>
    public event EventHandler? Changed;

    /// <summary>Asks the internet for this computer's address when the last answer is old enough; the tab calls it every second.</summary>
    public void Tick()
    {
        var wait = this.InternetFailed || this.Internet == null ? RetryAfter : KeepFor;
        if (this.asking || this.time.GetUtcNow() - this.askedAt < wait)
            return;
        _ = this.AskAsync();
    }

    async Task AskAsync()
    {
        this.asking = true;
        this.askedAt = this.time.GetUtcNow();
        try
        {
            var v4 = this.TraceAsync(V4Trace);
            var v6 = this.TraceAsync(V6Trace);
            await Task.WhenAll(v4, v6).ConfigureAwait(false);
            var (four, six) = (v4.Result, v6.Result);
            this.InternetFailed = four == null && six == null;
            // A failed ask keeps the last answer: it's still the best there is until the network says otherwise.
            if (!this.InternetFailed)
                this.Internet = new InternetAddresses(four, six, this.time.GetUtcNow());
        }
        finally
        {
            this.asking = false;
        }
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    async Task<IPAddress?> TraceAsync(Uri trace)
    {
        try
        {
            var text = await this.http.GetStringAsync(trace).ConfigureAwait(false);
            return ReadTrace(text);
        }
        catch (HttpRequestException)
        {
            return null;
        }
        catch (TaskCanceledException)
        {
            return null;
        }
    }

    /// <summary>The address in a Cloudflare trace's <c>ip=</c> line; null when there's none or it isn't an address.</summary>
    public static IPAddress? ReadTrace(string trace)
    {
        var line = trace.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.StartsWith("ip=", StringComparison.Ordinal));
        return line != null && IPAddress.TryParse(line[3..], out var address) ? address : null;
    }

    /// <summary>The network changed: the local addresses are read again, and the internet is asked again at the next tick.</summary>
    void OnAddressChanged(object? sender, EventArgs e)
    {
        this.local = null;
        this.askedAt = DateTimeOffset.MinValue;
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    static IReadOnlyList<LocalAddress> ReadLocal()
    {
        try
        {
            var found = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up)
                .Where(n => n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
                .Where(n => !Skipped.Any(s => n.Name.StartsWith(s, StringComparison.OrdinalIgnoreCase) || n.Description.StartsWith(s, StringComparison.OrdinalIgnoreCase)))
                .SelectMany(n => n.GetIPProperties().UnicastAddresses
                    .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork)
                    .Select(a => new LocalAddress(a.Address, n.Name)));
            return Arrange(found);
        }
        catch (NetworkInformationException)
        {
            return [];
        }
    }

    /// <summary>What's worth showing, best first: no loopback or self-assigned (169.254) addresses, the private ones first, then by interface.</summary>
    public static IReadOnlyList<LocalAddress> Arrange(IEnumerable<LocalAddress> addresses)
        => addresses
            .Where(a => !IPAddress.IsLoopback(a.Address) && !IsLinkLocal(a.Address))
            .OrderByDescending(a => IsPrivate(a.Address))
            .ThenBy(a => a.Interface, StringComparer.Ordinal)
            .ToList();

    static bool IsLinkLocal(IPAddress address)
    {
        var b = address.GetAddressBytes();
        return b[0] == 169 && b[1] == 254;
    }

    /// <summary>10/8, 172.16/12 and 192.168/16: what a home or office network hands out.</summary>
    static bool IsPrivate(IPAddress address)
    {
        var b = address.GetAddressBytes();
        return b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168);
    }

    public void Dispose()
    {
        NetworkChange.NetworkAddressChanged -= this.OnAddressChanged;
        this.http.Dispose();
    }
}
