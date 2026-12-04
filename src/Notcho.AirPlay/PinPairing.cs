using System.Security.Cryptography;
using System.Text;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Agreement.Srp;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Engines;
using Org.BouncyCastle.Crypto.Modes;
using Org.BouncyCastle.Math;

namespace Notcho.AirPlay;

/// <summary>
/// Pairing with the connection code, which is what a device does when the receiver advertises <c>pw=true</c>:
/// <c>/pair-pin-start</c> (the code goes on screen), then three <c>/pair-setup-pin</c> requests. The first two are
/// SRP-6a (RFC 5054's 2048-bit group, SHA-1, the device id as the user and the code as the password), and prove
/// both sides know the code without either sending it. The third swaps Ed25519 public keys, encrypted with AES-GCM
/// under a key from SRP's. <c>/pair-verify</c> follows as usual.
/// </summary>
/// <remarks>
/// As Apple TVs do it, and UxPlay and pyatv after them: k and u are over padded values (RFC 5054), and the session
/// key is two SHA-1s of the premaster secret, 40 bytes, rather than one.
/// </remarks>
public sealed class PinPairing
{
    readonly Srp6GroupParameters group;
    readonly byte[] ourPublicKey;
    byte[]? user;
    byte[]? salt;
    BigInteger? verifier;
    BigInteger? secret;
    BigInteger? serverPublic;
    byte[]? sessionKey;

    public PinPairing(byte[] ourPublicKey) : this(ourPublicKey, Srp6StandardGroups.rfc5054_2048)
    {
    }

    internal PinPairing(byte[] ourPublicKey, Srp6GroupParameters group)
    {
        this.ourPublicKey = ourPublicKey;
        this.group = group;
    }

    /// <summary>The device's Ed25519 public key, once the last step has checked out.</summary>
    public byte[]? DevicePublicKey { get; private set; }

    /// <summary>
    /// The first <c>/pair-setup-pin</c>, <c>{method: "pin", user}</c>: our SRP public value and a fresh salt
    /// back, <c>{pk, salt}</c>.
    /// </summary>
    public Dictionary<string, object> Start(Dictionary<string, object> request, string code)
    {
        if (!request.TryGetValue("user", out var u) || u is not string user)
            throw new InvalidDataException("pair-setup-pin didn't say who the user is.");

        this.user = Encoding.UTF8.GetBytes(user);
        this.salt = RandomNumberGenerator.GetBytes(16);
        var x = X(this.salt, this.user, Encoding.UTF8.GetBytes(code));
        this.verifier = this.group.G.ModPow(x, this.group.N);
        this.secret = new BigInteger(1, RandomNumberGenerator.GetBytes(32));
        this.serverPublic = ServerPublic(this.group, this.verifier, this.secret);
        this.sessionKey = null;
        this.DevicePublicKey = null;
        return new Dictionary<string, object> { ["pk"] = this.serverPublic.ToByteArrayUnsigned(), ["salt"] = this.salt };
    }

    /// <summary>
    /// The second, <c>{pk: A, proof: M1}</c>: our proof back, <c>{proof: M2}</c>. Null when the device's proof is
    /// wrong, which is to say it was given the wrong code.
    /// </summary>
    public Dictionary<string, object>? Prove(Dictionary<string, object> request)
    {
        if (this.user == null || this.salt == null || this.verifier == null || this.secret == null || this.serverPublic == null)
            throw new InvalidOperationException("pair-setup-pin's proof came before its start.");
        if (!request.TryGetValue("pk", out var pk) || pk is not byte[] devicePublic || !request.TryGetValue("proof", out var p) || p is not byte[] proof)
            throw new InvalidDataException("pair-setup-pin's proof is missing its key or proof.");

        var a = new BigInteger(1, devicePublic);
        if (a.Mod(this.group.N).SignValue == 0)
            throw new InvalidDataException("pair-setup-pin sent a public value of zero.");

        var u = U(this.group, a, this.serverPublic);
        var premaster = Premaster(this.group, a, this.verifier, u, this.secret);
        var key = SessionKey(premaster);
        var expected = ClientProof(this.group, this.user, this.salt, a, this.serverPublic, key);
        if (!CryptographicOperations.FixedTimeEquals(expected, proof))
            return null;

        this.sessionKey = key;
        return new Dictionary<string, object> { ["proof"] = ServerProof(a, proof, key) };
    }

    /// <summary>
    /// The third, <c>{epk, authTag}</c>: the device's Ed25519 key, encrypted, and ours back the same way. Throws
    /// when it doesn't decrypt.
    /// </summary>
    public Dictionary<string, object> Exchange(Dictionary<string, object> request)
    {
        if (this.sessionKey == null)
            throw new InvalidOperationException("pair-setup-pin's keys came before its proof.");
        if (!request.TryGetValue("epk", out var e) || e is not byte[] encrypted || !request.TryGetValue("authTag", out var t) || t is not byte[] tag)
            throw new InvalidDataException("pair-setup-pin's keys are missing.");

        var (key, iv) = ExchangeKey(this.sessionKey);
        iv[15]++;
        this.DevicePublicKey = Gcm(false, key, iv, [.. encrypted, .. tag]);
        if (this.DevicePublicKey.Length != 32)
            throw new InvalidDataException($"pair-setup-pin sent a {this.DevicePublicKey.Length} byte key, not 32.");

        iv[15]++;
        var sealedKey = Gcm(true, key, iv, this.ourPublicKey);
        return new Dictionary<string, object> { ["epk"] = sealedKey[..^16], ["authTag"] = sealedKey[^16..] };
    }

