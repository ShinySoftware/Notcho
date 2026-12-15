using System.Runtime.InteropServices;
using AudioToolbox;
using AVFoundation;
using Microsoft.Extensions.Logging;
using Notcho.AirPlay;
using AudioFormat = Notcho.AirPlay.AudioFormat;

namespace Notcho.MacOS;

/// <summary>
/// A mirrored device's sound: each packet decoded by AudioToolbox (AAC-ELD, AAC or Apple Lossless) to 16-bit
/// PCM, played through AVAudioEngine at the device's own volume, and handed to a recording when there is one.
/// </summary>
sealed class MacAudioPlayer : IDisposable
{
    const int SampleRate = 44100;
    const int Channels = 2;

    readonly ILogger logger;
    readonly Lock gate = new();
    readonly AVAudioEngine engine = new();
    readonly AVAudioPlayerNode player = new();
    // What the player node plays, made once: a buffer for every packet (a hundred a second) would make one each time.
    readonly AVAudioFormat playing = new(SampleRate, Channels);
    AudioConverter? converter;
    AudioFormat? format;
    byte[]? pending;
    float volume = 1;
    bool started;

    public MacAudioPlayer(ILogger logger)
    {
        this.logger = logger;
        this.engine.AttachNode(this.player);
        // Played as float, the mixer's own format: the player node is given 16-bit buffers converted below.
        if (OperatingSystem.IsMacOSVersionAtLeast(27))
        {
            if (!this.engine.Connect(this.player, this.engine.MainMixerNode, this.playing, out var error))
                logger.LogWarning("AirPlay: couldn't connect the sound ({Error})", error?.LocalizedDescription);
        }
        else
        {
            this.engine.Connect(this.player, this.engine.MainMixerNode, this.playing);
        }
    }

    /// <summary>Decoded sound, 16-bit interleaved stereo at 44.1 kHz, as it plays: for a recording.</summary>
    public event Action<short[]>? Decoded;

    public void SetFormat(AudioFormat format)
    {
        lock (this.gate)
        {
            this.format = format;
            this.converter?.Dispose();
            this.converter = null;
            try
            {
                this.converter = Create(format, out var error);
                if (this.converter == null)
                    this.logger.LogWarning("AirPlay: AudioToolbox couldn't decode {Codec} ({Error})", format.Codec, error);
            }
            catch (Exception ex)
            {
                // No sound rather than no app: a codec AudioToolbox won't take is logged and skipped.
                this.logger.LogWarning(ex, "AirPlay: AudioToolbox refused {Codec} with {Frames} samples a frame", format.Codec, format.SamplesPerFrame);
            }
        }
    }

    /// <summary>The device's volume in decibels (-30 to 0, -144 muted).</summary>
    public void SetVolume(double decibels)
    {
        this.volume = decibels <= -144 ? 0 : (float)Math.Pow(10, Math.Clamp(decibels, -30, 0) / 20);
        this.player.Volume = this.volume;
    }

    public void Play(AudioPacket packet)
    {
        short[]? pcm;
        lock (this.gate)
        {
            if (this.converter == null || this.format == null)
                return;
            pcm = this.Decode(packet.Data, this.format.SamplesPerFrame);
        }
        if (pcm == null || pcm.Length == 0)
            return;

        this.Decoded?.Invoke(pcm);
        this.Schedule(pcm);
    }

    short[]? Decode(byte[] data, int samplesPerFrame)
    {
        var outputBytes = samplesPerFrame * Channels * sizeof(short) * 2;
        var output = Marshal.AllocHGlobal(outputBytes);
        try
        {
            using var buffers = new AudioBuffers(1);
            buffers[0] = new AudioBuffer { NumberChannels = Channels, DataByteSize = outputBytes, Data = output };
            var frames = samplesPerFrame * 2;
            this.pending = data;
            var status = this.converter!.FillComplexBuffer(ref frames, buffers, null!, this.Supply);
            if (status != AudioConverterError.None && frames == 0)
                return null;

            var samples = new short[frames * Channels];
            Marshal.Copy(output, samples, 0, samples.Length);
            return samples;
        }
        finally
        {
            Marshal.FreeHGlobal(output);
        }
    }

    // The packet being decoded, given to the converter once; asking again means it has had it all.
    GCHandle supplied;

    AudioConverterError Supply(ref int numberDataPackets, AudioBuffers data, ref AudioStreamPacketDescription[]? descriptions)
    {
        if (this.supplied.IsAllocated)
            this.supplied.Free();
        if (this.pending == null)
        {
            numberDataPackets = 0;
            // Anything but None: "no more for now", which ends this FillComplexBuffer without an error.
            return (AudioConverterError)1;
        }

        this.supplied = GCHandle.Alloc(this.pending, GCHandleType.Pinned);
        data[0] = new AudioBuffer { NumberChannels = Channels, DataByteSize = this.pending.Length, Data = this.supplied.AddrOfPinnedObject() };
        descriptions = [new AudioStreamPacketDescription { StartOffset = 0, VariableFramesInPacket = 0, DataByteSize = this.pending.Length }];
        numberDataPackets = 1;
        this.pending = null;
        return AudioConverterError.None;
    }

