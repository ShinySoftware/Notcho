using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace Notcho.Deck.Server;

/// <summary>A local network address a phone could reach this computer on.</summary>
/// <param name="Interface">The interface's name ("en0", "Wi-Fi").</param>
public sealed record DeckAddress(IPAddress Address, string Interface, bool IsWireless)
{
    public string Url(int port, bool https = false) => $"{(https ? "https" : "http")}://{this.Address}:{port}/";
}

public static class DeckNetwork
{
    /// <summary>Interfaces that are never the local network: VPNs, virtual machines, containers, Apple's peer links.</summary>
    static readonly string[] Skipped = ["utun", "awdl", "llw", "bridge", "vEthernet", "docker", "veth", "vmnet", "vboxnet", "virbr", "tailscale", "zt", "anpi", "ap1"];

    /// <summary>The IPv4 addresses on the local network, Wi-Fi and Ethernet first.</summary>
    public static IReadOnlyList<DeckAddress> LanAddresses()
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up)
                .Where(n => n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
                .Where(n => !Skipped.Any(s => n.Name.StartsWith(s, StringComparison.OrdinalIgnoreCase) || n.Description.StartsWith(s, StringComparison.OrdinalIgnoreCase)))
                .SelectMany(n => n.GetIPProperties().UnicastAddresses
                    .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a.Address) && !IsLinkLocal(a.Address))
                    .Select(a => new DeckAddress(a.Address, n.Name, n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211)))
                .OrderByDescending(a => IsPrivate(a.Address))
                .ThenBy(a => a.Interface, StringComparer.Ordinal)
                .ToList();
        }
        catch (NetworkInformationException)
        {
            return [];
        }
    }

    static bool IsLinkLocal(IPAddress address)
    {
        var bytes = address.GetAddressBytes();
        return bytes[0] == 169 && bytes[1] == 254;
    }

    /// <summary>10/8, 172.16/12 and 192.168/16: what a home or office network hands out.</summary>
    static bool IsPrivate(IPAddress address)
    {
        var b = address.GetAddressBytes();
        return b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168);
    }
}
