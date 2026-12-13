using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Shiny;
using Notcho.Deck.Modules;
using Notcho.Deck.Server;

namespace Notcho.Services.Deck;

/// <summary>
/// The deck on phones: turned on and off from the notch, the pairing code and QR, the paired phones, and
/// asking before a new one pairs. Everything it raises is on the main thread.
/// </summary>
[Singleton]
public sealed class DeckRemote : IDisposable
{
    static readonly TimeSpan ApprovalTimeout = TimeSpan.FromSeconds(60);

    readonly DeckService deck;
    readonly DeckSettings settings;
    readonly IDispatcher dispatcher;
    readonly TimeProvider time;
    readonly ILogger<DeckRemote> logger;
    readonly DeckServer server;
    readonly Secrets secrets;
    readonly IChipHost chips;
    readonly InputModule inputModule;
    readonly DeckNeighbours neighbours;
    readonly PhoneGrants grants;
    IDispatcherTimer? clock;
    DateTimeOffset lastActivity;
    TaskCompletionSource<bool>? approval;

    public DeckRemote(DeckService deck, DeckInput input, DeckGamepads gamepads, InputModule inputModule, DeckNeighbours neighbours, PhoneGrants grants, IChipHost chips, DeckSettings settings, Secrets secrets, IDispatcher dispatcher, TimeProvider time, ILogger<DeckRemote> logger)
    {
        this.deck = deck;
        this.Input = input;
        this.inputModule = inputModule;
        this.neighbours = neighbours;
        this.grants = grants;
        this.chips = chips;
        this.settings = settings;
        this.dispatcher = dispatcher;
        this.time = time;
        this.logger = logger;
        this.secrets = secrets;
        this.server = new DeckServer(deck, new SettingsDeviceStore(settings, secrets), new DeckServerOptions
        {
            ComputerName = deck.ComputerName,
            Time = time,
            Logger = logger,
            ApprovePairing = this.ApproveAsync,
            HiddenPages = settings.HiddenPhonePages,
            OtherComputers = () => neighbours.Computers,
            Allows = grants.IsAllowed
        });
        // A phone refused a page in Settings ▸ Paired Devices leaves it at once.
        grants.Changed += (_, _) =>
        {
            this.server.RefreshGrants();
            this.OnMain(() => this.Changed?.Invoke(this, EventArgs.Empty));
        };
        this.Gamepads = gamepads;
        input.AccessChanged += (_, _) => this.OnMain(() => this.Changed?.Invoke(this, EventArgs.Empty));
        // Who's driving lives in the Remote page's module now: a phone allowed or refused there changes the notch.
        inputModule.DrivingChanged += (_, _) => this.OnMain(() => this.Changed?.Invoke(this, EventArgs.Empty));
        this.server.Changed += (_, _) => this.OnMain(() =>
        {
            // A phone coming or going is activity too: the last one leaving starts the time alone afresh.
            this.lastActivity = this.time.GetUtcNow();
            this.Changed?.Invoke(this, EventArgs.Empty);
        });
        this.server.Pairing.Changed += (_, _) => this.OnMain(() => this.Changed?.Invoke(this, EventArgs.Empty));
        this.server.Paired += (_, device) => this.OnMain(() =>
        {
            this.LastPaired = (device.Name, this.time.GetUtcNow());
            this.Paired?.Invoke(this, device);
        });
        // HTTPS turned on or off while Remote is on: it starts again the other way.
        settings.Changed += (_, key) =>
        {
            if (key == nameof(DeckSettings.DeckUseHttps) && this.IsOn)
                _ = this.RestartAsync();
            // A page hidden or shown from Settings leaves or reaches the phones at once, without starting over.
            // Announced to other Notchos, or kept to itself, from now.
            if (key == nameof(DeckSettings.DeckNearby) && this.IsOn)
                _ = this.AnnounceAsync();
            if (key == nameof(DeckSettings.HiddenPhonePages))
            {
                this.server.Options.HiddenPages = settings.HiddenPhonePages;
                this.server.RefreshPages();
            }
        };
    }

    /// <summary>Paired phones as game controllers.</summary>
    public DeckGamepads Gamepads { get; }

    public bool IsOn => this.server.Status is DeckServerStatus.Running or DeckServerStatus.Starting;

    public DeckServerStatus Status => this.server.Status;

    public string? Error => this.server.Error;

    /// <summary>The port phones use: HTTPS's while it's on.</summary>
    public int? Port => this.server.PhonePort;

    /// <summary>Whether Remote is serving over HTTPS now.</summary>
    public bool IsHttps => this.server.IsHttps;

    /// <summary>The certificate HTTPS uses, once there is one (it's made the first time HTTPS is used).</summary>
    public X509Certificate2? Certificate { get; private set; }

