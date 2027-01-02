using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Shiny.DocumentDb;
using Shiny.DocumentDb.Sqlite;
using Shiny.Extensions.Stores;
using Notcho.Chips;

namespace Notcho.Chips;

/// <summary>One chip's settings as stored: the body kept as JSON text, so the store never needs the chip's types.</summary>
public sealed class ChipDocument
{
    /// <summary>"weather/settings".</summary>
    public string Id { get; set; } = "";
    public string Chip { get; set; } = "";
    public int Version { get; set; }
    public string Body { get; set; } = "{}";
}

/// <summary>A token, key or identity <see cref="Notcho.Services.Secrets"/> keeps: its name, and the value as text (empty for none).</summary>
public sealed class SecretDocument
{
    public string Id { get; set; } = "";
    public string Value { get; set; } = "";
}

/// <summary>
/// Settings sync's record for one chip's settings (or the secrets, or the clock): when each setting last changed, as a
/// JSON object of name to <see cref="HlcStamp"/>. Kept beside the settings, never backed up.
/// </summary>
public sealed class SyncDocument
{
    /// <summary>The chip's id, <see cref="ChipStorage.SecretsSyncId"/>, or the clock's.</summary>
    public string Id { get; set; } = "";
    public string Body { get; set; } = "{}";
}

/// <summary>One setting (or secret) as Settings sync sends it: its value as JSON, when it changed, and its chip's settings version.</summary>
/// <param name="Chip">The chip's id, or <see cref="ChipStorage.SecretsSyncId"/> for a secret.</param>
/// <param name="Value">The value as JSON text; "null" for unset.</param>
/// <param name="Stamp">An <see cref="HlcStamp"/> as text.</param>
public sealed record SyncEntry(string Chip, string Key, string Value, string Stamp, int Version);

/// <summary>What applying synced settings to one chip did: the settings it changed, or why it took none.</summary>
/// <param name="Newer">The sender's version of the chip's settings is newer than this build reads, so none were taken.</param>
public sealed record SyncApplied(IReadOnlyList<string> Changed, bool Newer);

/// <summary>A setting written through a chip's settings class: which chip's, and its name. Raised by <see cref="ChipStorage.Written"/>.</summary>
public sealed record SettingWritten(string Chip, string Key);

[JsonSerializable(typeof(ChipDocument))]
[JsonSerializable(typeof(SecretDocument))]
[JsonSerializable(typeof(SyncDocument))]
sealed partial class ChipStorageJson : JsonSerializerContext;

/// <summary>Settings from before chips: Notcho's key/value store, or the settings of a backup made then.</summary>
public interface ILegacySettings
{
    /// <summary>The value at <paramref name="key"/>, read as <paramref name="kind"/>; null when there's none.</summary>
    JsonNode? Read(string key, SettingKind kind);
}

/// <summary>
/// Every chip's settings, in a DocumentDb SQLite file beside Notcho's other data. Each chip's are loaded once at launch
/// (<see cref="LoadAsync"/>): read from today's settings the first time, migrated when older, refused when newer.
/// After that reads come from memory and changes are written to the file shortly after, a burst of them as one write
/// (and before the app quits: <see cref="Flush"/>). The same file keeps
/// <see cref="Notcho.Services.Secrets"/>' tokens, in a table of their own.
/// </summary>
/// <remarks>The folder is the user's alone (0700) where the system has Unix permissions, as it holds the tokens.</remarks>
public sealed class ChipStorage : IChipSettingsHost, Notcho.Services.ISecretsBackend, IDisposable
{
    /// <summary>The database's connection string, kept so its pool can be cleared as the store closes.</summary>
    readonly string connection;

    readonly DocumentStore store;
    readonly ILegacySettings legacy;
    readonly Dictionary<string, Loaded> loaded = [];
    readonly ILogger? logger;
    /// <summary>Writes one after another, so an older body never lands over a newer one.</summary>
    readonly SemaphoreSlim writing = new(1, 1);
    /// <summary>
    /// Guards every chip's document in memory and <see cref="dirty"/>: settings are set from any thread, and a body is
    /// turned into text while the next change may be coming in.
    /// </summary>
    readonly object gate = new();
    /// <summary>The chips changed since their last write.</summary>
    readonly HashSet<Loaded> dirty = [];
    /// <summary>A write is already on its way: changes until then go with it.</summary>
    bool flushQueued;
    /// <summary>When each setting last changed, by chip then name (<see cref="SecretsSyncId"/> for the secrets). Under <see cref="gate"/>.</summary>
    readonly Dictionary<string, Dictionary<string, HlcStamp>> stamps = [];
    /// <summary>The chips whose stamps changed since their last write.</summary>
    readonly HashSet<string> stampsDirty = [];
    HybridClock? clock;
    bool secretStampsLoaded;

