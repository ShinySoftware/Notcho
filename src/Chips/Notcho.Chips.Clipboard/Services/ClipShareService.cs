using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using Shiny;
using Shiny.Net.Discovery;
using Notcho.ClipShare;
using Notcho.Drop;

namespace Notcho.Services;

/// <summary>A Notcho this one shares its clipboard with.</summary>
public sealed record ClipPairedMachine(string Fingerprint, string Id, string Name, DateTimeOffset Paired);

/// <summary>
/// Clipboard sharing: text and images copied here go to the Notchos this one is paired with, and theirs are put on the
/// clipboard here, into the history with the name of the Notcho they came from. While it's on, this install is
/// advertised on the local network (mDNS), a server takes pairings and copies, and the others are browsed for so a copy
/// knows where to go. Pairing is a code shown on one Notcho and typed on the other. Who a Notcho is comes from Notcho
/// Drop's identity, kept under the same name. Everything here changes on the main thread.
/// </summary>
[Singleton]
public sealed class ClipShareService
{
    readonly ClipShareSettings settings;
    readonly Secrets secrets;
    readonly ClipboardService clipboard;
    readonly IMdnsManager? mdns;
    readonly IDispatcher dispatcher;
    readonly TimeProvider time;
    readonly ILogger<ClipShareService> logger;
    readonly Dictionary<string, ClipPeer> peers = [];
    readonly ClipPairingCode code;
    DropIdentity? identity;
    ClipShareServer? server;
    IMdnsPublication? publication;
    CancellationTokenSource? browsing;
    string? lastShared;
    bool started;
    int restartToken;
    // One restart at a time: a stop has to finish before the next start, or an overlapping one leaks an advertisement.
    readonly SemaphoreSlim restarting = new(1, 1);

    public ClipShareService(ClipShareSettings settings, Secrets secrets, ClipboardService clipboard, IEnumerable<IMdnsManager> mdns, IDispatcher dispatcher, TimeProvider time, ILogger<ClipShareService> logger)
    {
        this.settings = settings;
        this.secrets = secrets;
        this.clipboard = clipboard;
        this.mdns = mdns.FirstOrDefault();
        this.dispatcher = dispatcher;
        this.time = time;
        this.logger = logger;
        this.code = new ClipPairingCode(time);
        this.code.Changed += (_, _) => this.dispatcher.Dispatch(this.Raise);
    }

    /// <summary>The others nearby, the paired list, the code or the state changed. On the main thread.</summary>
    public event EventHandler? Changed;

    /// <summary>This platform can find the others (mDNS is registered).</summary>
    public bool IsSupported => this.mdns != null;

    public bool IsOn => this.server?.IsRunning == true && this.server.Port != null;

    /// <summary>Why sharing couldn't start, if it couldn't.</summary>
    public string? Error { get; private set; }

    /// <summary>The name the others see: the one set in Settings, else the computer's.</summary>
    public string Name => this.settings.ClipShareName.Trim() is { Length: > 0 } name ? name : ComputerName;

    /// <summary>The name advertised, which the responder may have changed on a clash.</summary>
    public string? AdvertisedName { get; private set; }

    public static string ComputerName
    {
        get
        {
            var name = Environment.MachineName;
            return name.EndsWith(".local", StringComparison.OrdinalIgnoreCase) ? name[..^6] : name;
        }
    }

    /// <summary>The code another Notcho pairs with, while this one is pairing.</summary>
    public string? PairingCode => this.code.Code;

    public DateTimeOffset PairingExpiresAt => this.code.ExpiresAt;

    public IReadOnlyList<ClipPairedMachine> Paired => this.settings.ClipSharePaired
        .Select(ParsePaired)
        .OfType<ClipPairedMachine>()
        .ToList();

    /// <summary>Notchos nearby sharing their clipboard that this one isn't paired with yet, by name.</summary>
    public IReadOnlyList<ClipPeer> Unpaired => this.peers.Values
        .Where(p => !this.IsPaired(p.Fingerprint))
        .OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
        .ToList();

    /// <summary>A paired Notcho can be reached now: it's on the network, sharing.</summary>
    public bool IsOnline(string fingerprint) => this.PeerFor(fingerprint) != null;

    public bool IsPaired(string fingerprint) => this.Paired.Any(t => Same(t.Fingerprint, fingerprint));

    // ---------------------------------------------------------------------------------------------
    // Starting and stopping
    // ---------------------------------------------------------------------------------------------