    /// <summary>The certificate's fingerprint, for checking it's this computer's on a phone.</summary>
    public string? CertificateFingerprint => this.Certificate is { } c ? DeckCertificate.Fingerprint(c) : null;

    /// <summary>Where a phone downloads the certificate to trust it, while serving over HTTPS.</summary>
    /// <summary>Over plain HTTP, so a phone can fetch it before it trusts it.</summary>
    public string? CertificateUrl => this.IsHttps && this.server.Port is { } port && this.Addresses.FirstOrDefault() is { } address ? address.Url(port).TrimEnd('/') + DeckServer.CertificatePath : null;

    /// <summary>This computer's Bonjour name, which phones on the network can use instead of the address.</summary>
    public string LocalName { get; } = LocalHostName();

    public string? PairingCode => this.server.Pairing.Code;

    public DateTimeOffset PairingExpiresAt => this.server.Pairing.ExpiresAt;

    public IReadOnlyList<DeckDevice> Devices => this.server.Devices;

    public IReadOnlyCollection<string> ConnectedDeviceIds => this.server.ConnectedDeviceIds;

    public int ConnectedCount => this.ConnectedDeviceIds.Count;

    /// <summary>Mouse and keyboard from paired phones.</summary>
    public DeckInput Input { get; }

    /// <summary>The paired phones moving the pointer and typing now.</summary>
    public IReadOnlyList<DeckDevice> Driving
    {
        get
        {
            var ids = this.inputModule.DrivingDeviceIds;
            return this.Devices.Where(d => ids.Contains(d.Id)).ToList();
        }
    }

    /// <summary>The running chips' phone page modules, for Settings ▸ Deck ▸ Phone pages.</summary>
    public IReadOnlyList<IDeckPageModule> PhonePages => this.chips.DeckPages;

    /// <summary>Whether the user hid a module's page from phones.</summary>
    public bool IsPageHidden(string moduleId) => this.settings.HiddenPhonePages.Contains(moduleId);

    /// <summary>Hides a module's page from phones, or shows it again.</summary>
    public void HidePage(string moduleId, bool hide)
    {
        var hidden = this.settings.HiddenPhonePages.Where(id => id != moduleId).ToList();
        if (hide)
            hidden.Add(moduleId);
        this.settings.HiddenPhonePages = hidden.ToArray();
    }

    /// <summary>Stops every phone driving the mouse and keyboard: turns them off until they're turned on again.</summary>
    public void StopInput() => this.settings.DeckInputEnabled = false;

    /// <summary>The phone waiting to be allowed, when Ask before pairing is on.</summary>
    public string? PendingPairing { get; private set; }

    /// <summary>The last phone to pair, and when: the notch says so for a moment.</summary>
    public (string Name, DateTimeOffset At)? LastPaired { get; private set; }

    public static bool HasWebApp => DeckServer.HasWebApp;

    /// <summary>The local network addresses a phone can reach the deck on, while it's on.</summary>
    public IReadOnlyList<DeckAddress> Addresses => this.IsOn ? DeckNetwork.LanAddresses() : [];

    /// <summary>The address to show and put in the QR code.</summary>
    public string? Url => this.Port is { } port && this.Addresses.FirstOrDefault() is { } address ? address.Url(port, this.IsHttps) : null;

    /// <summary>The address by this computer's .local name, which stays the same when the network gives it a new address.</summary>
    public string? LocalUrl => this.Port is { } port ? $"{(this.IsHttps ? "https" : "http")}://{this.LocalName}:{port}/" : null;

    /// <summary>What the QR code holds: the address, with the pairing code, so scanning pairs straight away.</summary>
    public string? PairingUrl => this.Url is { } url && this.PairingCode is { } code ? $"{url}#pair={code}" : this.Url;

    /// <summary>Anything above changed.</summary>
    public event EventHandler? Changed;

    public event EventHandler<DeckDevice>? Paired;

    public async Task TurnOnAsync()
    {
        if (this.IsOn)
            return;
        this.server.Options.Port = (int)this.settings.DeckPort;
        this.server.Options.Certificate = this.settings.DeckUseHttps ? this.LoadCertificate() : null;
        // The running chips' modules, read as the server starts: Remote at launch waits for every chip to have started.
        this.server.Options.Pages = this.chips.DeckPages;
        this.server.Options.HiddenPages = this.settings.HiddenPhonePages;
        this.lastActivity = this.time.GetUtcNow();
        await this.server.StartAsync();
        if (this.server.Status != DeckServerStatus.Running)
            return;

        // While it's on, the deck is read every second so a timer's countdown or a track's position
        // reaches the phones, and Remote turns itself off once it's been left alone long enough.
        await this.AnnounceAsync();
        this.clock = this.dispatcher.CreateTimer();
        this.clock.Interval = TimeSpan.FromSeconds(1);
        this.clock.Tick += (_, _) => this.OnTick();
        this.clock.Start();
    }

