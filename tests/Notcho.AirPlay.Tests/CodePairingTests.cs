using Microsoft.Extensions.Logging.Abstractions;
using Org.BouncyCastle.Crypto.Agreement.Srp;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Math;
using Org.BouncyCastle.Security;

namespace Notcho.AirPlay.Tests;

/// <summary>Pairing with the connection code (SRP-6a, then an AES-GCM key swap), and the code itself.</summary>
public class CodePairingTests
{
    static BigInteger Hex(string text) => new(text.Replace(" ", "").Replace("\n", ""), 16);

    /// <summary>RFC 5054 appendix B: each SRP step, with its 1024-bit group, checked against the RFC's numbers.</summary>
    [Fact]
    public void SrpMatchesRfc5054()
    {
        var group = Srp6StandardGroups.rfc5054_1024;
        var salt = Hex("BEB25379 D1A8581E B5A72767 3A2441EE").ToByteArrayUnsigned();
        var b = Hex("E487CB59 D31AC550 471E81F0 0F6928E0 1DDA08E9 74A004F4 9E61F5D1 05284D20");
        var a = Hex("""
            61D5E490 F6F1B795 47B0704C 436F523D D0E560F0 C64115BB 72557EC4
            4352E890 3211C046 92272D8B 2D1A5358 A2CF1B6E 0BFCF99F 921530EC
            8E393561 79EAE45E 42BA92AE ACED8251 71E1E8B9 AF6D9C03 E1327F44
            BE087EF0 6530E69F 66615261 EEF54073 CA11CF58 58F0EDFD FE15EFEA
            B349EF5D 76988A36 72FAC47B 0769447B
            """);

        Assert.Equal(Hex("7556AA04 5AEF2CDD 07ABAF0F 665C3E81 8913186F"), PinPairing.K(group));
        var x = PinPairing.X(salt, "alice"u8.ToArray(), "password123"u8.ToArray());
        Assert.Equal(Hex("94B7555A ABE9127C C58CCF49 93DB6CF8 4D16C124"), x);
        var v = group.G.ModPow(x, group.N);
        Assert.Equal(Hex("""
            7E273DE8 696FFC4F 4E337D05 B4B375BE B0DDE156 9E8FA00A 9886D812
            9BADA1F1 822223CA 1A605B53 0E379BA4 729FDC59 F105B478 7E5186F5
            C671085A 1447B52A 48CF1970 B4FB6F84 00BBF4CE BFBB1681 52E08AB5
            EA53D15C 1AFF87B2 B9DA6E04 E058AD51 CC72BFC9 033B564E 26480D78
            E955A5E2 9E7AB245 DB2BE315 E2099AFB
            """), v);
        var serverPublic = PinPairing.ServerPublic(group, v, b);
        Assert.Equal(Hex("""
            BD0C6151 2C692C0C B6D041FA 01BB152D 4916A1E7 7AF46AE1 05393011
            BAF38964 DC46A067 0DD125B9 5A981652 236F99D9 B681CBF8 7837EC99
            6C6DA044 53728610 D0C6DDB5 8B318885 D7D82C7F 8DEB75CE 7BD4FBAA
            37089E6F 9C6059F3 88838E7A 00030B33 1EB76840 910440B1 B27AAEAE
            EB4012B7 D7665238 A8E3FB00 4B117B58
            """), serverPublic);
        var u = PinPairing.U(group, a, serverPublic);
        Assert.Equal(Hex("CE38B959 3487DA98 554ED47D 70A7AE5F 462EF019"), u);
        Assert.Equal(Hex("""
            B0DC82BA BCF30674 AE450C02 87745E79 90A3381F 63B387AA F271A10D
            233861E3 59B48220 F7C4693C 9AE12B0A 6F67809F 0876E2D0 13800D6C
            41BB59B6 D5979B5C 00A172B4 A2A5903A 0BDCAF8A 709585EB 2AFAFA8F
            3499B200 210DCC1F 10EB3394 3CD67FC8 8A2F39A4 BE5BEC4E C0A3212D
            C346D7E4 74B29EDE 8A469FFE CA686E5A
            """), PinPairing.Premaster(group, a, v, u, b));
    }

