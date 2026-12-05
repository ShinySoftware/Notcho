using System.Numerics;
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
    /// <summary>Counter blocks encrypted at a time: 64 KB of key stream.</summary>
    const int ChunkBlocks = 4096;
    readonly byte[] block = new byte[16];
    byte[] keyStream = [];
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
        // What's left of the part-used block first.
        var at = 0;
        while (at < data.Length && this.used < 16)
            data[at++] ^= this.block[this.used++];

        // Then whole blocks, many counters encrypted in one call rather than one call a block.
        while (data.Length - at >= 16)
        {
            var blocks = Math.Min((data.Length - at) / 16, ChunkBlocks);
            if (this.keyStream.Length < blocks * 16)
                this.keyStream = new byte[blocks * 16];
            var stream = this.keyStream.AsSpan(0, blocks * 16);
            for (var b = 0; b < blocks; b++)
            {
                this.counter.CopyTo(stream.Slice(b * 16, 16));
                Increment(this.counter);
            }
            this.aes.EncryptEcb(stream, stream, PaddingMode.None);
            Xor(data.Slice(at, stream.Length), stream);
            at += stream.Length;
        }

        // And the start of one more block for the rest, kept for the next call.
        if (at < data.Length)
        {
            this.aes.EncryptEcb(this.counter, this.block, PaddingMode.None);
            Increment(this.counter);
            this.used = 0;
            while (at < data.Length)
                data[at++] ^= this.block[this.used++];
        }
    }

    static void Xor(Span<byte> data, ReadOnlySpan<byte> key)
    {
        var i = 0;
        if (Vector.IsHardwareAccelerated)
        {
            for (; i <= data.Length - Vector<byte>.Count; i += Vector<byte>.Count)
                (new Vector<byte>(data[i..]) ^ new Vector<byte>(key[i..])).CopyTo(data[i..]);
        }
        for (; i < data.Length; i++)
            data[i] ^= key[i];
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
