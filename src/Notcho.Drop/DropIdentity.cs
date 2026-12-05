using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Notcho.Drop;

/// <summary>
/// Who this Notcho is to the others: an id, and a certificate that names no host or address, so it never has to
/// be made again and its fingerprint stays the same. Trust is kept against that fingerprint. The same certificate
/// is the server's (receiving) and the client's (sending), so both ends of a transfer know who the other is.
/// </summary>
public sealed class DropIdentity
{
    DropIdentity(string id, X509Certificate2 certificate)
    {
        this.Id = id;
        this.Certificate = certificate;
        this.Fingerprint = FingerprintOf(certificate);
    }

    public string Id { get; }

    /// <summary>With its private key.</summary>
    public X509Certificate2 Certificate { get; }

    public string Fingerprint { get; }

    /// <summary>A new identity: a random id and an ECDSA P-256 certificate good for 20 years.</summary>
    public static DropIdentity Create()
    {
        var id = Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest($"CN=Notcho Drop {id}", key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
            [new Oid("1.3.6.1.5.5.7.3.1"), new Oid("1.3.6.1.5.5.7.3.2")], false));
        var now = DateTimeOffset.UtcNow;
        using var made = request.CreateSelfSigned(now.AddDays(-1), now.AddYears(20));
        // Through PKCS#12, so the key is one the platform's TLS can use (macOS won't take an ephemeral one).
        return new DropIdentity(id, X509CertificateLoader.LoadPkcs12(made.Export(X509ContentType.Pkcs12), null, X509KeyStorageFlags.Exportable));
    }

    /// <summary>What <see cref="Export"/> gave, or null when it can't be read (made again then).</summary>
    public static DropIdentity? Load(string? saved)
    {
        if (String.IsNullOrEmpty(saved))
            return null;
        try
        {
            var parts = saved.Split('|', 2);
            if (parts.Length != 2)
                return null;
            var certificate = X509CertificateLoader.LoadPkcs12(Convert.FromBase64String(parts[1]), null, X509KeyStorageFlags.Exportable);
            return certificate.HasPrivateKey ? new DropIdentity(parts[0], certificate) : null;
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException)
        {
            return null;
        }
    }

    /// <summary>The id and the certificate with its key, for the secure store: never for a backup.</summary>
    public string Export() => $"{this.Id}|{Convert.ToBase64String(this.Certificate.Export(X509ContentType.Pkcs12))}";

    /// <summary>A certificate's SHA-256, as lowercase hex: what trust and the mDNS record match on.</summary>
    public static string FingerprintOf(X509Certificate certificate)
        => Convert.ToHexString(SHA256.HashData(certificate.GetRawCertData())).ToLowerInvariant();
}