    [Fact]
    public void PairsWithTheRightCode()
    {
        var identity = AirPlayIdentity.Create();
        var pairing = new PinPairing(identity.PublicKey);
        var client = new SrpClient("AA:BB:CC:DD:EE:FF", "1234");

        var start = pairing.Start(new() { ["method"] = "pin", ["user"] = client.User }, "1234");
        var (a, proof) = client.Prove((byte[])start["salt"], (byte[])start["pk"]);
        var reply = pairing.Prove(new() { ["pk"] = a, ["proof"] = proof });
        Assert.NotNull(reply);
        Assert.True(client.Check((byte[])reply["proof"]));

        var device = new Ed25519PrivateKeyParameters(new SecureRandom()).GeneratePublicKey().GetEncoded();
        var (key, iv) = PinPairing.ExchangeKey(client.SessionKey!);
        iv[15]++;
        var sealedKey = PinPairing.Gcm(true, key, iv, device);
        var keys = pairing.Exchange(new() { ["epk"] = sealedKey[..^16], ["authTag"] = sealedKey[^16..] });
        Assert.Equal(device, pairing.DevicePublicKey);

        iv[15]++;
        Assert.Equal(identity.PublicKey, PinPairing.Gcm(false, key, iv, [.. (byte[])keys["epk"], .. (byte[])keys["authTag"]]));
    }

    [Fact]
    public void RefusesTheWrongCode()
    {
        var pairing = new PinPairing(AirPlayIdentity.Create().PublicKey);
        var client = new SrpClient("AA:BB:CC:DD:EE:FF", "9999");
        var start = pairing.Start(new() { ["method"] = "pin", ["user"] = client.User }, "1234");
        var (a, proof) = client.Prove((byte[])start["salt"], (byte[])start["pk"]);
        Assert.Null(pairing.Prove(new() { ["pk"] = a, ["proof"] = proof }));
    }

    /// <summary>The code stays the same for every ask until a device passes, then goes; the next ask gets a new one.</summary>
    [Fact]
    public void CodeStaysUntilADevicePasses()
    {
        using var gate = new CodeGate();
        var shown = new List<string?>();
        gate.Shown += (_, code) => shown.Add(code);

        var code = gate.Ask();
        Assert.Equal(code, gate.Ask());
        gate.Passed();
        Assert.Null(shown[^1]);
        Assert.Matches("^[0-9]{4}$", gate.Ask());
    }

    [Fact]
    public async Task CodeGoesWhenNobodyAsks()
    {
        using var gate = new CodeGate(TimeSpan.FromMilliseconds(200));
        var hidden = new TaskCompletionSource();
        gate.Shown += (_, code) =>
        {
            if (code == null)
                hidden.TrySetResult();
        };
        gate.Ask();
        await hidden.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
    }

    [Fact]
    public void ThreeWrongTriesMakeANewCode()
    {
        using var gate = new CodeGate();
        var first = gate.Ask();
        Assert.Equal(first, gate.Failed());
        Assert.Equal(first, gate.Failed());
        // The third is a new code (which may, once in ten thousand, be the same digits): it's the one asked from now on.
        var third = gate.Failed();
        Assert.Equal(third, gate.Ask());
    }

    /// <summary>Two devices asked at once: each has its own challenge, so one asking doesn't spoil the other's answer.</summary>
    [Fact]
    public void DigestChallengesAreEachDevicesOwn()
    {
        using var gate = new CodeGate();
        string? oneNonce = null, twoNonce = null;
        var setup = new RtspRequest { Method = "SETUP", Uri = "rtsp://x/1", Protocol = "RTSP/1.0", Headers = new Dictionary<string, string>() };

        Assert.NotNull(gate.Check(setup, ref oneNonce));
        var code = gate.Ask();
        Assert.NotNull(gate.Check(setup, ref twoNonce));
        Assert.NotEqual(oneNonce, twoNonce);

        var answered = new RtspRequest { Method = "SETUP", Uri = "rtsp://x/1", Protocol = "RTSP/1.0", Headers = new Dictionary<string, string> { ["Authorization"] = Digest("SETUP", "rtsp://x/1", code, oneNonce!) } };
        Assert.Null(gate.Check(answered, ref oneNonce));
    }

