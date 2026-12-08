using System.Buffers;
using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Logging;

namespace Notcho.AirPlay;

/// <summary>
/// The mirrored screen: one TCP connection from the device to a port of our choosing. Each packet is a 128-byte
/// header (little-endian) and a payload: an encrypted picture, the codec's parameter sets in the clear, or a
/// once-a-second report. Pictures are decrypted with one continuous AES-CTR stream and handed on as they are.
/// </summary>
public sealed class MirrorStream : IAsyncDisposable
{
    const int HeaderSize = 128;
    const int MaxPayload = 32 * 1024 * 1024;

    readonly TcpListener listener;
    readonly AesCtr cipher;
    readonly Func<IMirrorSink?> sink;
    readonly ILogger logger;
    readonly CancellationTokenSource stop = new();
    readonly Task running;
    readonly IPAddress? device;
    VideoCodec codec = VideoCodec.H264;

    /// <param name="device">Where the stream has to come from (the control channel's address); any address when null.</param>
    public MirrorStream(byte[] key, byte[] iv, Func<IMirrorSink?> sink, ILogger logger, IPAddress? device = null)
    {
        this.device = device == null ? null : Normalize(device);
        this.cipher = new AesCtr(key, iv);
        this.sink = sink;
        this.logger = logger;
        this.listener = new TcpListener(IPAddress.IPv6Any, 0);
        this.listener.Server.DualMode = true;
        this.listener.Start();
        this.Port = ((IPEndPoint)this.listener.LocalEndpoint).Port;
        this.running = this.RunAsync(this.stop.Token);
    }

    /// <summary>Where the device sends the stream (SETUP's <c>dataPort</c>).</summary>
    public int Port { get; }

    /// <summary>Pictures received so far.</summary>
    public long Frames { get; private set; }

