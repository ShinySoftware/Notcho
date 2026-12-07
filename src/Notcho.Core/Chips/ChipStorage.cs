using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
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

[JsonSerializable(typeof(ChipDocument))]
[JsonSerializable(typeof(SecretDocument))]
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
/// After that reads come from memory and every change is written to the file straight away. The same file keeps
/// <see cref="Notcho.Services.Secrets"/>' tokens, in a table of their own.
/// </summary>
/// <remarks>The folder is the user's alone (0700) where the system has Unix permissions, as it holds the tokens.</remarks>
public sealed class ChipStorage : IChipSettingsHost, Notcho.Services.ISecretsBackend, IDisposable
{
    readonly DocumentStore store;
    readonly ILegacySettings legacy;
    readonly Dictionary<string, Loaded> loaded = [];
    /// <summary>Writes one after another, so an older body never lands over a newer one.</summary>
    readonly SemaphoreSlim writing = new(1, 1);

    public ChipStorage(LegacySettings legacy) : this(DefaultPath(), legacy) { }

    public ChipStorage(string path, ILegacySettings legacy)
    {
        this.legacy = legacy;
        var options = new DocumentStoreOptions
        {
            DatabaseProvider = new SqliteDatabaseProvider($"Data Source={path}"),
            JsonSerializerOptions = ChipStorageJson.Default.Options,
            UseReflectionFallback = false
        };
        options.ConfigureDocument<ChipDocument>(cfg => cfg.Table = "chips");
        options.ConfigureDocument<SecretDocument>(cfg => cfg.Table = "secrets");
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
        if (stored == null || from != registration.Version)
            await this.SaveAsync(entry);
    }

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
            foreach (var (key, value) in entry.Json.Where(p => !local.Contains(p.Key)).OrderBy(p => p.Key, StringComparer.Ordinal))
                values[key] = value?.DeepClone();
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
        foreach (var document in restore.Others)
            await this.store.Upsert(document, false, ChipStorageJson.Default.ChipDocument, ct);

        var changed = new List<string>();
        foreach (var (chipId, values) in restore.Settings)
        {
            var entry = this.loaded.Values.First(e => e.Registration.ChipId == chipId);
            foreach (var (key, value) in values)
                entry.Json[key] = value?.DeepClone();
            await this.SaveAsync(entry);
            foreach (var key in values.Select(v => v.Key))
                entry.Instance.RaiseChanged(key);
            changed.Add(chipId);
        }
        return changed;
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

    public void Dispose()
    {
        // Waits for a write under way, so the file is never closed in the middle of one.
        this.writing.Wait(TimeSpan.FromSeconds(2));
        this.store.Dispose();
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

    async Task SaveAsync(Loaded entry)
    {
        await this.writing.WaitAsync();
        try
        {
            // Read under the lock, so the body written is the newest one.
            var document = new ChipDocument { Id = entry.Registration.Key, Chip = entry.Registration.ChipId, Version = entry.Registration.Version, Body = entry.Json.ToJsonString() };
            await this.store.Upsert(document, false, ChipStorageJson.Default.ChipDocument);
        }
        finally
        {
            this.writing.Release();
        }
    }

    /// <summary>A loaded chip's settings: its document in memory, which its settings class reads and writes.</summary>
    sealed class Loaded(SettingsRegistration registration, JsonObject json, ChipSettings instance, ChipStorage storage) : IChipSettingsBackend
    {
        readonly Dictionary<string, SettingKind> kinds = [];

        public SettingsRegistration Registration => registration;
        public JsonObject Json => json;
        public ChipSettings Instance => instance;

        public JsonNode? Get(string key) => json[key];

        public void Set(string key, JsonNode? value)
        {
            json[key] = value;
            _ = storage.SaveAsync(this);
        }

        public void Note(string key, SettingKind kind)
        {
            lock (this.kinds)
                this.kinds[key] = kind;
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