    static string Digest(string method, string uri, string code, string nonce)
    {
        static string Md5(string text) => Convert.ToHexString(System.Security.Cryptography.MD5.HashData(System.Text.Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
        var response = Md5($"{Md5($"iPhone:raop:{code}")}:{nonce}:{Md5($"{method}:{uri}")}");
        return $"Digest username=\"iPhone\", realm=\"raop\", nonce=\"{nonce}\", uri=\"{uri}\", response=\"{response}\"";
    }

    [Fact]
    public void ReadsASpeakerAnnouncement()
    {
        const string sdp = "v=0\r\no=iTunes 62786209 0 IN IP4 192.168.0.84\r\ns=iTunes\r\nc=IN IP4 192.168.0.84\r\nt=0 0\r\nm=audio 0 RTP/AVP 96\r\na=rtpmap:96 AppleLossless\r\na=fmtp:96 352 0 16 40 10 14 2 255 0 0 44100\r\n";
        var announced = SpeakerAnnouncement.Parse(sdp);
        Assert.Equal(new AudioFormat(AudioCodec.Alac, 44100, 2, 352), announced.Format);
        Assert.Null(announced.FairPlayKey);
        Assert.False(announced.HasRsaKey);

        var eld = SpeakerAnnouncement.Parse("a=rtpmap:96 mpeg4-generic/44100/2\r\na=fmtp:96 mode=AAC-eld; constantDuration=480\r\na=fpaeskey:RlBMWQ\r\na=aesiv:AAECAwQFBgcICQoLDA0ODw\r\n");
        Assert.Equal(new AudioFormat(AudioCodec.AacEld, 44100, 2, 480), eld.Format);
        Assert.Equal("FPLY"u8.ToArray(), eld.FairPlayKey);
        Assert.Equal(16, eld.Iv?.Length);

        Assert.True(SpeakerAnnouncement.Parse("a=rtpmap:96 AppleLossless\r\na=rsaaeskey:AAAA\r\n").HasRsaKey);
        Assert.Null(SpeakerAnnouncement.Parse("a=rtpmap:96 L16/44100/2\r\n").Format);
    }

    [Fact]
    public void ReadsTransportValues()
    {
        const string transport = "RTP/AVP/UDP;unicast;interleaved=0-1;mode=record;control_port=6001;timing_port=6002";
        Assert.Equal(6001, AirPlayConnection.TransportValue(transport, "control_port"));
        Assert.Equal(6002, AirPlayConnection.TransportValue(transport, "timing_port"));
        Assert.Equal(0, AirPlayConnection.TransportValue(transport, "server_port"));
    }

    /// <summary>A Mac sending its sound to Notcho as a speaker: Apple Lossless in the clear arrives as it was sent.</summary>
    [Fact]
    public async Task PlaysAsASpeaker()
    {
        var sink = new MirroringTests.RecordingSink();
        await using var receiver = new AirPlayReceiver(AirPlayIdentity.Create(), new MirroringTests.NoMdns(), new NoFairPlay(), new AirPlayOptions { Name = "Test", Port = 0 }, NullLogger.Instance);
        receiver.Connected += (_, connection) => connection.Sink = sink;
        await receiver.StartAsync(TestContext.Current.CancellationToken);

        await using var sender = new FakeSender("127.0.0.1", new NoFairPlay());
        await sender.StartSpeakerAsync(receiver.Port);
        var sound = Enumerable.Range(0, 5).Select(i => System.Security.Cryptography.RandomNumberGenerator.GetBytes(300 + i * 11)).ToList();
        foreach (var packet in sound)
            await sender.SendClearAudioAsync(packet);

        await sink.WaitAsync(() => sink.Audio.Count == sound.Count);
        Assert.Equal(new AudioFormat(AudioCodec.Alac, 44100, 2, 352), sink.AudioFormat);
        Assert.Equal(sound, sink.Audio.Select(a => a.Data));
        Assert.NotNull(sink.Device);
    }

    sealed class NoFairPlay : IFairPlay
    {
        public Task<byte[]> SetupAsync(byte[] request, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<byte[]> HandshakeAsync(byte[] request, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<byte[]> DecryptAsync(byte[] handshake, byte[] ekey, CancellationToken ct = default) => throw new NotSupportedException();
    }
}
