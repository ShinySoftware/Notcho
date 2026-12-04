using System.Buffers.Binary;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.Security;

namespace Notcho.AirPlay.Tests;

/// <summary>
/// The device's side of screen mirroring, as an iPhone does it with legacy pairing: <c>/info</c>, pairing, the two
/// FairPlay setups, SETUP for the session and the streams, then the mirror stream's codec packet and encrypted
/// pictures, and audio packets. Its own stream key comes from the same FairPlay helper the receiver uses.
/// </summary>
sealed class FakeSender : IAsyncDisposable
{
    readonly TcpClient control = new();
    readonly string host;
    readonly IFairPlay fairPlay;
    int sequence;
    NetworkStream? stream;
    TcpClient? mirror;
    AesCtr? mirrorCipher;
    UdpClient? audio;
    int audioPort;
    byte[]? sessionKey;
    byte[]? sessionIv;
    ushort audioSequence;
    uint audioTimestamp;

    public FakeSender(string host, IFairPlay fairPlay)
    {
        this.host = host;
        this.fairPlay = fairPlay;
    }

    public string Name { get; init; } = "Test iPhone";

    /// <summary>Samples per audio frame, as SETUP declares it: 480 for AirPlay's AAC-ELD.</summary>
    public int SamplesPerFrame { get; init; } = 480;

    /// <summary>
    /// When set, the device pairs with the connection code first, as a real one does when it's asked for: the
    /// code it "types" is what this gives once the receiver has shown one.
    /// </summary>
    public Func<string?>? Code { get; init; }

    /// <summary>The device's Ed25519 key, the same for every connection it makes (as a real device's is).</summary>
    public Ed25519PrivateKeyParameters Signing { get; init; } = new(new SecureRandom());

    /// <summary>Connects the control channel alone.</summary>
    public async Task OpenAsync(int port)
    {
        await this.control.ConnectAsync(this.host, port);
        this.stream = this.control.GetStream();
    }

    public async Task ConnectAsync(int port, bool withAudio = true)
    {
        await this.OpenAsync(port);

        var info = await this.RequestAsync("GET", "/info");
        Assert.Equal(200, info.Status);

        // Pairing, with keys of our own: with the code, or the plain swap.
        var random = new SecureRandom();
        var signing = this.Signing;
        var signingPublic = signing.GeneratePublicKey().GetEncoded();
        var receiverSigning = this.Code != null
            ? await this.PairWithCodeAsync(signingPublic, this.Code)
            : (await this.RequestAsync("POST", "/pair-setup", signingPublic)).Body;

        var ephemeral = new X25519PrivateKeyParameters(random);
        var ephemeralPublic = ephemeral.GeneratePublicKey().GetEncoded();
        var verify = (await this.RequestAsync("POST", "/pair-verify", [1, 0, 0, 0, .. ephemeralPublic, .. signingPublic])).Body;
        var receiverEphemeral = verify[..32];
        var secret = new byte[32];
        ephemeral.GenerateSecret(new X25519PublicKeyParameters(receiverEphemeral), secret, 0);

        using var ctr = new AesCtr(PairingSession.Derive("Pair-Verify-AES-Key", secret), PairingSession.Derive("Pair-Verify-AES-IV", secret));
        var theirs = verify[32..];
        ctr.Transform(theirs);
        var verifier = new Ed25519Signer();
        verifier.Init(false, new Ed25519PublicKeyParameters(receiverSigning));
        byte[] signed = [.. receiverEphemeral, .. ephemeralPublic];
        verifier.BlockUpdate(signed, 0, signed.Length);
        Assert.True(verifier.VerifySignature(theirs), "The receiver's pair-verify signature didn't check out.");

        var signer = new Ed25519Signer();
        signer.Init(true, signing);
        byte[] mine = [.. ephemeralPublic, .. receiverEphemeral];
        signer.BlockUpdate(mine, 0, mine.Length);
        var signature = signer.GenerateSignature();
        ctr.Transform(signature);
        Assert.Equal(200, (await this.RequestAsync("POST", "/pair-verify", [0, 0, 0, 0, .. signature])).Status);

        // FairPlay: the mode-0 setup, then a handshake whose last 20 bytes come back.
        byte[] setup = [0x46, 0x50, 0x4C, 0x59, 0x03, 0x01, 0x01, 0, 0, 0, 0, 0x04, 0x02, 0x00, 0x00, 0xBB];
        Assert.Equal(142, (await this.RequestAsync("POST", "/fp-setup", setup)).Body.Length);
        // Byte 12 is the mode, the same as the setup's.
        byte[] handshake = [0x46, 0x50, 0x4C, 0x59, 0x03, 0x01, 0x03, 0, 0, 0, 0, 0x98, 0x00, .. RandomNumberGenerator.GetBytes(151)];
        var handshakeReply = (await this.RequestAsync("POST", "/fp-setup", handshake)).Body;
        Assert.Equal(handshake[144..], handshakeReply[12..]);

        // The session: whatever key the ekey unwraps to, worked out the receiver's way.
        var ekey = RandomNumberGenerator.GetBytes(72);
        this.sessionIv = RandomNumberGenerator.GetBytes(16);
        this.sessionKey = StreamKeys.Session(await this.fairPlay.DecryptAsync(handshake, ekey), secret);
        var session = await this.SetupAsync(new Dictionary<string, object>
        {
            ["ekey"] = ekey,
            ["eiv"] = this.sessionIv,
            ["deviceID"] = "AA:BB:CC:DD:EE:FF",
            ["name"] = this.Name,
            ["model"] = "iPhone16,1",
            ["timingProtocol"] = "NTP",
            ["timingPort"] = 7010,
            ["isScreenMirroringSession"] = true
        });
        Assert.True(session.ContainsKey("eventPort"));

        const long connectionId = 0x7766554433221100;
        var streams = new List<object> { new Dictionary<string, object> { ["type"] = 110, ["streamConnectionID"] = connectionId } };
        if (withAudio)
            streams.Add(new Dictionary<string, object> { ["type"] = 96, ["ct"] = 8, ["spf"] = this.SamplesPerFrame, ["controlPort"] = 7011 });
        var reply = await this.SetupAsync(new Dictionary<string, object> { ["streams"] = streams });
        var replies = ((List<object>)reply["streams"]).Cast<Dictionary<string, object>>().ToList();

        var dataPort = (int)(long)replies.First(r => (long)r["type"] == 110)["dataPort"];
        var (key, iv) = StreamKeys.Mirror(this.sessionKey, connectionId);
        this.mirrorCipher = new AesCtr(key, iv);
        this.mirror = new TcpClient();
        await this.mirror.ConnectAsync(this.host, dataPort);

        if (withAudio)
        {
            this.audioPort = (int)(long)replies.First(r => (long)r["type"] == 96)["dataPort"];
            this.audio = new UdpClient(this.host, this.audioPort);
        }

        Assert.Equal(200, (await this.RequestAsync("RECORD", "rtsp://receiver/1")).Status);
    }

