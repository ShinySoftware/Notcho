using System.Security.Cryptography;
using System.Text;

namespace Notcho.AirPlay;

/// <summary>The keys a session's streams are encrypted with, all from the one AES key FairPlay unwraps.</summary>
public static class StreamKeys
{
    /// <summary>
    /// The session key: FairPlay's key, hashed with the pairing secret when the device paired (when it
    /// didn't, as with features bit 27 off, it's used as it is).
    /// </summary>
    public static byte[] Session(byte[] fairPlayKey, byte[]? pairingSecret)
        => pairingSecret == null ? fairPlayKey : SHA512.HashData([.. fairPlayKey, .. pairingSecret])[..16];

    /// <summary>The mirroring stream's AES-CTR key and IV, from the session key and the stream's connection id.</summary>
    public static (byte[] Key, byte[] Iv) Mirror(byte[] sessionKey, ulong streamConnectionId)
    {
        var key = SHA512.HashData([.. Encoding.ASCII.GetBytes($"AirPlayStreamKey{streamConnectionId}"), .. sessionKey])[..16];
        var iv = SHA512.HashData([.. Encoding.ASCII.GetBytes($"AirPlayStreamIV{streamConnectionId}"), .. sessionKey])[..16];
        return (key, iv);
    }
}