    /// <summary>The AES-GCM key and (16-byte) IV the keys are swapped under.</summary>
    internal static (byte[] Key, byte[] Iv) ExchangeKey(byte[] sessionKey)
        => (PairingSession.Derive("Pair-Setup-AES-Key", sessionKey), PairingSession.Derive("Pair-Setup-AES-IV", sessionKey));

    /// <summary>AES-GCM with a 128-bit tag on the end; .NET's own only takes 12-byte nonces.</summary>
    internal static byte[] Gcm(bool encrypt, byte[] key, byte[] iv, byte[] input)
    {
        var cipher = new GcmBlockCipher(new AesEngine());
        cipher.Init(encrypt, new AeadParameters(new KeyParameter(key), 128, iv));
        var output = new byte[cipher.GetOutputSize(input.Length)];
        var length = cipher.ProcessBytes(input, 0, input.Length, output, 0);
        try
        {
            length += cipher.DoFinal(output, length);
        }
        catch (InvalidCipherTextException ex)
        {
            throw new CryptographicException("pair-setup-pin's keys didn't decrypt.", ex);
        }
        return output[..length];
    }

    // ---------------------------------------------------------------------------------------------
    // SRP-6a, each step on its own so RFC 5054's test vectors can check it
    // ---------------------------------------------------------------------------------------------

    static byte[] Sha1(params byte[][] parts) => SHA1.HashData(parts.SelectMany(p => p).ToArray());

    static BigInteger Number(byte[] hash) => new(1, hash);

    /// <summary>A value as big-endian bytes, left-padded to the group's size.</summary>
    static byte[] Pad(Srp6GroupParameters group, BigInteger value)
    {
        var size = (group.N.BitLength + 7) / 8;
        var bytes = value.ToByteArrayUnsigned();
        return bytes.Length >= size ? bytes : [.. new byte[size - bytes.Length], .. bytes];
    }

    /// <summary>k = H(N | PAD(g)).</summary>
    internal static BigInteger K(Srp6GroupParameters group) => Number(Sha1(group.N.ToByteArrayUnsigned(), Pad(group, group.G)));

    /// <summary>x = H(s | H(I | ":" | P)).</summary>
    internal static BigInteger X(byte[] salt, byte[] user, byte[] password) => Number(Sha1(salt, Sha1(user, ":"u8.ToArray(), password)));

    /// <summary>B = k*v + g^b mod N.</summary>
    internal static BigInteger ServerPublic(Srp6GroupParameters group, BigInteger verifier, BigInteger secret)
        => K(group).Multiply(verifier).Add(group.G.ModPow(secret, group.N)).Mod(group.N);

    /// <summary>u = H(PAD(A) | PAD(B)).</summary>
    internal static BigInteger U(Srp6GroupParameters group, BigInteger a, BigInteger b) => Number(Sha1(Pad(group, a), Pad(group, b)));

    /// <summary>S = (A * v^u) ^ b mod N.</summary>
    internal static BigInteger Premaster(Srp6GroupParameters group, BigInteger a, BigInteger verifier, BigInteger u, BigInteger secret)
        => a.Multiply(verifier.ModPow(u, group.N)).Mod(group.N).ModPow(secret, group.N);

    /// <summary>K = H(S | 00000000) | H(S | 00000001): Apple's 40-byte session key.</summary>
    internal static byte[] SessionKey(BigInteger premaster)
    {
        var s = premaster.ToByteArrayUnsigned();
        return [.. Sha1(s, [0, 0, 0, 0]), .. Sha1(s, [0, 0, 0, 1])];
    }

    /// <summary>M1 = H(H(N) xor H(g) | H(I) | s | A | B | K).</summary>
    internal static byte[] ClientProof(Srp6GroupParameters group, byte[] user, byte[] salt, BigInteger a, BigInteger b, byte[] key)
    {
        var hn = Sha1(group.N.ToByteArrayUnsigned());
        var hg = Sha1(group.G.ToByteArrayUnsigned());
        var xor = hn.Zip(hg, (l, r) => (byte)(l ^ r)).ToArray();
        return Sha1(xor, Sha1(user), salt, a.ToByteArrayUnsigned(), b.ToByteArrayUnsigned(), key);
    }

    /// <summary>M2 = H(A | M1 | K).</summary>
    internal static byte[] ServerProof(BigInteger a, byte[] clientProof, byte[] key) => Sha1(a.ToByteArrayUnsigned(), clientProof, key);
}
