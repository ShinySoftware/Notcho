using System.Globalization;
using Microsoft.Extensions.Logging;
using Shiny;
using Shiny.Net.Discovery;
using Notcho.Chips;
using Notcho.Drop;
using Notcho.Link;

namespace Notcho.Services;

/// <summary>
/// Notcho pairing (<see cref="INotchoPairing"/>): while it's on, this install is advertised on the local network (mDNS),
/// a <see cref="LinkServer"/> takes pairings and features' messages, and the others are browsed for so a message knows
/// where to go. Pairing is a code shown on one computer and typed on the other. The paired computers and each one's
/// switches are kept in <see cref="ComputersSettings"/>; who this computer is comes from Notcho Drop's identity, kept
/// under the same name, so a Notcho is one machine to the others whichever feature is asking.
/// </summary>
/// <remarks>
/// The features and channels are found when first needed, not taken in the constructor: a channel usually needs its
/// feature's service, which needs this one, and the container can't make a circle.
/// </remarks>
[Singleton(AsSelf = true)]
public sealed class NotchoPairingService : INotchoPairing
{
    /// <summary>The secure store's name for the identity: Notcho Drop's, so a Notcho is one machine to the others.</summary>
    public const string IdentityKey = "DropIdentity";

    readonly ComputersSettings settings;
    readonly Secrets secrets;
    readonly IMdnsManager? mdns;
    readonly IDispatcher dispatcher;
    readonly TimeProvider time;
    readonly IServiceProvider services;
    readonly NotchoPairingServiceLocalized l;
    readonly ILogger<NotchoPairingService> logger;
    readonly LinkPairingCode code;
    readonly Lock gate = new();
    /// <summary>The others on the network, by their record's name. Changed on the main thread, read on any under <see cref="gate"/>.</summary>
    readonly Dictionary<string, LinkPeer> peers = [];
    // One restart at a time: a stop has to finish before the next start, or an overlapping one leaks an advertisement.
    readonly SemaphoreSlim restarting = new(1, 1);
    IReadOnlyList<INotchoFeature>? features;
    IReadOnlyList<INotchoChannel>? channels;
    IReadOnlyList<INotchoStream>? streams;
    /// <summary>Every stream open now, either way, so one whose computer or feature goes is closed at once.</summary>
    readonly System.Collections.Concurrent.ConcurrentDictionary<NotchoPipe, byte> pipes = new();
    DropIdentity? identity;
    LinkServer? server;
    IMdnsPublication? publication;
    CancellationTokenSource? browsing;
    bool started;
    int restartToken;
    /// <summary>The paired computers and their switches as read last, for the server's threads to check without parsing the settings.</summary>
    volatile Snapshot known = Snapshot.Empty;
    int raisePending;

    public NotchoPairingService(
        ComputersSettings settings,
        Secrets secrets,
        IEnumerable<IMdnsManager> mdns,
        IDispatcher dispatcher,
        TimeProvider time,
        IServiceProvider services,
        Notcho.Services.NotchoPairingServiceLocalized l,
        ILogger<NotchoPairingService> logger)
    {
        this.settings = settings;
        this.secrets = secrets;
        this.mdns = mdns.FirstOrDefault();
        this.dispatcher = dispatcher;
        this.time = time;
        this.services = services;
        this.l = l;
        this.logger = logger;
        this.code = new LinkPairingCode(time);
        this.code.Changed += (_, _) => this.Raise();
        this.Refresh();
        settings.Changed += (_, key) =>
        {
            if (key is not (nameof(ComputersSettings.ComputersPaired) or nameof(ComputersSettings.ComputersFeatures)))
                return;
            this.Refresh();
            this.Raise();
        };
    }

    public event EventHandler? Changed;

    /// <summary>This platform can find the others (mDNS is registered).</summary>
    public bool IsSupported => this.mdns != null;

    public bool IsOn => this.server?.IsRunning == true && this.server.Port != null;

    public string? Error { get; private set; }

    public string Id => this.Identity().Id;

