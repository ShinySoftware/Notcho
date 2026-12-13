using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Logging;
using Shiny;
using Shiny.Net.Discovery;
using Notcho.Deck;

namespace Notcho.Services.Deck;

/// <summary>
/// The other Notchos on the network with their Deck on, so a paired phone can move between computers: while Remote is on,
/// this one's deck is advertised by mDNS (<see cref="DeckDiscovery.ServiceType"/>) and the others' are listened for.
/// Settings ▸ Deck can keep this computer to itself (<see cref="DeckSettings.DeckNearby"/>). The phone pairs with each
/// computer once, as with any; nothing here lets one computer use another's pairings.
/// </summary>
[Singleton]
public sealed class DeckNeighbours : IDisposable
{
    readonly IMdnsManager? mdns;
    readonly DeckSettings settings;
    readonly ILogger logger;
    readonly Lock gate = new();
    readonly Dictionary<string, DeckComputer> found = [];
    IMdnsPublication? publication;
    CancellationTokenSource? browsing;
    int token;

    public DeckNeighbours(IEnumerable<IMdnsManager> mdns, DeckSettings settings, ILogger<DeckNeighbours> logger)
    {
        this.mdns = mdns.FirstOrDefault();
        this.settings = settings;
        this.logger = logger;
    }

    /// <summary>The other computers found, by name; none while Remote is off or this is turned off.</summary>
    public IReadOnlyList<DeckComputer> Computers
    {
        get
        {
            lock (this.gate)
                return this.found.Values.OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }
    }

    /// <summary>Remote came on: advertise this deck and look for the others, unless Settings says not to.</summary>
    public async Task StartAsync(string computerName, int port, bool https)
    {
        await this.StopAsync();
        if (this.mdns == null || !this.settings.DeckNearby)
            return;

        var mine = ++this.token;
        var cancel = new CancellationTokenSource();
        this.browsing = cancel;
        try
        {
            var registration = new MdnsServiceRegistration(computerName, DeckDiscovery.ServiceType, port)
            {
                TxtRecords = new Dictionary<string, string>
                {
                    [DeckDiscovery.HttpsKey] = https ? "1" : "0",
                    [DeckDiscovery.NameKey] = computerName
                }
            };
            var published = await this.mdns.Publish(registration);
            // Turned off, or started again, while it was publishing: that one owns the advertisement.
            if (mine != this.token)
            {
                await published.DisposeAsync();
                return;
            }
            this.publication = published;
            _ = this.BrowseAsync(this.mdns, published.InstanceName, cancel.Token);
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "The deck couldn't be advertised to other Notchos");
        }
    }

    /// <summary>Remote went off: stop advertising and looking, and forget what was found.</summary>
    public async Task StopAsync()
    {
        this.token++;
        this.browsing?.Cancel();
        this.browsing?.Dispose();
        this.browsing = null;
        lock (this.gate)
            this.found.Clear();
        var published = this.publication;
        this.publication = null;
        if (published != null)
            await published.DisposeAsync();
    }

    async Task BrowseAsync(IMdnsManager manager, string ownInstance, CancellationToken cancellationToken)
    {
        try
        {
            var config = new MdnsBrowseConfig(DeckDiscovery.ServiceType) { ResolveServices = true, ResolveTimeout = TimeSpan.FromSeconds(5) };
            await foreach (var result in manager.Browse(config, cancellationToken))
                this.Note(result, ownInstance);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Looking for other Notchos' decks failed");
        }
    }

    void Note(MdnsBrowseResult result, string ownInstance)
    {
        var service = result.Service;
        var computer = result.Status == MdnsBrowseStatus.Found && service.InstanceName != ownInstance ? Computer(service) : null;
        lock (this.gate)
        {
            if (computer == null)
                this.found.Remove(service.FullName);
            else
                this.found[service.FullName] = computer;
        }
    }

    /// <summary>A found deck as a phone reaches it, or null while it's unresolved or has no address a phone could use.</summary>
    internal static DeckComputer? Computer(MdnsService service)
    {
        if (!service.IsResolved || service.Port <= 0)
            return null;
        var address = PhoneAddress(service.Addresses);
        if (address == null)
            return null;
        var https = service.TxtRecords.TryGetValue(DeckDiscovery.HttpsKey, out var flag) && flag == "1";
        var name = service.TxtRecords.TryGetValue(DeckDiscovery.NameKey, out var n) && n.Length > 0 ? n : service.InstanceName;
        return new DeckComputer(name, $"{(https ? "https" : "http")}://{address}:{service.Port}/");
    }

    /// <summary>The first IPv4 address that isn't loopback or link-local: what a phone on the same Wi-Fi can reach.</summary>
    internal static string? PhoneAddress(IEnumerable<IPAddress> addresses)
        => addresses
            .Where(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a))
            .Where(a => a.GetAddressBytes() is not [169, 254, ..])
            .Select(a => a.ToString())
            .FirstOrDefault();

    public void Dispose() => _ = this.StopAsync();
}
