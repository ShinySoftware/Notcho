using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.Logging;

namespace Notcho.AirPlay;

/// <summary>
/// One device's control channel, answered request by request until it hangs up: <c>/info</c>, pairing,
/// FairPlay, then SETUP for the session (keys and timing) and for each stream (the mirrored screen, its sound),
/// volume, and TEARDOWN. The streams run on ports of their own and go to <see cref="Sink"/>.
/// </summary>
public sealed class AirPlayConnection : IAsyncDisposable
{
    const int MirrorStreamType = 110;
    const int AudioStreamType = 96;

    readonly TcpClient client;
    readonly AirPlayIdentity identity;
    readonly AirPlayOptions options;
    readonly IFairPlay fairPlay;
    readonly CodeGate codes;
    readonly string name;
    readonly ILogger logger;
    readonly PairingSession pairing;
    readonly CancellationTokenSource closing = new();
    byte[]? fairPlayHandshake;
    byte[]? sessionKey;
    byte[]? sessionIv;
    bool authorized;
    TimingClient? timing;
    MirrorStream? mirror;
    AudioStream? audio;
    int disposed;

    internal AirPlayConnection(TcpClient client, AirPlayIdentity identity, AirPlayOptions options, IFairPlay fairPlay, CodeGate codes, string name, ILogger logger)
    {
        this.client = client;
        this.identity = identity;
        this.options = options;
        this.fairPlay = fairPlay;
        this.codes = codes;
        this.name = name;
        this.logger = logger;
        this.pairing = new PairingSession(identity);
        this.authorized = !options.RequireCode;
        this.Remote = client.Client.RemoteEndPoint as IPEndPoint;
    }

    public IPEndPoint? Remote { get; }

    /// <summary>The device's name ("Allan's iPhone"), once it has said it in SETUP; null before.</summary>
    public string? DeviceName { get; private set; }

    /// <summary>The device's model ("iPhone16,1"), once it has said it.</summary>
    public string? DeviceModel { get; private set; }

    /// <summary>Where the streams go. Set it when the device connects, before it starts sending.</summary>
    public IMirrorSink? Sink { get; set; }

    /// <summary>The screen is being mirrored.</summary>
    public bool IsMirroring => this.mirror != null;

    /// <summary>Hangs up on the device.</summary>
    public void Disconnect() => this.closing.Cancel();