    /// <summary>The name advertised, which the responder may have changed on a clash; else the one set, else the computer's.</summary>
    public string Name => this.AdvertisedName ?? this.ChosenName;

    /// <summary>The name set in Settings, else the computer's.</summary>
    public string ChosenName => this.settings.ComputersName.Trim() is { Length: > 0 } name ? name : ComputerName;

    public string? AdvertisedName { get; private set; }

    public static string ComputerName
    {
        get
        {
            var name = Environment.MachineName;
            return name.EndsWith(".local", StringComparison.OrdinalIgnoreCase) ? name[..^6] : name;
        }
    }

    public string? Code => this.code.Code;

    public DateTimeOffset CodeExpiresAt => this.code.ExpiresAt;

    public IReadOnlyList<NotchoComputer> Computers => this.known.Paired.Values
        .Select(p => new NotchoComputer(p.Id, p.Name, p.Fingerprint, p.PairedAt, this.PeerFor(p.Fingerprint) != null))
        .OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
        .ToList();

    public IReadOnlyList<NearbyComputer> Nearby
    {
        get
        {
            var paired = this.known.Paired;
            lock (this.gate)
            {
                return this.peers.Values
                    .Select(p => new NearbyComputer(p.Key, p.Name, p.Os, paired.ContainsKey(p.Fingerprint), p.Compatible))
                    .OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
                    .ToList();
            }
        }
    }

    public IReadOnlyList<INotchoFeature> Features => this.AllFeatures.Where(f => f.IsAvailable).ToList();

    IReadOnlyList<INotchoFeature> AllFeatures => this.features ??= this.services.GetServices<INotchoFeature>().DistinctBy(f => f.Id).ToList();

    IReadOnlyList<INotchoChannel> Channels => this.channels ??= this.services.GetServices<INotchoChannel>().DistinctBy(c => c.Id).ToList();

    IReadOnlyList<INotchoStream> Streams => this.streams ??= this.services.GetServices<INotchoStream>().DistinctBy(s => s.Id).ToList();

    public bool IsFeatureOn(string computerId, string featureId)
        => this.known.Switches.TryGetValue((computerId, featureId), out var on)
            ? on
            : this.AllFeatures.FirstOrDefault(f => f.Id == featureId)?.OnAtFirst == true;

    public void Set(string computerId, string featureId, bool on)
    {
        var others = this.known.Switches.Where(s => s.Key != (computerId, featureId));
        this.SaveSwitches(others.Append(new((computerId, featureId), on)));
    }

    // ---------------------------------------------------------------------------------------------
    // Starting and stopping
    // ---------------------------------------------------------------------------------------------

    /// <summary>Goes on the network if it's on, and follows Settings from then on. Once, at startup.</summary>
    public void Start()
    {
        if (this.started || !this.IsSupported)
            return;
        this.started = true;
        this.settings.Changed += (_, key) =>
        {
            if (key is nameof(ComputersSettings.ComputersEnabled) or nameof(ComputersSettings.ComputersName))
                this.Restart();
        };
        this.Restart();
    }

    public async Task StopAsync()
    {
        this.restartToken++;
        await this.restarting.WaitAsync();
        try
        {
            await this.StopServingAsync();
        }
        finally
        {
            this.restarting.Release();
        }
    }

    void Restart()
    {
        var token = ++this.restartToken;
        _ = this.RestartAsync(token);
    }