    public async Task TurnOffAsync()
    {
        this.clock?.Stop();
        this.clock = null;
        this.approval?.TrySetResult(false);
        await this.neighbours.StopAsync();
        await this.server.StopAsync();
    }

    /// <summary>Tells other Notchos this deck is here (and listens for theirs), on the port phones use.</summary>
    Task AnnounceAsync() => this.Port is { } port ? this.neighbours.StartAsync(this.deck.ComputerName, port, this.IsHttps) : Task.CompletedTask;

    public Task ToggleAsync() => this.IsOn ? this.TurnOffAsync() : this.TurnOnAsync();

    async Task RestartAsync()
    {
        await this.TurnOffAsync();
        await this.TurnOnAsync();
    }

    /// <summary>
    /// This computer's certificate, made if there isn't one yet: shared with the Share tab, so one certificate
    /// is all a phone or browser ever has to trust.
    /// </summary>
    public X509Certificate2? EnsureCertificate() => this.Certificate ?? this.LoadCertificate();

    /// <summary>
    /// The kept certificate, or a new one when there's none, it can't be read, or it's about to expire.
    /// A new one has to be trusted on each phone again.
    /// </summary>
    X509Certificate2? LoadCertificate()
    {
        var now = this.time.GetUtcNow();
        // The one in hand while it's still good: each start used to read a fresh copy and drop the last undisposed. It
        // isn't disposed when replaced either, as ContactDAV and Share may still be serving it.
        if (this.Certificate is { } current && this.StillGood(current, now))
            return current;
        var kept = this.secrets.DeckCertificate is { } text ? Decode(text) : null;
        // Kept while it still names this computer: a renamed one needs a certificate with its new name.
        if (kept != null && this.StillGood(kept, now))
            return this.Certificate = kept;
        // Read only to be found stale, and never handed out.
        kept?.Dispose();
        return this.Certificate = this.MakeCertificate(now);
    }

    bool StillGood(X509Certificate2 certificate, DateTimeOffset now)
        => !DeckCertificate.NeedsRenewal(certificate, now) && DeckCertificate.Names(certificate).Contains(this.LocalName, StringComparer.OrdinalIgnoreCase);

    X509Certificate2? MakeCertificate(DateTimeOffset now)
    {
        try
        {
            var certificate = DeckCertificate.Create(this.LocalName, DeckNetwork.LanAddresses().Select(a => a.Address), now);
            this.secrets.DeckCertificate = Convert.ToBase64String(DeckCertificate.Export(certificate));
            this.logger.LogInformation("Made a new certificate for Remote, {Fingerprint}", DeckCertificate.Fingerprint(certificate));
            return certificate;
        }
        catch (Exception ex) when (ex is System.Security.Cryptography.CryptographicException or PlatformNotSupportedException)
        {
            this.logger.LogError(ex, "Couldn't make a certificate for Remote; serving over HTTP");
            return null;
        }
    }

    static X509Certificate2? Decode(string text)
    {
        try
        {
            return DeckCertificate.Load(Convert.FromBase64String(text));
        }
        catch (FormatException)
        {
            return null;
        }
    }