    /// <summary>Settings sync's name for the secrets, where a chip's id would be: no chip's id starts with "~".</summary>
    public const string SecretsSyncId = "~secrets";

    /// <summary>The clock's own record: this computer's part of every stamp.</summary>
    const string ClockSyncId = "~clock";

    /// <summary>How long a change waits for others to go in the same write (the last tab, a slider being dragged).</summary>
    static readonly TimeSpan SaveDelay = TimeSpan.FromMilliseconds(300);

    public ChipStorage(LegacySettings legacy, ILogger<ChipStorage>? logger = null) : this(DefaultPath(), legacy, logger) { }

    public ChipStorage(string path, ILegacySettings legacy, ILogger? logger = null)
    {
        this.connection = $"Data Source={path}";
        this.legacy = legacy;
        this.logger = logger;
        // Writes still waiting go in before the process ends (macOS also flushes when the app is told to quit).
        AppDomain.CurrentDomain.ProcessExit += this.OnProcessExit;
        var options = new DocumentStoreOptions
        {
            DatabaseProvider = new SqliteDatabaseProvider(this.connection),
            JsonSerializerOptions = ChipStorageJson.Default.Options,
            UseReflectionFallback = false
        };
        options.ConfigureDocument<ChipDocument>(cfg => cfg.Table = "chips");
        options.ConfigureDocument<SecretDocument>(cfg => cfg.Table = "secrets");
        options.ConfigureDocument<SyncDocument>(cfg => cfg.Table = "sync");
        this.store = new DocumentStore(options);
    }

    static string DefaultPath()
    {
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Notcho");
        Directory.CreateDirectory(folder);
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return Path.Combine(folder, "chips.db");
    }

    /// <summary>
    /// Loads <paramref name="chip"/>'s settings and brings them up to date. Throws when they can't be read, which keeps
    /// the chip out of this run.
    /// </summary>
    public async Task LoadAsync(ChipDescriptor chip, CancellationToken ct = default)
    {
        if (chip.Settings is not { } registration || this.loaded.ContainsKey(registration.Key))
            return;

        await this.ClockAsync(ct);
        var stored = await this.store.Get(registration.Key, ChipStorageJson.Default.ChipDocument, ct);
        var json = stored == null ? Import(registration, this.legacy) : Parse(stored.Body);
        var from = stored?.Version ?? registration.Version;
        if (from > registration.Version)
            throw new InvalidOperationException($"{chip.Id}'s settings were saved by a newer Notcho (version {from}, this one reads up to {registration.Version}).");
        registration.Migrations.Run(json, from, registration.Version);

        var instance = registration.Create();
        var entry = new Loaded(registration, json, instance, this);
        instance.Bind(entry);
        this.loaded[registration.Key] = entry;
        await this.LoadStampsAsync(registration.ChipId, json, ct);
        if (stored == null || from != registration.Version)
            await this.SaveAsync(entry);
    }

    /// <summary>The time each setting a chip has last changed, as kept; the first time, every setting it has as <see cref="HlcStamp.Baseline"/>.</summary>
    async Task LoadStampsAsync(string chipId, JsonObject json, CancellationToken ct)
    {
        var stored = await this.store.Get(chipId, ChipStorageJson.Default.SyncDocument, ct);
        var clock = this.clock!;
        lock (this.gate)
        {
            if (stored == null)
            {
                // Settings from before Settings sync: older than any change made since, so a computer that changes
                // one later wins, and between two computers that only ever had them, one is picked the same way on both.
                this.stamps[chipId] = json.Select(p => p.Key).ToDictionary(k => k, _ => HlcStamp.Baseline(clock.Node));
                this.stampsDirty.Add(chipId);
                return;
            }
            this.stamps[chipId] = ParseStamps(stored.Body);
            foreach (var stamp in this.stamps[chipId].Values)
                clock.Observe(stamp);
        }
    }

    /// <summary>This computer's clock, its part of each stamp made the first time and kept.</summary>
    async Task<HybridClock> ClockAsync(CancellationToken ct = default)
    {
        if (this.clock is { } made)
            return made;
        var stored = await this.store.Get(ClockSyncId, ChipStorageJson.Default.SyncDocument, ct);
        var node = stored != null && Parse(stored.Body)["node"] is JsonValue v && v.TryGetValue<string>(out var saved) && saved.Length > 0
            ? saved
            : Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();
        if (stored == null)
            await this.store.Upsert(new SyncDocument { Id = ClockSyncId, Body = new JsonObject { ["node"] = node }.ToJsonString() }, false, ChipStorageJson.Default.SyncDocument, ct);
        return this.clock ??= new HybridClock(node, this.Time);
    }