    async Task RestartAsync(int token)
    {
        await this.restarting.WaitAsync();
        try
        {
            await this.StopServingAsync();
            if (token != this.restartToken || !this.settings.ComputersEnabled)
            {
                this.Raise();
                return;
            }

            var identity = this.Identity();
            var server = new LinkServer(new LinkServerOptions
            {
                Identity = identity,
                Name = () => this.Name,
                Code = this.code,
                IsPaired = fingerprint => this.known.Paired.ContainsKey(fingerprint),
                Paired = peer => this.dispatcher.Dispatch(() => this.AddPaired(peer)),
                Unpaired = fingerprint => this.dispatcher.Dispatch(() => this.Forget(fingerprint)),
                MaxBytes = channel => this.Channels.FirstOrDefault(c => c.Id == channel)?.MaxBytes,
                Allows = this.Allows,
                Received = this.ReceivedAsync,
                AllowsStream = this.AllowsStream,
                Opened = this.OpenedAsync,
                Time = this.time,
                Logger = this.logger
            });
            await server.StartAsync();
            if (token != this.restartToken)
            {
                await server.DisposeAsync();
                return;
            }
            this.server = server;
            if (server.Port is not { } port)
            {
                this.Error = server.Error;
                this.Raise();
                return;
            }

            this.Error = null;
            var registration = new MdnsServiceRegistration(this.ChosenName, LinkProtocol.ServiceType, port)
            {
                TxtRecords = new Dictionary<string, string>
                {
                    [LinkProtocol.IdKey] = identity.Id,
                    [LinkProtocol.FingerprintKey] = identity.Fingerprint,
                    [LinkProtocol.VersionKey] = LinkProtocol.Version,
                    [LinkProtocol.OsKey] = OsName
                }
            };
            var publication = await this.mdns!.Publish(registration);
            // Turned off or renamed while publishing: the next restart owns the server, this advertisement goes.
            if (token != this.restartToken)
            {
                await publication.DisposeAsync();
                return;
            }
            this.publication = publication;
            this.AdvertisedName = publication.InstanceName;
            this.StartBrowsing();
            this.Raise();
        }
        catch (Exception ex)
        {
            this.logger.LogError(ex, "Notcho pairing couldn't start");
            this.Error = ex.Message;
            this.Raise();
        }
        finally
        {
            this.restarting.Release();
        }
    }

    async Task StopServingAsync()
    {
        var publication = this.publication;
        var server = this.server;
        this.publication = null;
        this.server = null;
        this.AdvertisedName = null;
        this.code.Stop();
        this.StopBrowsing();
        await this.ClosePipesAsync(_ => true);
        if (publication != null)
            await publication.DisposeAsync();
        if (server != null)
            await server.DisposeAsync();
    }

    // ---------------------------------------------------------------------------------------------
    // Pairing
    // ---------------------------------------------------------------------------------------------

    public void BeginPairing()
    {
        if (this.IsOn)
            this.code.Start();
    }

    public void EndPairing() => this.code.Stop();

    public async Task<string?> PairAsync(string nearbyKey, string pairingCode)
    {
        LinkPeer? peer;
        lock (this.gate)
            peer = this.peers.GetValueOrDefault(nearbyKey);
        if (!this.IsOn || peer == null)
            return this.l.Failed;
        if (!peer.Compatible)
            return this.l.NeedsNewer;
        var client = new LinkClient(this.Identity(), this.Name, this.logger);
        var result = await Task.Run(() => client.PairAsync(peer, pairingCode));
        if (result.Paired is { } paired)
            this.AddPaired(paired);
        return result.Reason switch
        {
            null => null,
            LinkReasons.WrongCode => this.l.WrongCode,
            LinkReasons.NotPairing => this.l.NotPairingFormat(peer.Name),
            LinkReasons.Unreachable => this.l.UnreachableFormat(peer.Name),
            LinkReasons.Busy => this.l.Busy,
            _ => this.l.Failed
        };
    }

    public void Remove(string computerId)
    {
        var computer = this.known.Paired.Values.FirstOrDefault(p => p.Id == computerId);
        if (computer == null)
            return;
        var peer = this.PeerFor(computer.Fingerprint);
        this.Forget(computer.Fingerprint);
        if (peer != null)
        {
            var client = new LinkClient(this.Identity(), this.Name, this.logger);
            _ = Task.Run(() => client.UnpairAsync(peer));
        }
    }

    public void Adopt(string fingerprint, string id, string name, IEnumerable<string> featureIds)
    {
        if (fingerprint.Length == 0)
            return;
        if (!this.known.Paired.ContainsKey(fingerprint))
            this.AddPaired(new LinkPairedPeer(fingerprint, id, name), this.time.GetUtcNow());
        var computerId = this.known.Paired[fingerprint].Id;
        var turnedOn = featureIds.Select(f => new KeyValuePair<(string, string), bool>((computerId, f), true)).ToList();
        this.SaveSwitches(this.known.Switches.Where(s => turnedOn.All(t => t.Key != s.Key)).Concat(turnedOn));
    }

