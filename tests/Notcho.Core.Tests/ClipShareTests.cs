using System.Net;
using Notcho.ClipShare;
using Notcho.Drop;

namespace Notcho.Core.Tests;

public class ClipPairingCodeTests
{
    [Fact]
    public void ThereIsNoCodeUntilPairingStarts()
    {
        using var code = new ClipPairingCode(TimeProvider.System);
        Assert.Null(code.Current());
        code.Start();
        Assert.Matches("^[0-9]{6}$", code.Current());
        code.Used();
        Assert.Null(code.Current());
    }

    [Fact]
    public void TooManyWrongTriesReplaceTheCode()
    {
        using var code = new ClipPairingCode(TimeProvider.System);
        code.Start();
        var codes = new HashSet<string>();
        // A new code is random, so it may come up the same; over several rounds it won't every time.
        for (var round = 0; round < 5; round++)
        {
            codes.Add(code.Current()!);
            for (var i = 0; i < ClipPairingCode.MaxFailures; i++)
                code.Failed();
        }
        Assert.True(codes.Count > 1);
        Assert.NotNull(code.Current());
    }
}

/// <summary>Two Notchos in one process, each with its own identity: the one showing a code on a free port on loopback.</summary>
public sealed class ClipShareLoopbackTests : IAsyncLifetime
{
    readonly DropIdentity hostIdentity = DropIdentity.Create();
    readonly DropIdentity guestIdentity = DropIdentity.Create();
    readonly ClipPairingCode code = new(TimeProvider.System);
    readonly HashSet<string> paired = new(StringComparer.OrdinalIgnoreCase);
    readonly List<ClipReceived> received = [];
    readonly List<string> unpaired = [];
    ClipShareServer server = null!;

    public async ValueTask InitializeAsync()
    {
        this.server = new ClipShareServer(new ClipShareServerOptions
        {
            Port = 0,
            Address = IPAddress.Loopback,
            Identity = this.hostIdentity,
            Name = () => "Host",
            Code = this.code,
            IsPaired = fp => { lock (this.paired) return this.paired.Contains(fp); },
            Paired = peer => { lock (this.paired) this.paired.Add(peer.Fingerprint); },
            Unpaired = fp => { lock (this.paired) { this.paired.Remove(fp); this.unpaired.Add(fp); } },
            Received = r => { lock (this.received) this.received.Add(r); }
        });
        await this.server.StartAsync(TestContext.Current.CancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        await this.server.DisposeAsync();
        this.code.Dispose();
    }

    ClipPeer Host(string? fingerprint = null) => new(
        "Host._notchoclip._tcp.local", this.hostIdentity.Id, "Host",
        fingerprint ?? this.hostIdentity.Fingerprint, [IPAddress.Loopback], this.server.Port!.Value, "macos", true);

    ClipShareClient Guest(DropIdentity? identity = null) => new(identity ?? this.guestIdentity, "Guest");

    [Fact]
    public async Task TheRightCodePairsBothSides()
    {
        this.code.Start();
        var result = await this.Guest().PairAsync(this.Host(), this.code.Code!, TestContext.Current.CancellationToken);

        Assert.Null(result.Reason);
        Assert.NotNull(result.Paired);
        Assert.Equal(this.hostIdentity.Fingerprint, result.Paired.Fingerprint);
        Assert.Equal(this.hostIdentity.Id, result.Paired.Id);
        Assert.Equal("Host", result.Paired.Name);
        Assert.Contains(this.guestIdentity.Fingerprint, this.paired);
        // Used up.
        Assert.Null(this.code.Current());
    }

    [Fact]
    public async Task AWrongCodeDoesNotPair()
    {
        this.code.Start();
        var wrong = ((Int32.Parse(this.code.Code!) + 1) % 1_000_000).ToString("000000");
        var result = await this.Guest().PairAsync(this.Host(), wrong, TestContext.Current.CancellationToken);

        Assert.Equal(ClipReasons.WrongCode, result.Reason);
        Assert.Null(result.Paired);
        Assert.Empty(this.paired);
        // Still there for another try.
        Assert.NotNull(this.code.Current());
    }

    [Fact]
    public async Task NobodyPairsWhileNoCodeIsShown()
    {
        var result = await this.Guest().PairAsync(this.Host(), "123456", TestContext.Current.CancellationToken);
        Assert.Equal(ClipReasons.NotPairing, result.Reason);
        Assert.Empty(this.paired);
    }

    [Fact]
    public async Task AServerWithAnotherFingerprintIsNotTalkedTo()
    {
        this.code.Start();
        var result = await this.Guest().PairAsync(this.Host(DropIdentity.Create().Fingerprint), this.code.Code!, TestContext.Current.CancellationToken);
        Assert.Null(result.Paired);
        Assert.Empty(this.paired);
    }

    [Fact]
    public async Task APairedNotchosTextAndImagesArrive()
    {
        lock (this.paired)
            this.paired.Add(this.guestIdentity.Fingerprint);
        var guest = this.Guest();
        var png = new byte[200_000];
        Random.Shared.NextBytes(png);

        Assert.True(await guest.SendAsync(this.Host(), ClipContent.OfText("héllo · world"), TestContext.Current.CancellationToken));
        Assert.True(await guest.SendAsync(this.Host(), ClipContent.OfImage(png), TestContext.Current.CancellationToken));

        Assert.Equal(2, this.received.Count);
        Assert.Equal("héllo · world", this.received[0].Content.Text);
        Assert.Equal("Guest", this.received[0].SenderName);
        Assert.Equal(this.guestIdentity.Fingerprint, this.received[0].Fingerprint);
        Assert.Equal(png, this.received[1].Content.Png);
    }

    [Fact]
    public async Task AnUnpairedNotchosCopiesAreTurnedAway()
    {
        Assert.False(await this.Guest().SendAsync(this.Host(), ClipContent.OfText("nope"), TestContext.Current.CancellationToken));
        Assert.Empty(this.received);
    }

    [Fact]
    public async Task UnpairingIsHeardOnTheOtherSide()
    {
        lock (this.paired)
            this.paired.Add(this.guestIdentity.Fingerprint);
        await this.Guest().UnpairAsync(this.Host(), TestContext.Current.CancellationToken);
        Assert.Empty(this.paired);
        Assert.Equal([this.guestIdentity.Fingerprint], this.unpaired);
    }
}

public class ClipSrpTests
{
    [Fact]
    public void TheSameCodeAndFingerprintsProveEachOther()
    {
        var user = ClipSrp.User("aa", "bb");
        var server = new ClipSrp.Server(user, "123456");
        var client = new ClipSrp.Client();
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
        var host = new ClipSrp.Server(ClipSrp.User("host", "relay"), "123456");
        var guest = new ClipSrp.Client();
        var (a, m1) = guest.Answer(host.Salt, host.B, ClipSrp.User("relay", "guest"), "123456")!.Value;
        Assert.Null(host.Verify(a, m1));
    }

    [Fact]
    public void AWrongCodeDoesNotCheckOut()
    {
        var user = ClipSrp.User("aa", "bb");
        var server = new ClipSrp.Server(user, "123456");
        var (a, m1) = new ClipSrp.Client().Answer(server.Salt, server.B, user, "654321")!.Value;
        Assert.Null(server.Verify(a, m1));
    }
}