    static Dictionary<string, HlcStamp> ParseStamps(string body)
        => Parse(body)
            .Select(p => (p.Key, Stamp: p.Value is JsonValue v && v.TryGetValue<string>(out var text) ? HlcStamp.Parse(text) : null))
            .Where(p => p.Stamp != null)
            .ToDictionary(p => p.Key, p => p.Stamp!.Value);

    /// <summary>The wall clock stamps read; a test's own.</summary>
    public TimeProvider Time { get; set; } = TimeProvider.System;

    /// <summary>This computer's clock for Settings sync; there once any chip's settings have loaded.</summary>
    public HybridClock Clock => this.clock ?? throw new InvalidOperationException("No chip's settings have loaded yet.");

    /// <summary>
    /// A setting was written through a chip's settings class (Settings, the app's own bookkeeping, a restore), and stamped.
    /// Raised on the thread that wrote it, never for what Settings sync put there.
    /// </summary>
    public event EventHandler<SettingWritten>? Written;

    /// <summary>A backup is being put back: Settings sync waits until it's done.</summary>
    public bool IsRestoring { get; private set; }

    /// <summary>Set once the chips have started: from then on, a chip whose settings aren't loaded is one that didn't start.</summary>
    public bool Started { get; set; }

    /// <summary>
    /// A chip's settings class, bound to its document. Asked for before the chips start (the language, read as the app
    /// opens), the settings are loaded there and then; asked for after, of a chip that didn't start, it throws.
    /// </summary>
    public ChipSettings Bound(SettingsRegistration registration)
    {
        if (this.loaded.TryGetValue(registration.Key, out var entry))
            return entry.Instance;
        if (this.Started)
            throw new InvalidOperationException($"{registration.ChipId}'s settings were asked for, but it didn't start.");
        // Off the calling thread, so nothing waits on a dispatcher this thread is holding.
        var registrationOnly = new ChipDescriptor(registration.ChipId, 0, [], registration, [], [], [], []);
        Task.Run(() => this.LoadAsync(registrationOnly)).GetAwaiter().GetResult();
        return this.loaded[registration.Key].Instance;
    }

    /// <summary>Every loaded chip's backed-up settings, and the settings of chips this build doesn't have, kept as they were.</summary>
    public async Task<JsonObject> ExportAsync(CancellationToken ct = default)
    {
        var chips = new JsonObject();
        foreach (var entry in this.loaded.Values.OrderBy(e => e.Registration.ChipId, StringComparer.Ordinal))
        {
            var local = entry.Instance.LocalKeys;
            var values = new JsonObject();
            lock (this.gate)
            {
                foreach (var (key, value) in entry.Json.Where(p => !local.Contains(p.Key)).OrderBy(p => p.Key, StringComparer.Ordinal))
                    values[key] = value?.DeepClone();
            }
            chips[entry.Registration.ChipId] = new JsonObject { ["version"] = entry.Registration.Version, ["settings"] = values };
        }
        var others = await this.store.Query(ChipStorageJson.Default.ChipDocument).ToList(ct);
        foreach (var document in others.Where(d => !this.loaded.ContainsKey(d.Id)).OrderBy(d => d.Id, StringComparer.Ordinal))
            chips[document.Chip] = new JsonObject { ["version"] = document.Version, ["settings"] = Parse(document.Body) };
        return chips;
    }

