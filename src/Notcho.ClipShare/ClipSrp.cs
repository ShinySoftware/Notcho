using System.Text;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Agreement.Srp;
using Org.BouncyCastle.Crypto.Digests;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Math;
using Org.BouncyCastle.Security;

namespace Notcho.ClipShare;

/// <summary>
/// SRP-6a (RFC 5054's 2048-bit group, SHA-256) with the pairing code as the password, so each side proves it knows
/// the code without sending it, and a wrong guess teaches nothing offline. The user name is both certificates'
/// fingerprints, server first: a Notcho standing in the middle with its own certificate is pairing under a different
/// name on each side, so neither proof checks out even if it relays every message.
/// </summary>
static class ClipSrp
{
    static readonly Srp6GroupParameters Group = Srp6StandardGroups.rfc5054_2048;

    public static byte[] User(string serverFingerprint, string clientFingerprint)
        => Encoding.UTF8.GetBytes($"notcho-clip|{serverFingerprint.ToLowerInvariant()}|{clientFingerprint.ToLowerInvariant()}");

    /// <summary>The server's half: a fresh salt and verifier for the code, and its public value B.</summary>
    public sealed class Server
    {
        readonly Srp6Server srp = new();

        public Server(byte[] user, string code)
        {
            var random = new SecureRandom();
            this.Salt = SecureRandom.GetNextBytes(random, 16);
            var generator = new Srp6VerifierGenerator();
            generator.Init(Group, new Sha256Digest());
            var verifier = generator.GenerateVerifier(this.Salt, user, Encoding.UTF8.GetBytes(code));
            this.srp.Init(Group, verifier, new Sha256Digest(), random);
            this.B = this.srp.GenerateServerCredentials().ToByteArrayUnsigned();
        }

        public byte[] Salt { get; }
        public byte[] B { get; }

        /// <summary>The server's proof M2 when the client's M1 shows it knew the code; null when it didn't.</summary>
        public byte[]? Verify(byte[] a, byte[] m1)
        {
            try
            {
                this.srp.CalculateSecret(new BigInteger(1, a));
                if (!this.srp.VerifyClientEvidenceMessage(new BigInteger(1, m1)))
                    return null;
                return this.srp.CalculateServerEvidenceMessage().ToByteArrayUnsigned();
            }
            catch (CryptoException)
            {
                return null;
            }
        }
    }

    /// <summary>The client's half: its public value A and proof M1 for the server's challenge, then the server's proof checked.</summary>
    public sealed class Client
    {
        readonly Srp6Client srp = new();

        public Client() => this.srp.Init(Group, new Sha256Digest(), new SecureRandom());

        /// <summary>A and M1; null when the server's B isn't a valid value.</summary>
        public (byte[] A, byte[] M1)? Answer(byte[] salt, byte[] b, byte[] user, string code)
        {
            try
            {
                var a = this.srp.GenerateClientCredentials(salt, user, Encoding.UTF8.GetBytes(code));
                this.srp.CalculateSecret(new BigInteger(1, b));
                var m1 = this.srp.CalculateClientEvidenceMessage();
                return (a.ToByteArrayUnsigned(), m1.ToByteArrayUnsigned());
            }
            catch (CryptoException)
            {
                return null;
            }
        }

        public bool Check(byte[] m2)
        {
            try
            {
                return this.srp.VerifyServerEvidenceMessage(new BigInteger(1, m2));
            }
            catch (CryptoException)
            {
                return false;
            }
        }
    }
}
