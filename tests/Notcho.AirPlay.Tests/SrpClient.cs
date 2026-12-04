using System.Security.Cryptography;
using System.Text;
using Org.BouncyCastle.Crypto.Agreement.Srp;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Math;

namespace Notcho.AirPlay.Tests;

/// <summary>SRP-6a, the device's side, as an iPhone pairs with a code: built on the receiver's own steps where they're the same.</summary>
sealed class SrpClient(string user, string code)
{
    static readonly Srp6GroupParameters Group = Srp6StandardGroups.rfc5054_2048;
    readonly BigInteger secret = new(1, RandomNumberGenerator.GetBytes(32));
    BigInteger? a;
    byte[]? proof;

    public string User => user;

    public byte[]? SessionKey { get; private set; }

    /// <summary>A = g^a, then S = (B - k*g^x)^(a + u*x), K, and M1.</summary>
    public (byte[] A, byte[] Proof) Prove(byte[] salt, byte[] serverPublic)
    {
        this.a = Group.G.ModPow(this.secret, Group.N);
        var b = new BigInteger(1, serverPublic);
        var x = PinPairing.X(salt, Encoding.UTF8.GetBytes(user), Encoding.UTF8.GetBytes(code));
        var u = PinPairing.U(Group, this.a, b);
        var k = PinPairing.K(Group);
        var s = b.Subtract(k.Multiply(Group.G.ModPow(x, Group.N))).Mod(Group.N).ModPow(this.secret.Add(u.Multiply(x)), Group.N);
        this.SessionKey = PinPairing.SessionKey(s);
        this.proof = PinPairing.ClientProof(Group, Encoding.UTF8.GetBytes(user), salt, this.a, b, this.SessionKey);
        return (this.a.ToByteArrayUnsigned(), this.proof);
    }

    /// <summary>The receiver's M2 = H(A | M1 | K).</summary>
    public bool Check(byte[] serverProof) => PinPairing.ServerProof(this.a!, this.proof!, this.SessionKey!).SequenceEqual(serverProof);
}
