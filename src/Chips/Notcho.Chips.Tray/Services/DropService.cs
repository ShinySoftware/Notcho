using System.Globalization;
using Microsoft.Extensions.Logging;
using Shiny;
using Shiny.Net.Discovery;
using Notcho.Drop;

namespace Notcho.Services;

/// <summary>A machine whose files are accepted without asking.</summary>
public sealed record DropTrustedMachine(string Fingerprint, string Name, DateTimeOffset Trusted);

/// <summary>
/// Notcho Drop: files sent from this tray to another Notcho nearby, and taken from them. While receiving isn't off,
/// this install is advertised on the local network (mDNS) with its identity's fingerprint, and a server takes offers:
/// a trusted machine's are accepted at once, anyone else's wait for <see cref="Answer"/> in the notch. While the
/// "Send to…" picker is open, the others are browsed for. Everything here changes on the main thread.
/// </summary>
[Singleton]
public sealed class DropService
{
    /// <summary>How long a finished transfer stays in the tray, saying how it went.</summary>
    static readonly TimeSpan FinishedShown = TimeSpan.FromSeconds(10);
    static readonly TimeSpan AskFor = TimeSpan.FromSeconds(60);
    /// <summary>How long a computer files are sent to without the picker is looked for on the network.</summary>
    static readonly TimeSpan FindFor = TimeSpan.FromSeconds(6);
    const int MaxTransfersKept = 4;

    readonly DropSettings settings;
    readonly Secrets secrets;
    readonly FileTrayService tray;
    readonly IMdnsManager? mdns;
    readonly INotchoPairing? pairing;
    readonly IDispatcher dispatcher;
    readonly TimeProvider time;
    readonly ILogger<DropService> logger;
    readonly List<DropTransfer> transfers = [];
    readonly Dictionary<DropTransfer, CancellationTokenSource> sending = [];
    readonly Dictionary<string, DropPeer> peers = [];
    DropIdentity? identity;
    DropServer? server;
    IMdnsPublication? publication;
    CancellationTokenSource? browsing;
    TaskCompletionSource<DropDecision>? asking;
    IDispatcherTimer? clock;
    bool started;
    int restartToken;

    public DropService(DropSettings settings, Secrets secrets, FileTrayService tray, IEnumerable<IMdnsManager> mdns, IEnumerable<INotchoPairing> pairing, IDispatcher dispatcher, TimeProvider time, ILogger<DropService> logger)
    {
        this.pairing = pairing.FirstOrDefault();
        this.settings = settings;
        this.secrets = secrets;
        this.tray = tray;
        this.mdns = mdns.FirstOrDefault();
        this.dispatcher = dispatcher;
        this.time = time;
        this.logger = logger;
    }

    /// <summary>Something the tray shows changed: the others nearby, an offer waiting, a transfer starting or ending. On the main thread.</summary>
    public event EventHandler? Changed;

    /// <summary>Files from another Notcho arrived and went into the tray. On the main thread.</summary>
    public event EventHandler<DropTransfer>? Received;

    /// <summary>This platform can find the others (mDNS is registered).</summary>
    public bool IsSupported => this.mdns != null;

    public bool IsReceiving => this.server?.IsRunning == true;

    /// <summary>Why receiving couldn't start, if it couldn't.</summary>
    public string? Error { get; private set; }

    /// <summary>The name the others see: the one set in Settings, else the computer's.</summary>
    public string Name => this.settings.DropName.Trim() is { Length: > 0 } name ? name : ComputerName;

    /// <summary>The name advertised, which the responder may have changed on a clash ("Allan's Mac (2)").</summary>
    public string? AdvertisedName { get; private set; }

    public static string ComputerName
    {
        get
        {
            var name = Environment.MachineName;
            return name.EndsWith(".local", StringComparison.OrdinalIgnoreCase) ? name[..^6] : name;
        }
    }

    /// <summary>Where received files go: the folder set in Settings, else Downloads.</summary>
    public string Folder => this.settings.DropFolder is { Length: > 0 } folder ? folder : DefaultFolder;