    /// <summary>
    /// PIN pairing, the device's side, as iOS does it: <c>/pair-pin-start</c> on a connection of its own, which it
    /// hangs up straight after (the person is asked for the code meanwhile); then, on this one, SRP-6a with the
    /// code shown, then our key swapped for the receiver's under AES-GCM. The receiver's key back.
    /// </summary>
    public async Task<byte[]> PairWithCodeAsync(byte[] signingPublic, Func<string?> code)
    {
        await using (var asking = new FakeSender(this.host, this.fairPlay))
        {
            await asking.OpenAsync(((System.Net.IPEndPoint)this.control.Client.RemoteEndPoint!).Port);
            Assert.Equal(200, (await asking.RequestAsync("POST", "/pair-pin-start")).Status);
        }
        // Long enough for the receiver to see the hang-up, as it would while the person types.
        await Task.Delay(200);
        var client = new SrpClient("AA:BB:CC:DD:EE:FF", code() ?? throw new InvalidOperationException("No code was shown."));

        var start = await this.PlistAsync("/pair-setup-pin", new Dictionary<string, object> { ["method"] = "pin", ["user"] = client.User });
        var (a, proof) = client.Prove((byte[])start["salt"], (byte[])start["pk"]);
        var (status, body, _) = await this.RequestAsync("POST", "/pair-setup-pin", BinaryPlist.Write(new Dictionary<string, object> { ["pk"] = a, ["proof"] = proof }), "application/x-apple-binary-plist");
        if (status != 200)
            throw new UnauthorizedAccessException($"The code was refused ({status}).");
        Assert.True(client.Check((byte[])((Dictionary<string, object>)BinaryPlist.Read(body))["proof"]), "The receiver's SRP proof didn't check out.");

        var (key, iv) = PinPairing.ExchangeKey(client.SessionKey!);
        iv[15]++;
        var sealedKey = PinPairing.Gcm(true, key, iv, signingPublic);
        var keys = await this.PlistAsync("/pair-setup-pin", new Dictionary<string, object> { ["epk"] = sealedKey[..^16], ["authTag"] = sealedKey[^16..] });
        iv[15]++;
        return PinPairing.Gcm(false, key, iv, [.. (byte[])keys["epk"], .. (byte[])keys["authTag"]]);
    }

    async Task<Dictionary<string, object>> PlistAsync(string uri, Dictionary<string, object> plist)
    {
        var response = await this.RequestAsync("POST", uri, BinaryPlist.Write(plist), "application/x-apple-binary-plist");
        Assert.Equal(200, response.Status);
        return (Dictionary<string, object>)BinaryPlist.Read(response.Body);
    }