    /// <summary>Starts sharing if it's on, and follows Settings from then on. Once, at startup.</summary>
    public void Start()
    {
        if (this.started || !this.IsSupported)
            return;
        this.started = true;
        this.clipboard.Copied += (_, copy) => this.OnCopied(copy);
        this.settings.Changed += (_, key) =>
        {
            if (key is nameof(ClipShareSettings.ClipShareEnabled) or nameof(ClipShareSettings.ClipShareName))
                this.Restart();
        };
        this.Restart();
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
            await this.StopAsync();
            if (token != this.restartToken || !this.settings.ClipShareEnabled)
            {
                this.Raise();
                return;
            }

            var identity = this.Identity();
            var server = new ClipShareServer(new ClipShareServerOptions
            {
                Identity = identity,
                Name = () => this.AdvertisedName ?? this.Name,
                Code = this.code,
                IsPaired = fingerprint => this.pairedFingerprints.Contains(fingerprint),
                Paired = peer => this.dispatcher.Dispatch(() => this.AddPaired(peer)),
                Unpaired = fingerprint => this.dispatcher.Dispatch(() => this.Forget(fingerprint)),
                // Hashed here, on the server's thread: an image can be megabytes, too slow for the main thread.
                Received = received =>
                {
                    var hash = Hash(received.Content);
                    this.dispatcher.Dispatch(() => this.OnReceived(received, hash));
                },
                Time = this.time,
                Logger = this.logger
            });
            this.RefreshPairedFingerprints();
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
            var registration = new MdnsServiceRegistration(this.Name, ClipProtocol.ServiceType, port)
            {
                TxtRecords = new Dictionary<string, string>
                {
                    [ClipProtocol.IdKey] = identity.Id,
                    [ClipProtocol.FingerprintKey] = identity.Fingerprint,
                    [ClipProtocol.VersionKey] = ClipProtocol.Version,
                    [ClipProtocol.OsKey] = OsName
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
            this.logger.LogError(ex, "Clipboard sharing couldn't start");
            this.Error = ex.Message;
            this.Raise();
        }
        finally
        {
            this.restarting.Release();
        }
    }

    async Task StopAsync()
    {
        var publication = this.publication;
        var server = this.server;
        this.publication = null;
        this.server = null;
        this.AdvertisedName = null;
        this.code.Stop();
        this.StopBrowsing();
        if (publication != null)
            await publication.DisposeAsync();
        if (server != null)
            await server.DisposeAsync();
    }

    // ---------------------------------------------------------------------------------------------
    // Sharing
    // ---------------------------------------------------------------------------------------------

    /// <summary>Something copied here: sent to every paired Notcho that's on the network now.</summary>
    void OnCopied(ClipboardCopy copy) => _ = this.ShareAsync(copy);

    async Task ShareAsync(ClipboardCopy copy)
    {
        try
        {
            if (!this.IsOn)
                return;
            var content = copy.Png is { } png ? ClipContent.OfImage(png) : ClipContent.OfText(copy.Text ?? "");
            if (!Fits(content))
                return;
            // Off the main thread: an image can be megabytes. Back on it after, where everything here changes.
            var hash = await Task.Run(() => Hash(content));
            // What just arrived from another Notcho (which some heads report as a copy) or was just sent isn't sent again,
            // so two Notchos never pass the same copy back and forth.
            if (hash == this.lastShared || !this.IsOn)
                return;

            var targets = this.Paired.Select(p => this.PeerFor(p.Fingerprint)).OfType<ClipPeer>().ToList();
            if (targets.Count == 0)
                return;
            // Only once it's really sent: copied with nobody online, it still goes when copied again later.
            this.lastShared = hash;
            var client = new ClipShareClient(this.Identity(), this.AdvertisedName ?? this.Name, this.logger);
            foreach (var peer in targets)
                _ = Task.Run(() => client.SendAsync(peer, content));
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Clipboard sharing: sending a copy failed");
        }
    }

    void OnReceived(ClipReceived received, string hash)
    {
        // Unpaired while it was on its way.
        if (!this.IsPaired(received.Fingerprint))
            return;
        this.lastShared = hash;
        this.Touch(received.Fingerprint, received.SenderName);
        var from = this.Paired.FirstOrDefault(p => Same(p.Fingerprint, received.Fingerprint))?.Name ?? received.SenderName;
        if (received.Content.Png is { } png)
            this.clipboard.ReceiveImage(png, from);
        else if (received.Content.Text is { } text)
            this.clipboard.Receive(text, from);
    }

    static bool Fits(ClipContent content) => content.Png is { } png
        ? png.Length <= ClipProtocol.MaxImageBytes
        : content.Text is { Length: > 0 } text && Encoding.UTF8.GetByteCount(text) <= ClipProtocol.MaxTextBytes;

    static string Hash(ClipContent content)
    {
        var bytes = content.Png ?? Encoding.UTF8.GetBytes(content.Text ?? "");
        return (content.IsImage ? "i:" : "t:") + Convert.ToHexString(SHA256.HashData(bytes));
    }

    // ---------------------------------------------------------------------------------------------
    // Pairing
    // ---------------------------------------------------------------------------------------------

    /// <summary>Shows a code for another Notcho to type, for a few minutes or until it's used.</summary>
    public void BeginPairing()
    {
        if (this.IsOn)
            this.code.Start();
    }

    public void EndPairing() => this.code.Stop();

    /// <summary>Pairs with a Notcho nearby that's showing <paramref name="pairingCode"/>. Null when it worked, else one of <see cref="ClipReasons"/>.</summary>
    public async Task<string?> PairAsync(ClipPeer peer, string pairingCode)
    {
        if (!this.IsOn)
            return ClipReasons.Failed;
        var client = new ClipShareClient(this.Identity(), this.AdvertisedName ?? this.Name, this.logger);
        var result = await Task.Run(() => client.PairAsync(peer, pairingCode));
        if (result.Paired is { } paired)
            this.AddPaired(paired);
        return result.Reason;
    }

    /// <summary>Stops sharing with a Notcho, and tells it so if it's there, so it stops too.</summary>
    public void Unpair(string fingerprint)
    {
        var peer = this.PeerFor(fingerprint);
        this.Forget(fingerprint);
        if (peer != null)
        {
            var client = new ClipShareClient(this.Identity(), this.AdvertisedName ?? this.Name, this.logger);
            _ = Task.Run(() => client.UnpairAsync(peer));
        }
    }

    void AddPaired(ClipPairedPeer peer)
    {
        var others = this.Paired.Where(t => !Same(t.Fingerprint, peer.Fingerprint));
        var machine = new ClipPairedMachine(peer.Fingerprint, peer.Id, peer.Name, this.time.GetUtcNow());
        this.Save(others.Append(machine));
        this.code.Stop();
    }

    void Forget(string fingerprint)
    {
        this.Save(this.Paired.Where(t => !Same(t.Fingerprint, fingerprint)));
        // Its kept connection goes too: unpaired while it was away, or by the other side, nothing else drops it.
        ClipShareClient.Forget(fingerprint);
    }

    /// <summary>A paired Notcho sent something: its name kept up to date, as it may have been renamed.</summary>
    void Touch(string fingerprint, string name)
    {
        var known = this.Paired.FirstOrDefault(t => Same(t.Fingerprint, fingerprint));
        if (known != null && known.Name != name)
            this.Save(this.Paired.Select(t => t == known ? t with { Name = name } : t));
    }

    void Save(IEnumerable<ClipPairedMachine> machines)
    {
        this.settings.ClipSharePaired = machines.Select(Format).ToList();
        this.RefreshPairedFingerprints();
        this.Raise();
    }

    /// <summary>The paired fingerprints, for the server to check on its own threads without touching the settings.</summary>
    volatile HashSet<string> pairedFingerprints = new(StringComparer.OrdinalIgnoreCase);

    void RefreshPairedFingerprints()
        => this.pairedFingerprints = this.Paired.Select(p => p.Fingerprint).ToHashSet(StringComparer.OrdinalIgnoreCase);

    static string Format(ClipPairedMachine machine)
        => $"{machine.Fingerprint}|{machine.Id.Replace('|', ' ')}|{machine.Name.Replace('|', ' ')}|{machine.Paired.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture)}";

    static ClipPairedMachine? ParsePaired(string saved)
    {
        var parts = saved.Split('|');
        if (parts.Length != 4 || parts[0].Length == 0)
            return null;
        var seconds = Int64.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out var s) ? s : 0;
        return new ClipPairedMachine(parts[0], parts[1], parts[2], DateTimeOffset.FromUnixTimeSeconds(seconds));
    }

