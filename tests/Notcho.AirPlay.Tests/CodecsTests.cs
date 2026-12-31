namespace Notcho.AirPlay.Tests;

public class CodecsTests
{
    [Fact]
    public void LengthsBecomeStartCodes_InPlace()
    {
        byte[] picture = [0, 0, 0, 2, 0x65, 0xAA, 0, 0, 0, 3, 0x41, 0xBB, 0xCC];

        Assert.True(AnnexB.FromLengths(picture));

        Assert.Equal([0, 0, 0, 1, 0x65, 0xAA, 0, 0, 0, 1, 0x41, 0xBB, 0xCC], picture);
    }

    [Fact]
    public void LengthsThatDontAddUp_AreRefused()
    {
        Assert.False(AnnexB.FromLengths(new byte[] { 0, 0, 0, 9, 0x65, 0xAA }));
        Assert.False(AnnexB.FromLengths(new byte[] { 0, 0, 0, 1, 0x65, 0, 0 }));
        Assert.False(AnnexB.FromLengths(new byte[] { 0, 0, 0, 0, 0x65 }));
    }

    [Fact]
    public void ParameterSets_EachAfterAStartCode()
    {
        var format = new VideoFormat(VideoCodec.H264, [[0x67, 1, 2], [0x68, 3]], 1170, 2532);

        Assert.Equal([0, 0, 0, 1, 0x67, 1, 2, 0, 0, 0, 1, 0x68, 3], AnnexB.ParameterSets(format));
    }

    [Fact]
    public void AacEld_SaysItsFrameLength()
    {
        // ER AAC ELD (39), 44.1 kHz, stereo; 480 samples a frame is AirPlay's, 512 the other.
        Assert.Equal([0xF8, 0xE8, 0x50, 0x00], AudioConfig.Specific(new AudioFormat(AudioCodec.AacEld, 44100, 2, 480)));
        Assert.Equal([0xF8, 0xE8, 0x40, 0x00], AudioConfig.Specific(new AudioFormat(AudioCodec.AacEld, 44100, 2, 512)));
        Assert.Equal([0x12, 0x10], AudioConfig.Specific(new AudioFormat(AudioCodec.Aac, 44100, 2, 1024)));
        Assert.Null(AudioConfig.Specific(new AudioFormat(AudioCodec.Alac, 44100, 2, 352)));
    }

    [Fact]
    public void AppleLossless_CookieInItsAtom()
    {
        var format = new AudioFormat(AudioCodec.Alac, 44100, 2, 352);

        var atom = AudioConfig.AlacAtom(format)!;

        Assert.Equal(36, atom.Length);
        Assert.Equal([0, 0, 0, 36, (byte)'a', (byte)'l', (byte)'a', (byte)'c', 0, 0, 0, 0], atom[..12]);
        // The frame length, then 16-bit samples, two channels and 44100.
        Assert.Equal([0, 0, 0x01, 0x60], atom[12..16]);
        Assert.Equal(16, atom[17]);
        Assert.Equal(2, atom[21]);
        Assert.Equal([0, 0, 0xAC, 0x44], atom[^4..]);
        Assert.Null(AudioConfig.AlacAtom(new AudioFormat(AudioCodec.AacEld, 44100, 2, 480)));
    }
}