    /// <summary>
    /// Checks a backup's settings without changing anything: each running chip's brought up to date, each setting it
    /// knows holding the kind it keeps there, none from a newer version. A format 1 backup (before chips) is shared out
    /// to the chips by key. Settings for chips this build doesn't have are kept, for a build that does.
    /// </summary>
    /// <exception cref="FormatException">A chip's settings can't be restored, and why.</exception>
    public ChipRestore Verify(int format, JsonObject? chips, JsonObject? flat, Func<string> newerVersion, Func<string, string> badSetting)
    {
        var settings = new Dictionary<string, JsonObject>();
        var unknown = 0;
        foreach (var entry in this.loaded.Values)
        {
            var registration = entry.Registration;
            var kinds = entry.Kinds();
            JsonObject? values = null;
            if (format >= SettingsBackup.Format && chips?[registration.ChipId] is JsonObject chip)
            {
                var version = chip["version"] is JsonValue v && v.TryGetValue<int>(out var n) ? n : 1;
                if (version > registration.Version)
                    throw new FormatException(newerVersion());
                values = registration.Migrations.Run((JsonObject)(chip["settings"] ?? new JsonObject()).DeepClone(), version, registration.Version);
            }
            else if (format < SettingsBackup.Format && flat != null)
            {
                values = new JsonObject();
                foreach (var key in kinds.Keys.Where(flat.ContainsKey))
                    values[key] = flat[key]?.DeepClone();
            }

            var restorable = new JsonObject();
            foreach (var (key, value) in values ?? [])
            {
                if (!kinds.TryGetValue(key, out var kind) || entry.Instance.LocalKeys.Contains(key))
                    unknown++;
                else if (!ChipSettings.IsKind(value, kind))
                    throw new FormatException(badSetting(key));
                else
                    restorable[key] = value!.DeepClone();
            }
            if (restorable.Count > 0)
                settings[registration.ChipId] = restorable;
        }

        // A format 1 backup's settings no chip took: from a newer version, or one this version has retired.
        if (format < SettingsBackup.Format && flat != null)
            unknown = flat.Count - settings.Values.Sum(s => s.Count);

        var others = (chips ?? []).Where(c => this.loaded.Values.All(e => e.Registration.ChipId != c.Key) && c.Value is JsonObject)
            .Select(c => new ChipDocument
            {
                Id = $"{c.Key}/settings", Chip = c.Key,
                Version = c.Value!["version"] is JsonValue v && v.TryGetValue<int>(out var n) ? n : 1,
                Body = (c.Value["settings"] ?? new JsonObject()).ToJsonString()
            })
            .ToList();
        return new ChipRestore(settings, others, unknown);
    }

    /// <summary>
    /// Puts back a verified restore: each chip's settings set as Settings would set them (raising Changed for each),
    /// other chips' kept for later. Returns the chips whose settings changed.
    /// </summary>
    public async Task<IReadOnlyList<string>> RestoreAsync(ChipRestore restore, CancellationToken ct = default)
    {
        this.IsRestoring = true;
        try
        {
            // Changes still waiting are written first, so none lands over what's restored.
            await this.FlushAsync(rethrow: true);
            foreach (var document in restore.Others)
                await this.store.Upsert(document, false, ChipStorageJson.Default.ChipDocument, ct);

            var changed = new List<string>();
            foreach (var (chipId, values) in restore.Settings)
            {
                var entry = this.loaded.Values.First(e => e.Registration.ChipId == chipId);
                lock (this.gate)
                {
                    // Stamped as changed now: a restore is the person's latest word, for Settings sync to pass on.
                    foreach (var (key, value) in values)
                    {
                        entry.Json[key] = value?.DeepClone();
                        this.StampLocked(chipId, key, this.Clock.Now());
                    }
                }
                await this.SaveAsync(entry, rethrow: true);
                foreach (var key in values.Select(v => v.Key))
                {
                    entry.Instance.RaiseChanged(key);
                    this.Written?.Invoke(this, new SettingWritten(chipId, key));
                }
                changed.Add(chipId);
            }
            return changed;
        }
        finally
        {
            this.IsRestoring = false;
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Settings sync
    // ---------------------------------------------------------------------------------------------

    void StampLocked(string chipId, string key, HlcStamp stamp)
    {
        if (!this.stamps.TryGetValue(chipId, out var chip))
        {
            chip = [];
            this.stamps[chipId] = chip;
        }
        chip[key] = stamp;
        this.stampsDirty.Add(chipId);
    }

    Loaded? LoadedChip(string chipId) => this.loaded.Values.FirstOrDefault(e => e.Registration.ChipId == chipId);

    /// <summary>Whether a setting of a chip may travel: one the chip has, never this computer's alone (local or machine-only).</summary>
    static bool Travels(Loaded entry, string key, IReadOnlyDictionary<string, SettingKind> kinds)
        => kinds.ContainsKey(key) && !entry.Instance.LocalKeys.Contains(key) && !entry.Instance.MachineKeys.Contains(key);

    /// <summary>
    /// The loaded chips with any setting that may travel, by id. Worked out once the chips have started, as reading every
    /// chip's settings for their kinds isn't free, and neither the chips nor their settings change after that.
    /// </summary>
    public IReadOnlyList<string> SyncableChips()
    {
        if (this.syncable is { } known)
            return known;
        var chips = this.loaded.Values
            .Where(e => { var kinds = e.SyncKinds(); return kinds.Keys.Any(k => Travels(e, k, kinds)); })
            .Select(e => e.Registration.ChipId)
            .OrderBy(id => id, StringComparer.Ordinal)
            .ToList();
        if (this.Started)
            this.syncable = chips;
        return chips;
    }

    IReadOnlyList<string>? syncable;

    /// <summary>
    /// A chip's settings that may travel and have a stamp, each with its value now: all of them, or only
    /// <paramref name="keys"/>. Empty for a chip that isn't loaded.
    /// </summary>
    public IReadOnlyList<SyncEntry> SyncEntries(string chipId, IReadOnlyCollection<string>? keys = null)
    {
        if (this.LoadedChip(chipId) is not { } entry)
            return [];
        var kinds = entry.SyncKinds();
        lock (this.gate)
        {
            if (!this.stamps.TryGetValue(chipId, out var chip))
                return [];
            return chip
                .Where(s => (keys == null || keys.Contains(s.Key)) && Travels(entry, s.Key, kinds))
                .OrderBy(s => s.Key, StringComparer.Ordinal)
                .Select(s => new SyncEntry(chipId, s.Key, entry.Json[s.Key]?.ToJsonString() ?? "null", s.Value.ToString(), entry.Registration.Version))
                .ToList();
        }
    }

    /// <summary>
    /// A short summary of a chip's stamps (or the secrets', with <paramref name="secretKeys"/>): two computers with the same
    /// one have the same settings, as the same stamp is the same change.
    /// </summary>
    public string SyncDigest(string chipId, IEnumerable<string>? secretKeys = null)
    {
        // Which may travel is worked out first: reading a chip's settings for their kinds takes the gate too.
        Func<string, bool> travels;
        if (secretKeys != null)
        {
            var wanted = secretKeys.ToHashSet(StringComparer.Ordinal);
            travels = wanted.Contains;
        }
        else if (this.LoadedChip(chipId) is { } entry)
        {
            var kinds = entry.SyncKinds();
            travels = key => Travels(entry, key, kinds);
        }
        else
        {
            travels = _ => false;
        }
        List<KeyValuePair<string, HlcStamp>> stamped;
        lock (this.gate)
        {
            if (secretKeys != null)
                this.SecretStampsLocked();
            stamped = (this.stamps.GetValueOrDefault(chipId) ?? []).Where(s => travels(s.Key)).ToList();
        }
        var lines = String.Join("\n", stamped.OrderBy(s => s.Key, StringComparer.Ordinal).Select(s => $"{s.Key}={s.Value}"));
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(lines)))[..32];
    }

