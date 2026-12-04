namespace Notcho.AirPlay;

/// <summary>
/// What a device sending sound alone (Notcho picked as a speaker) says in ANNOUNCE: an SDP description of the
/// codec and, when the sound is encrypted, its key. Apple Lossless or AAC; a FairPlay-wrapped key
/// (<c>fpaeskey</c>) or none. RSA-wrapped keys (<c>rsaaeskey</c>) aren't offered (<c>et</c> has no 1), so
/// aren't taken.
/// </summary>
/// <param name="Format">The codec, or null when it isn't one that's played.</param>
/// <param name="Codec">The codec's name as the device gave it, for the log.</param>
/// <param name="FairPlayKey">The 72-byte FairPlay-wrapped AES key; null when there's none.</param>
/// <param name="Iv">The AES IV; null when there's no key.</param>
/// <param name="HasRsaKey">The key is RSA-wrapped, which isn't supported.</param>
public sealed record SpeakerAnnouncement(AudioFormat? Format, string Codec, byte[]? FairPlayKey, byte[]? Iv, bool HasRsaKey)
{
    public static SpeakerAnnouncement Parse(string sdp)
    {
        var attributes = sdp.Split('\n')
            .Select(line => line.Trim())
            .Where(line => line.StartsWith("a=", StringComparison.Ordinal) && line.Contains(':'))
            .Select(line => (Name: line[2..line.IndexOf(':')], Value: line[(line.IndexOf(':') + 1)..].Trim()))
            .GroupBy(a => a.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().Value, StringComparer.OrdinalIgnoreCase);

        // "96 AppleLossless", "96 mpeg4-generic/44100/2"; fmtp starts with the same payload type.
        var codec = attributes.TryGetValue("rtpmap", out var rtpmap) ? AfterPayloadType(rtpmap) : "";
        var fmtp = attributes.TryGetValue("fmtp", out var f) ? AfterPayloadType(f) : "";
        var format = FormatOf(codec, fmtp);

        return new SpeakerAnnouncement(
            format,
            codec,
            attributes.TryGetValue("fpaeskey", out var key) ? Base64(key) : null,
            attributes.TryGetValue("aesiv", out var iv) ? Base64(iv) : null,
            attributes.ContainsKey("rsaaeskey")
        );
    }

    static string AfterPayloadType(string value) => value.IndexOf(' ') is var space and >= 0 ? value[(space + 1)..].Trim() : value;

    static AudioFormat? FormatOf(string codec, string fmtp)
    {
        if (codec.StartsWith("AppleLossless", StringComparison.OrdinalIgnoreCase))
        {
            // frameLength, compatibleVersion, bitDepth, pb, mb, kb, channels, maxRun, maxFrameBytes, avgBitRate, sampleRate.
            var values = fmtp.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(v => int.TryParse(v, out var n) ? n : 0).ToArray();
            var frames = values.Length > 0 && values[0] > 0 ? values[0] : 352;
            var rate = values.Length > 10 && values[10] > 0 ? values[10] : 44100;
            return new AudioFormat(AudioCodec.Alac, rate, 2, frames);
        }

        if (codec.StartsWith("mpeg4-generic", StringComparison.OrdinalIgnoreCase))
        {
            var parameters = fmtp.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(p => p.Contains('='))
                .ToDictionary(p => p[..p.IndexOf('=')], p => p[(p.IndexOf('=') + 1)..], StringComparer.OrdinalIgnoreCase);
            var mode = parameters.TryGetValue("mode", out var m) ? m : "";
            var duration = parameters.TryGetValue("constantDuration", out var d) && int.TryParse(d, out var n) && n > 0 ? n : 0;
            return mode.Equals("AAC-eld", StringComparison.OrdinalIgnoreCase)
                ? new AudioFormat(AudioCodec.AacEld, 44100, 2, duration > 0 ? duration : 480)
                : new AudioFormat(AudioCodec.Aac, 44100, 2, 1024);
        }

        return null;
    }

    static byte[]? Base64(string text)
    {
        // SDP drops base64's padding.
        var padded = text.PadRight(text.Length + (4 - text.Length % 4) % 4, '=');
        try
        {
            return Convert.FromBase64String(padded);
        }
        catch (FormatException)
        {
            return null;
        }
    }
}
