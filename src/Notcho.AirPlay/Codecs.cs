using System.Buffers.Binary;

namespace Notcho.AirPlay;

/// <summary>
/// What a decoder is told about a device's sound before its first packet: the bytes every head's decoder starts from
/// (an MPEG-4 AudioSpecificConfig, or Apple Lossless's cookie), the same whoever decodes it.
/// </summary>
public static class AudioConfig
{
    /// <summary>AirPlay's sound is always 44.1 kHz.</summary>
    public const int SampleRate = 44100;

    /// <summary>And stereo.</summary>
    public const int Channels = 2;

    /// <summary>
    /// The MPEG-4 AudioSpecificConfig for AAC or AAC-ELD at 44.1 kHz in stereo: AAC-LC's two bytes, or ER AAC ELD's
    /// four, whose frame length flag picks 480 samples (a mirrored screen's) or 512. Null for Apple Lossless.
    /// </summary>
    public static byte[]? Specific(AudioFormat format) => format.Codec switch
    {
        AudioCodec.Aac => [0x12, 0x10],
        AudioCodec.AacEld => [0xF8, 0xE8, format.SamplesPerFrame == 512 ? (byte)0x40 : (byte)0x50, 0x00],
        _ => null
    };

    /// <summary>
    /// Apple Lossless's 24-byte cookie (its ALACSpecificConfig): the frame length, 16-bit samples, the rice
    /// parameters every sender uses, two channels and 44.1 kHz. Null for AAC.
    /// </summary>
    public static byte[]? AlacCookie(AudioFormat format) => format.Codec != AudioCodec.Alac ? null :
    [
        0, 0, (byte)(format.SamplesPerFrame >> 8), (byte)format.SamplesPerFrame, // frame length (32-bit)
        0, // compatible version
        16, // bit depth
        40, 10, 14, // pb, mb, kb
        2, // channels
        0, 255, // max run
        0, 0, 0, 0, // max frame bytes
        0, 0, 0, 0, // average bit rate
        0, 0, 0xAC, 0x44 // sample rate, 44100
    ];

    /// <summary>
    /// The cookie inside its <c>alac</c> atom (a 12-byte header: size, type, version and flags), as FFmpeg's decoder and
    /// a QuickTime file take it.
    /// </summary>
    public static byte[]? AlacAtom(AudioFormat format)
    {
        if (AlacCookie(format) is not { } cookie)
            return null;
        var atom = new byte[12 + cookie.Length];
        BinaryPrimitives.WriteInt32BigEndian(atom, atom.Length);
        "alac"u8.CopyTo(atom.AsSpan(4));
        cookie.CopyTo(atom.AsSpan(12));
        return atom;
    }
}

/// <summary>
/// A device's pictures in the form most decoders outside Apple's take (Annex B): each NAL unit after a start code rather
/// than its length, with the parameter sets in front of a picture once the format changes.
/// </summary>
public static class AnnexB
{
    static ReadOnlySpan<byte> StartCode => [0, 0, 0, 1];

    /// <summary>
    /// Turns 4-byte big-endian lengths into start codes in place (both are four bytes, so nothing moves). False when the
    /// lengths don't add up, and the picture is better dropped than decoded.
    /// </summary>
    public static bool FromLengths(Span<byte> data)
    {
        var at = 0;
        while (at < data.Length)
        {
            if (at + 4 > data.Length)
                return false;
            var length = BinaryPrimitives.ReadInt32BigEndian(data[at..]);
            if (length <= 0 || at + 4L + length > data.Length)
                return false;
            StartCode.CopyTo(data[at..]);
            at += 4 + length;
        }
        return true;
    }

    /// <summary>The format's parameter sets (VPS, SPS and PPS for H.265; SPS and PPS for H.264), each after a start code.</summary>
    public static byte[] ParameterSets(VideoFormat format)
    {
        var all = new byte[format.ParameterSets.Sum(set => set.Length + 4)];
        var at = 0;
        foreach (var set in format.ParameterSets)
        {
            StartCode.CopyTo(all.AsSpan(at));
            set.CopyTo(all.AsSpan(at + 4));
            at += set.Length + 4;
        }
        return all;
    }
}