    /// <summary>
    /// Settings from another computer for one chip, put back as a restore would: migrated from the sender's version, each
    /// checked against the kind the chip keeps there, this computer's own (local and machine-only) left alone, and each
    /// taken only when its stamp is later than the one here, then kept with the stamp it came with, so it isn't sent back.
    /// Raises the chip's Changed for each setting taken. Refused whole when the sender's version is newer than this build.
    /// </summary>
    /// <remarks>Called on the main thread, as Changed's handlers expect.</remarks>
    public async Task<SyncApplied> ApplySyncedAsync(string chipId, int version, IReadOnlyList<SyncEntry> entries)
    {
        if (this.LoadedChip(chipId) is not { } entry)
            return new SyncApplied([], false);
        var registration = entry.Registration;
        if (version > registration.Version)
            return new SyncApplied([], true);

        var incoming = new JsonObject();
        var stampOf = new Dictionary<string, HlcStamp>();
        var stamped = entries
            .Where(e => e.Chip == chipId)
            .Select(e => (Sent: e, Stamp: HlcStamp.Parse(e.Stamp)))
            .Where(e => e.Stamp is { } stamp && this.Clock.IsPlausible(stamp));
        foreach (var (sent, stamp) in stamped)
        {
            try
            {
                incoming[sent.Key] = JsonNode.Parse(sent.Value);
                stampOf[sent.Key] = stamp!.Value;
            }
            catch (System.Text.Json.JsonException)
            {
                this.logger?.LogInformation("Settings sync: {Chip}.{Key} came unreadable", chipId, sent.Key);
            }
        }
        if (stampOf.Count == 0)
            return new SyncApplied([], false);
        // A setting a migration made or renamed takes the latest stamp among those sent.
        var latest = stampOf.Values.Max();
        var values = registration.Migrations.Run(incoming, version, registration.Version);

        var kinds = entry.SyncKinds();
        var merged = entry.Instance.MergedKeys;
        var changed = new List<string>();
        // Merged into something the other computer hasn't got all of: stamped now, to go back to it.
        var answered = new List<string>();
        lock (this.gate)
        {
            var here = this.stamps.GetValueOrDefault(chipId) ?? [];
            // Taken: a setting that may travel, holding the kind the chip keeps there, changed later than here; or merged.
            var taken = values.ToList()
                .Select(p => (p.Key, p.Value, Stamp: stampOf.TryGetValue(p.Key, out var own) ? own : latest))
                .Where(p => Travels(entry, p.Key, kinds)
                    && (p.Value == null || ChipSettings.IsKind(p.Value, kinds[p.Key]))
                    && (merged.Contains(p.Key) || !here.TryGetValue(p.Key, out var mine) || p.Stamp > mine))
                .ToList();
            foreach (var (key, sent, stamp) in taken)
            {
                this.Clock.Observe(stamp);
                var value = sent;
                if (merged.Contains(key))
                {
                    value = entry.Instance.Merge(key, entry.Json[key]?.DeepClone(), sent?.DeepClone());
                    if (!JsonNode.DeepEquals(value, sent))
                        answered.Add(key);
                }
                var later = here.TryGetValue(key, out var mine) && mine > stamp ? mine : stamp;
                this.StampLocked(chipId, key, answered.Contains(key) ? this.Clock.Now() : later);
                // The same value under a later stamp (made on both): only the stamp moves.
                if (!JsonNode.DeepEquals(entry.Json[key], value))
                {
                    entry.Json[key] = value?.DeepClone();
                    changed.Add(key);
                }
            }
        }
        await this.SaveAsync(entry);
        foreach (var key in changed)
            entry.Instance.RaiseChanged(key);
        foreach (var key in answered)
            this.Written?.Invoke(this, new SettingWritten(chipId, key));
        return new SyncApplied(changed, false);
    }

