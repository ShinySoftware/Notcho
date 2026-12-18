using System.Net;
using Notcho.Drop;
using Notcho.Link;
using Notcho.Services;

namespace Notcho.Core.Tests;

public class LinkPairingCodeTests
{
    [Fact]
    public void ThereIsNoCodeUntilPairingStarts()
    {
        using var code = new LinkPairingCode(TimeProvider.System);
        Assert.Null(code.Current());
        code.Start();
        Assert.Matches("^[0-9]{6}$", code.Current());
        code.Used();
        Assert.Null(code.Current());
    }

    [Fact]
    public void TooManyWrongTriesReplaceTheCode()
    {
        using var code = new LinkPairingCode(TimeProvider.System);
        code.Start();
        var codes = new HashSet<string>();
        // A new code is random, so it may come up the same; over several rounds it won't every time.
        for (var round = 0; round < 5; round++)
        {
            codes.Add(code.Current()!);
            for (var i = 0; i < LinkPairingCode.MaxFailures; i++)
                code.Failed();
        }
        Assert.True(codes.Count > 1);
        Assert.NotNull(code.Current());
    }
}

/// <summary>A Notcho on loopback, as another computer sees it: its server, its paired list and what it allows on each channel.</summary>
sealed class LinkHost : IAsyncDisposable
{
    public const string Echo = "echo";
    public const string Quiet = "quiet";
    public const int EchoLimit = 1024;

    readonly HashSet<string> paired = new(StringComparer.OrdinalIgnoreCase);

    public LinkHost(string name)
    {
        this.Name = name;
        this.Server = new LinkServer(new LinkServerOptions
        {
            Port = 0,
            Address = IPAddress.Loopback,
            Identity = this.Identity,
            Name = () => name,
            Code = this.Code,
            IsPaired = fp => { lock (this.paired) return this.paired.Contains(fp); },
            Paired = peer => { lock (this.paired) this.paired.Add(peer.Fingerprint); },
            Unpaired = fp => { lock (this.paired) { this.paired.Remove(fp); this.Unpaired.Add(fp); } },
            // "echo" answers with the body backwards; "quiet" takes it and says nothing; nothing else is listened on.
            MaxBytes = channel => channel switch { Echo => EchoLimit, Quiet => 64, _ => null },
            Allows = (fp, channel) => { lock (this.Allowed) return this.Allowed.Contains((fp, channel)); },
            Received = (message, _) =>
            {
                lock (this.Received)
                    this.Received.Add(message);
                return Task.FromResult(message.Channel == Echo ? message.Body.Reverse().ToArray() : null);
            },
            // The "echo" stream sends each frame back backwards until the other end closes it.
            AllowsStream = (fp, stream) => stream == Echo && this.Allowed.Contains((fp, stream)),
            Opened = async (pipe, sender, ct) =>
            {
                lock (this.Streams)
                    this.Streams.Add((pipe.Fingerprint, sender));
                await foreach (var frame in pipe.ReceiveAllAsync(ct))
                    await pipe.SendAsync(frame.ToArray().Reverse().ToArray(), ct);
            }
        });
    }

    public string Name { get; }
    public DropIdentity Identity { get; } = DropIdentity.Create();
    public LinkPairingCode Code { get; } = new(TimeProvider.System);
    public LinkServer Server { get; }
    public List<LinkMessage> Received { get; } = [];
    public List<string> Unpaired { get; } = [];

    /// <summary>Who opened a stream here: their fingerprint and the name they gave.</summary>
    public List<(string Fingerprint, string Name)> Streams { get; } = [];

    /// <summary>The channels each fingerprint may send on: its feature switched on for it.</summary>
    public HashSet<(string Fingerprint, string Channel)> Allowed { get; } = [];

    public bool IsPaired(string fingerprint)
    {
        lock (this.paired)
            return this.paired.Contains(fingerprint);
    }

    public void Pair(string fingerprint, params string[] channels)
    {
        lock (this.paired)
            this.paired.Add(fingerprint);
        lock (this.Allowed)
        {
            foreach (var channel in channels)
                this.Allowed.Add((fingerprint, channel));
        }
    }

    /// <summary>How another Notcho finds this one, as its mDNS record would say; a fingerprint given stands in for someone else's.</summary>
    public LinkPeer Peer(string? fingerprint = null) => new(
        $"{this.Name}._notcholink._tcp.local", this.Identity.Id, this.Name,
        fingerprint ?? this.Identity.Fingerprint, [IPAddress.Loopback], this.Server.Port!.Value, "macos", true);