    void AddPaired(LinkPairedPeer peer) => this.AddPaired(peer, this.time.GetUtcNow());

    /// <summary>
    /// A computer paired: kept by its fingerprint. One already kept under the same id but another certificate (made
    /// again, or someone else claiming it) is replaced, and its switches go with it.
    /// </summary>
    void AddPaired(LinkPairedPeer peer, DateTimeOffset at)
    {
        var id = peer.Id.Length > 0 ? peer.Id : peer.Fingerprint[..Math.Min(16, peer.Fingerprint.Length)];
        var replaced = this.known.Paired.Values.Where(p => p.Id == id && !Same(p.Fingerprint, peer.Fingerprint)).Select(p => p.Id).ToHashSet();
        var others = this.known.Paired.Values.Where(p => !Same(p.Fingerprint, peer.Fingerprint) && p.Id != id);
        var machine = new Paired(peer.Fingerprint, id, peer.Name, at);
        this.settings.ComputersPaired = others.Append(machine).Select(Format).ToList();
        if (replaced.Count > 0)
            this.SaveSwitches(this.known.Switches.Where(s => !replaced.Contains(s.Key.Computer)));
        this.Refresh();
        this.code.Stop();
        this.Raise();
    }

    /// <summary>A computer removed, from either end: nothing it was given is kept, so pairing again starts afresh.</summary>
    void Forget(string fingerprint)
    {
        var gone = this.known.Paired.Values.Where(p => Same(p.Fingerprint, fingerprint)).Select(p => p.Id).ToHashSet();
        this.settings.ComputersPaired = this.known.Paired.Values.Where(p => !Same(p.Fingerprint, fingerprint)).Select(Format).ToList();
        this.SaveSwitches(this.known.Switches.Where(s => !gone.Contains(s.Key.Computer)));
        // Its kept connection goes too: removed while it was away, or by the other side, nothing else drops it.
        LinkClient.Forget(fingerprint);
        this.Refresh();
        this.Raise();
    }

    /// <summary>A paired computer sent something: its name kept up to date, as it may have been renamed.</summary>
    void Touch(string fingerprint, string name)
    {
        if (!this.known.Paired.TryGetValue(fingerprint, out var paired) || paired.Name == name || name == "Notcho")
            return;
        this.settings.ComputersPaired = this.known.Paired.Values.Select(p => p == paired ? p with { Name = name } : p).Select(Format).ToList();
        this.Refresh();
        this.Raise();
    }

    void SaveSwitches(IEnumerable<KeyValuePair<(string Computer, string Feature), bool>> switches)
    {
        this.settings.ComputersFeatures = switches.Select(s => $"{s.Key.Computer}|{s.Key.Feature}|{(s.Value ? "1" : "0")}").ToList();
        this.Refresh();
        this.Raise();
    }

    void Refresh()
    {
        this.known = new Snapshot(
            this.settings.ComputersPaired.Select(ParsePaired).OfType<Paired>().DistinctBy(p => p.Fingerprint, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(p => p.Fingerprint, StringComparer.OrdinalIgnoreCase),
            ParseSwitches(this.settings.ComputersFeatures));
        // A computer removed, or a stream's feature turned off for it: its streams close now, not at their next frame.
        if (!this.pipes.IsEmpty)
            _ = this.ClosePipesAsync(p => !this.known.Paired.ContainsKey(p.Computer.Fingerprint) || !this.IsFeatureOn(p.Computer.Id, p.FeatureId));
    }

    sealed record Paired(string Fingerprint, string Id, string Name, DateTimeOffset PairedAt);

    sealed record Snapshot(IReadOnlyDictionary<string, Paired> Paired, IReadOnlyDictionary<(string Computer, string Feature), bool> Switches)
    {
        public static readonly Snapshot Empty = new(new Dictionary<string, Paired>(), new Dictionary<(string, string), bool>());
    }

    static string Format(Paired machine)
        => $"{machine.Fingerprint}|{machine.Id.Replace('|', ' ')}|{machine.Name.Replace('|', ' ')}|{machine.PairedAt.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture)}";

    static Paired? ParsePaired(string saved)
    {
        var parts = saved.Split('|');
        if (parts.Length != 4 || parts[0].Length == 0 || parts[1].Length == 0)
            return null;
        var seconds = Int64.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out var s) ? s : 0;
        return new Paired(parts[0], parts[1], parts[2], DateTimeOffset.FromUnixTimeSeconds(seconds));
    }

