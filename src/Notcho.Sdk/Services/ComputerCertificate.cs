using System.Security.Cryptography.X509Certificates;

namespace Notcho.Services;

/// <summary>
/// This computer's certificate, made the first time it's asked for: one certificate for everything Notcho serves (the
/// deck's Remote, the Share tab), so a phone or browser only ever has to trust one. The Deck chip provides it.
/// </summary>
public interface IComputerCertificate
{
    /// <summary>The certificate, made if there isn't one yet; null when one can't be made, to serve over HTTP.</summary>
    X509Certificate2? Ensure();
}