    /// <summary>
    /// A new certificate, for when this computer's address has changed (the old one names the old address)
    /// or it should be replaced. Every phone has to trust the new one.
    /// </summary>
    public async Task NewCertificateAsync()
    {
        this.Certificate = this.MakeCertificate(this.time.GetUtcNow());
        if (this.IsOn && this.settings.DeckUseHttps)
            await this.RestartAsync();
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// The name Bonjour answers for, with .local. On macOS that's the local host name, which macOS renames
    /// ("Name-2") when another computer has it, so it's asked for rather than guessed. Elsewhere the computer's
    /// name; never the DNS host name, which can be a "name.localdomain" from the router.
    /// </summary>
    static string LocalHostName()
    {
        var name = OperatingSystem.IsMacOS() ? MacLocalHostName() : null;
        return (name ?? Environment.MachineName.Split('.')[0]) + ".local";
    }

    static string? MacLocalHostName()
    {
        try
        {
            var info = new System.Diagnostics.ProcessStartInfo("/usr/sbin/scutil") { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
            info.ArgumentList.Add("--get");
            info.ArgumentList.Add("LocalHostName");
            using var process = System.Diagnostics.Process.Start(info);
            var output = process?.StandardOutput.ReadToEnd().Trim();
            process?.WaitForExit(2000);
            return String.IsNullOrEmpty(output) ? null : output;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return null;
        }
    }

    public void StartIfAskedAtLaunch()
    {
        if (this.settings.DeckRemoteAtLaunch)
            _ = this.TurnOnAsync();
    }

    /// <summary>A new code now, the old one stops working.</summary>
    public void NewCode() => this.server.Pairing.Rotate();

    /// <summary>Removes a phone, and what it was given with it: pairing again starts afresh.</summary>
    public void Revoke(string deviceId)
    {
        this.server.Revoke(deviceId);
        this.grants.Forget(deviceId);
    }

    public void RevokeAll()
    {
        this.server.RevokeAll();
        this.grants.ForgetAll();
    }

    /// <summary>Answers the Allow / Deny the notch shows for <see cref="PendingPairing"/>.</summary>
    public void Approve(bool allow) => this.approval?.TrySetResult(allow);

    void OnTick()
    {
        this.deck.Refresh();
        this.Input.CheckTrust();
        // A phone connected counts as activity: the time alone starts when the last one goes, not when it came.
        if (this.ConnectedCount > 0)
            this.lastActivity = this.time.GetUtcNow();
        var minutes = this.settings.DeckRemoteAutoOff;
        if (minutes <= 0 || this.ConnectedCount > 0 || this.PendingPairing != null)
            return;
        if (this.time.GetUtcNow() - this.lastActivity >= TimeSpan.FromMinutes(minutes))
        {
            this.logger.LogInformation("Remote turned itself off after {Minutes} minutes with no phone connected", minutes);
            _ = this.TurnOffAsync();
        }
    }

    /// <summary>Asks on the notch, when Ask before pairing is on; any phone that gave the right code otherwise.</summary>
    async Task<bool> ApproveAsync(string deviceName, CancellationToken cancellationToken)
    {
        if (!this.settings.DeckAskBeforePairing)
            return true;

        var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        await this.dispatcher.DispatchAsync(() =>
        {
            this.approval?.TrySetResult(false);
            this.approval = answer;
            this.PendingPairing = deviceName;
            this.Changed?.Invoke(this, EventArgs.Empty);
        });

        try
        {
            return await answer.Task.WaitAsync(ApprovalTimeout, cancellationToken);
        }
        catch (Exception ex) when (ex is TimeoutException or OperationCanceledException)
        {
            return false;
        }
        finally
        {
            this.OnMain(() =>
            {
                if (this.approval == answer)
                {
                    this.approval = null;
                    this.PendingPairing = null;
                    this.Changed?.Invoke(this, EventArgs.Empty);
                }
            });
        }
    }

    void OnMain(Action action)
    {
        if (this.dispatcher.IsDispatchRequired)
            this.dispatcher.Dispatch(action);
        else
            action();
    }

    public void Dispose()
    {
        this.clock?.Stop();
        _ = this.server.DisposeAsync().AsTask();
    }
}

/// <summary>
/// The paired phones: their names and dates in settings (left out of backups), and their token hashes in
/// the secure store.
/// </summary>
sealed class SettingsDeviceStore(DeckSettings settings, Secrets secrets) : IDeckDeviceStore
{
    public IReadOnlyList<DeckDevice> Load()
    {
        try
        {
            var devices = settings.DeckDevices is { } json ? JsonSerializer.Deserialize(json, DeckStoreJson.Default.ListStoredDevice) ?? [] : [];
            var hashes = secrets.DeckTokenHashes is { } h ? JsonSerializer.Deserialize(h, DeckStoreJson.Default.DictionaryStringString) ?? [] : [];
            return devices
                .Where(d => hashes.ContainsKey(d.Id))
                .Select(d => new DeckDevice(d.Id, d.Name, d.PairedAt, d.LastSeen, hashes[d.Id]))
                .ToList();
        }
        catch (JsonException)
        {
            return [];
        }
    }

    public void Save(IReadOnlyList<DeckDevice> devices)
    {
        settings.DeckDevices = JsonSerializer.Serialize(devices.Select(d => new StoredDevice(d.Id, d.Name, d.PairedAt, d.LastSeen)).ToList(), DeckStoreJson.Default.ListStoredDevice);
        secrets.DeckTokenHashes = devices.Count == 0 ? null : JsonSerializer.Serialize(devices.ToDictionary(d => d.Id, d => d.TokenHash), DeckStoreJson.Default.DictionaryStringString);
    }
}

sealed record StoredDevice(string Id, string Name, DateTimeOffset PairedAt, DateTimeOffset LastSeen);

[JsonSerializable(typeof(List<StoredDevice>))]
[JsonSerializable(typeof(Dictionary<string, string>))]
sealed partial class DeckStoreJson : JsonSerializerContext;