    /// <summary>The secrets' stamps, loaded the first time they're asked for.</summary>
    Dictionary<string, HlcStamp> SecretStampsLocked()
    {
        if (!this.secretStampsLoaded)
        {
            this.secretStampsLoaded = true;
            // Off the calling thread, so nothing waits on a dispatcher this thread is holding.
            var stored = Task.Run(() => this.store.Get(SecretsSyncId, ChipStorageJson.Default.SyncDocument)).GetAwaiter().GetResult();
            this.stamps[SecretsSyncId] = stored == null ? [] : ParseStamps(stored.Body);
            foreach (var stamp in this.stamps[SecretsSyncId].Values)
                this.Clock.Observe(stamp);
        }
        return this.stamps[SecretsSyncId];
    }

    /// <summary>When each secret last changed, by name.</summary>
    public IReadOnlyDictionary<string, HlcStamp> SecretStamps()
    {
        lock (this.gate)
            return new Dictionary<string, HlcStamp>(this.SecretStampsLocked());
    }

    /// <summary>Secrets kept before Settings sync, given <see cref="HlcStamp.Baseline"/> stamps, as settings are.</summary>
    public void BaselineSecrets(IEnumerable<string> keys)
    {
        lock (this.gate)
        {
            var stamped = this.SecretStampsLocked();
            foreach (var key in keys.Where(k => !stamped.ContainsKey(k)).ToList())
                this.StampLocked(SecretsSyncId, key, HlcStamp.Baseline(this.Clock.Node));
        }
        this.SaveStampsLater();
    }

    /// <summary>A secret was changed here: stamped now.</summary>
    public void StampSecret(string key)
    {
        lock (this.gate)
        {
            this.SecretStampsLocked();
            this.StampLocked(SecretsSyncId, key, this.Clock.Now());
        }
        this.SaveStampsLater();
    }

    /// <summary>
    /// A secret from another computer: whether its stamp is later than the one here (and believable), in which case it's
    /// kept as this secret's stamp and the caller sets the value.
    /// </summary>
    public bool TakeSecretStamp(string key, HlcStamp stamp)
    {
        if (!this.Clock.IsPlausible(stamp))
            return false;
        lock (this.gate)
        {
            var stamped = this.SecretStampsLocked();
            if (stamped.TryGetValue(key, out var mine) && !(stamp > mine))
                return false;
            this.Clock.Observe(stamp);
            this.StampLocked(SecretsSyncId, key, stamp);
        }
        this.SaveStampsLater();
        return true;
    }

    /// <summary>Stamps changed with no chip's settings to write them with (the secrets'): written on the next delayed write.</summary>
    void SaveStampsLater()
    {
        lock (this.gate)
        {
            if (this.flushQueued)
                return;
            this.flushQueued = true;
        }
        _ = Task.Run(async () =>
        {
            await Task.Delay(SaveDelay).ConfigureAwait(false);
            await this.FlushAsync().ConfigureAwait(false);
        });
    }

    public IReadOnlyDictionary<string, string> LoadSecrets()
    {
        // Off the calling thread, so nothing waits on a dispatcher this thread is holding.
        var documents = Task.Run(() => this.store.Query(ChipStorageJson.Default.SecretDocument).ToList()).GetAwaiter().GetResult();
        return documents.ToDictionary(d => d.Id, d => d.Value);
    }

