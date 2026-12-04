using System.Security.Cryptography;

namespace Notcho.AirPlay;

/// <summary>
/// AES-128 in counter mode, which the BCL doesn't offer: the key stream is the big-endian counter block
/// encrypted with ECB. One instance is one continuous stream, carrying a part-used block from one call to the
/// next, as the mirroring stream needs (its packets don't end on block boundaries).
/// </summary>
public sealed class AesCtr : IDisposable
{
    readonly Aes aes;
    readonly byte[] counter;
    readonly byte[] block = new byte[16];
    int used = 16;

    public AesCtr(ReadOnlySpan<byte> key, ReadOnlySpan<byte> iv)
    {
        this.aes = Aes.Create();
        this.aes.Key = key.ToArray();
        this.counter = iv.ToArray();
    }

    /// <summary>XORs <paramref name="data"/> with the next bytes of the key stream, in place. Encrypting and decrypting are the same.</summary>
    public void Transform(Span<byte> data)
    {
        for (var i = 0; i < data.Length; i++)
        {
            if (this.used == 16)
            {
                this.aes.EncryptEcb(this.counter, this.block, PaddingMode.None);
                Increment(this.counter);
                this.used = 0;
            }
            data[i] ^= this.block[this.used++];
        }
    }

    /// <summary>Moves past <paramref name="count"/> bytes of the key stream.</summary>
    public void Skip(int count) => this.Transform(new byte[count]);

    static void Increment(byte[] counter)
    {
        for (var i = counter.Length - 1; i >= 0; i--)
        {
            if (++counter[i] != 0)
                return;
        }
    }

    public void Dispose() => this.aes.Dispose();
}
