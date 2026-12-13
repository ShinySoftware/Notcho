using System.Net;
using Shiny.Net.Discovery;
using Notcho.Deck;
using Notcho.Services.Deck;

namespace Notcho.Deck.Tests;

/// <summary>Other Notchos' decks, as found by mDNS and offered to a phone.</summary>
public class DeckNeighboursTests
{
    static MdnsService Service(int port, string? https, params IPAddress[] addresses) => new()
    {
        InstanceName = "Studio-Mac",
        ServiceType = DeckDiscovery.ServiceType,
        HostName = "studio.local",
        Port = port,
        Addresses = addresses,
        TxtRecords = https == null
            ? new Dictionary<string, string> { [DeckDiscovery.NameKey] = "Studio" }
            : new Dictionary<string, string> { [DeckDiscovery.NameKey] = "Studio", [DeckDiscovery.HttpsKey] = https }
    };

    [Fact]
    public void AFoundDeckIsReachedByItsLanAddressOverItsOwnScheme()
    {
        var plain = DeckNeighbours.Computer(Service(47800, "0", IPAddress.Parse("169.254.3.4"), IPAddress.Parse("192.168.1.20")));
        Assert.Equal(new DeckComputer("Studio", "http://192.168.1.20:47800/"), plain);

        var secure = DeckNeighbours.Computer(Service(47801, "1", IPAddress.Parse("10.0.0.5")));
        Assert.Equal("https://10.0.0.5:47801/", secure!.Url);
    }

    [Fact]
    public void ADeckWithNoAddressAPhoneCanUseIsLeftOut()
    {
        Assert.Null(DeckNeighbours.Computer(Service(47800, "0", IPAddress.Loopback, IPAddress.Parse("169.254.9.9"), IPAddress.IPv6Loopback)));
        Assert.Null(DeckNeighbours.Computer(Service(0, "0", IPAddress.Parse("192.168.1.20"))));
    }
}