    public static string DefaultFolder
    {
        get
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            // Linux keeps its own name for it, in user-dirs.dirs.
            if (OperatingSystem.IsLinux() && Environment.GetEnvironmentVariable("XDG_DOWNLOAD_DIR") is { Length: > 0 } xdg)
                return xdg.Replace("$HOME", home, StringComparison.Ordinal);
            return Path.Combine(home, "Downloads");
        }
    }

    /// <summary>The others nearby, while browsing: by name, this one left out.</summary>
    public IReadOnlyList<DropPeer> Peers => this.peers.Values.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList();

    public bool IsBrowsing => this.browsing != null;

    /// <summary>The paths the picker is choosing a destination for; null when it's closed.</summary>
    public IReadOnlyList<string>? Picking { get; private set; }

    /// <summary>An offer waiting for <see cref="Answer"/>.</summary>
    public DropOfferRequest? Pending { get; private set; }

    /// <summary>Transfers going, and those finished in the last few seconds: newest first.</summary>
    public IReadOnlyList<DropTransfer> Transfers => this.transfers.ToList();

    public IReadOnlyList<DropTrustedMachine> Trusted => this.settings.DropTrusted
        .Select(ParseTrusted)
        .OfType<DropTrustedMachine>()
        .ToList();

    // ---------------------------------------------------------------------------------------------
    // Receiving
    // ---------------------------------------------------------------------------------------------

    /// <summary>Starts receiving if it's on, and follows Settings from then on. Once, at startup.</summary>
    public void Start()
    {
        if (this.started || !this.IsSupported)
            return;
        this.started = true;
        this.settings.Changed += (_, key) =>
        {
            if (key is nameof(DropSettings.DropReceiving) or nameof(DropSettings.DropName))
                this.Restart();
        };
        this.Restart();
    }

    /// <summary>Receiving set up again to match Settings: started, republished under a new name, or stopped.</summary>
    void Restart()
    {
        var token = ++this.restartToken;
        _ = this.RestartAsync(token);
    }

    async Task RestartAsync(int token)
    {
        try
        {
            await this.StopReceivingAsync();
            if (token != this.restartToken || this.settings.DropReceiving == DropReceiving.Off)
                return;

            var identity = this.Identity();
            var server = new DropServer(new DropServerOptions
            {
                Identity = identity,
                Folder = () => this.Folder,
                Decide = this.DecideAsync,
                Time = this.time,
                Logger = this.logger
            });
            server.TransferChanged += (_, transfer) => this.dispatcher.Dispatch(() => this.OnReceiving(transfer));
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
            var registration = new MdnsServiceRegistration(this.Name, DropProtocol.ServiceType, port)
            {
                TxtRecords = new Dictionary<string, string>
                {
                    [DropProtocol.IdKey] = identity.Id,
                    [DropProtocol.FingerprintKey] = identity.Fingerprint,
                    [DropProtocol.VersionKey] = DropProtocol.Version,
                    [DropProtocol.OsKey] = OsName
                }
            };
            this.publication = await this.mdns!.Publish(registration);
            this.AdvertisedName = this.publication.InstanceName;
            this.Raise();
        }
        catch (Exception ex)
        {
            this.logger.LogError(ex, "Drop couldn't start receiving");
            this.Error = ex.Message;
            this.Raise();
        }
    }

    async Task StopReceivingAsync()
    {
        var publication = this.publication;
        var server = this.server;
        this.publication = null;
        this.server = null;
        this.AdvertisedName = null;
        this.asking?.TrySetResult(DropDecision.Off);
        if (publication != null)
            await publication.DisposeAsync();
        if (server != null)
            await server.DisposeAsync();
    }

    /// <summary>An offer: trusted machines' accepted, others asked about, as Settings says.</summary>
    async Task<DropDecision> DecideAsync(DropOfferRequest offer, CancellationToken cancellationToken)
    {
        var trusted = this.IsTrusted(offer.Fingerprint);
        if (trusted)
        {
            this.dispatcher.Dispatch(() => this.Touch(offer.Fingerprint, offer.SenderName));
            return DropDecision.Accept;
        }
        if (this.settings.DropReceiving == DropReceiving.TrustedOnly)
            return DropDecision.TrustedOnly;
        if (this.settings.DropReceiving == DropReceiving.Off)
            return DropDecision.Off;

        var answer = new TaskCompletionSource<DropDecision>(TaskCreationOptions.RunContinuationsAsynchronously);
        await this.dispatcher.DispatchAsync(() =>
        {
            this.asking = answer;
            this.Pending = offer;
            this.Raise();
        });
        try
        {
            return await answer.Task.WaitAsync(AskFor, cancellationToken);
        }
        catch (TimeoutException)
        {
            return DropDecision.Decline;
        }
        finally
        {
            this.dispatcher.Dispatch(() =>
            {
                if (ReferenceEquals(this.asking, answer))
                {
                    this.asking = null;
                    this.Pending = null;
                    this.Raise();
                }
            });
        }
    }

    /// <summary>The notch's answer to the offer waiting: yes, no, or yes and trust this machine from now on.</summary>
    public void Answer(bool accept, bool trust = false)
    {
        if (this.Pending is { } offer && accept && trust)
            this.Trust(offer.Fingerprint, offer.SenderName);
        this.asking?.TrySetResult(accept ? DropDecision.Accept : DropDecision.Decline);
    }

    void OnReceiving(DropTransfer transfer)
    {
        this.Keep(transfer);
        var arrived = transfer.State == DropTransferState.Done && transfer.Saved.Count > 0;
        if (arrived)
            this.tray.Add(transfer.Saved);
        this.Raise();
        if (arrived)
            this.Received?.Invoke(this, transfer);
    }

    // ---------------------------------------------------------------------------------------------
    // Sending
    // ---------------------------------------------------------------------------------------------

    /// <summary>Opens the picker for these paths: the others nearby are looked for until it closes.</summary>
    public void Pick(IReadOnlyList<string> paths)
    {
        if (!this.IsSupported || paths.Count == 0)
            return;
        this.Picking = paths;
        this.StartBrowsing();
        this.Raise();
    }

    public void ClosePicker()
    {
        if (this.Picking == null)
            return;
        this.Picking = null;
        this.StopBrowsing();
        this.Raise();
    }

    /// <summary>Sends what the picker was opened for to the Notcho picked, and closes the picker.</summary>
    public void SendTo(DropPeer peer)
    {
        if (this.Picking is not { } paths)
            return;
        this.Picking = null;
        this.StopBrowsing();

        var client = new DropClient(this.Identity(), this.Name, this.time, this.logger);
        var transfer = client.Prepare(peer);
        var cancel = new CancellationTokenSource();
        this.sending[transfer] = cancel;
        this.Keep(transfer);
        this.Raise();
        _ = this.SendAsync(client, peer, paths, transfer, cancel);
    }

    async Task SendAsync(DropClient client, DropPeer peer, IReadOnlyList<string> paths, DropTransfer transfer, CancellationTokenSource cancel)
    {
        try
        {
            // The client only touches the transfer; the tray hears about it here, on the main thread.
            await Task.Run(() => client.SendAsync(peer, paths, transfer, () => this.dispatcher.Dispatch(this.Raise), cancel.Token));
        }
        catch (Exception ex)
        {
            this.logger.LogError(ex, "Drop: sending to {Peer} failed", peer.Name);
        }
        finally
        {
            this.dispatcher.Dispatch(() =>
            {
                this.sending.Remove(transfer);
                cancel.Dispose();
                this.Raise();
            });
        }
    }

    /// <summary>
    /// Sends files to the Notcho with this certificate, without the picker: found on the network (for a few seconds at
    /// most), then sent as the picker would, the transfer shown in the tray. True once they've all arrived. For a paired
    /// computer, which takes them without asking where Drop is on for this one.
    /// </summary>
    public async Task<bool> SendToAsync(string fingerprint, IReadOnlyList<string> paths, CancellationToken cancellationToken = default)
    {
        if (!this.IsSupported || paths.Count == 0)
            return false;
        var peer = await this.FindAsync(fingerprint, cancellationToken);
        if (peer == null)
        {
            this.logger.LogInformation("Drop: the computer to send to wasn't found nearby");
            return false;
        }
        var client = new DropClient(this.Identity(), this.Name, this.time, this.logger);
        var transfer = client.Prepare(peer);
        var cancel = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        await this.dispatcher.DispatchAsync(() =>
        {
            this.sending[transfer] = cancel;
            this.Keep(transfer);
            this.Raise();
        });
        await this.SendAsync(client, peer, paths, transfer, cancel);
        return transfer.State == DropTransferState.Done;
    }

    /// <summary>The Notcho nearby with this certificate, looked for until it's found or a few seconds have passed.</summary>
    async Task<DropPeer?> FindAsync(string fingerprint, CancellationToken cancellationToken)
    {
        using var looking = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        looking.CancelAfter(FindFor);
        try
        {
            var config = new MdnsBrowseConfig(DropProtocol.ServiceType) { ResolveServices = true, ResolveTimeout = TimeSpan.FromSeconds(3) };
            await foreach (var result in this.mdns!.Browse(config, looking.Token))
            {
                var found = result.Status == MdnsBrowseStatus.Found ? Peer(result.Service) : null;
                if (found is { Compatible: true } && String.Equals(found.Fingerprint, fingerprint, StringComparison.OrdinalIgnoreCase))
                    return found;
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Drop: looking for a paired computer failed");
        }
        return null;
    }

    /// <summary>Stops a transfer: one being sent is called off on both sides.</summary>
    public void Cancel(DropTransfer transfer)
    {
        if (this.sending.TryGetValue(transfer, out var cancel))
            cancel.Cancel();
    }

    void StartBrowsing()
    {
        if (this.browsing != null || this.mdns == null)
            return;
        this.peers.Clear();
        var cancel = this.browsing = new CancellationTokenSource();
        _ = this.BrowseAsync(this.mdns, cancel.Token);
    }

    void StopBrowsing()
    {
        this.browsing?.Cancel();
        this.browsing?.Dispose();
        this.browsing = null;
        this.peers.Clear();
    }

    async Task BrowseAsync(IMdnsManager manager, CancellationToken cancellationToken)
    {
        var own = this.Identity().Id;
        try
        {
            var config = new MdnsBrowseConfig(DropProtocol.ServiceType) { ResolveServices = true, ResolveTimeout = TimeSpan.FromSeconds(5) };
            await foreach (var result in manager.Browse(config, cancellationToken))
            {
                var service = result.Service;
                var found = result.Status == MdnsBrowseStatus.Found ? Peer(service) : null;
                this.dispatcher.Dispatch(() =>
                {
                    if (cancellationToken.IsCancellationRequested)
                        return;
                    if (found == null)
                        this.peers.Remove(service.FullName);
                    else if (found.Id != own)
                        this.peers[found.Key] = found;
                    this.Raise();
                });
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Drop: looking for other Notchos failed");
        }
    }

    /// <summary>A record as a peer to send to; one without a fingerprint, or of another version, can't be sent to.</summary>
    static DropPeer? Peer(MdnsService service)
    {
        if (!service.IsResolved)
            return null;
        var fingerprint = service.GetTxt(DropProtocol.FingerprintKey) ?? "";
        var version = service.GetTxt(DropProtocol.VersionKey);
        return new DropPeer(
            service.FullName,
            service.GetTxt(DropProtocol.IdKey) ?? service.FullName,
            service.InstanceName,
            fingerprint,
            service.Addresses,
            service.Port,
            service.GetTxt(DropProtocol.OsKey),
            fingerprint.Length > 0 && version == DropProtocol.Version);
    }

    // ---------------------------------------------------------------------------------------------
    // Trust
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// A machine whose files are taken without asking: one trusted here (Drop's own list), or a computer paired through
    /// Notcho pairing with Drop switched on for it. Both are matched on the certificate's fingerprint, which is the same
    /// identity for Drop and pairing.
    /// </summary>
    public bool IsTrusted(string fingerprint)
        => this.Trusted.Any(t => String.Equals(t.Fingerprint, fingerprint, StringComparison.OrdinalIgnoreCase)) || this.IsPairedForDrop(fingerprint);

    bool IsPairedForDrop(string fingerprint)
    {
        var computer = this.pairing?.Computers.FirstOrDefault(c => String.Equals(c.Fingerprint, fingerprint, StringComparison.OrdinalIgnoreCase));
        return computer != null && this.pairing!.IsFeatureOn(computer.Id, DropFeature.FeatureId);
    }

    public void Trust(string fingerprint, string name)
    {
        var others = this.Trusted.Where(t => !String.Equals(t.Fingerprint, fingerprint, StringComparison.OrdinalIgnoreCase));
        var machine = new DropTrustedMachine(fingerprint, name, this.time.GetUtcNow());
        this.settings.DropTrusted = others.Append(machine).Select(Format).ToList();
        this.Raise();
    }

    public void Untrust(string fingerprint)
    {
        this.settings.DropTrusted = this.Trusted
            .Where(t => !String.Equals(t.Fingerprint, fingerprint, StringComparison.OrdinalIgnoreCase))
            .Select(Format)
            .ToList();
        this.Raise();
    }

    /// <summary>A trusted machine sent something: its name kept up to date, as it may have been renamed.</summary>
    void Touch(string fingerprint, string name)
    {
        var known = this.Trusted.FirstOrDefault(t => String.Equals(t.Fingerprint, fingerprint, StringComparison.OrdinalIgnoreCase));
        if (known != null && known.Name != name)
            this.settings.DropTrusted = this.Trusted.Select(t => t == known ? t with { Name = name } : t).Select(Format).ToList();
    }

    static string Format(DropTrustedMachine machine)
        => $"{machine.Fingerprint}|{machine.Name.Replace('|', ' ')}|{machine.Trusted.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture)}";

    static DropTrustedMachine? ParseTrusted(string saved)
    {
        var parts = saved.Split('|');
        if (parts.Length != 3 || parts[0].Length == 0)
            return null;
        var seconds = Int64.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var s) ? s : 0;
        return new DropTrustedMachine(parts[0], parts[1], DateTimeOffset.FromUnixTimeSeconds(seconds));
    }

    // ---------------------------------------------------------------------------------------------
    // The rest
    // ---------------------------------------------------------------------------------------------

    /// <summary>This install's identity, made and kept on first use.</summary>
    DropIdentity Identity()
    {
        if (this.identity != null)
            return this.identity;
        var loaded = DropIdentity.Load(this.secrets.DropIdentity);
        if (loaded == null)
        {
            loaded = DropIdentity.Create();
            this.secrets.DropIdentity = loaded.Export();
        }
        this.identity = loaded;
        return loaded;
    }

    /// <summary>The newest first; finished ones drop off after a few seconds, or when there are too many.</summary>
    void Keep(DropTransfer transfer)
    {
        if (!this.transfers.Contains(transfer))
            this.transfers.Insert(0, transfer);
        while (this.transfers.Count > MaxTransfersKept && this.transfers.LastOrDefault(t => !t.IsActive) is { } old)
            this.transfers.Remove(old);
        this.EnsureClock();
    }

    /// <summary>A second's tick while anything's shown: the speeds worked out, and finished transfers let go in time.</summary>
    void EnsureClock()
    {
        if (this.clock == null)
        {
            this.clock = this.dispatcher.CreateTimer();
            this.clock.Interval = TimeSpan.FromSeconds(1);
            this.clock.Tick += (_, _) => this.Tick();
        }
        if (!this.clock.IsRunning)
            this.clock.Start();
    }

    void Tick()
    {
        var now = this.time.GetUtcNow();
        foreach (var transfer in this.transfers.Where(t => t.IsActive))
            transfer.Sample(now);
        var expired = this.transfers.Where(t => !t.IsActive && !this.Finished.ContainsKey(t)).ToList();
        foreach (var transfer in expired)
            this.Finished[transfer] = now;
        var gone = this.Finished.Where(f => now - f.Value > FinishedShown).Select(f => f.Key).ToList();
        foreach (var transfer in gone)
        {
            this.Finished.Remove(transfer);
            this.transfers.Remove(transfer);
        }
        if (gone.Count > 0)
            this.Raise();
        if (this.transfers.Count == 0)
            this.clock?.Stop();
    }

    /// <summary>When each finished transfer was first seen finished.</summary>
    Dictionary<DropTransfer, DateTimeOffset> Finished { get; } = [];

    static string OsName => OperatingSystem.IsMacOS() ? "macos" : OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsLinux() ? "linux" : "other";

    void Raise() => this.Changed?.Invoke(this, EventArgs.Empty);
}

/// <summary>
/// Notcho Drop as a feature of Notcho pairing: a paired computer with it on is trusted, its files taken without asking,
/// even when only trusted machines may send. On for a new computer, as it's the person's own.
/// </summary>
sealed class DropFeature(DropFeatureLocalized l) : INotchoFeature
{
    /// <summary>Stored with each computer's switches: never renamed.</summary>
    public const string FeatureId = "drop";

    public string Id => FeatureId;
    public string Name => l.Name;
    public string Description => l.Description;
    public string Symbol => "tray.and.arrow.down";
    public bool OnAtFirst => true;
}
