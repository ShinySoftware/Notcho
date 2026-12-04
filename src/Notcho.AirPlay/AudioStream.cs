using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using Microsoft.Extensions.Logging;

namespace Notcho.AirPlay;

/// <summary>
/// A device's sound: RTP over UDP to a data port, each packet's payload encrypted with AES-CBC (key and IV fresh
/// for every packet; a last part-block left in the clear), or all of it in the clear when there's no key (a Mac
/// sending its sound to a speaker may not encrypt it). A control port takes the device's sync packets.
/// Packets are handed on in the order they arrive; a late or missing one is just skipped.
/// </summary>
public sealed class AudioStream : IAsyncDisposable
{
    readonly UdpClient data;
    readonly UdpClient control;
    readonly Aes? aes;
    readonly byte[]? iv;
    readonly Func<IMirrorSink?> sink;
    readonly ILogger logger;
    readonly CancellationTokenSource stop = new();
    readonly Task receiving;
    readonly Task syncing;
    int lastSequence = -1;

    /// <param name="key">The AES key, or null when the sound comes in the clear.</param>
    public AudioStream(byte[]? key, byte[]? iv, Func<IMirrorSink?> sink, ILogger logger)
    {
        if (key != null && iv != null)
        {
            this.aes = Aes.Create();
            this.aes.Key = key;
            this.iv = iv;
        }
        this.sink = sink;
        this.logger = logger;
        this.data = Bind();
        this.control = Bind();
        this.DataPort = ((IPEndPoint)this.data.Client.LocalEndPoint!).Port;
        this.ControlPort = ((IPEndPoint)this.control.Client.LocalEndPoint!).Port;
        this.receiving = this.ReceiveAsync(this.stop.Token);
        this.syncing = this.ControlAsync(this.stop.Token);
    }

    public int DataPort { get; }

    public int ControlPort { get; }

    /// <summary>The device's position for "now", from its latest sync packet: an RTP timestamp and its NTP time.</summary>
    public (uint RtpTimestamp, double NtpTime)? LastSync { get; private set; }

    /// <summary>The device skipped (FLUSH): whatever comes next is played, even if it's numbered lower.</summary>
    public void Flush() => this.lastSequence = -1;

    static UdpClient Bind()
    {
        var client = new UdpClient(AddressFamily.InterNetworkV6);
        client.Client.DualMode = true;
        client.Client.ReceiveBufferSize = 512 * 1024;
        client.Client.Bind(new IPEndPoint(IPAddress.IPv6Any, 0));
        return client;
    }

    async Task ReceiveAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var result = await this.data.ReceiveAsync(ct);
                this.Handle(result.Buffer);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or SocketException)
        {
            // Stopped.
        }
        catch (Exception ex)
        {
            this.logger.LogError(ex, "AirPlay: the audio stream failed");
        }
    }

    void Handle(byte[] packet)
    {
        // A 12-byte RTP header: payload type in the second byte, then sequence number and timestamp.
        if (packet.Length <= 12 || (packet[0] >> 6) != 2)
            return;

        var sequence = BinaryPrimitives.ReadUInt16BigEndian(packet.AsSpan(2));
        var timestamp = BinaryPrimitives.ReadUInt32BigEndian(packet.AsSpan(4));
        // Behind the last one played (allowing for the 16-bit number wrapping): too late to use.
        var isLate = this.lastSequence >= 0 && (short)(sequence - this.lastSequence) <= 0;
        if (isLate)
            return;
        this.lastSequence = sequence;

        var payload = packet.AsSpan(12).ToArray();
        var whole = payload.Length / 16 * 16;
        if (whole > 0 && this.aes != null && this.iv != null)
            this.aes.DecryptCbc(payload.AsSpan(0, whole), this.iv, payload.AsSpan(0, whole), PaddingMode.None);
        this.sink()?.AudioPacketReceived(new AudioPacket(payload, timestamp, sequence));
    }

    /// <summary>Sync packets (type 0x54): the RTP timestamp playing now, and the device's NTP time for it.</summary>
    async Task ControlAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var result = await this.control.ReceiveAsync(ct);
                var packet = result.Buffer;
                if (packet.Length >= 20 && (packet[1] & 0x7F) == 0x54)
                {
                    var ntp = BinaryPrimitives.ReadUInt64BigEndian(packet.AsSpan(8));
                    this.LastSync = (BinaryPrimitives.ReadUInt32BigEndian(packet.AsSpan(16)), (ntp >> 32) + (ntp & 0xFFFFFFFF) / 4294967296.0);
                }
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or SocketException)
        {
            // Stopped.
        }
    }

    public async ValueTask DisposeAsync()
    {
        this.stop.Cancel();
        this.data.Dispose();
        this.control.Dispose();
        await Task.WhenAll(this.receiving, this.syncing);
        this.aes?.Dispose();
        this.stop.Dispose();
        this.sink()?.AudioStopped();
    }
}