    /// <summary>The stored switches, a line that can't be read left out; the last of two for one computer and feature wins.</summary>
    internal static IReadOnlyDictionary<(string Computer, string Feature), bool> ParseSwitches(IEnumerable<string> lines)
    {
        var switches = new Dictionary<(string, string), bool>();
        foreach (var parts in lines.Select(l => l.Split('|')).Where(p => p.Length == 3 && p[0].Length > 0 && p[1].Length > 0))
            switches[(parts[0], parts[1])] = parts[2] == "1";
        return switches;
    }

    static bool Same(string a, string b) => String.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    // ---------------------------------------------------------------------------------------------
    // Features' messages
    // ---------------------------------------------------------------------------------------------

    /// <summary>A paired computer may send on a channel: its feature is one this computer has, and on for that computer.</summary>
    bool Allows(string fingerprint, string channelId)
    {
        if (!this.known.Paired.TryGetValue(fingerprint, out var paired))
            return false;
        var channel = this.Channels.FirstOrDefault(c => c.Id == channelId);
        var feature = this.AllFeatures.FirstOrDefault(f => f.Id == channel?.FeatureId);
        return feature is { IsAvailable: true } && this.IsFeatureOn(paired.Id, feature.Id);
    }

    async Task<byte[]?> ReceivedAsync(LinkMessage message, CancellationToken cancellationToken)
    {
        // Checked again: removed, or the feature turned off, since the server asked.
        if (!this.Allows(message.Fingerprint, message.Channel) || !this.known.Paired.TryGetValue(message.Fingerprint, out var paired))
            return null;
        var channel = this.Channels.First(c => c.Id == message.Channel);
        this.dispatcher.Dispatch(() => this.Touch(message.Fingerprint, message.SenderName));
        var from = new NotchoComputer(paired.Id, paired.Name, paired.Fingerprint, paired.PairedAt, true);
        return await channel.ReceiveAsync(from, message.Body, cancellationToken);
    }

    public async Task<byte[]?> SendAsync(string computerId, string channelId, byte[] body, CancellationToken cancellationToken = default)
    {
        var paired = this.known.Paired.Values.FirstOrDefault(p => p.Id == computerId);
        var channel = this.Channels.FirstOrDefault(c => c.Id == channelId);
        // Only what this computer has on for it leaves: the other end checks its own switch too.
        if (!this.IsOn || paired == null || channel == null || !this.IsFeatureOn(computerId, channel.FeatureId) || body.Length > channel.MaxBytes)
            return null;
        var peer = this.PeerFor(paired.Fingerprint);
        if (peer == null)
            return null;
        var client = new LinkClient(this.Identity(), this.Name, this.logger);
        var result = await Task.Run(() => client.SendAsync(peer, channelId, body, cancellationToken), cancellationToken);
        if (result.Reason != null)
            this.logger.LogInformation("Notcho pairing: {Computer} turned away a message on {Channel}: {Reason}", paired.Name, channelId, result.Reason);
        return result.Reply;
    }

    // ---------------------------------------------------------------------------------------------
    // Features' streams
    // ---------------------------------------------------------------------------------------------

    /// <summary>A paired computer may open a stream: its feature is one this computer has, and on for that computer.</summary>
    bool AllowsStream(string fingerprint, string streamId)
    {
        if (!this.known.Paired.TryGetValue(fingerprint, out var paired))
            return false;
        var stream = this.Streams.FirstOrDefault(s => s.Id == streamId);
        var feature = this.AllFeatures.FirstOrDefault(f => f.Id == stream?.FeatureId);
        return feature is { IsAvailable: true } && this.IsFeatureOn(paired.Id, feature.Id);
    }

