using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Logging;

namespace Notcho.AirPlay;

/// <summary>
/// AirPlay's NTP-style timing: every few seconds we ask the device the time (to the timing port it gave in SETUP)
/// and work out how far its clock is from ours. Devices expect to be asked; the offset lines up their
/// timestamps with ours.
/// </summary>
public sealed class TimingClient : IAsyncDisposable
{
    static readonly DateTime NtpEpoch = new(1900, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    static readonly TimeSpan Interval = TimeSpan.FromSeconds(3);

    readonly UdpClient socket;
    readonly IPEndPoint device;
    readonly ILogger logger;
    readonly CancellationTokenSource stop = new();
    readonly Task asking;
    readonly Task answering;

    public TimingClient(IPAddress deviceAddress, int devicePort, ILogger logger)
    {
        this.logger = logger;
        this.device = new IPEndPoint(deviceAddress, devicePort);
        this.socket = new UdpClient(AddressFamily.InterNetworkV6);
        this.socket.Client.DualMode = true;
        this.socket.Client.Bind(new IPEndPoint(IPAddress.IPv6Any, 0));
        this.Port = ((IPEndPoint)this.socket.Client.LocalEndPoint!).Port;
        this.asking = this.AskAsync(this.stop.Token);
        this.answering = this.ListenAsync(this.stop.Token);
    }

    /// <summary>Our timing port, for SETUP's reply.</summary>
    public int Port { get; }

    /// <summary>The device's clock minus ours, in seconds; null until it has answered.</summary>
    public double? Offset { get; private set; }

    /// <summary>Now, as an NTP timestamp (seconds since 1900, 32.32 fixed point).</summary>
    internal static ulong Now()
    {
        var seconds = (DateTime.UtcNow - NtpEpoch).TotalSeconds;
        var whole = Math.Floor(seconds);
        return ((ulong)whole << 32) | (ulong)((seconds - whole) * 4294967296.0);
    }

    internal static double Seconds(ulong ntp) => (ntp >> 32) + (ntp & 0xFFFFFFFF) / 4294967296.0;

    async Task AskAsync(CancellationToken ct)
    {
        var request = new byte[32];
        request[0] = 0x80;
        request[1] = 0xD2;
        request[3] = 0x07;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                BinaryPrimitives.WriteUInt64BigEndian(request.AsSpan(24), Now());
                await this.socket.SendAsync(request, this.device, ct);
                await Task.Delay(Interval, ct);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
        {
            // Stopped.
        }
        catch (SocketException ex)
        {
            this.logger.LogWarning(ex, "AirPlay: couldn't ask the device the time");
        }
    }

    async Task ListenAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var result = await this.socket.ReceiveAsync(ct);
                var reply = result.Buffer;
                if (reply.Length >= 32 && (reply[1] & 0x7F) == 0x53)
                {
                    // Our send time echoed (t1), the device's receive (t2) and send (t3) times, and now (t4).
                    var t4 = Seconds(Now());
                    var t1 = Seconds(BinaryPrimitives.ReadUInt64BigEndian(reply.AsSpan(8)));
                    var t2 = Seconds(BinaryPrimitives.ReadUInt64BigEndian(reply.AsSpan(16)));
                    var t3 = Seconds(BinaryPrimitives.ReadUInt64BigEndian(reply.AsSpan(24)));
                    this.Offset = ((t2 - t1) + (t3 - t4)) / 2;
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
        this.socket.Dispose();
        await Task.WhenAll(this.asking, this.answering);
        this.stop.Dispose();
    }
}
