using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Notcho.Services;

namespace Notcho.Chips;

/// <summary>A Settings sync message: changed settings pushed ("push"), or a summary of each chip's to compare ("digest").</summary>
public sealed record SyncMessage(string Kind, List<SyncEntry>? Entries, Dictionary<string, string>? Digest);

/// <summary>
/// The answer: for a digest, the receiver's settings of the chips that differ (<paramref name="Mismatched"/>), so the
/// sender takes what's newer and sends its own back; <paramref name="Busy"/> while a restore is being put back there.
/// </summary>
/// <param name="More">Not every chip that differs fitted: another digest follows.</param>
public sealed record SyncReply(List<SyncEntry>? Entries, List<string>? Mismatched, bool Busy, bool More);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(SyncMessage))]
[JsonSerializable(typeof(SyncReply))]
sealed partial class SyncJson : JsonSerializerContext;

/// <summary>
/// Settings sync: each chip's settings (and the secrets) kept the same on the person's paired computers that have it on,
/// over Notcho pairing's "sync" feature and channel. Every write is stamped where it's made (<see cref="ChipStorage"/>,
/// with a <see cref="HybridClock"/>); a change here is pushed to the computers online a moment later, a computer that
/// comes online compares a digest of each chip's stamps and both take what's newer, and the latest change wins each
/// setting, ties settled by the computer. Never what's this computer's alone: <see cref="ChipSettings.LocalKeys"/>,
/// <see cref="ChipSettings.MachineKeys"/>, <see cref="LocalSecret"/>s and <see cref="PairingIdentity"/>s stay here.
/// What arrives is put back as a restore puts a backup back, then each chip is told
/// (<see cref="SettingsChangeReason.Synced"/>).
/// </summary>
public sealed class SettingsSync : ISettingsSync, IChipLifecycle
{
    public const string FeatureId = "sync";
    public const string ChannelId = "sync";

    /// <summary>The most one message carries; settings are small, but a chip's list (the snippets, the deck) can grow.</summary>
    public const int MaxMessageBytes = 8 * 1024 * 1024;

    /// <summary>What a push or a reply is split at, well under <see cref="MaxMessageBytes"/>.</summary>
    const int BatchBytes = 1024 * 1024;

    /// <summary>How long a change waits for the rest of its burst (a slider dragged) before it goes.</summary>
    static readonly TimeSpan PushDelay = TimeSpan.FromSeconds(2);

    /// <summary>How often the computers online compare digests anyway, for anything a push missed.</summary>
    static readonly TimeSpan CatchUpEvery = TimeSpan.FromMinutes(10);

    /// <summary>The most digest rounds one catch-up takes, when each reply says there's more.</summary>
    const int MaxRounds = 16;

    readonly ChipStorage storage;
    readonly ChipRegistry registry;
    readonly Secrets secrets;
    readonly AppSettings app;
    readonly INotchoPairing? pairing;
    readonly IDispatcher dispatcher;
    readonly TimeProvider time;
    readonly SettingsSyncLocalized l;
    readonly ILogger<SettingsSync> logger;
    readonly Lock gate = new();
    /// <summary>Settings changed here and not yet pushed, by chip (or the secrets) and name.</summary>
    readonly HashSet<(string Chip, string Key)> pending = [];
    readonly Dictionary<string, DateTimeOffset> lastSynced = [];
    /// <summary>Why a chip isn't syncing, by id: a computer has a newer version of its settings.</summary>
    readonly Dictionary<string, string> problems = [];
    /// <summary>The computers online with sync on, as last seen: one newly here catches up.</summary>
    HashSet<string> online = [];
    ITimer? catchUp;
    bool pushQueued;
    bool started;

    /// <summary>A secret being set from another computer, on this thread: not stamped as a change made here.</summary>
    [ThreadStatic]
    static bool applyingSecret;

