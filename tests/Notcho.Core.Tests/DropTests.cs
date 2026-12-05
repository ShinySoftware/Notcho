using System.Net;
using Notcho.Drop;

namespace Notcho.Core.Tests;

public class DropNamesTests
{
    [Theory]
    [InlineData("photo.jpg", "photo.jpg")]
    [InlineData("../../etc/passwd", "passwd")]
    [InlineData("..\\..\\boot.ini", "boot.ini")]
    [InlineData("a/b/c.txt", "c.txt")]
    [InlineData(".hidden", "hidden")]
    [InlineData("..", "file")]
    [InlineData("", "file")]
    [InlineData("na\u0001me.txt", "name.txt")]
    [InlineData("what?.txt", "what.txt")]
    public void CleanKeepsOnlyASafeLastPart(string name, string expected) => Assert.Equal(expected, DropNames.Clean(name));

    [Fact]
    public void CleanTrimsLongNamesKeepingTheExtension()
    {
        var clean = DropNames.Clean(new string('a', 400) + ".pdf");
        Assert.True(clean.Length <= 200);
        Assert.EndsWith(".pdf", clean);
    }
}

public class DropIdentityTests
{
    [Fact]
    public void ExportedIdentityLoadsBackTheSame()
    {
        var identity = DropIdentity.Create();
        var loaded = DropIdentity.Load(identity.Export());
        Assert.NotNull(loaded);
        Assert.Equal(identity.Id, loaded.Id);
        Assert.Equal(identity.Fingerprint, loaded.Fingerprint);
        Assert.True(loaded.Certificate.HasPrivateKey);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("nope")]
    [InlineData("id|not-base64!")]
    public void UnreadableIdentityIsNull(string? saved) => Assert.Null(DropIdentity.Load(saved));
}

/// <summary>Two Notchos in one process, each with its own identity: the receiver on a free port on loopback.</summary>
public sealed class DropLoopbackTests : IAsyncLifetime
{
    readonly string folder = Path.Combine(Path.GetTempPath(), "notcho-drop-tests-" + Guid.NewGuid().ToString("N"));
    readonly string outbox = Path.Combine(Path.GetTempPath(), "notcho-drop-out-" + Guid.NewGuid().ToString("N"));
    readonly DropIdentity receiverIdentity = DropIdentity.Create();
    readonly DropIdentity senderIdentity = DropIdentity.Create();
    readonly List<DropTransfer> received = [];
    DropServer server = null!;
    Func<DropOfferRequest, CancellationToken, Task<DropDecision>> decide = (_, _) => Task.FromResult(DropDecision.Accept);