    async Task RunAsync(CancellationToken ct)
    {
        try
        {
            using var client = await this.AcceptDeviceAsync(ct);
            this.listener.Stop();
            client.NoDelay = true;
            client.ReceiveBufferSize = 1024 * 1024;
            var stream = client.GetStream();
            this.logger.LogInformation("AirPlay: mirror stream connected from {Remote}", client.Client.RemoteEndPoint);

            var header = new byte[HeaderSize];
            while (!ct.IsCancellationRequested)
            {
                await stream.ReadExactlyAsync(header, ct);
                var size = BinaryPrimitives.ReadInt32LittleEndian(header);
                if (size < 0 || size > MaxPayload)
                    throw new InvalidDataException($"A mirror packet claims {size} bytes.");

                // Lent from the pool: pictures come 30 to 60 times a second, and a key frame is big enough for the
                // large object heap. A picture's bytes go on to the sink with the frame (see VideoFrame.Release).
                var payload = ArrayPool<byte>.Shared.Rent(size);
                await stream.ReadExactlyAsync(payload.AsMemory(0, size), ct);
                this.Handle(header, payload, size);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or EndOfStreamException or IOException or SocketException)
        {
            // The device stopped, or we did.
        }
        catch (Exception ex)
        {
            this.logger.LogError(ex, "AirPlay: the mirror stream failed");
        }
        this.logger.LogInformation("AirPlay: mirror stream ended after {Frames} pictures", this.Frames);
        this.sink()?.VideoStopped();
    }

    /// <summary>
    /// The device's connection. Anyone else on the network connecting first is hung up on, rather than taking
    /// the one place there is.
    /// </summary>
    async Task<TcpClient> AcceptDeviceAsync(CancellationToken ct)
    {
        while (true)
        {
            var client = await this.listener.AcceptTcpClientAsync(ct);
            var from = (client.Client.RemoteEndPoint as IPEndPoint)?.Address;
            var fromDevice = this.device == null || (from != null && Normalize(from).Equals(this.device));
            if (fromDevice)
                return client;
            this.logger.LogWarning("AirPlay: refused a mirror stream from {Remote}, not the device", client.Client.RemoteEndPoint);
            client.Dispose();
        }
    }

    static IPAddress Normalize(IPAddress address) => address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;

    /// <summary>A packet, its <paramref name="size"/> bytes at the start of a pooled <paramref name="payload"/>, which this hands on or back.</summary>
    void Handle(byte[] header, byte[] payload, int size)
    {
        var type = header[4];
        if (type == 0x00)
        {
            // An encrypted picture, its timestamp an NTP-style 32.32 fixed point on the device's clock. The frame
            // owns the bytes from here: the sink hands them back, or the collector takes them.
            this.cipher.Transform(payload.AsSpan(0, size));
            var timestamp = BinaryPrimitives.ReadUInt64LittleEndian(header.AsSpan(8));
            this.Frames++;
            var frame = VideoFrame.Lent(payload, size, (timestamp >> 32) + (timestamp & 0xFFFFFFFF) / 4294967296.0);
            var sink = this.sink();
            if (sink == null)
                frame.Release();
            else
                sink.VideoFrameReceived(frame);
            return;
        }

        try
        {
            // 0x01 is the codec's parameter sets (rare: the start, a rotation); 0x02 the old once-a-second
            // keep-alive, 0x05 a report on how streaming is going: nothing to do for those.
            if (type == 0x01)
                this.FormatChanged(header, payload.AsSpan(0, size).ToArray());
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(payload);
        }
    }

    void FormatChanged(byte[] header, byte[] payload)
    {
        var width = (int)BinaryPrimitives.ReadSingleLittleEndian(header.AsSpan(56));
        var height = (int)BinaryPrimitives.ReadSingleLittleEndian(header.AsSpan(60));
        var format = ParseFormat(payload, width, height);
        if (format == null)
        {
            this.logger.LogWarning("AirPlay: couldn't read the codec's parameter sets ({Bytes} bytes, option {Option:X2}{Option2:X2})", payload.Length, header[6], header[7]);
            return;
        }
        this.codec = format.Codec;
        this.logger.LogInformation("AirPlay: video is {Codec} {Width}x{Height}", format.Codec, format.Width, format.Height);
        this.sink()?.VideoFormatChanged(format);
    }

    /// <summary>
    /// The parameter sets from a codec packet: an avcC record for H.264; for H.265 an hvcC-like record, marked
    /// "hvc1" at offset 4, whose VPS, SPS and PPS each follow a 0xA0/0xA1/0xA2 0x00 0x01 0x00 marker and a
    /// length from 0x75 on.
    /// </summary>
    internal static VideoFormat? ParseFormat(byte[] payload, int width, int height)
    {
        try
        {
            if (payload.Length > 8 && payload.AsSpan(4, 4).SequenceEqual("hvc1"u8))
            {
                var sets = new List<byte[]>();
                var at = 0x75;
                foreach (var marker in new byte[] { 0xA0, 0xA1, 0xA2 })
                {
                    if (payload[at] != marker || payload[at + 1] != 0x00 || payload[at + 2] != 0x01 || payload[at + 3] != 0x00)
                        return null;
                    var length = BinaryPrimitives.ReadUInt16BigEndian(payload.AsSpan(at + 3));
                    sets.Add(payload.AsSpan(at + 5, length).ToArray());
                    at += 5 + length;
                }
                return new VideoFormat(VideoCodec.H265, sets, width, height);
            }

            var spsLength = BinaryPrimitives.ReadUInt16BigEndian(payload.AsSpan(6));
            var sps = payload.AsSpan(8, spsLength).ToArray();
            var ppsLength = BinaryPrimitives.ReadUInt16BigEndian(payload.AsSpan(9 + spsLength));
            var pps = payload.AsSpan(11 + spsLength, ppsLength).ToArray();
            return new VideoFormat(VideoCodec.H264, [sps, pps], width, height);
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
        catch (IndexOutOfRangeException)
        {
            return null;
        }
    }

    public async ValueTask DisposeAsync()
    {
        this.stop.Cancel();
        this.listener.Stop();
        await this.running;
        this.cipher.Dispose();
        this.stop.Dispose();
    }
}