    public SettingsSync(
        ChipStorage storage,
        ChipRegistry registry,
        Secrets secrets,
        AppSettings app,
        IEnumerable<INotchoPairing> pairing,
        IDispatcher dispatcher,
        TimeProvider time,
        SettingsSyncLocalized l,
        ILogger<SettingsSync> logger)
    {
        this.storage = storage;
        this.registry = registry;
        this.secrets = secrets;
        this.app = app;
        this.pairing = pairing.FirstOrDefault();
        this.dispatcher = dispatcher;
        this.time = time;
        this.l = l;
        this.logger = logger;
    }

    public event EventHandler? Changed;

    // ---------------------------------------------------------------------------------------------
    // Starting and stopping
    // ---------------------------------------------------------------------------------------------

    /// <summary>Follows every change from now on, and catches up with the computers already online. Nothing without Notcho pairing.</summary>
    public Task StartAsync(CancellationToken ct)
    {
        if (this.started || this.pairing == null)
            return Task.CompletedTask;
        this.started = true;
        this.storage.Written += this.OnWritten;
        this.secrets.Changed += this.OnSecretChanged;
        this.pairing.Changed += (_, _) => this.OnPairingChanged();
        this.app.Changed += (_, key) =>
        {
            if (key != nameof(AppSettings.SettingsSyncOff))
                return;
            this.Raise();
            // A chip turned back on catches up with what it missed.
            this.CatchUpAll();
        };
        // Secrets kept before Settings sync are as old as the settings were: any change made since wins over them.
        this.storage.BaselineSecrets(this.secrets.ForSync());
        this.catchUp = this.time.CreateTimer(_ => this.CatchUpAll(), null, CatchUpEvery, CatchUpEvery);
        this.OnPairingChanged();
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken ct)
    {
        this.catchUp?.Dispose();
        this.catchUp = null;
        return Task.CompletedTask;
    }

    // ---------------------------------------------------------------------------------------------
    // What Settings ▸ Computers shows
    // ---------------------------------------------------------------------------------------------

    public IReadOnlyList<SyncedChip> Chips
    {
        get
        {
            var off = this.app.SettingsSyncOff;
            lock (this.gate)
            {
                return this.storage.SyncableChips()
                    .Select(id => new SyncedChip(id, this.NameOf(id), !off.Contains(id), this.problems.GetValueOrDefault(id)))
                    .OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
                    .ToList();
            }
        }
    }

    public void Set(string chipId, bool on)
    {
        var others = this.app.SettingsSyncOff.Where(id => id != chipId);
        this.app.SettingsSyncOff = on ? others.ToList() : others.Append(chipId).ToList();
    }

    public DateTimeOffset? LastSynced(string computerId)
    {
        lock (this.gate)
            return this.lastSynced.TryGetValue(computerId, out var at) ? at : null;
    }

    string NameOf(string chipId) => chipId == CoreChip.ChipId ? this.l.Notch : this.registry.NameOf(chipId);

    /// <summary>Whether a chip's settings travel: it has some that may, and it isn't turned off here.</summary>
    bool IsSynced(string chipId) => !this.app.SettingsSyncOff.Contains(chipId) && this.storage.SyncableChips().Contains(chipId);

    // ---------------------------------------------------------------------------------------------
    // Changes made here
    // ---------------------------------------------------------------------------------------------

    void OnWritten(object? sender, SettingWritten written)
    {
        lock (this.gate)
            this.pending.Add((written.Chip, written.Key));
        this.PushLater();
    }

    void OnSecretChanged(object? sender, string key)
    {
        if (applyingSecret || !this.secrets.CanSync(key))
            return;
        this.storage.StampSecret(key);
        lock (this.gate)
            this.pending.Add((ChipStorage.SecretsSyncId, key));
        this.PushLater();
    }

    void PushLater()
    {
        lock (this.gate)
        {
            if (this.pushQueued)
                return;
            this.pushQueued = true;
        }
        _ = Task.Run(async () =>
        {
            await Task.Delay(PushDelay, this.time).ConfigureAwait(false);
            await this.PushAsync().ConfigureAwait(false);
        });
    }

