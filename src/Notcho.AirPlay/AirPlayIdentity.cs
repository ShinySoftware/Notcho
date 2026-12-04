using System.Security.Cryptography;
using Org.BouncyCastle.Crypto.Parameters;

namespace Notcho.AirPlay;

/// <summary>
/// Who the receiver is to the devices that mirror to it: a hardware-style device id, the Ed25519 key pairing
/// signs with (its public half is advertised as <c>pk</c>), and a fixed instance id. Made once and kept: a
/// device remembers the receiver by these, and a new key looks like a different receiver.
/// </summary>
public sealed class AirPlayIdentity
{
    AirPlayIdentity(byte[] deviceId, byte[] privateKey, Guid instanceId)
    {
        this.DeviceIdBytes = deviceId;
        this.PrivateKey = new Ed25519PrivateKeyParameters(privateKey);
        this.PublicKey = this.PrivateKey.GeneratePublicKey().GetEncoded();
        this.InstanceId = instanceId;
    }

    /// <summary>Six bytes, shaped like a MAC address.</summary>
    public byte[] DeviceIdBytes { get; }

    /// <summary>"AA:BB:CC:DD:EE:FF", as <c>deviceid</c> and <c>/info</c> give it.</summary>
    public string DeviceId => string.Join(':', this.DeviceIdBytes.Select(b => b.ToString("X2")));

    /// <summary>"AABBCCDDEEFF", the start of the <c>_raop._tcp</c> instance name.</summary>
    public string DeviceIdHex => Convert.ToHexString(this.DeviceIdBytes);

    public Ed25519PrivateKeyParameters PrivateKey { get; }

    /// <summary>The Ed25519 public key, 32 bytes.</summary>
    public byte[] PublicKey { get; }

    /// <summary>The <c>pi</c> advertised and returned by <c>/info</c>.</summary>
    public Guid InstanceId { get; }

    public static AirPlayIdentity Create()
    {
        var id = RandomNumberGenerator.GetBytes(6);
        // A locally administered, unicast address: it can't clash with a real network card's.
        id[0] = (byte)((id[0] & 0xFC) | 0x02);
        return new AirPlayIdentity(id, RandomNumberGenerator.GetBytes(32), Guid.NewGuid());
    }

    /// <summary>For keeping somewhere safe (it holds the private key): see <see cref="Parse"/>.</summary>
    public string Serialize()
        => $"1|{Convert.ToBase64String(this.DeviceIdBytes)}|{Convert.ToBase64String(this.PrivateKey.GetEncoded())}|{this.InstanceId}";

    /// <summary>An identity from <see cref="Serialize"/>; null when the text isn't one.</summary>
    public static AirPlayIdentity? Parse(string? text)
    {
        var parts = text?.Split('|') ?? [];
        if (parts.Length != 4 || parts[0] != "1" || !Guid.TryParse(parts[3], out var instance))
            return null;

        try
        {
            var id = Convert.FromBase64String(parts[1]);
            var key = Convert.FromBase64String(parts[2]);
            return id.Length == 6 && key.Length == 32 ? new AirPlayIdentity(id, key, instance) : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }
}
