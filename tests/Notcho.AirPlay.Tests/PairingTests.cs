using System.Security.Cryptography;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.Security;

namespace Notcho.AirPlay.Tests;

public class PairingTests
{
    [Fact]
    public void IdentityRoundTrips()
    {
        var made = AirPlayIdentity.Create();
        var kept = AirPlayIdentity.Parse(made.Serialize())!;
        Assert.Equal(made.DeviceId, kept.DeviceId);
        Assert.Equal(made.PublicKey, kept.PublicKey);
        Assert.Equal(made.InstanceId, kept.InstanceId);
        // Locally administered and unicast, like a made-up MAC address should be.
        Assert.Equal(0x02, made.DeviceIdBytes[0] & 0x03);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("1|nope|nope|nope")]
    public void BadIdentityIsNull(string? text) => Assert.Null(AirPlayIdentity.Parse(text));

    /// <summary>The device's side of legacy pairing, done here with BouncyCastle, against the receiver's.</summary>
    [Fact]
    public void PairsWithADevice()
    {
        var identity = AirPlayIdentity.Create();
        var session = new PairingSession(identity);
        var random = new SecureRandom();

        var deviceSigning = new Ed25519PrivateKeyParameters(random);
        var devicePublic = deviceSigning.GeneratePublicKey().GetEncoded();
        Assert.Equal(identity.PublicKey, session.Setup(devicePublic));

        var deviceEphemeral = new X25519PrivateKeyParameters(random);
        var deviceEphemeralPublic = deviceEphemeral.GeneratePublicKey().GetEncoded();
        var reply = session.Verify([1, 0, 0, 0, .. deviceEphemeralPublic, .. devicePublic]);
        Assert.Equal(96, reply.Length);

        // The device works out the same secret and key, and checks the receiver's signature.
        var receiverEphemeral = reply[..32];
        var secret = new byte[32];
        deviceEphemeral.GenerateSecret(new X25519PublicKeyParameters(receiverEphemeral), secret, 0);
        Assert.Equal(secret, session.SharedSecret);

        var key = PairingSession.Derive("Pair-Verify-AES-Key", secret);
        var iv = PairingSession.Derive("Pair-Verify-AES-IV", secret);
        using var ctr = new AesCtr(key, iv);
        var receiverSignature = reply[32..];
        ctr.Transform(receiverSignature);
        var verifier = new Ed25519Signer();
        verifier.Init(false, new Ed25519PublicKeyParameters(identity.PublicKey));
        byte[] signed = [.. receiverEphemeral, .. deviceEphemeralPublic];
        verifier.BlockUpdate(signed, 0, signed.Length);
        Assert.True(verifier.VerifySignature(receiverSignature));

        // Then signs both keys the other way round, encrypted with the next 64 bytes of the same stream.
        var signer = new Ed25519Signer();
        signer.Init(true, deviceSigning);
        byte[] mine = [.. deviceEphemeralPublic, .. receiverEphemeral];
        signer.BlockUpdate(mine, 0, mine.Length);
        var deviceSignature = signer.GenerateSignature();
        ctr.Transform(deviceSignature);

        Assert.Empty(session.Verify([0, 0, 0, 0, .. deviceSignature]));
        Assert.True(session.IsVerified);
    }

    [Fact]
    public void RefusesABadSignature()
    {
        var session = new PairingSession(AirPlayIdentity.Create());
        var random = new SecureRandom();
        var devicePublic = new Ed25519PrivateKeyParameters(random).GeneratePublicKey().GetEncoded();
        var ephemeral = new X25519PrivateKeyParameters(random).GeneratePublicKey().GetEncoded();
        session.Verify([1, 0, 0, 0, .. ephemeral, .. devicePublic]);

        Assert.Throws<CryptographicException>(() => session.Verify([0, 0, 0, 0, .. new byte[64]]));
        Assert.False(session.IsVerified);
    }

    /// <summary>NIST SP 800-38A F.5.1, CTR-AES128, fed in uneven pieces to check the carried-over block.</summary>
    [Fact]
    public void AesCtrMatchesNist()
    {
        var key = Convert.FromHexString("2b7e151628aed2a6abf7158809cf4f3c");
        var iv = Convert.FromHexString("f0f1f2f3f4f5f6f7f8f9fafbfcfdfeff");
        var plain = Convert.FromHexString("6bc1bee22e409f96e93d7e117393172aae2d8a571e03ac9c9eb76fac45af8e5130c81c46a35ce411e5fbc1191a0a52eff69f2445df4f9b17ad2b417be66c3710");
        var expected = Convert.FromHexString("874d6191b620e3261bef6864990db6ce9806f66b7970fdff8617187bb9fffdff5ae4df3edbd5d35e5b4f09020db03eab1e031dda2fbe03d1792170a0f3009cee");

        using var ctr = new AesCtr(key, iv);
        var data = plain.ToArray();
        ctr.Transform(data.AsSpan(0, 5));
        ctr.Transform(data.AsSpan(5, 20));
        ctr.Transform(data.AsSpan(25));
        Assert.Equal(expected, data);
    }
}