    async Task OpenedAsync(LinkPipe link, string senderName, CancellationToken cancellationToken)
    {
        if (!this.AllowsStream(link.Fingerprint, link.Stream) || !this.known.Paired.TryGetValue(link.Fingerprint, out var paired))
            return;
        var stream = this.Streams.First(s => s.Id == link.Stream);
        this.dispatcher.Dispatch(() => this.Touch(link.Fingerprint, senderName));
        var from = new NotchoComputer(paired.Id, paired.Name, paired.Fingerprint, paired.PairedAt, true);
        await using var pipe = this.Track(new NotchoPipe(link, from, stream.FeatureId, this.pipes));
        await stream.AcceptAsync(from, pipe, cancellationToken);
    }

    public async Task<INotchoPipe?> OpenStreamAsync(string computerId, string streamId, CancellationToken cancellationToken = default)
    {
        var paired = this.known.Paired.Values.FirstOrDefault(p => p.Id == computerId);
        var stream = this.Streams.FirstOrDefault(s => s.Id == streamId);
        // Only what this computer has on for it opens: the other end checks its own switch too.
        if (!this.IsOn || paired == null || stream == null || !this.IsFeatureOn(computerId, stream.FeatureId))
            return null;
        var peer = this.PeerFor(paired.Fingerprint);
        if (peer == null)
            return null;
        var client = new LinkClient(this.Identity(), this.Name, this.logger);
        var result = await Task.Run(() => client.OpenStreamAsync(peer, streamId, cancellationToken), cancellationToken);
        if (result.Pipe is not { } link)
        {
            this.logger.LogInformation("Notcho pairing: {Computer} turned away the {Stream} stream: {Reason}", paired.Name, streamId, result.Reason);
            return null;
        }
        var computer = new NotchoComputer(paired.Id, paired.Name, paired.Fingerprint, paired.PairedAt, true);
        return this.Track(new NotchoPipe(link, computer, stream.FeatureId, this.pipes));
    }

    /// <summary>A pipe kept with the open ones; closed at once if its computer or feature went while it was opening.</summary>
    NotchoPipe Track(NotchoPipe pipe)
    {
        this.pipes[pipe] = 0;
        if (!this.known.Paired.ContainsKey(pipe.Computer.Fingerprint) || !this.IsFeatureOn(pipe.Computer.Id, pipe.FeatureId))
            _ = pipe.DisposeAsync().AsTask();
        return pipe;
    }

    async Task ClosePipesAsync(Func<NotchoPipe, bool> which)
    {
        var closing = this.pipes.Keys.Where(which).ToList();
        foreach (var pipe in closing)
            await pipe.DisposeAsync();
    }

    /// <summary>A link's pipe as a feature sees it: the computer on the other end, and out of the open list once closed.</summary>
    sealed class NotchoPipe(LinkPipe link, NotchoComputer computer, string featureId, System.Collections.Concurrent.ConcurrentDictionary<NotchoPipe, byte> open) : INotchoPipe
    {
        public NotchoComputer Computer => computer;
        public string FeatureId => featureId;
        public bool IsOpen => link.IsOpen;
        public CancellationToken Closed => link.Closed;

        public ValueTask<bool> SendAsync(ReadOnlyMemory<byte> frame, CancellationToken cancellationToken = default)
            => frame.Length > INotchoPipe.MaxFrameBytes ? ValueTask.FromResult(false) : link.SendAsync(frame, cancellationToken);

        public IAsyncEnumerable<ReadOnlyMemory<byte>> ReceiveAllAsync(CancellationToken cancellationToken = default) => link.ReceiveAllAsync(cancellationToken);