    /// <summary>
    /// Sends what changed since the last push to every computer online with sync on. One that doesn't take it catches up
    /// when it's next online, by digest, so nothing is kept back for it here.
    /// </summary>
    internal async Task PushAsync()
    {
        if (this.storage.IsRestoring)
        {
            // Never in the middle of a restore: what it puts back goes once it's done.
            lock (this.gate)
                this.pushQueued = false;
            this.PushLater();
            return;
        }
        List<(string Chip, string Key)> changed;
        lock (this.gate)
        {
            this.pushQueued = false;
            changed = [.. this.pending];
            this.pending.Clear();
        }
        var entries = changed
            .GroupBy(c => c.Chip)
            .SelectMany(g => this.EntriesOf(g.Key, g.Select(c => c.Key).ToHashSet()))
            .ToList();
        if (entries.Count == 0 || this.pairing == null)
            return;
        var targets = this.Targets();
        // Timed for usage: how many settings went to how many computers, never which.
        using var push = Usage.Time("sync.push");
        push?.SetTag("settings", entries.Count);
        push?.SetTag("computers", targets.Count);
        foreach (var computer in targets)
            await this.SendEntriesAsync(computer.Id, entries);
    }

    /// <summary>A chip's settings that travel (or the secrets that may), all or only <paramref name="keys"/>, with their stamps and values.</summary>
    IReadOnlyList<SyncEntry> EntriesOf(string chipId, IReadOnlyCollection<string>? keys = null)
    {
        if (chipId != ChipStorage.SecretsSyncId)
            return this.IsSynced(chipId) ? this.storage.SyncEntries(chipId, keys) : [];
        var stamps = this.storage.SecretStamps();
        return stamps
            .Where(s => (keys == null || keys.Contains(s.Key)) && this.secrets.CanSync(s.Key))
            .OrderBy(s => s.Key, StringComparer.Ordinal)
            .Select(s => new SyncEntry(ChipStorage.SecretsSyncId, s.Key, JsonValue.Create(this.secrets.Get(s.Key) ?? "").ToJsonString(), s.Value.ToString(), 1))
            .ToList();
    }

    /// <summary>The paired computers on the network now with Settings sync on for them.</summary>
    IReadOnlyList<NotchoComputer> Targets()
        => this.pairing == null ? [] : this.pairing.Computers.Where(c => c.IsOnline && this.pairing.IsFeatureOn(c.Id, FeatureId)).ToList();

    async Task<bool> SendEntriesAsync(string computerId, IReadOnlyList<SyncEntry> entries)
    {
        foreach (var batch in Batches(entries))
        {
            var reply = await this.SendAsync(computerId, new SyncMessage("push", batch, null));
            if (reply == null || reply.Busy)
                return false;
        }
        this.Synced(computerId);
        return true;
    }

    /// <summary>Entries in batches of about <see cref="BatchBytes"/>; one too big for a message on its own is left out.</summary>
    static IEnumerable<List<SyncEntry>> Batches(IEnumerable<SyncEntry> entries)
    {
        var batch = new List<SyncEntry>();
        var size = 0;
        foreach (var entry in entries.Where(e => Size(e) < MaxMessageBytes / 2))
        {
            if (batch.Count > 0 && size + Size(entry) > BatchBytes)
            {
                yield return batch;
                batch = [];
                size = 0;
            }
            batch.Add(entry);
            size += Size(entry);
        }
        if (batch.Count > 0)
            yield return batch;
    }

    static int Size(SyncEntry entry) => entry.Chip.Length + entry.Key.Length + entry.Value.Length + entry.Stamp.Length + 64;