    void Schedule(short[] pcm)
    {
        if (!this.started)
        {
            this.engine.Prepare();
            if (!this.engine.StartAndReturnError(out var error))
            {
                this.logger.LogWarning("AirPlay: couldn't start the sound ({Error})", error?.LocalizedDescription);
                return;
            }
            if (OperatingSystem.IsMacOSVersionAtLeast(27))
            {
                if (!this.player.Play(out var playError))
                {
                    this.logger.LogWarning("AirPlay: couldn't play the sound ({Error})", playError?.LocalizedDescription);
                    return;
                }
            }
            else
            {
                this.player.Play();
            }
            this.started = true;
        }

        // Int16 interleaved to float non-interleaved: what the player node plays.
        var frames = pcm.Length / Channels;
        var buffer = new AVAudioPcmBuffer(this.playing, (uint)frames) { FrameLength = (uint)frames };
        unsafe
        {
            var channels = (float**)buffer.FloatChannelData;
            for (var i = 0; i < frames; i++)
            {
                channels[0][i] = pcm[i * 2] / 32768f;
                channels[1][i] = pcm[i * 2 + 1] / 32768f;
            }
        }
        this.player.ScheduleBuffer(buffer, () => buffer.Dispose());
    }

    public void Stop()
    {
        this.player.Stop();
        this.engine.Stop();
        this.started = false;
    }

    /// <summary>A converter from the device's codec to 16-bit PCM, with the codec's configuration as its magic cookie.</summary>
    static AudioConverter? Create(AudioFormat format, out AudioConverterError error)
    {
        var source = format.Codec switch
        {
            AudioCodec.Alac => new AudioStreamBasicDescription { Format = AudioFormatType.AppleLossless, SampleRate = SampleRate, ChannelsPerFrame = Channels, FramesPerPacket = format.SamplesPerFrame },
            AudioCodec.Aac => new AudioStreamBasicDescription { Format = AudioFormatType.MPEG4AAC, SampleRate = SampleRate, ChannelsPerFrame = Channels, FramesPerPacket = 1024 },
            _ => new AudioStreamBasicDescription { Format = AudioFormatType.MPEG4AAC_ELD, SampleRate = SampleRate, ChannelsPerFrame = Channels, FramesPerPacket = format.SamplesPerFrame }
        };
        var destination = AudioStreamBasicDescription.CreateLinearPCM(SampleRate, Channels, 16);
        var converter = AudioConverter.Create(source, destination, out error);
        if (converter != null)
            converter.DecompressionMagicCookie = Cookie(format);
        return converter;
    }

    /// <summary>
    /// The codec's configuration, as AudioToolbox takes it: for AAC, the AudioSpecificConfig (LC, or ELD with 480- or
    /// 512-sample frames) inside an MPEG-4 ES descriptor; for Apple Lossless, an ALACSpecificConfig (16-bit stereo at
    /// 44.1 kHz, as AirPlay sends it).
    /// </summary>
    internal static byte[] Cookie(AudioFormat format) => format.Codec switch
    {
        AudioCodec.Aac => Esds([0x12, 0x10]),
        // ER AAC ELD, 44.1 kHz, stereo; the frame length flag picks 480 samples (AirPlay's) or 512.
        AudioCodec.AacEld => Esds([0xF8, 0xE8, format.SamplesPerFrame == 512 ? (byte)0x40 : (byte)0x50, 0x00]),
        _ => [
            0, 0, (byte)(format.SamplesPerFrame >> 8), (byte)format.SamplesPerFrame, // frame length (32-bit)
            0, // compatible version
            16, // bit depth
            40, 10, 14, // pb, mb, kb
            2, // channels
            0, 255, // max run
            0, 0, 0, 0, // max frame bytes
            0, 0, 0, 0, // average bit rate
            0, 0, 0xAC, 0x44 // sample rate, 44100
        ]
    };

    /// <summary>
    /// An MPEG-4 ES descriptor around an AudioSpecificConfig: the ES descriptor, a decoder config (MPEG-4 audio, an
    /// audio stream), the config itself as decoder-specific info, and the SL config. Every length fits a byte.
    /// </summary>
    internal static byte[] Esds(byte[] config)
    {
        byte[] specific = [0x05, (byte)config.Length, .. config];
        byte[] decoder = [0x04, (byte)(13 + specific.Length), 0x40, 0x15, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, .. specific];
        byte[] sl = [0x06, 0x01, 0x02];
        return [0x03, (byte)(3 + decoder.Length + sl.Length), 0x00, 0x00, 0x00, .. decoder, .. sl];
    }

    public void Dispose()
    {
        this.Stop();
        lock (this.gate)
        {
            this.converter?.Dispose();
            this.converter = null;
        }
        if (this.supplied.IsAllocated)
            this.supplied.Free();
        this.player.Dispose();
        this.engine.Dispose();
        this.playing.Dispose();
    }
}