    /// <summary>
    /// Sound alone, as a Mac does it when Notcho is picked as a speaker: ANNOUNCE with Apple Lossless in the
    /// clear, SETUP with a Transport header, RECORD. Packets then go to the data port SETUP gave back.
    /// </summary>
    public async Task StartSpeakerAsync(int port)
    {
        await this.OpenAsync(port);
        Assert.Equal(200, (await this.RequestAsync("OPTIONS", "*")).Status);
        const string sdp = "v=0\r\no=iTunes 62786209 0 IN IP4 127.0.0.1\r\ns=iTunes\r\nc=IN IP4 127.0.0.1\r\nt=0 0\r\nm=audio 0 RTP/AVP 96\r\na=rtpmap:96 AppleLossless\r\na=fmtp:96 352 0 16 40 10 14 2 255 0 0 44100\r\n";
        Assert.Equal(200, (await this.RequestAsync("ANNOUNCE", "rtsp://127.0.0.1/62786209", Encoding.ASCII.GetBytes(sdp), "application/sdp")).Status);

        var setup = await this.RequestAsync("SETUP", "rtsp://127.0.0.1/62786209", null, null, new() { ["Transport"] = "RTP/AVP/UDP;unicast;interleaved=0-1;mode=record;control_port=6001;timing_port=6002" });
        Assert.Equal(200, setup.Status);
        this.audioPort = AirPlayConnection.TransportValue(setup.Headers["Transport"], "server_port");
        Assert.True(this.audioPort > 0);
        this.audio = new UdpClient(this.host, this.audioPort);
        Assert.Equal(200, (await this.RequestAsync("RECORD", "rtsp://127.0.0.1/62786209")).Status);
    }