    public void SaveSecret(string key, string value) => _ = this.SaveSecretAsync(key, value);

    async Task SaveSecretAsync(string key, string value)
    {
        await this.writing.WaitAsync();
        try
        {
            // An empty one stays, as the note that the name has nothing: the old secure store isn't asked about it again.
            await this.store.Upsert(new SecretDocument { Id = key, Value = value }, false, ChipStorageJson.Default.SecretDocument);
        }
        finally
        {
            this.writing.Release();
        }
    }

    void OnProcessExit(object? sender, EventArgs e) => this.Flush();

    public void Dispose()
    {
        AppDomain.CurrentDomain.ProcessExit -= this.OnProcessExit;
        this.Flush();
        // Waits for a write under way, so the file is never closed in the middle of one.
        this.writing.Wait(TimeSpan.FromSeconds(2));
        this.store.Dispose();
        // The pool keeps the file open after the store lets go; Windows won't move or delete a file that's open, so a
        // restore putting the database back, or a test's folder, would be refused.
        using var pooled = new SqliteConnection(this.connection);
        SqliteConnection.ClearPool(pooled);
    }

    /// <summary>Writes every change still waiting, now: as the app quits, when nothing would wait for the delayed write.</summary>
    public void Flush()
    {
        // Off the calling thread, so nothing waits on a dispatcher this thread is holding.
        try
        {
            Task.Run(() => this.FlushAsync()).Wait(TimeSpan.FromSeconds(2));
        }
        catch (Exception ex)
        {
            this.logger?.LogWarning(ex, "Chip settings weren't all written before closing");
        }
    }

    /// <summary>Today's settings for every key the chip reads, as each setting reads it.</summary>
    static JsonObject Import(SettingsRegistration registration, ILegacySettings legacy)
    {
        var recorder = new Recorder();
        var instance = registration.Create();
        instance.Bind(recorder);
        registration.Sweep(instance);
        var json = new JsonObject();
        foreach (var (key, kind) in recorder.Kinds)
        {
            var value = legacy.Read(key, kind);
            if (value != null)
                json[key] = value;
        }
        return json;
    }

    static JsonObject Parse(string body) => JsonNode.Parse(body) as JsonObject ?? [];

    /// <summary>Writes <paramref name="entry"/> now (with any other chip waiting).</summary>
    async Task SaveAsync(Loaded entry, bool rethrow = false)
    {
        lock (this.gate)
            this.dirty.Add(entry);
        await this.FlushAsync(rethrow);
    }

    /// <summary>A setting changed: written after <see cref="SaveDelay"/>, with every other change made by then.</summary>
    void SaveLater(Loaded entry)
    {
        lock (this.gate)
        {
            this.dirty.Add(entry);
            if (this.flushQueued)
                return;
            this.flushQueued = true;
        }
        _ = Task.Run(async () =>
        {
            await Task.Delay(SaveDelay).ConfigureAwait(false);
            await this.FlushAsync().ConfigureAwait(false);
        });
    }

    /// <summary>
    /// Writes each changed chip's document as it is now, one write at a time. A failed write is logged (thrown too,
    /// when <paramref name="rethrow"/>) and the chip kept as changed, for the next write to try again.
    /// </summary>
    async Task FlushAsync(bool rethrow = false)
    {
        await this.writing.WaitAsync().ConfigureAwait(false);
        try
        {
            List<(Loaded Entry, ChipDocument Document)> documents;
            List<SyncDocument> stampDocuments;
            // Taken under the gate, so the body written is the newest one and never read while it's being changed.
            lock (this.gate)
            {
                this.flushQueued = false;
                documents = this.dirty.Select(e => (e, Document(e))).ToList();
                this.dirty.Clear();
                stampDocuments = this.stampsDirty.Select(id => StampDocument(id, this.stamps.GetValueOrDefault(id) ?? [])).ToList();
                this.stampsDirty.Clear();
            }

            Exception? failed = null;
            foreach (var (entry, document) in documents)
            {
                try
                {
                    await this.store.Upsert(document, false, ChipStorageJson.Default.ChipDocument).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    failed ??= ex;
                    this.logger?.LogWarning(ex, "Settings for {Chip} weren't saved", entry.Registration.ChipId);
                    lock (this.gate)
                        this.dirty.Add(entry);
                }
            }
            foreach (var document in stampDocuments)
            {
                try
                {
                    await this.store.Upsert(document, false, ChipStorageJson.Default.SyncDocument).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    // Lost, the stamps are only older than they should be: a later change still wins.
                    this.logger?.LogWarning(ex, "Settings sync's record for {Chip} wasn't saved", document.Id);
                }
            }
            if (rethrow && failed != null)
                throw failed;
        }
        finally
        {
            this.writing.Release();
        }
    }

