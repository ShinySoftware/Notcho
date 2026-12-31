using System.Diagnostics;
using System.Security.Cryptography;
using Microsoft.Extensions.Logging.Abstractions;
using Shiny.Net.Discovery;

namespace Notcho.AirPlay.Tests;

/// <summary>
/// A whole mirroring session against a real receiver on this computer: pairing, FairPlay (through the real helper,
/// built from src/Notcho.FairPlay), SETUP, and pictures and sound that come out decrypted, byte for byte.
/// </summary>
public class MirroringTests
{
    /// <summary>
    /// The helper, built once into the test's folder as each head builds it (build.sh on a Mac and Linux, build.cmd with
    /// Visual Studio's C compiler on Windows); null where it can't be (no C compiler).
    /// </summary>
    internal static readonly Lazy<string?> Helper = new(() =>
    {
        var repo = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        var source = Path.Combine(repo, "src", "Notcho.FairPlay");
        var output = Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "notcho-fairplay.exe" : "notcho-fairplay");
        var start = OperatingSystem.IsWindows()
            ? new ProcessStartInfo("cmd.exe", ["/c", Path.Combine(source, "build.cmd"), output])
            : new ProcessStartInfo("sh", [Path.Combine(source, "build.sh"), output]);
        start.UseShellExecute = false;
        try
        {
            using var build = Process.Start(start)!;
            build.WaitForExit();
            return build.ExitCode == 0 && File.Exists(output) ? output : null;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return null;
        }
    });

    [Fact]
    public async Task PicturesAndSoundArriveDecrypted()
    {
        Assert.SkipWhen(Helper.Value == null, "The FairPlay helper couldn't be built here (no C compiler).");
        using var fairPlay = new FairPlayProcess(Helper.Value!);
        var sink = new RecordingSink();
        await using var receiver = new AirPlayReceiver(AirPlayIdentity.Create(), new NoMdns(), fairPlay, new AirPlayOptions { Name = "Test", Port = 0 }, NullLogger.Instance);
        receiver.Connected += (_, connection) => connection.Sink = sink;
        await receiver.StartAsync(TestContext.Current.CancellationToken);

        await using var sender = new FakeSender("127.0.0.1", fairPlay);
        await sender.ConnectAsync(receiver.Port);
        var sps = new byte[] { 0x67, 0x64, 0x00, 0x28, 0xAC, 0xD9 };
        var pps = new byte[] { 0x68, 0xEB, 0xE3, 0xCB };
        await sender.SendFormatAsync(sps, pps, 1170, 2532);

        // Sizes that don't end on a block boundary, so the carried-over key stream is exercised.
        var frames = Enumerable.Range(0, 20).Select(i => RandomNumberGenerator.GetBytes(100 + i * 37)).ToList();
        for (var i = 0; i < frames.Count; i++)
            await sender.SendFrameAsync(frames[i], 1000 + i / 30.0);
        var sound = Enumerable.Range(0, 5).Select(i => RandomNumberGenerator.GetBytes(200 + i * 7)).ToList();
        foreach (var packet in sound)
            await sender.SendAudioAsync(packet);

        await sink.WaitAsync(() => sink.Frames.Count == frames.Count && sink.Audio.Count == sound.Count);

        Assert.Equal(("Test iPhone", "iPhone16,1"), sink.Device);
        var format = Assert.Single(sink.Formats);
        Assert.Equal(VideoCodec.H264, format.Codec);
        Assert.Equal((1170, 2532), (format.Width, format.Height));
        Assert.Equal(sps, format.ParameterSets[0]);
        Assert.Equal(pps, format.ParameterSets[1]);
        Assert.Equal(frames, sink.Frames.Select(f => f.Data.ToArray()));
        Assert.Equal(1000, sink.Frames[0].Timestamp, 6);
        Assert.Equal(AudioCodec.AacEld, sink.AudioFormat?.Codec);
        Assert.Equal(sound, sink.Audio.Select(a => a.Data));

        await sender.TeardownAsync();
    }

    [Fact]
    public async Task AsksForTheCodeFirst()
    {
        Assert.SkipWhen(Helper.Value == null, "The FairPlay helper couldn't be built here (no C compiler).");
        using var fairPlay = new FairPlayProcess(Helper.Value!);
        await using var receiver = new AirPlayReceiver(AirPlayIdentity.Create(), new NoMdns(), fairPlay, new AirPlayOptions { Name = "Test", Port = 0, RequireCode = true }, NullLogger.Instance);
        string? shown = null;
        receiver.CodeShown += (_, code) => shown = code;
        await receiver.StartAsync(TestContext.Current.CancellationToken);

        await using var sender = new FakeSender("127.0.0.1", fairPlay);
        var refused = await Assert.ThrowsAnyAsync<Exception>(() => sender.ConnectAsync(receiver.Port));
        Assert.NotNull(shown);
        Assert.Matches("^[0-9]{4}$", shown);
    }

    /// <summary>With the code asked for, a device pairs with it (PIN pairing, as iOS does) and then mirrors.</summary>
    [Fact]
    public async Task PairsWithTheCodeThenMirrors()
    {
        Assert.SkipWhen(Helper.Value == null, "The FairPlay helper couldn't be built here (no C compiler).");
        using var fairPlay = new FairPlayProcess(Helper.Value!);
        var sink = new RecordingSink();
        var paired = new PairedDevices();
        await using var receiver = new AirPlayReceiver(AirPlayIdentity.Create(), new NoMdns(), fairPlay, new AirPlayOptions { Name = "Test", Port = 0, RequireCode = true }, NullLogger.Instance, paired);
        var shown = new List<string?>();
        receiver.CodeShown += (_, code) => shown.Add(code);
        receiver.Connected += (_, connection) => connection.Sink = sink;
        await receiver.StartAsync(TestContext.Current.CancellationToken);

        var signing = new Org.BouncyCastle.Crypto.Parameters.Ed25519PrivateKeyParameters(new Org.BouncyCastle.Security.SecureRandom());
        await using (var sender = new FakeSender("127.0.0.1", fairPlay) { Code = () => shown.LastOrDefault(), Signing = signing })
        {
            await sender.ConnectAsync(receiver.Port);
            await sender.SendFrameAsync([1, 2, 3], 1);
            await sink.WaitAsync(() => sink.Frames.Count == 1);
            await sender.TeardownAsync();
        }

        // The code was shown, then put away once it was typed; the device is remembered.
        Assert.Matches("^[0-9]{4}$", shown[0]);
        Assert.Null(shown[^1]);
        Assert.True(paired.Contains(signing.GeneratePublicKey().GetEncoded()));

        // Back again, it goes straight to pair-verify and isn't asked.
        shown.Clear();
        await using var again = new FakeSender("127.0.0.1", fairPlay) { Signing = signing };
        await again.ConnectAsync(receiver.Port);
        Assert.Empty(shown);
    }

    [Fact]
    public async Task RefusesTheWrongCode()
    {
        Assert.SkipWhen(Helper.Value == null, "The FairPlay helper couldn't be built here (no C compiler).");
        using var fairPlay = new FairPlayProcess(Helper.Value!);
        await using var receiver = new AirPlayReceiver(AirPlayIdentity.Create(), new NoMdns(), fairPlay, new AirPlayOptions { Name = "Test", Port = 0, RequireCode = true }, NullLogger.Instance);
        string? shown = null;
        receiver.CodeShown += (_, code) => shown = code;
        await receiver.StartAsync(TestContext.Current.CancellationToken);

        await using var sender = new FakeSender("127.0.0.1", fairPlay) { Code = () => shown == "0000" ? "0001" : "0000" };
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => sender.ConnectAsync(receiver.Port));
    }

    /// <summary>A mirroring device that stops posting feedback (it slept, or lost the network) is hung up on.</summary>
    [Fact]
    public async Task HangsUpOnASilentDevice()
    {
        Assert.SkipWhen(Helper.Value == null, "The FairPlay helper couldn't be built here (no C compiler).");
        using var fairPlay = new FairPlayProcess(Helper.Value!);
        await using var receiver = new AirPlayReceiver(AirPlayIdentity.Create(), new NoMdns(), fairPlay, new AirPlayOptions { Name = "Test", Port = 0, FeedbackTimeout = TimeSpan.FromSeconds(1) }, NullLogger.Instance);
        var gone = new TaskCompletionSource();
        receiver.Disconnected += (_, _) => gone.TrySetResult();
        await receiver.StartAsync(TestContext.Current.CancellationToken);

        await using var sender = new FakeSender("127.0.0.1", fairPlay);
        await sender.ConnectAsync(receiver.Port);
        Assert.Equal(200, (await sender.RequestAsync("POST", "/feedback")).Status);
        await gone.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.True(sender.IsClosedByReceiver());
    }

    /// <summary>A new name (or the code turned on) is advertised afresh, and the device mirroring stays.</summary>
    [Fact]
    public async Task ChangingSettingsKeepsTheDevice()
    {
        Assert.SkipWhen(Helper.Value == null, "The FairPlay helper couldn't be built here (no C compiler).");
        using var fairPlay = new FairPlayProcess(Helper.Value!);
        var mdns = new NoMdns();
        var sink = new RecordingSink();
        await using var receiver = new AirPlayReceiver(AirPlayIdentity.Create(), mdns, fairPlay, new AirPlayOptions { Name = "Test", Port = 0 }, NullLogger.Instance);
        receiver.Connected += (_, connection) => connection.Sink = sink;
        await receiver.StartAsync(TestContext.Current.CancellationToken);

        await using var sender = new FakeSender("127.0.0.1", fairPlay);
        await sender.ConnectAsync(receiver.Port);
        await receiver.ChangeAsync(receiver.Options with { Name = "Renamed", RequireCode = true }, TestContext.Current.CancellationToken);

        Assert.Equal("Renamed", receiver.AdvertisedName);
        Assert.Equal(4, mdns.Published.Count);
        Assert.Equal("true", mdns.Published[^2].TxtRecords!["pw"]);
        Assert.Single(receiver.Connections);
        await sender.SendFrameAsync([1, 2, 3], 1);
        await sink.WaitAsync(() => sink.Frames.Count == 1);
    }

    [Fact]
    public void DigestChecksOut()
    {
        // RFC 2617's own example.
        const string header = "Digest username=\"Mufasa\", realm=\"testrealm@host.com\", nonce=\"dcd98b7102dd2f0e8b11d0f600bfb0c093\", uri=\"/dir/index.html\", qop=auth, nc=00000001, cnonce=\"0a4f113b\", response=\"6629fae49393a05397450978507c4ef1\"";
        Assert.True(CodeGate.Verify("GET", header, "Circle Of Life", "dcd98b7102dd2f0e8b11d0f600bfb0c093"));
        Assert.False(CodeGate.Verify("GET", header, "Circle of Life", "dcd98b7102dd2f0e8b11d0f600bfb0c093"));
    }

    [Fact]
    public void ReadsH265ParameterSets()
    {
        var payload = new byte[0x75 + 3 * 5 + 6];
        "hvc1"u8.CopyTo(payload.AsSpan(4));
        var at = 0x75;
        foreach (var (marker, set) in new[] { ((byte)0xA0, new byte[] { 0x40, 0x01 }), ((byte)0xA1, new byte[] { 0x42, 0x01 }), ((byte)0xA2, new byte[] { 0x44, 0x01 }) })
        {
            payload[at] = marker;
            payload[at + 1] = 0;
            payload[at + 2] = 1;
            payload[at + 3] = 0;
            payload[at + 4] = (byte)set.Length;
            set.CopyTo(payload, at + 5);
            at += 5 + set.Length;
        }

        var format = MirrorStream.ParseFormat(payload, 3840, 2160)!;
        Assert.Equal(VideoCodec.H265, format.Codec);
        Assert.Equal(3, format.ParameterSets.Count);
        Assert.Equal(new byte[] { 0x42, 0x01 }, format.ParameterSets[1]);
    }

    [Fact]
    public void FeaturesTextCarriesH265()
    {
        Assert.Equal("0x5A7FFEE6", AirPlayRecords.FeaturesText(false));
        Assert.Equal("0x5A7FFEE6,0x400", AirPlayRecords.FeaturesText(true));
    }

    /// <summary>
    /// Streams real H.264 into the receiver of a running Notcho, to watch it work: set NOTCHO_AIRPLAY_LIVE to
    /// "host:port" and NOTCHO_AIRPLAY_VIDEO to an Annex B .h264 file (more files, separated by ';', play one
    /// after the other, as a rotation would).
    /// </summary>
    [Fact]
    public async Task StreamsToARunningNotcho()
    {
        var live = Environment.GetEnvironmentVariable("NOTCHO_AIRPLAY_LIVE");
        var videos = Environment.GetEnvironmentVariable("NOTCHO_AIRPLAY_VIDEO");
        Assert.SkipWhen(live == null || videos == null || Helper.Value == null, "Set NOTCHO_AIRPLAY_LIVE and NOTCHO_AIRPLAY_VIDEO to stream to a running Notcho.");
        using var fairPlay = new FairPlayProcess(Helper.Value!);
        var parts = live!.Split(':');
        // NOTCHO_AIRPLAY_AUDIO: raw AAC-ELD packets (512 samples each, from afconvert) and a .sizes file beside them, one size a line.
        var audio = Environment.GetEnvironmentVariable("NOTCHO_AIRPLAY_AUDIO");
        await using var sender = new FakeSender(parts[0], fairPlay) { Name = Environment.GetEnvironmentVariable("NOTCHO_AIRPLAY_NAME") ?? "Test iPhone", SamplesPerFrame = 512 };
        await sender.ConnectAsync(int.Parse(parts[1]), withAudio: audio != null);
        // Muted, so a test doesn't play out loud: the volume is applied at playback, after decoding and recording.
        await sender.RequestAsync("SET_PARAMETER", "rtsp://receiver/1", System.Text.Encoding.ASCII.GetBytes("volume: -144.000000\r\n"), "text/parameters");
        using var stopAudio = new CancellationTokenSource();
        var sound = audio == null ? Task.CompletedTask : Task.Run(async () =>
        {
            var raw = File.ReadAllBytes(audio);
            var sizes = File.ReadAllLines(Path.ChangeExtension(audio, ".sizes")).Select(int.Parse).ToList();
            var clock = Stopwatch.StartNew();
            var sent = 0;
            while (!stopAudio.IsCancellationRequested)
            {
                var at = 0;
                foreach (var size in sizes)
                {
                    await sender.SendAudioAsync(raw[at..(at + size)]);
                    at += size;
                    sent++;
                    // In real time: 512 samples at 44.1 kHz each.
                    var due = TimeSpan.FromSeconds(sent * 512 / 44100.0) - clock.Elapsed;
                    if (due > TimeSpan.Zero)
                        await Task.Delay(due);
                }
            }
        });

        var time = 5000.0;
        var seconds = double.TryParse(Environment.GetEnvironmentVariable("NOTCHO_AIRPLAY_SECONDS"), out var s) ? s : 0;
        foreach (var video in videos!.Split(';'))
        {
            var (sps, pps, frames) = FakeSender.Pictures(File.ReadAllBytes(video));
            var size = video.Contains("landscape") ? (1920, 886) : (886, 1920);
            await sender.SendFormatAsync(sps, pps, size.Item1, size.Item2);
            var clock = Stopwatch.StartNew();
            var loops = 0;
            do
            {
                foreach (var frame in frames)
                {
                    await sender.SendFrameAsync(frame, time);
                    time += 1 / 30.0;
                    await Task.Delay(33);
                }
                loops++;
            }
            while (clock.Elapsed.TotalSeconds < seconds && loops < 100);
        }
        stopAudio.Cancel();
        await sound;
        await sender.TeardownAsync();
    }

    internal sealed class NoMdns : IMdnsManager
    {
        public IAsyncEnumerable<MdnsBrowseResult> Browse(MdnsBrowseConfig config, CancellationToken ct = default) => throw new NotSupportedException();

        public Task<MdnsService?> Resolve(string instanceName, string serviceType, TimeSpan? timeout = null, CancellationToken ct = default) => throw new NotSupportedException();

        /// <summary>Everything published, in order.</summary>
        public List<MdnsServiceRegistration> Published { get; } = [];

        public Task<IMdnsPublication> Publish(MdnsServiceRegistration registration, CancellationToken ct = default)
        {
            this.Published.Add(registration);
            return Task.FromResult<IMdnsPublication>(new Publication(registration));
        }

        sealed class Publication(MdnsServiceRegistration registration) : IMdnsPublication
        {
            public string InstanceName => registration.InstanceName;
            public string ServiceType => registration.ServiceType;
            public string Domain => "local";
            public int Port => registration.Port;
            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }

    internal sealed class RecordingSink : IMirrorSink
    {
        readonly Lock gate = new();

        public (string, string)? Device { get; private set; }
        public List<VideoFormat> Formats { get; } = [];
        public List<VideoFrame> Frames { get; } = [];
        public AudioFormat? AudioFormat { get; private set; }
        public List<AudioPacket> Audio { get; } = [];

        public async Task WaitAsync(Func<bool> done)
        {
            var clock = Stopwatch.StartNew();
            while (clock.Elapsed < TimeSpan.FromSeconds(10))
            {
                lock (this.gate)
                {
                    if (done())
                        return;
                }
                await Task.Delay(20);
            }
            Assert.Fail($"Timed out: {this.Frames.Count} pictures, {this.Audio.Count} audio packets.");
        }

        public void Identified(string name, string model) => this.Device = (name, model);
        public void VideoFormatChanged(VideoFormat format) { lock (this.gate) this.Formats.Add(format); }
        public void VideoFrameReceived(VideoFrame frame) { lock (this.gate) this.Frames.Add(frame); }
        public void AudioFormatChanged(AudioFormat format) => this.AudioFormat = format;
        public void AudioPacketReceived(AudioPacket packet) { lock (this.gate) this.Audio.Add(packet); }
        public void VolumeChanged(double decibels) { }
        public void VideoStopped() { }
        public void AudioStopped() { }
    }
}

