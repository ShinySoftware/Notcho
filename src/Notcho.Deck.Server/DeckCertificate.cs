using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Notcho.Deck.Server;

/// <summary>
/// The deck's own certificate, for Remote over HTTPS: self-signed, one per computer. A phone warns about it
/// until it's told to trust it, so it's made to be trustable: iOS only offers full trust to a certificate
/// that is a CA, and only accepts server certificates that name the host in a subject alternative name,
/// carry the server-auth usage and last at most 825 days.
/// </summary>
public static class DeckCertificate
{
    /// <summary>Apple's limit for a TLS server certificate, less a little.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(820);

    /// <summary>A certificate this close to expiring is replaced.</summary>
    public static readonly TimeSpan RenewBefore = TimeSpan.FromDays(14);

    const string ServerAuth = "1.3.6.1.5.5.7.3.1";

    /// <summary>
    /// A new certificate for this computer: its name and its .local name, localhost, and every address given.
    /// </summary>
    public static X509Certificate2 Create(string hostName, IEnumerable<IPAddress> addresses, DateTimeOffset now)
    {
        var host = hostName.EndsWith(".local", StringComparison.OrdinalIgnoreCase) ? hostName[..^6] : hostName;
        using var key = RSA.Create(2048);
        var request = new CertificateRequest($"CN=Notcho Deck ({host}), O=Notcho", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);

        var names = new SubjectAlternativeNameBuilder();
        foreach (var name in new[] { host, host + ".local", "localhost" }.Distinct(StringComparer.OrdinalIgnoreCase))
            names.AddDnsName(name);
        foreach (var address in addresses.Append(IPAddress.Loopback).Distinct())
            names.AddIpAddress(address);
        request.CertificateExtensions.Add(names.Build());

        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(certificateAuthority: true, hasPathLengthConstraint: true, pathLengthConstraint: 0, critical: true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment | X509KeyUsageFlags.KeyCertSign, critical: true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid(ServerAuth)], critical: false));
        request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, critical: false));

        var created = request.CreateSelfSigned(now.AddMinutes(-5), now + Lifetime);
        // Round-tripped through PKCS#12 so the private key is one the TLS stack can use on every platform.
        return Load(Export(created))!;
    }

    /// <summary>The certificate with its private key, for keeping.</summary>
    public static byte[] Export(X509Certificate2 certificate) => certificate.Export(X509ContentType.Pkcs12);

    /// <summary>A kept certificate, or null when it can't be read.</summary>
    public static X509Certificate2? Load(byte[] pkcs12)
    {
        try
        {
            return X509CertificateLoader.LoadPkcs12(pkcs12, null, X509KeyStorageFlags.Exportable);
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    /// <summary>Whether a kept certificate should be replaced: unreadable, without a key, or expiring.</summary>
    public static bool NeedsRenewal(X509Certificate2? certificate, DateTimeOffset now)
        => certificate == null || !certificate.HasPrivateKey || certificate.NotAfter.ToUniversalTime() - now.UtcDateTime < RenewBefore;

    /// <summary>The host names the certificate is for.</summary>
    public static IReadOnlyList<string> Names(X509Certificate2 certificate)
        => certificate.Extensions.OfType<X509SubjectAlternativeNameExtension>().SelectMany(e => e.EnumerateDnsNames()).ToList();

    /// <summary>The SHA-256 fingerprint, grouped for reading aloud and comparing on a phone ("AB:CD:…").</summary>
    public static string Fingerprint(X509Certificate2 certificate)
        => String.Join(':', Convert.ToHexString(certificate.GetCertHash(HashAlgorithmName.SHA256)).Chunk(2).Select(c => new string(c)));
}
