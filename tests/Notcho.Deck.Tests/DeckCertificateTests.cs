using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography.X509Certificates;
using Notcho.Deck.Server;

namespace Notcho.Deck.Tests;

public class DeckCertificateTests
{
    static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-30T12:00:00Z");

    [Fact]
    public void It_names_the_computer_its_local_name_and_its_addresses()
    {
        using var certificate = DeckCertificate.Create("ACRMBP5.local", [IPAddress.Parse("192.168.0.84")], Now);

        var names = certificate.Extensions.OfType<X509SubjectAlternativeNameExtension>().Single();
        Assert.Contains("ACRMBP5", names.EnumerateDnsNames());
        Assert.Contains("ACRMBP5.local", names.EnumerateDnsNames());
        Assert.Contains("localhost", names.EnumerateDnsNames());
        Assert.Contains(IPAddress.Parse("192.168.0.84"), names.EnumerateIPAddresses());
        Assert.Contains(IPAddress.Loopback, names.EnumerateIPAddresses());
    }

    [Fact]
    public void It_can_be_trusted_on_an_iphone()
    {
        using var certificate = DeckCertificate.Create("mac", [], Now);

        Assert.True(certificate.HasPrivateKey);
        Assert.True(certificate.Extensions.OfType<X509BasicConstraintsExtension>().Single().CertificateAuthority);
        Assert.Contains(certificate.Extensions.OfType<X509EnhancedKeyUsageExtension>().Single().EnhancedKeyUsages.Cast<System.Security.Cryptography.Oid>(), o => o.Value == "1.3.6.1.5.5.7.3.1");
        Assert.True((certificate.NotAfter - certificate.NotBefore).TotalDays <= 825);
        Assert.Equal(2048, certificate.GetRSAPublicKey()!.KeySize);
    }

    [Fact]
    public void It_survives_being_kept_and_is_renewed_near_the_end()
    {
        using var certificate = DeckCertificate.Create("mac", [], Now);
        using var kept = DeckCertificate.Load(DeckCertificate.Export(certificate));

        Assert.NotNull(kept);
        Assert.True(kept!.HasPrivateKey);
        Assert.Equal(DeckCertificate.Fingerprint(certificate), DeckCertificate.Fingerprint(kept));
        Assert.False(DeckCertificate.NeedsRenewal(kept, Now));
        Assert.True(DeckCertificate.NeedsRenewal(kept, Now + DeckCertificate.Lifetime - TimeSpan.FromDays(1)));
        Assert.True(DeckCertificate.NeedsRenewal(null, Now));
        Assert.Null(DeckCertificate.Load([1, 2, 3]));
    }

    [Fact]
    public async Task The_deck_serves_over_https_and_offers_its_certificate()
    {
        using var certificate = DeckCertificate.Create("localhost", [], DateTimeOffset.UtcNow);
        await using var server = new DeckServer(new FakeHost(), new MemoryDeviceStore(), new DeckServerOptions
        {
            Port = 0,
            Address = IPAddress.Loopback,
            Certificate = certificate
        });
        await server.StartAsync();
        Assert.True(server.IsHttps);

        // The phone's side: it trusts exactly this certificate.
        using var handler = new HttpClientHandler
        {
            ServerCertificateCustomValidationCallback = (_, presented, _, _) => presented?.Thumbprint == certificate.Thumbprint
        };
        using var http = new HttpClient(handler) { BaseAddress = new Uri($"https://localhost:{server.HttpsPort}/") };
        Assert.Equal(server.HttpsPort, server.PhonePort);

        // Plain HTTP on the old port sends phones to HTTPS, and still hands out the certificate.
        using var plain = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = new Uri($"http://localhost:{server.Port}/") };
        using var redirect = await plain.GetAsync("/?x=1");
        Assert.Equal(HttpStatusCode.Found, redirect.StatusCode);
        Assert.Equal($"https://localhost:{server.HttpsPort}/?x=1", redirect.Headers.Location?.ToString());
        using var plainCertificate = await plain.GetAsync(DeckServer.CertificatePath);
        Assert.Equal(HttpStatusCode.OK, plainCertificate.StatusCode);

        using var page = await http.GetAsync("/");
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);

        using var download = await http.GetAsync(DeckServer.CertificatePath);
        var bytes = await download.Content.ReadAsByteArrayAsync();
        using var downloaded = X509CertificateLoader.LoadCertificate(bytes);
        Assert.Equal(certificate.Thumbprint, downloaded.Thumbprint);
        Assert.False(downloaded.HasPrivateKey);

        var pair = await http.PostAsJsonAsync(DeckRoutes.Pair, new PairRequest(server.Pairing.Code!, "phone"), DeckJson.Default.PairRequest);
        Assert.Equal(HttpStatusCode.OK, pair.StatusCode);
    }
}
