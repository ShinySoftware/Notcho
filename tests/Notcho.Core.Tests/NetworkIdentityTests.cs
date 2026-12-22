using System.Net;
using Notcho.Services;

namespace Notcho.Core.Tests;

/// <summary>The System tab's addresses: the internet's read from Cloudflare's trace, and which local ones are shown first.</summary>
public sealed class NetworkIdentityTests
{
    [Theory]
    [InlineData("fl=786f169\nh=1.1.1.1\nip=203.0.113.42\nts=1797898341.000\nloc=CA\n", "203.0.113.42")]
    [InlineData("h=[2606:4700:4700::1111]\r\nip=2001:db8::5\r\nloc=CA\r\n", "2001:db8::5")]
    public void TheInternetsAddressIsTheTracesIpLine(string trace, string address)
        => Assert.Equal(IPAddress.Parse(address), NetworkIdentity.ReadTrace(trace));

    [Theory]
    [InlineData("")]
    [InlineData("<html>Forbidden</html>")]
    [InlineData("fl=1\nip=not an address\n")]
    [InlineData("fl=1\nvisit_ip=203.0.113.42\n")]
    public void NoIpLineIsNoAddress(string trace) => Assert.Null(NetworkIdentity.ReadTrace(trace));

    [Fact]
    public void PrivateAddressesComeFirstAndLoopbackAndSelfAssignedOnesAreLeftOut()
    {
        LocalAddress At(string address, string nic) => new(IPAddress.Parse(address), nic);

        var shown = NetworkIdentity.Arrange([
            At("100.64.1.2", "en5"),
            At("169.254.10.20", "en7"),
            At("127.0.0.1", "lo0"),
            At("192.168.1.24", "en1"),
            At("10.0.0.8", "en0")
        ]);

        Assert.Equal(["10.0.0.8", "192.168.1.24", "100.64.1.2"], shown.Select(a => a.Address.ToString()));
    }
}