    static SyncDocument StampDocument(string id, Dictionary<string, HlcStamp> stamped)
    {
        var body = new JsonObject();
        foreach (var (key, stamp) in stamped.OrderBy(s => s.Key, StringComparer.Ordinal))
            body[key] = stamp.ToString();
        return new SyncDocument { Id = id, Body = body.ToJsonString() };
    }

    static ChipDocument Document(Loaded entry) => new()
    {
        Id = entry.Registration.Key,
        Chip = entry.Registration.ChipId,
        Version = entry.Registration.Version,
        Body = entry.Json.ToJsonString()
    };

    /// <summary>A loaded chip's settings: its document in memory, which its settings class reads and writes.</summary>
    sealed class Loaded(SettingsRegistration registration, JsonObject json, ChipSettings instance, ChipStorage storage) : IChipSettingsBackend
    {
        readonly Dictionary<string, SettingKind> kinds = [];

        public SettingsRegistration Registration => registration;
        public JsonObject Json => json;
        public ChipSettings Instance => instance;

        public JsonNode? Get(string key)
        {
            lock (storage.gate)
                return json[key];
        }

        public void Set(string key, JsonNode? value)
        {
            lock (storage.gate)
            {
                // The same value again (the last tab, each time the panel opens): nothing to write.
                if (JsonNode.DeepEquals(json[key], value))
                    return;
                json[key] = value;
                storage.StampLocked(registration.ChipId, key, storage.Clock.Now());
            }
            storage.SaveLater(this);
            storage.Written?.Invoke(storage, new SettingWritten(registration.ChipId, key));
        }

        public void Note(string key, SettingKind kind)
        {
            lock (this.kinds)
                this.kinds[key] = kind;
        }

        bool swept;

        /// <summary>Every setting the chip has, with its kind, as first read in full: what Settings sync checks against, often.</summary>
        public IReadOnlyDictionary<string, SettingKind> SyncKinds()
        {
            if (!this.swept)
            {
                registration.Sweep(instance);
                this.swept = true;
            }
            lock (this.kinds)
                return new Dictionary<string, SettingKind>(this.kinds);
        }

        /// <summary>Every setting the chip has, with its kind: each read once, so none is missed.</summary>
        public IReadOnlyDictionary<string, SettingKind> Kinds()
        {
            registration.Sweep(instance);
            lock (this.kinds)
                return new Dictionary<string, SettingKind>(this.kinds);
        }
    }

    /// <summary>Notes what a settings class reads, and reads nothing.</summary>
    sealed class Recorder : IChipSettingsBackend
    {
        public Dictionary<string, SettingKind> Kinds { get; } = [];
        public JsonNode? Get(string key) => null;
        public void Set(string key, JsonNode? value) { }
        public void Note(string key, SettingKind kind) => this.Kinds[key] = kind;
    }
}

/// <summary>A backup's chip settings, checked and migrated, ready to put back.</summary>
/// <param name="Settings">Each running chip's settings to restore, by chip id.</param>
/// <param name="Others">Settings for chips this build doesn't have, kept as they were.</param>
/// <param name="Unknown">Settings passed over: no chip here has them, or they're never restored.</param>
public sealed record ChipRestore(IReadOnlyDictionary<string, JsonObject> Settings, IReadOnlyList<ChipDocument> Others, int Unknown)
{
    public int Count => this.Settings.Values.Sum(s => s.Count);
}

/// <summary>Today's key/value settings (Shiny's default store), for each chip's first load.</summary>
public sealed class LegacySettings : ILegacySettings
{
    readonly IKeyValueStore store;

    public LegacySettings(IKeyValueStore store) => this.store = store;

    public JsonNode? Read(string key, SettingKind kind)
    {
        if (!this.store.Contains(key))
            return null;
        try
        {
            return kind switch
            {
                SettingKind.Text => this.store.Get<string?>(key, null) is { } s ? JsonValue.Create(s) : null,
                SettingKind.Number => JsonValue.Create(this.store.Get(key, 0d)),
                SettingKind.Flag => JsonValue.Create(this.store.Get(key, false)),
                _ => this.store.Get<string[]?>(key, null) is { } list ? ChipSettings.ToNode(list) : null
            };
        }
        catch
        {
            // Unreadable as the kind it's read as: no worse than unset, as it always was.
            return null;
        }
    }
}