    public LinkClient Client() => new(this.Identity, this.Name);

    public async ValueTask DisposeAsync()
    {
        await this.Server.DisposeAsync();
        this.Code.Dispose();
    }
}

/// <summary>Two Notchos in one process, each with its own identity: the one showing a code on a free port on loopback.</summary>
public sealed class LinkLoopbackTests : IAsyncLifetime
{
    readonly LinkHost host = new("Host");
    readonly LinkHost guest = new("Guest");

    public async ValueTask InitializeAsync()
    {
        await this.host.Server.StartAsync(TestContext.Current.CancellationToken);
        await this.guest.Server.StartAsync(TestContext.Current.CancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        await this.host.DisposeAsync();
        await this.guest.DisposeAsync();
    }

    [Fact]
    public async Task TheRightCodePairsBothSides()
    {
        this.host.Code.Start();
        var result = await this.guest.Client().PairAsync(this.host.Peer(), this.host.Code.Code!, TestContext.Current.CancellationToken);

        Assert.Null(result.Reason);
        Assert.NotNull(result.Paired);
        Assert.Equal(this.host.Identity.Fingerprint, result.Paired.Fingerprint);
        Assert.Equal(this.host.Identity.Id, result.Paired.Id);
        Assert.Equal("Host", result.Paired.Name);
        Assert.True(this.host.IsPaired(this.guest.Identity.Fingerprint));
        // Used up.
        Assert.Null(this.host.Code.Current());
    }

    [Fact]
    public async Task AWrongCodeDoesNotPair()
    {
        this.host.Code.Start();
        var wrong = ((Int32.Parse(this.host.Code.Code!) + 1) % 1_000_000).ToString("000000");
        var result = await this.guest.Client().PairAsync(this.host.Peer(), wrong, TestContext.Current.CancellationToken);

        Assert.Equal(LinkReasons.WrongCode, result.Reason);
        Assert.Null(result.Paired);
        Assert.False(this.host.IsPaired(this.guest.Identity.Fingerprint));
        // Still there for another try.
        Assert.NotNull(this.host.Code.Current());
    }

    [Fact]
    public async Task NobodyPairsWhileNoCodeIsShown()
    {
        var result = await this.guest.Client().PairAsync(this.host.Peer(), "123456", TestContext.Current.CancellationToken);
        Assert.Equal(LinkReasons.NotPairing, result.Reason);
        Assert.False(this.host.IsPaired(this.guest.Identity.Fingerprint));
    }

    [Fact]
    public async Task AServerWithAnotherFingerprintIsNotTalkedTo()
    {
        this.host.Code.Start();
        var result = await this.guest.Client().PairAsync(this.host.Peer(DropIdentity.Create().Fingerprint), this.host.Code.Code!, TestContext.Current.CancellationToken);
        Assert.Null(result.Paired);
        Assert.False(this.host.IsPaired(this.guest.Identity.Fingerprint));
    }

    [Fact]
    public async Task APairedComputersMessageArrivesAndIsAnswered()
    {
        this.host.Pair(this.guest.Identity.Fingerprint, LinkHost.Echo, LinkHost.Quiet);
        var client = this.guest.Client();

        var echoed = await client.SendAsync(this.host.Peer(), LinkHost.Echo, [1, 2, 3], TestContext.Current.CancellationToken);
        var quiet = await client.SendAsync(this.host.Peer(), LinkHost.Quiet, [9], TestContext.Current.CancellationToken);

        Assert.Null(echoed.Reason);
        Assert.Equal([3, 2, 1], echoed.Reply);
        // Taken, with nothing to say back.
        Assert.Null(quiet.Reason);
        Assert.Empty(quiet.Reply!);
        Assert.Equal(2, this.host.Received.Count);
        Assert.Equal(this.guest.Identity.Fingerprint, this.host.Received[0].Fingerprint);
        Assert.Equal("Guest", this.host.Received[0].SenderName);
        Assert.Equal(LinkHost.Echo, this.host.Received[0].Channel);
    }

    [Fact]
    public async Task AThirdCertificateCanNeitherPairNorSend()
    {
        this.host.Code.Start();
        var code = this.host.Code.Code!;
        Assert.Null((await this.guest.Client().PairAsync(this.host.Peer(), code, TestContext.Current.CancellationToken)).Reason);
        this.host.Pair(this.guest.Identity.Fingerprint, LinkHost.Echo);

        // Someone else who saw the code: it's used up, and their certificate was never paired.
        await using var stranger = new LinkHost("Stranger");
        var pairing = await stranger.Client().PairAsync(this.host.Peer(), code, TestContext.Current.CancellationToken);
        var sending = await stranger.Client().SendAsync(this.host.Peer(), LinkHost.Echo, [1], TestContext.Current.CancellationToken);

        Assert.Equal(LinkReasons.NotPairing, pairing.Reason);
        Assert.Equal(LinkReasons.NotPaired, sending.Reason);
        Assert.False(this.host.IsPaired(stranger.Identity.Fingerprint));
        Assert.Empty(this.host.Received);
    }

    [Fact]
    public async Task AChannelIsRefusedWithoutItsFeatureOn()
    {
        // Paired, but only "quiet"'s feature is on for it here.
        this.host.Pair(this.guest.Identity.Fingerprint, LinkHost.Quiet);
        var result = await this.guest.Client().SendAsync(this.host.Peer(), LinkHost.Echo, [1], TestContext.Current.CancellationToken);
        Assert.Equal(LinkReasons.NotAllowed, result.Reason);
        Assert.Null(result.Reply);
        Assert.Empty(this.host.Received);
    }

    [Fact]
    public async Task AChannelNobodyListensOnIsRefused()
    {
        this.host.Pair(this.guest.Identity.Fingerprint, LinkHost.Echo);
        var result = await this.guest.Client().SendAsync(this.host.Peer(), "settings-from-the-future", [1], TestContext.Current.CancellationToken);
        Assert.Equal(LinkReasons.UnknownChannel, result.Reason);
    }

    [Fact]
    public async Task AMessageBiggerThanItsChannelTakesIsRefused()
    {
        this.host.Pair(this.guest.Identity.Fingerprint, LinkHost.Echo);
        var result = await this.guest.Client().SendAsync(this.host.Peer(), LinkHost.Echo, new byte[LinkHost.EchoLimit + 1], TestContext.Current.CancellationToken);
        Assert.Equal(LinkReasons.TooBig, result.Reason);
        Assert.Empty(this.host.Received);
    }

    [Fact]
    public async Task RemovingIsHeardOnTheOtherSideFromEitherEnd()
    {
        this.host.Pair(this.guest.Identity.Fingerprint);
        this.guest.Pair(this.host.Identity.Fingerprint);

        await this.guest.Client().UnpairAsync(this.host.Peer(), TestContext.Current.CancellationToken);
        Assert.False(this.host.IsPaired(this.guest.Identity.Fingerprint));
        Assert.Equal([this.guest.Identity.Fingerprint], this.host.Unpaired);

        // And the other way: the host removing the guest.
        this.host.Pair(this.guest.Identity.Fingerprint);
        await this.host.Client().UnpairAsync(this.guest.Peer(), TestContext.Current.CancellationToken);
        Assert.False(this.guest.IsPaired(this.host.Identity.Fingerprint));
        Assert.Equal([this.host.Identity.Fingerprint], this.guest.Unpaired);
    }

    [Fact]
    public async Task AStreamCarriesFramesBothWaysInOrder()
    {
        this.host.Pair(this.guest.Identity.Fingerprint, LinkHost.Echo);
        var opened = await this.guest.Client().OpenStreamAsync(this.host.Peer(), LinkHost.Echo, TestContext.Current.CancellationToken);
        Assert.Null(opened.Reason);
        await using var pipe = opened.Pipe!;

        var frames = Enumerable.Range(0, 200).Select(i => new[] { (byte)i, (byte)(i + 1) }).ToList();
        foreach (var frame in frames)
            Assert.True(await pipe.SendAsync(frame, TestContext.Current.CancellationToken));

        var back = new List<byte[]>();
        await foreach (var frame in pipe.ReceiveAllAsync(TestContext.Current.CancellationToken))
        {
            back.Add(frame.ToArray());
            if (back.Count == frames.Count)
                break;
        }
        Assert.Equal(frames.Select(f => f.Reverse().ToArray()), back);
        Assert.Equal((this.guest.Identity.Fingerprint, "Guest"), Assert.Single(this.host.Streams));
    }

    [Fact]
    public async Task AStreamIsRefusedWithoutItsFeatureOnOrUnpaired()
    {
        var unpaired = await this.guest.Client().OpenStreamAsync(this.host.Peer(), LinkHost.Echo, TestContext.Current.CancellationToken);
        Assert.Equal(LinkReasons.NotAllowed, unpaired.Reason);

        this.host.Pair(this.guest.Identity.Fingerprint, LinkHost.Quiet);
        var off = await this.guest.Client().OpenStreamAsync(this.host.Peer(), LinkHost.Echo, TestContext.Current.CancellationToken);
        Assert.Equal(LinkReasons.NotAllowed, off.Reason);
        Assert.Null(off.Pipe);

        var unknown = await this.guest.Client().OpenStreamAsync(this.host.Peer(), "Not A Name", TestContext.Current.CancellationToken);
        Assert.Equal(LinkReasons.UnknownChannel, unknown.Reason);
        Assert.Empty(this.host.Streams);
    }

    [Fact]
    public async Task AStreamToAServerWithAnotherFingerprintIsNotOpened()
    {
        this.host.Pair(this.guest.Identity.Fingerprint, LinkHost.Echo);
        var opened = await this.guest.Client().OpenStreamAsync(this.host.Peer(DropIdentity.Create().Fingerprint), LinkHost.Echo, TestContext.Current.CancellationToken);
        Assert.Null(opened.Pipe);
        Assert.Empty(this.host.Streams);
    }

    [Fact]
    public async Task ClosingAStreamEndsItAtTheOtherEnd()
    {
        this.host.Pair(this.guest.Identity.Fingerprint, LinkHost.Echo);
        var pipe = (await this.guest.Client().OpenStreamAsync(this.host.Peer(), LinkHost.Echo, TestContext.Current.CancellationToken)).Pipe!;
        Assert.True(await pipe.SendAsync(new byte[] { 1 }, TestContext.Current.CancellationToken));
        await pipe.DisposeAsync();

        Assert.False(pipe.IsOpen);
        Assert.True(pipe.Closed.IsCancellationRequested);
        Assert.False(await pipe.SendAsync(new byte[] { 2 }, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ACopyCrossesTheLinkAsTheClipboardSendsIt()
    {
        this.host.Pair(this.guest.Identity.Fingerprint, LinkHost.Quiet);
        var body = ClipShareService.Encode(1, "héllo"u8.ToArray());
        Assert.Null((await this.guest.Client().SendAsync(this.host.Peer(), LinkHost.Quiet, body, TestContext.Current.CancellationToken)).Reason);

        var copy = ClipShareService.Decode(Assert.Single(this.host.Received).Body);
        Assert.NotNull(copy);
        Assert.Equal("héllo", System.Text.Encoding.UTF8.GetString(copy.Value.Bytes));
        // An empty copy, or one of a kind this Notcho doesn't know, isn't put on the clipboard.
        Assert.Null(ClipShareService.Decode([1]));
        Assert.Null(ClipShareService.Decode([7, 1, 2]));
    }
}

public class LinkSrpTests
{
    [Fact]
    public void TheSameCodeAndFingerprintsProveEachOther()
    {
        var user = LinkSrp.User("aa", "bb");
        var server = new LinkSrp.Server(user, "123456");
        var client = new LinkSrp.Client();
        var (a, m1) = client.Answer(server.Salt, server.B, user, "123456")!.Value;
        var m2 = server.Verify(a, m1);
        Assert.NotNull(m2);
        Assert.True(client.Check(m2));
    }

    [Fact]
    public void ARelayInTheMiddleDoesNotCheckOut()
    {
        // The guest found the relay's record (so pinned the relay's fingerprint); the host sees the relay's
        // certificate as the caller. With the right code relayed both ways, the names differ, and so do the proofs.
        var host = new LinkSrp.Server(LinkSrp.User("host", "relay"), "123456");
        var guest = new LinkSrp.Client();
        var (a, m1) = guest.Answer(host.Salt, host.B, LinkSrp.User("relay", "guest"), "123456")!.Value;
        Assert.Null(host.Verify(a, m1));
    }

    [Fact]
    public void AWrongCodeDoesNotCheckOut()
    {
        var user = LinkSrp.User("aa", "bb");
        var server = new LinkSrp.Server(user, "123456");
        var (a, m1) = new LinkSrp.Client().Answer(server.Salt, server.B, user, "654321")!.Value;
        Assert.Null(server.Verify(a, m1));
    }
}