    /// <summary>A sound packet in the clear, as a speaker gets it.</summary>
    public async Task SendClearAudioAsync(byte[] frame)
    {
        var packet = new byte[12 + frame.Length];
        packet[0] = 0x80;
        packet[1] = 0x60;
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(2), ++this.audioSequence);
        BinaryPrimitives.WriteUInt32BigEndian(packet.AsSpan(4), this.audioTimestamp += 352);
        frame.CopyTo(packet, 12);
        await this.audio!.SendAsync(packet);
    }

    /// <summary>The codec packet: an avcC record of the SPS and PPS, the picture's size in the header.</summary>
    public async Task SendFormatAsync(byte[] sps, byte[] pps, int width, int height)
    {
        byte[] avcc = [1, sps[1], sps[2], sps[3], 0xFF, 0xE1, (byte)(sps.Length >> 8), (byte)sps.Length, .. sps, 1, (byte)(pps.Length >> 8), (byte)pps.Length, .. pps];
        var header = new byte[128];
        BinaryPrimitives.WriteInt32LittleEndian(header, avcc.Length);
        header[4] = 1;
        header[6] = 0x16;
        header[7] = 0x01;
        BinaryPrimitives.WriteSingleLittleEndian(header.AsSpan(56), width);
        BinaryPrimitives.WriteSingleLittleEndian(header.AsSpan(60), height);
        await this.mirror!.GetStream().WriteAsync((byte[])[.. header, .. avcc]);
    }

    /// <summary>A picture: NAL units with 4-byte lengths, encrypted with the stream's AES-CTR, timestamped.</summary>
    public async Task SendFrameAsync(byte[] avcc, double seconds)
    {
        var payload = avcc.ToArray();
        this.mirrorCipher!.Transform(payload);
        var header = new byte[128];
        BinaryPrimitives.WriteInt32LittleEndian(header, payload.Length);
        var whole = Math.Floor(seconds);
        BinaryPrimitives.WriteUInt64LittleEndian(header.AsSpan(8), ((ulong)whole << 32) | (ulong)((seconds - whole) * 4294967296.0));
        await this.mirror!.GetStream().WriteAsync((byte[])[.. header, .. payload]);
    }

    /// <summary>An audio frame as RTP: AES-CBC with the session key and IV, the last part-block in the clear.</summary>
    public async Task SendAudioAsync(byte[] frame)
    {
        var payload = frame.ToArray();
        var whole = payload.Length / 16 * 16;
        using var aes = Aes.Create();
        aes.Key = this.sessionKey!;
        aes.EncryptCbc(payload.AsSpan(0, whole), this.sessionIv!, payload.AsSpan(0, whole), PaddingMode.None);

        var packet = new byte[12 + payload.Length];
        packet[0] = 0x80;
        packet[1] = 0x60;
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(2), ++this.audioSequence);
        BinaryPrimitives.WriteUInt32BigEndian(packet.AsSpan(4), this.audioTimestamp += (uint)this.SamplesPerFrame);
        payload.CopyTo(packet, 12);
        await this.audio!.SendAsync(packet);
    }

    public async Task TeardownAsync() => await this.RequestAsync("TEARDOWN", "rtsp://receiver/1", BinaryPlist.Write(new Dictionary<string, object>()), "application/x-apple-binary-plist");

    async Task<Dictionary<string, object>> SetupAsync(Dictionary<string, object> plist)
    {
        var response = await this.RequestAsync("SETUP", "rtsp://receiver/1", BinaryPlist.Write(plist), "application/x-apple-binary-plist");
        Assert.Equal(200, response.Status);
        return (Dictionary<string, object>)BinaryPlist.Read(response.Body);
    }

    public async Task<(int Status, byte[] Body, Dictionary<string, string> Headers)> RequestAsync(string method, string uri, byte[]? body = null, string? contentType = "application/octet-stream", Dictionary<string, string>? headers = null)
    {
        body ??= [];
        var extra = string.Concat((headers ?? []).Select(h => $"{h.Key}: {h.Value}\r\n"));
        var type = contentType != null ? $"Content-Type: {contentType}\r\n" : "";
        var head = $"{method} {uri} RTSP/1.0\r\nCSeq: {++this.sequence}\r\nUser-Agent: AirPlay/890.79.5\r\n{extra}{type}Content-Length: {body.Length}\r\n\r\n";
        await this.stream!.WriteAsync((byte[])[.. Encoding.ASCII.GetBytes(head), .. body]);

        var lines = new StringBuilder();
        var one = new byte[1];
        while (!lines.ToString().EndsWith("\r\n\r\n"))
        {
            await this.stream.ReadExactlyAsync(one);
            lines.Append((char)one[0]);
        }
        var text = lines.ToString();
        var status = int.Parse(text.Split(' ')[1]);
        var length = text.Split("\r\n").Where(l => l.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)).Select(l => int.Parse(l[15..].Trim())).FirstOrDefault();
        var reply = new byte[length];
        await this.stream.ReadExactlyAsync(reply);
        var replyHeaders = text.Split("\r\n").Skip(1).Where(l => l.Contains(':')).ToDictionary(l => l[..l.IndexOf(':')].Trim(), l => l[(l.IndexOf(':') + 1)..].Trim(), StringComparer.OrdinalIgnoreCase);
        return (status, reply, replyHeaders);
    }

    public ValueTask DisposeAsync()
    {
        this.mirror?.Dispose();
        this.audio?.Dispose();
        this.mirrorCipher?.Dispose();
        this.control.Dispose();
        return ValueTask.CompletedTask;
    }

    /// <summary>The receiver has hung up on this device.</summary>
    public bool IsClosedByReceiver()
    {
        try
        {
            return this.control.Client.Poll(0, SelectMode.SelectRead) && this.control.Client.Available == 0;
        }
        catch (ObjectDisposedException)
        {
            return true;
        }
    }

    // ---------------------------------------------------------------------------------------------
    // H.264 from an Annex B file, the way the device sends it
    // ---------------------------------------------------------------------------------------------

    /// <summary>The NAL units of an Annex B stream (split at 00 00 01 / 00 00 00 01).</summary>
    public static List<byte[]> NalUnits(byte[] annexB)
    {
        var starts = new List<(int Start, int Code)>();
        for (var i = 0; i + 3 <= annexB.Length; i++)
        {
            if (annexB[i] == 0 && annexB[i + 1] == 0 && annexB[i + 2] == 1)
            {
                var code = i > 0 && annexB[i - 1] == 0 ? 4 : 3;
                starts.Add((i + 3, code));
                i += 2;
            }
        }
        var units = new List<byte[]>();
        for (var n = 0; n < starts.Count; n++)
        {
            var end = n + 1 < starts.Count ? starts[n + 1].Start - starts[n + 1].Code : annexB.Length;
            units.Add(annexB[starts[n].Start..end]);
        }
        return units;
    }

    /// <summary>Pictures as the device sends them: each slice with the SEI before it, lengths in front.</summary>
    public static (byte[] Sps, byte[] Pps, List<byte[]> Frames) Pictures(byte[] annexB)
    {
        byte[]? sps = null, pps = null;
        var frames = new List<byte[]>();
        var current = new List<byte>();
        foreach (var unit in NalUnits(annexB))
        {
            var type = unit[0] & 0x1F;
            if (type == 7)
            {
                sps ??= unit;
            }
            else if (type == 8)
            {
                pps ??= unit;
            }
            else if (type != 9)
            {
                var length = new byte[4];
                BinaryPrimitives.WriteInt32BigEndian(length, unit.Length);
                current.AddRange(length);
                current.AddRange(unit);
                if (type is 1 or 5)
                {
                    frames.Add(current.ToArray());
                    current.Clear();
                }
            }
        }
        return (sps!, pps!, frames);
    }
}