    static bool Same(string a, string b) => String.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    // ---------------------------------------------------------------------------------------------
    // Finding the others
    // ---------------------------------------------------------------------------------------------

    ClipPeer? PeerFor(string fingerprint) => this.peers.Values.FirstOrDefault(p => p.Compatible && Same(p.Fingerprint, fingerprint));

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
            var config = new MdnsBrowseConfig(ClipProtocol.ServiceType) { ResolveServices = true, ResolveTimeout = TimeSpan.FromSeconds(5) };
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
            this.logger.LogWarning(ex, "Clipboard sharing: looking for other Notchos failed");
        }
    }

    static ClipPeer? Peer(MdnsService service)
    {
        if (!service.IsResolved)
            return null;
        var fingerprint = service.GetTxt(ClipProtocol.FingerprintKey) ?? "";
        var version = service.GetTxt(ClipProtocol.VersionKey);
        return new ClipPeer(
            service.FullName,
            service.GetTxt(ClipProtocol.IdKey) ?? service.FullName,
            service.InstanceName,
            fingerprint,
            service.Addresses,
            service.Port,
            service.GetTxt(ClipProtocol.OsKey),
            fingerprint.Length > 0 && version == ClipProtocol.Version);
    }

    // ---------------------------------------------------------------------------------------------
    // The rest
    // ---------------------------------------------------------------------------------------------

    /// <summary>This install's identity, Notcho Drop's: made and kept on first use by whichever needs it first.</summary>
    DropIdentity Identity()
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

    /// <summary>The secure store's name for the identity: Notcho Drop's, so a Notcho is one machine to the others.</summary>
    const string IdentityKey = "DropIdentity";

    static string OsName => OperatingSystem.IsMacOS() ? "macos" : OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsLinux() ? "linux" : "other";

    void Raise() => this.Changed?.Invoke(this, EventArgs.Empty);
}