    internal async Task RunAsync(CancellationToken ct)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, this.closing.Token);
        var stream = this.client.GetStream();
        this.logger.LogInformation("AirPlay: {Remote} connected", this.Remote);
        try
        {
            while (!linked.IsCancellationRequested)
            {
                var request = await RtspRequest.ReadAsync(stream, linked.Token);
                if (request == null)
                    break;

                var response = await this.HandleAsync(request, linked.Token);
                await stream.WriteAsync(response.Serialize(request), linked.Token);
            }
        }
        catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException)
        {
            // The device went away, or the receiver stopped.
        }
        catch (Exception ex)
        {
            this.logger.LogError(ex, "AirPlay: {Remote}'s connection failed", this.Remote);
        }
        this.logger.LogInformation("AirPlay: {Remote} disconnected", this.Remote);
    }

    async Task<RtspResponse> HandleAsync(RtspRequest request, CancellationToken ct)
    {
        // Feedback comes every two seconds: not worth a line each time.
        var quiet = request.Uri == "/feedback";
        if (!quiet)
            this.logger.LogInformation("AirPlay: {Remote} {Request}", this.Remote, request);
        try
        {
            var response = (request.Method, request.Uri) switch
            {
                ("GET", "/info") => this.Info(request),
                ("POST", "/pair-setup") => RtspResponse.Data(this.pairing.Setup(request.Body)),
                ("POST", "/pair-verify") => RtspResponse.Data(this.pairing.Verify(request.Body)),
                ("POST", "/fp-setup") => await this.FairPlaySetupAsync(request, ct),
                ("OPTIONS", _) => Options(),
                ("SETUP", _) => await this.SetupAsync(request, ct),
                ("RECORD", _) => Record(),
                ("GET_PARAMETER", _) => GetParameter(request),
                ("SET_PARAMETER", _) => this.SetParameter(request),
                ("FLUSH", _) => RtspResponse.Ok(),
                ("TEARDOWN", _) => await this.TeardownAsync(request),
                ("POST", "/feedback") => RtspResponse.Ok(),
                ("POST", "/audioMode") => RtspResponse.Ok(),
                _ => this.Unknown(request)
            };
            if (!quiet)
                this.logger.LogInformation("AirPlay: {Remote} {Method} {Uri} -> {Status} ({Bytes} bytes)", this.Remote, request.Method, request.Uri, response.Status, response.Body.Length);
            return response;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            this.logger.LogWarning(ex, "AirPlay: {Remote} {Method} {Uri} failed", this.Remote, request.Method, request.Uri);
            return RtspResponse.Error(400, "Bad Request");
        }
    }

    RtspResponse Info(RtspRequest request)
    {
        var qualifier = request.Plist() is { } asked && asked.TryGetValue("qualifier", out var q) && q is List<object> { Count: > 0 } list ? list[0] as string : null;
        return RtspResponse.Plist(AirPlayRecords.Info(this.identity, this.name, this.options, qualifier));
    }

    static RtspResponse Options()
    {
        var response = RtspResponse.Ok();
        response.Headers["Public"] = "SETUP, RECORD, PAUSE, FLUSH, TEARDOWN, OPTIONS, GET_PARAMETER, SET_PARAMETER, POST, GET";
        return response;
    }

    /// <summary>
    /// The first <c>/fp-setup</c> (16 bytes) gets a canned reply; the second (164 bytes) is kept, as it's what the
    /// stream key is unwrapped with, and gets the last 20 bytes back behind a header.
    /// </summary>
    async Task<RtspResponse> FairPlaySetupAsync(RtspRequest request, CancellationToken ct)
    {
        if (request.Body.Length > 4 && request.Body[4] != 0x03)
        {
            this.logger.LogWarning("AirPlay: the device asked for FairPlay version {Version}, which isn't supported", request.Body[4]);
            return RtspResponse.Error(421, "Misdirected Request");
        }

        switch (request.Body.Length)
        {
            case 16:
                return RtspResponse.Data(await this.fairPlay.SetupAsync(request.Body, ct));
            case 164:
                this.fairPlayHandshake = request.Body;
                return RtspResponse.Data(await this.fairPlay.HandshakeAsync(request.Body, ct));
            default:
                return RtspResponse.Error(400, "Bad Request");
        }
    }

    async Task<RtspResponse> SetupAsync(RtspRequest request, CancellationToken ct)
    {
        var plist = request.Plist() ?? [];
        var reply = new Dictionary<string, object>();

        if (plist.TryGetValue("ekey", out var ekey) && ekey is byte[] wrapped && plist.TryGetValue("eiv", out var eiv) && eiv is byte[] iv)
        {
            if (!this.authorized && this.codes.Check(request) is { } refusal)
                return refusal;
            this.authorized = true;

            this.DeviceName = plist.TryGetValue("name", out var n) ? n as string : null;
            this.DeviceModel = plist.TryGetValue("model", out var m) ? m as string : null;
            this.logger.LogInformation("AirPlay: session from {Name} ({Model}): {Plist}", this.DeviceName, this.DeviceModel, Describe(plist));
            this.Sink?.Identified(this.DeviceName ?? "", this.DeviceModel ?? "");

            if (this.fairPlayHandshake == null)
                throw new InvalidOperationException("SETUP came before FairPlay was set up.");
            var key = await this.fairPlay.DecryptAsync(this.fairPlayHandshake, wrapped, ct);
            this.sessionKey = StreamKeys.Session(key, this.pairing.SharedSecret);
            this.logger.LogInformation("AirPlay: session keyed (paired: {Paired}, key {Key})", this.pairing.SharedSecret != null, Fingerprint(this.sessionKey));
            this.sessionIv = iv;

            if (plist.TryGetValue("timingPort", out var tp) && tp is long timingPort && timingPort > 0 && this.Remote != null)
            {
                if (this.timing != null)
                    await this.timing.DisposeAsync();
                this.timing = new TimingClient(this.Remote.Address, (int)timingPort, this.logger);
                reply["timingPort"] = this.timing.Port;
            }
            reply["eventPort"] = 0;
        }

        if (plist.TryGetValue("streams", out var s) && s is List<object> streams)
        {
            var replies = new List<object>();
            foreach (var stream in streams.OfType<Dictionary<string, object>>())
                replies.Add(await this.SetupStreamAsync(stream));
            reply["streams"] = replies;
        }
        return RtspResponse.Plist(reply);
    }

    async Task<Dictionary<string, object>> SetupStreamAsync(Dictionary<string, object> stream)
    {
        if (this.sessionKey == null || this.sessionIv == null)
            throw new InvalidOperationException("A stream was set up before the session.");

        var type = stream.TryGetValue("type", out var t) && t is long value ? (int)value : 0;
        this.logger.LogInformation("AirPlay: stream {Type}: {Plist}", type, Describe(stream));
        switch (type)
        {
            case MirrorStreamType:
                {
                    var id = stream.TryGetValue("streamConnectionID", out var c) && c is long connection ? unchecked((ulong)connection) : 0;
                    var (key, iv) = StreamKeys.Mirror(this.sessionKey, id);
                    if (this.mirror != null)
                        await this.mirror.DisposeAsync();
                    this.mirror = new MirrorStream(key, iv, () => this.Sink, this.logger);
                    return new Dictionary<string, object> { ["type"] = MirrorStreamType, ["dataPort"] = this.mirror.Port };
                }
            case AudioStreamType:
                {
                    var ct = stream.TryGetValue("ct", out var codec) && codec is long ctValue ? (int)ctValue : 8;
                    var spf = stream.TryGetValue("spf", out var frames) && frames is long spfValue ? (int)spfValue : 480;
                    var format = new AudioFormat(ct switch { 2 => AudioCodec.Alac, 4 => AudioCodec.Aac, _ => AudioCodec.AacEld }, 44100, 2, spf);
                    this.Sink?.AudioFormatChanged(format);
                    if (this.audio != null)
                        await this.audio.DisposeAsync();
                    this.audio = new AudioStream(this.sessionKey, this.sessionIv, () => this.Sink, this.logger);
                    return new Dictionary<string, object> { ["type"] = AudioStreamType, ["dataPort"] = this.audio.DataPort, ["controlPort"] = this.audio.ControlPort };
                }
            default:
                this.logger.LogWarning("AirPlay: stream type {Type} isn't supported", type);
                return new Dictionary<string, object> { ["type"] = type };
        }
    }

    static RtspResponse Record()
    {
        var response = RtspResponse.Ok();
        response.Headers["Audio-Latency"] = "0";
        response.Headers["Audio-Jack-Status"] = "connected; type=analog";
        return response;
    }

    /// <summary>The device asking our volume: always full, as it's the device's own volume that's applied.</summary>
    static RtspResponse GetParameter(RtspRequest request)
        => Encoding.ASCII.GetString(request.Body).Contains("volume")
            ? RtspResponse.Data(Encoding.ASCII.GetBytes("volume: 0.000000\r\n"), "text/parameters")
            : RtspResponse.Ok();

    /// <summary>"volume: -15.000000" as text; now-playing details (artwork, progress) are ignored.</summary>
    RtspResponse SetParameter(RtspRequest request)
    {
        if (request.Header("Content-Type") == "text/parameters")
        {
            var text = Encoding.ASCII.GetString(request.Body);
            var line = text.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.StartsWith("volume:", StringComparison.OrdinalIgnoreCase));
            if (line != null && double.TryParse(line["volume:".Length..], NumberStyles.Float, CultureInfo.InvariantCulture, out var volume))
                this.Sink?.VolumeChanged(volume);
        }
        return RtspResponse.Ok();
    }

    /// <summary>Stops the streams named (110, 96), or everything when none is: the device has stopped.</summary>
    async Task<RtspResponse> TeardownAsync(RtspRequest request)
    {
        var types = request.Plist() is { } plist && plist.TryGetValue("streams", out var s) && s is List<object> streams
            ? streams.OfType<Dictionary<string, object>>().Select(d => d.TryGetValue("type", out var t) && t is long v ? (int)v : 0).ToList()
            : [];
        var all = types.Count == 0;
        if ((all || types.Contains(MirrorStreamType)) && this.mirror != null)
        {
            await this.mirror.DisposeAsync();
            this.mirror = null;
        }
        if ((all || types.Contains(AudioStreamType)) && this.audio != null)
        {
            await this.audio.DisposeAsync();
            this.audio = null;
        }

        var response = RtspResponse.Ok();
        if (all)
            response.Headers["Connection"] = "close";
        return response;
    }

    /// <summary>What isn't spoken here: logged with its body, and refused.</summary>
    RtspResponse Unknown(RtspRequest request)
    {
        var body = request.Plist() is { } plist ? Describe(plist) : request.Body.Length > 0 ? Convert.ToHexString(request.Body.AsSpan(0, Math.Min(request.Body.Length, 256))) : "";
        this.logger.LogWarning("AirPlay: not handled: {Method} {Uri} {Headers} {Body}", request.Method, request.Uri, string.Join(", ", request.Headers.Select(h => $"{h.Key}={h.Value}")), body);
        return RtspResponse.Error(501, "Not Implemented");
    }

    /// <summary>The first bytes of a key's SHA-256, to tell keys apart in the log without writing them down.</summary>
    internal static string Fingerprint(byte[] key) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(key).AsSpan(0, 4));

    /// <summary>A plist as text, for the log: data shown as its length.</summary>
    internal static string Describe(object? value) => value switch
    {
        Dictionary<string, object> dict => "{" + string.Join(", ", dict.Select(kv => $"{kv.Key}: {Describe(kv.Value)}")) + "}",
        List<object> list => "[" + string.Join(", ", list.Select(Describe)) + "]",
        byte[] data => $"<{data.Length} bytes>",
        string text => $"\"{text}\"",
        null => "null",
        _ => value.ToString() ?? ""
    };

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref this.disposed, 1) == 1)
            return;
        this.closing.Cancel();
        if (this.mirror != null)
            await this.mirror.DisposeAsync();
        if (this.audio != null)
            await this.audio.DisposeAsync();
        if (this.timing != null)
            await this.timing.DisposeAsync();
        this.mirror = null;
        this.audio = null;
        this.timing = null;
        this.client.Dispose();
    }
}