public class FairPlayProcessTests
{
    [Fact]
    public async Task DecryptMatchesTheHelperRunByHand()
    {
        Assert.SkipWhen(MirroringTests.Helper.Value == null, "The FairPlay helper couldn't be built here (no C compiler).");
        using var fairPlay = new FairPlayProcess(MirroringTests.Helper.Value!);
        byte[] handshake = [0x46, 0x50, 0x4C, 0x59, 0x03, 0x01, 0x03, 0, 0, 0, 0, 0x98, 0x00, .. Enumerable.Range(1, 151).Select(i => (byte)(i * 7 % 256))];
        var ekey = Enumerable.Range(0, 72).Select(i => (byte)((i * 13 + 5) % 256)).ToArray();
        Assert.Equal("406C0C54AA764A886F5B39362C8B3E64", Convert.ToHexString(await fairPlay.DecryptAsync(handshake, ekey)));
        Assert.Equal("406C0C54AA764A886F5B39362C8B3E64", Convert.ToHexString(await fairPlay.DecryptAsync(handshake, ekey)));
    }

    /// <summary>As a connection uses it: setup, handshake, then the key.</summary>
    [Fact]
    public async Task DecryptAfterTheSetupsMatches()
    {
        Assert.SkipWhen(MirroringTests.Helper.Value == null, "The FairPlay helper couldn't be built here (no C compiler).");
        using var fairPlay = new FairPlayProcess(MirroringTests.Helper.Value!);
        byte[] handshake = [0x46, 0x50, 0x4C, 0x59, 0x03, 0x01, 0x03, 0, 0, 0, 0, 0x98, 0x00, .. Enumerable.Range(1, 151).Select(i => (byte)(i * 7 % 256))];
        var ekey = Enumerable.Range(0, 72).Select(i => (byte)((i * 13 + 5) % 256)).ToArray();
        await fairPlay.SetupAsync([0x46, 0x50, 0x4C, 0x59, 0x03, 0x01, 0x01, 0, 0, 0, 0, 0x04, 0x02, 0x00, 0x00, 0xBB]);
        await fairPlay.HandshakeAsync(handshake);
        Assert.Equal("406C0C54AA764A886F5B39362C8B3E64", Convert.ToHexString(await fairPlay.DecryptAsync(handshake, ekey)));
    }
}