    async Task<SyncReply?> SendAsync(string computerId, SyncMessage message)
    {
        var body = JsonSerializer.SerializeToUtf8Bytes(message, SyncJson.Default.SyncMessage);
        var reply = await this.pairing!.SendAsync(computerId, ChannelId, body);
        if (reply == null)
            return null;
        try
        {
            return reply.Length == 0 ? new SyncReply(null, null, false, false) : JsonSerializer.Deserialize(reply, SyncJson.Default.SyncReply);
        }
        catch (JsonException ex)
        {
            this.logger.LogInformation(ex, "Settings sync: a reply couldn't be read");
            return null;
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Catching up
    // ---------------------------------------------------------------------------------------------

    void OnPairingChanged()
    {
        var now = this.Targets().Select(c => c.Id).ToHashSet();
        var arrived = now.Where(id => !this.online.Contains(id)).ToList();
        this.online = now;
        foreach (var id in arrived)
            _ = this.CatchUpAsync(id);
    }

    void CatchUpAll()
    {
        foreach (var computer in this.Targets())
            _ = this.CatchUpAsync(computer.Id);
    }

    /// <summary>A digest of every chip's stamps (and the secrets'), for the chips that travel from here.</summary>
    Dictionary<string, string> Digest()
    {
        var digest = this.storage.SyncableChips().Where(this.IsSynced).ToDictionary(id => id, id => this.storage.SyncDigest(id));
        digest[ChipStorage.SecretsSyncId] = this.storage.SyncDigest(ChipStorage.SecretsSyncId, this.storage.SecretStamps().Keys.Where(this.secrets.CanSync));
        return digest;
    }

    /// <summary>
    /// Compares digests with a computer: it answers with its settings of each chip that differs, which are taken where
    /// newer, and this computer's of the same chips go back, where it takes what's newer. Both then match.
    /// </summary>
    internal async Task CatchUpAsync(string computerId)
    {
        try
        {
            var rounds = 0;
            var more = true;
            while (more && rounds++ < MaxRounds && !this.storage.IsRestoring)
            {
                var reply = await this.SendAsync(computerId, new SyncMessage("digest", null, this.Digest()));
                if (reply == null || reply.Busy)
                    return;
                var from = this.pairing!.Computers.FirstOrDefault(c => c.Id == computerId)?.Name ?? computerId;
                await this.ApplyAsync(from, reply.Entries ?? []);
                var digest = this.Digest();
                var ours = (reply.Mismatched ?? []).Where(digest.ContainsKey).SelectMany(chip => this.EntriesOf(chip)).ToList();
                if (ours.Count > 0 && !await this.SendEntriesAsync(computerId, ours))
                    return;
                this.Synced(computerId);
                more = reply.More;
            }
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Settings sync: catching up with a computer failed");
        }
    }

    void Synced(string computerId)
    {
        lock (this.gate)
            this.lastSynced[computerId] = this.time.GetUtcNow();
        this.Raise();
    }

    // ---------------------------------------------------------------------------------------------
    // What comes in
    // ---------------------------------------------------------------------------------------------

    /// <summary>A message on the "sync" channel from a paired computer with sync on at both ends. On a network thread.</summary>
    internal async Task<byte[]?> ReceiveAsync(NotchoComputer from, byte[] body)
    {
        SyncMessage? message;
        try
        {
            message = JsonSerializer.Deserialize(body, SyncJson.Default.SyncMessage);
        }
        catch (JsonException)
        {
            message = null;
        }
        if (message == null)
            return null;
        if (this.storage.IsRestoring)
            return Reply(new SyncReply(null, null, true, false));

        if (message.Kind == "push")
        {
            await this.ApplyAsync(from.Name, message.Entries ?? []);
            this.Synced(from.Id);
            return Reply(new SyncReply(null, null, false, false));
        }
        if (message.Kind != "digest")
            return null;

        // The chips both have that differ: this computer's settings of as many as fit go back, the rest next round.
        var theirs = message.Digest ?? [];
        var ours = this.Digest();
        var mismatched = ours.Where(p => theirs.TryGetValue(p.Key, out var hash) && hash != p.Value).Select(p => p.Key).ToList();
        var sent = new List<string>();
        var entries = new List<SyncEntry>();
        var size = 0;
        foreach (var chip in mismatched)
        {
            var chipEntries = this.EntriesOf(chip);
            var chipSize = chipEntries.Sum(Size);
            if (sent.Count > 0 && size + chipSize > BatchBytes * 4)
                break;
            sent.Add(chip);
            entries.AddRange(chipEntries.Where(e => Size(e) < MaxMessageBytes / 2));
            size += chipSize;
        }
        this.Synced(from.Id);
        return Reply(new SyncReply(entries, sent, false, sent.Count < mismatched.Count));
    }

    static byte[] Reply(SyncReply reply) => JsonSerializer.SerializeToUtf8Bytes(reply, SyncJson.Default.SyncReply);

    /// <summary>
    /// Settings from another computer, put back on the main thread: each chip's through <see cref="ChipStorage.ApplySyncedAsync"/>,
    /// the secrets through <see cref="Secrets"/> where one may travel and is newer. Then each chip changed is told.
    /// </summary>
    async Task ApplyAsync(string fromName, IReadOnlyList<SyncEntry> entries)
    {
        if (entries.Count == 0)
            return;
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        this.dispatcher.Dispatch(async () =>
        {
            try
            {
                await this.ApplyHereAsync(fromName, entries);
                done.TrySetResult();
            }
            catch (Exception ex)
            {
                done.TrySetException(ex);
            }
        });
        await done.Task;
    }

    async Task ApplyHereAsync(string fromName, IReadOnlyList<SyncEntry> entries)
    {
        if (this.storage.IsRestoring)
            return;
        var secrets = entries.Where(e => e.Chip == ChipStorage.SecretsSyncId && this.secrets.CanSync(e.Key));
        foreach (var entry in secrets)
            this.TakeSecret(entry);

        var changed = new List<string>();
        foreach (var chip in entries.Where(e => e.Chip != ChipStorage.SecretsSyncId && this.IsSynced(e.Chip)).GroupBy(e => e.Chip))
        {
            var applied = await this.storage.ApplySyncedAsync(chip.Key, chip.First().Version, chip.ToList());
            lock (this.gate)
            {
                if (applied.Newer)
                    this.problems[chip.Key] = this.l.NewerFormat(fromName);
                else
                    this.problems.Remove(chip.Key);
            }
            if (applied.Changed.Count > 0)
                changed.Add(chip.Key);
        }
        if (changed.Count > 0)
            await this.registry.SettingsSyncedAsync(changed);
        this.Raise();
    }

    void TakeSecret(SyncEntry entry)
    {
        string? value;
        try
        {
            value = JsonNode.Parse(entry.Value) is JsonValue v && v.TryGetValue<string>(out var text) ? text : null;
        }
        catch (JsonException)
        {
            value = null;
        }
        if (value == null || HlcStamp.Parse(entry.Stamp) is not { } stamp || !this.storage.TakeSecretStamp(entry.Key, stamp))
            return;
        applyingSecret = true;
        try
        {
            this.secrets.Set(entry.Key, value);
        }
        finally
        {
            applyingSecret = false;
        }
    }

    void Raise() => this.dispatcher.Dispatch(() => this.Changed?.Invoke(this, EventArgs.Empty));
}

/// <summary>Settings sync as a feature of Notcho pairing: off for a new computer, as it changes this computer's settings.</summary>
sealed class SyncFeature(SyncFeatureLocalized l) : INotchoFeature
{
    public string Id => SettingsSync.FeatureId;
    public string Name => l.Name;
    public string Description => l.Description;
    public string Symbol => "arrow.triangle.2.circlepath";
    public bool OnAtFirst => false;
}

/// <summary>Where settings from the paired computers arrive.</summary>
sealed class SyncChannel(SettingsSync sync) : INotchoChannel
{
    public string Id => SettingsSync.ChannelId;
    public string FeatureId => SettingsSync.FeatureId;
    public int MaxBytes => SettingsSync.MaxMessageBytes;

    public Task<byte[]?> ReceiveAsync(NotchoComputer from, byte[] body, CancellationToken cancellationToken) => sync.ReceiveAsync(from, body);
}