        public async ValueTask DisposeAsync()
        {
            open.TryRemove(this, out _);
            await link.DisposeAsync();
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Finding the others
    // ---------------------------------------------------------------------------------------------

    LinkPeer? PeerFor(string fingerprint)
    {
        lock (this.gate)
            return this.peers.Values.FirstOrDefault(p => p.Compatible && Same(p.Fingerprint, fingerprint));
    }

    void StartBrowsing()
    {
        if (this.browsing != null || this.mdns == null)
            return;
        lock (this.gate)
            this.peers.Clear();
        var cancel = this.browsing = new CancellationTokenSource();
        _ = this.BrowseAsync(this.mdns, cancel.Token);
    }

    void StopBrowsing()
    {
        this.browsing?.Cancel();
        this.browsing?.Dispose();
        this.browsing = null;
        lock (this.gate)
            this.peers.Clear();
    }

    async Task BrowseAsync(IMdnsManager manager, CancellationToken cancellationToken)
    {
        var own = this.Identity().Id;
        try
        {
            var config = new MdnsBrowseConfig(LinkProtocol.ServiceType) { ResolveServices = true, ResolveTimeout = TimeSpan.FromSeconds(5) };
            await foreach (var result in manager.Browse(config, cancellationToken))
            {
                var service = result.Service;
                var found = result.Status == MdnsBrowseStatus.Found ? Peer(service) : null;
                this.dispatcher.Dispatch(() => this.Found(service.FullName, found, own, cancellationToken));
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Notcho pairing: looking for other Notchos failed");
        }
    }

    /// <summary>A record came or went; raised only when the list (or a peer's address) changed, not for every repeat.</summary>
    void Found(string fullName, LinkPeer? found, string own, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
            return;
        bool changed;
        lock (this.gate)
        {
            if (found == null)
            {
                changed = this.peers.Remove(fullName);
            }
            else if (found.Id == own)
            {
                changed = false;
            }
            else
            {
                changed = !this.peers.TryGetValue(found.Key, out var was) || !Equivalent(was, found);
                this.peers[found.Key] = found;
            }
        }
        if (changed)
            this.Raise();
    }

    static bool Equivalent(LinkPeer a, LinkPeer b)
        => a.Id == b.Id && a.Name == b.Name && a.Fingerprint == b.Fingerprint && a.Port == b.Port && a.Os == b.Os
            && a.Compatible == b.Compatible && a.Addresses.SequenceEqual(b.Addresses);

    static LinkPeer? Peer(MdnsService service)
    {
        if (!service.IsResolved)
            return null;
        var fingerprint = service.GetTxt(LinkProtocol.FingerprintKey) ?? "";
        var version = service.GetTxt(LinkProtocol.VersionKey);
        return new LinkPeer(
            service.FullName,
            service.GetTxt(LinkProtocol.IdKey) ?? service.FullName,
            service.InstanceName,
            fingerprint,
            service.Addresses,
            service.Port,
            service.GetTxt(LinkProtocol.OsKey),
            fingerprint.Length > 0 && version == LinkProtocol.Version);
    }

    // ---------------------------------------------------------------------------------------------
    // The rest
    // ---------------------------------------------------------------------------------------------

    /// <summary>This install's identity, Notcho Drop's: made and kept on first use by whichever needs it first.</summary>
    DropIdentity Identity()
    {
        lock (this.gate)
        {
            if (this.identity != null)
                return this.identity;
            var loaded = DropIdentity.Load(this.secrets.Get(IdentityKey));
            if (loaded == null)
            {
                loaded = DropIdentity.Create();
                this.secrets.Set(IdentityKey, loaded.Export());
            }
            this.identity = loaded;
            return loaded;
        }
    }

    static string OsName => OperatingSystem.IsMacOS() ? "macos" : OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsLinux() ? "linux" : "other";

    /// <summary>
    /// Raises <see cref="Changed"/> on the main thread, once for a burst: a pairing writes the paired list and the switches
    /// together, and the page is built again only once for both.
    /// </summary>
    void Raise()
    {
        if (Interlocked.Exchange(ref this.raisePending, 1) != 0)
            return;
        this.dispatcher.Dispatch(() =>
        {
            Volatile.Write(ref this.raisePending, 0);
            this.Changed?.Invoke(this, EventArgs.Empty);
        });
    }
}