    public async ValueTask InitializeAsync()
    {
        Directory.CreateDirectory(this.folder);
        Directory.CreateDirectory(this.outbox);
        this.server = new DropServer(new DropServerOptions
        {
            Port = 0,
            Address = IPAddress.Loopback,
            Identity = this.receiverIdentity,
            Folder = () => this.folder,
            Decide = (offer, ct) => this.decide(offer, ct)
        });
        this.server.TransferChanged += (_, t) =>
        {
            lock (this.received)
                this.received.Add(t);
        };
        await this.server.StartAsync(TestContext.Current.CancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        await this.server.DisposeAsync();
        TryDelete(this.folder);
        TryDelete(this.outbox);
    }

    DropPeer Peer(string? fingerprint = null) => new(
        "Receiver._notcho-drop._tcp.local", this.receiverIdentity.Id, "Receiver",
        fingerprint ?? this.receiverIdentity.Fingerprint, [IPAddress.Loopback], this.server.Port!.Value, "macos", true);

    string Write(string name, int bytes)
    {
        var path = Path.Combine(this.outbox, name);
        var data = new byte[bytes];
        Random.Shared.NextBytes(data);
        File.WriteAllBytes(path, data);
        return path;
    }

    async Task<DropTransfer> SendAsync(IReadOnlyList<string> paths, DropPeer? peer = null, CancellationToken cancellationToken = default)
    {
        var client = new DropClient(this.senderIdentity, "Sender");
        var target = peer ?? this.Peer();
        var transfer = client.Prepare(target);
        await client.SendAsync(target, paths, transfer, null, cancellationToken);
        return transfer;
    }

    [Fact]
    public async Task AcceptedFilesArriveWhole()
    {
        var a = this.Write("a.bin", 300_000);
        var b = this.Write("b.txt", 12);
        var transfer = await this.SendAsync([a, b], cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(DropTransferState.Done, transfer.State);
        Assert.Equal(1, transfer.Progress);
        Assert.Equal(File.ReadAllBytes(a), File.ReadAllBytes(Path.Combine(this.folder, "a.bin")));
        Assert.Equal(File.ReadAllBytes(b), File.ReadAllBytes(Path.Combine(this.folder, "b.txt")));
        Assert.Empty(Directory.GetFiles(this.folder, "*.notcho-partial"));

        var done = this.received.Last();
        Assert.Equal(DropTransferState.Done, done.State);
        Assert.Equal(DropDirection.Receiving, done.Direction);
        Assert.Equal("Sender", done.PeerName);
        Assert.Equal(2, done.Saved.Count);
    }

    [Fact]
    public async Task AFileLargerThanTheServersBodyLimitArrives()
    {
        // Past Shiny.Net.HttpServer's default request body limit (about 30 MB).
        var big = this.Write("big.bin", 40 * 1024 * 1024);
        var transfer = await this.SendAsync([big], cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(DropTransferState.Done, transfer.State);
        Assert.Equal(new FileInfo(big).Length, new FileInfo(Path.Combine(this.folder, "big.bin")).Length);
    }

    [Fact]
    public async Task TheReceiverKnowsTheSenderByItsCertificate()
    {
        DropOfferRequest? seen = null;
        this.decide = (offer, _) =>
        {
            seen = offer;
            return Task.FromResult(DropDecision.Accept);
        };
        await this.SendAsync([this.Write("c.bin", 10)], cancellationToken: TestContext.Current.CancellationToken);

        Assert.NotNull(seen);
        Assert.Equal(this.senderIdentity.Fingerprint, seen.Fingerprint);
        Assert.Equal(this.senderIdentity.Id, seen.SenderId);
        Assert.Equal(10, seen.TotalBytes);
    }

    [Fact]
    public async Task ADeclinedOfferSendsNothing()
    {
        this.decide = (_, _) => Task.FromResult(DropDecision.Decline);
        var transfer = await this.SendAsync([this.Write("d.bin", 10)], cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(DropTransferState.Refused, transfer.State);
        Assert.Equal(DropReasons.Declined, transfer.Reason);
        Assert.Empty(Directory.GetFileSystemEntries(this.folder));
    }

    [Fact]
    public async Task TrustedOnlyAndOffSayWhy()
    {
        this.decide = (_, _) => Task.FromResult(DropDecision.TrustedOnly);
        var trusted = await this.SendAsync([this.Write("e.bin", 10)], cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(DropReasons.TrustedOnly, trusted.Reason);

        this.decide = (_, _) => Task.FromResult(DropDecision.Off);
        var off = await this.SendAsync([this.Write("f.bin", 10)], cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(DropReasons.Off, off.Reason);
    }

    [Fact]
    public async Task AReceiverThatIsntWhoItWasFoundAsIsNotSentTo()
    {
        var impostor = DropIdentity.Create().Fingerprint;
        var transfer = await this.SendAsync([this.Write("g.bin", 10)], this.Peer(impostor), TestContext.Current.CancellationToken);

        Assert.Equal(DropTransferState.Failed, transfer.State);
        Assert.Equal(DropReasons.Unreachable, transfer.Reason);
        Assert.Empty(Directory.GetFileSystemEntries(this.folder));
    }

    [Fact]
    public async Task AFolderArrivesUnpacked()
    {
        var source = Path.Combine(this.outbox, "Photos");
        Directory.CreateDirectory(Path.Combine(source, "2026"));
        File.WriteAllText(Path.Combine(source, "one.txt"), "one");
        File.WriteAllText(Path.Combine(source, "2026", "two.txt"), "two");

        var transfer = await this.SendAsync([source], cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(DropTransferState.Done, transfer.State);
        Assert.Equal("one", File.ReadAllText(Path.Combine(this.folder, "Photos", "one.txt")));
        Assert.Equal("two", File.ReadAllText(Path.Combine(this.folder, "Photos", "2026", "two.txt")));
    }

    [Fact]
    public async Task ANameAlreadyThereGetsAFreeOne()
    {
        File.WriteAllText(Path.Combine(this.folder, "same.txt"), "old");
        await this.SendAsync([this.Write("same.txt", 5)], cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal("old", File.ReadAllText(Path.Combine(this.folder, "same.txt")));
        Assert.True(File.Exists(Path.Combine(this.folder, "same (2).txt")));
    }

    static void TryDelete(string path)
    {
        try
        {
            Directory.Delete(path, true);
        }
        catch (IOException)
        {
        }
    }
}
