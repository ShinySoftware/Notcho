using System.Security.Cryptography;
using System.Text;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;

namespace Notcho.AirPlay;

/// <summary>
/// Legacy pairing, as a device does it with an Apple TV 3: <c>/pair-setup</c> swaps Ed25519 public keys, then
/// <c>/pair-verify</c> agrees an X25519 secret and each side signs both ephemeral keys, the signatures sent
/// encrypted with AES-CTR under a key from that secret. The secret goes on to key the stream.
/// </summary>
public sealed class PairingSession
{
    readonly AirPlayIdentity identity;
    byte[]? deviceEphemeral;
    byte[]? ourEphemeral;
    byte[]? verifyKey;
    byte[]? verifyIv;

    public PairingSession(AirPlayIdentity identity) => this.identity = identity;

    /// <summary>The X25519 secret from <c>/pair-verify</c>; null until it has run.</summary>
    public byte[]? SharedSecret { get; private set; }

    /// <summary>The device's Ed25519 public key, from <c>/pair-setup</c> or <c>/pair-verify</c>.</summary>
    public byte[]? DeviceSigningKey { get; private set; }

    /// <summary>Both signatures checked out.</summary>
    public bool IsVerified { get; private set; }

    /// <summary><c>/pair-setup</c>: the device's Ed25519 public key in, ours out.</summary>
    public byte[] Setup(ReadOnlySpan<byte> body)
    {
        if (body.Length != 32)
            throw new InvalidDataException($"pair-setup sent {body.Length} bytes, not a 32-byte key.");
        // A new key hasn't been verified: a verification with another key mustn't carry over to this one.
        this.IsVerified = false;
        this.SharedSecret = null;
        this.DeviceSigningKey = body.ToArray();
        return this.identity.PublicKey;
    }

    /// <summary>
    /// <c>/pair-verify</c>. The first call (flag 1) carries the device's X25519 and Ed25519 public keys and gets
    /// our X25519 key and encrypted signature back; the second (flag 0) carries the device's encrypted signature,
    /// checked here, and gets an empty reply.
    /// </summary>
    public byte[] Verify(ReadOnlySpan<byte> body)
    {
        if (body.Length < 4)
            throw new InvalidDataException("pair-verify sent too little.");

        return body[0] == 1 ? this.VerifyStart(body[4..]) : this.VerifyFinish(body[4..]);
    }

    byte[] VerifyStart(ReadOnlySpan<byte> keys)
    {
        if (keys.Length != 64)
            throw new InvalidDataException($"pair-verify sent {keys.Length} bytes of keys, not 64.");

        // Starting again: whatever was verified before was for other keys.
        this.IsVerified = false;
        this.SharedSecret = null;
        this.deviceEphemeral = keys[..32].ToArray();
        // Some devices skip pair-setup when they already know us: the signing key comes here too.
        this.DeviceSigningKey = keys[32..].ToArray();

        var ours = new X25519PrivateKeyParameters(new Org.BouncyCastle.Security.SecureRandom());
        this.ourEphemeral = ours.GeneratePublicKey().GetEncoded();
        var secret = new byte[32];
        ours.GenerateSecret(new X25519PublicKeyParameters(this.deviceEphemeral), secret, 0);
        this.SharedSecret = secret;
        this.verifyKey = Derive("Pair-Verify-AES-Key", secret);
        this.verifyIv = Derive("Pair-Verify-AES-IV", secret);

        var signature = Sign(this.identity.PrivateKey, [.. this.ourEphemeral, .. this.deviceEphemeral]);
        using var ctr = new AesCtr(this.verifyKey, this.verifyIv);
        ctr.Transform(signature);
        return [.. this.ourEphemeral, .. signature];
    }

    byte[] VerifyFinish(ReadOnlySpan<byte> encrypted)
    {
        if (this.verifyKey == null || this.verifyIv == null || this.deviceEphemeral == null || this.ourEphemeral == null || this.DeviceSigningKey == null)
            throw new InvalidOperationException("pair-verify finished before it started.");
        if (encrypted.Length != 64)
            throw new InvalidDataException($"pair-verify sent a {encrypted.Length} byte signature, not 64.");

        // The same key stream, past the 64 bytes our own signature used.
        var signature = encrypted.ToArray();
        using var ctr = new AesCtr(this.verifyKey, this.verifyIv);
        ctr.Skip(64);
        ctr.Transform(signature);

        var verifier = new Ed25519Signer();
        verifier.Init(false, new Ed25519PublicKeyParameters(this.DeviceSigningKey));
        byte[] message = [.. this.deviceEphemeral, .. this.ourEphemeral];
        verifier.BlockUpdate(message, 0, message.Length);
        this.IsVerified = verifier.VerifySignature(signature);
        if (!this.IsVerified)
            throw new CryptographicException("The device's pair-verify signature didn't check out.");
        return [];
    }

    static byte[] Sign(Ed25519PrivateKeyParameters key, byte[] message)
    {
        var signer = new Ed25519Signer();
        signer.Init(true, key);
        signer.BlockUpdate(message, 0, message.Length);
        return signer.GenerateSignature();
    }

    /// <summary>The first 16 bytes of SHA-512 over a label and the secret.</summary>
    internal static byte[] Derive(string label, ReadOnlySpan<byte> secret)
        => SHA512.HashData([.. Encoding.ASCII.GetBytes(label), .. secret])[..16];
}
