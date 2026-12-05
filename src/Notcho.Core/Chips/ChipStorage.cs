using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Shiny.DocumentDb;
using Shiny.DocumentDb.Sqlite;
using Notcho.Chips;
using Shiny.Extensions.Stores;

namespace Notcho.Chips;

/// <summary>One chip document as stored: its JSON body kept as text, so the store never needs the chip's types.</summary>
public sealed class ChipDocument
{
    /// <summary>"chip/Name", e.g. "weather/WeatherSettings".</summary>
    public string Id { get; set; } = "";
    public string Chip { get; set; } = "";
    public string Name { get; set; } = "";
    public ChipScope Scope { get; set; }
    public int Version { get; set; }
    public string Body { get; set; } = "{}";
}

[JsonSerializable(typeof(ChipDocument))]
[JsonSourceGenerationOptions(UseStringEnumConverter = true)]
sealed partial class ChipStorageJson : JsonSerializerContext;

/// <summary>A backup's chip documents, checked and migrated, ready to write.</summary>
/// <param name="Documents">Every document to write: this build's chips, brought up to date, and others kept as they were.</param>
/// <param name="Restored">The keys of this build's documents among them.</param>
public sealed record ChipRestore(IReadOnlyList<ChipDocument> Documents, IReadOnlySet<string> Restored);

/// <summary>
/// Every chip's documents, in a DocumentDb SQLite file beside Notcho's other data. Each is loaded and migrated once
/// at launch (<see cref="LoadAsync"/>); after that reads come from memory and writes go straight to the file.
/// </summary>
public sealed class ChipStorage : IChipStoreFactory, IDisposable
{
    /// <summary>The backup format with chips in it. Format 1 is a key/value backup from before chips.</summary>
    public const int BackupFormat = 2;

    readonly DocumentStore store;
    readonly ILegacySettings legacy;
    readonly Dictionary<string, JsonObject> loaded = [];
    readonly Dictionary<string, Action<SettingsChange>> listeners = [];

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
        this.store = new DocumentStore(options);
    }

    static string DefaultPath()
    {
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Notcho");
        Directory.CreateDirectory(folder);
        return Path.Combine(folder, "chips.db");
    }

    /// <summary>
    /// Loads <paramref name="chip"/>'s documents and brings each up to date: read from today's settings the first
    /// time, migrated when older, refused when newer. Throws when one can't be read, which keeps the chip out of this run.
    /// </summary>
    public async Task LoadAsync(ChipDescriptor chip, CancellationToken ct = default)
    {
        foreach (var registration in chip.Documents)
        {
            var stored = await this.store.Get(registration.Key, ChipStorageJson.Default.ChipDocument, ct);
            var (json, from) = stored == null ? this.FirstTime(registration) : (Parse(stored.Body), stored.Version);
            var current = Bring(registration, json, from);
            if (stored == null || from != registration.Version)
                await this.store.Upsert(ToDocument(registration, current), false, ChipStorageJson.Default.ChipDocument, ct);
            this.loaded[registration.Key] = current;
        }
    }

    public IChipStore<T> Create<T>(DocumentRegistration registration, JsonTypeInfo<T> json) where T : class, new()
        => new ChipStore<T>(this, registration, json);

    /// <summary>Every chip document in the Settings scope, this build's and any others the file holds, for a backup.</summary>
    public async Task<JsonObject> ExportAsync(CancellationToken ct = default)
    {
        var all = await this.store.Query(ChipStorageJson.Default.ChipDocument).Where(d => d.Scope == ChipScope.Settings).ToList(ct);
        var chips = new JsonObject();
        foreach (var document in all.OrderBy(d => d.Id, StringComparer.Ordinal))
            chips[document.Id] = new JsonObject { ["version"] = document.Version, ["body"] = Parse(document.Body) };
        return chips;
    }

    /// <summary>
    /// Checks a backup's chips without changing anything: each of this build's documents migrated up to date and
    /// readable, none from a newer version. A format 1 backup (before chips) is read through each chip's legacy
    /// reader instead. Documents for chips this build doesn't have are kept as they are, for a build that does.
    /// </summary>
    /// <exception cref="FormatException">A document can't be restored, and why.</exception>
    public ChipRestore Verify(int format, JsonObject? chips, JsonObject? legacySettings, IEnumerable<ChipDescriptor> descriptors)
    {
        var registrations = descriptors.SelectMany(d => d.Documents).Where(r => r.Scope == ChipScope.Settings).ToDictionary(r => r.Key);
        var documents = new List<ChipDocument>();
        var restored = new HashSet<string>();

        foreach (var registration in registrations.Values)
        {
            var (json, from) = format >= BackupFormat
                ? chips?[registration.Key] is JsonObject entry ? (entry["body"] as JsonObject ?? [], entry["version"]?.GetValue<int>() ?? 1) : (null, 0)
                : registration.Migrations.Legacy is { } read && legacySettings != null ? (read(new BackupLegacySettings(legacySettings)), 1) : (null, 0);
            if (json != null)
            {
                documents.Add(ToDocument(registration, Checked(registration, json, from)));
                restored.Add(registration.Key);
            }
        }

        var others = (chips ?? []).Where(c => !registrations.ContainsKey(c.Key) && c.Value is JsonObject).Select(c => (c.Key, Entry: (JsonObject)c.Value!));
        foreach (var (key, entry) in others)
        {
            var parts = key.Split('/', 2);
            documents.Add(new ChipDocument
            {
                Id = key, Chip = parts[0], Name = parts.Length > 1 ? parts[1] : "", Scope = ChipScope.Settings,
                Version = entry["version"]?.GetValue<int>() ?? 1, Body = (entry["body"] ?? new JsonObject()).ToJsonString()
            });
        }
        return new ChipRestore(documents, restored);
    }

    /// <summary>Writes a verified restore in one transaction, then tells each restored document's store.</summary>
    public async Task RestoreAsync(ChipRestore restore, CancellationToken ct = default)
    {
        await using (var session = this.store.OpenSession())
        {
            foreach (var document in restore.Documents)
                session.Upsert(document, ChipStorageJson.Default.ChipDocument);
            await session.SaveChanges(ct);
        }

        foreach (var document in restore.Documents.Where(d => restore.Restored.Contains(d.Id)))
        {
            this.loaded[document.Id] = Parse(document.Body);
            if (this.listeners.TryGetValue(document.Id, out var listener))
                listener(new SettingsChange(SettingsChangeReason.Restored));
        }
    }

    public void Dispose() => this.store.Dispose();

    (JsonObject Json, int Version) FirstTime(DocumentRegistration registration)
        => registration.Migrations.Legacy is { } read ? (read(this.legacy), 1) : ([], registration.Version);

    /// <summary>Up to date, or an exception saying why not.</summary>
    static JsonObject Bring(DocumentRegistration registration, JsonObject json, int from)
    {
        if (from > registration.Version)
            throw new InvalidOperationException($"{registration.Key} was saved by a newer Notcho (version {from}, this one reads up to {registration.Version}).");
        var current = registration.Migrations.Run(json, from, registration.Version);
        // Read it once as the chip's type, so a document that can't be read fails here, at launch, not in the tab.
        JsonSerializer.Deserialize(current, registration.Json);
        return current;
    }

    static JsonObject Checked(DocumentRegistration registration, JsonObject json, int from)
    {
        try
        {
            return Bring(registration, (JsonObject)json.DeepClone(), from);
        }
        catch (Exception ex)
        {
            throw new FormatException($"{registration.Key}: {ex.Message}", ex);
        }
    }

    static JsonObject Parse(string body) => JsonNode.Parse(body) as JsonObject ?? [];

    static ChipDocument ToDocument(DocumentRegistration registration, JsonObject json) => new()
    {
        Id = registration.Key, Chip = registration.ChipId, Name = registration.Name,
        Scope = registration.Scope, Version = registration.Version, Body = json.ToJsonString()
    };

    internal JsonObject Current(DocumentRegistration registration)
        => this.loaded.TryGetValue(registration.Key, out var json) ? json : throw new InvalidOperationException($"{registration.Key} wasn't loaded: its chip isn't running.");

    internal Task SaveAsync(DocumentRegistration registration, JsonObject json)
    {
        this.loaded[registration.Key] = json;
        return this.store.Upsert(ToDocument(registration, json), false, ChipStorageJson.Default.ChipDocument);
    }

    internal void Listen(DocumentRegistration registration, Action<SettingsChange> listener) => this.listeners[registration.Key] = listener;

    /// <summary>A format 1 backup's settings, read the way today's store reads them.</summary>
    sealed class BackupLegacySettings(JsonObject settings) : ILegacySettings
    {
        public string? Text(string key) => settings[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
        public double? Number(string key) => settings[key] is JsonValue v && v.TryGetValue<double>(out var d) ? d : null;
        public bool? Flag(string key) => settings[key] is JsonValue v && v.TryGetValue<bool>(out var b) ? b : null;
        public string[]? List(string key) => settings[key] is JsonArray a ? a.Select(n => n?.GetValue<string>() ?? "").ToArray() : null;
    }
}

/// <summary>A chip's document in memory, its writes going to <see cref="ChipStorage"/>.</summary>
sealed class ChipStore<T> : IChipStore<T> where T : class, new()
{
    readonly ChipStorage storage;
    readonly DocumentRegistration registration;
    readonly JsonTypeInfo<T> json;
    T? value;

    public ChipStore(ChipStorage storage, DocumentRegistration registration, JsonTypeInfo<T> json)
    {
        this.storage = storage;
        this.registration = registration;
        this.json = json;
        storage.Listen(registration, change =>
        {
            this.value = null;
            this.Changed?.Invoke(this, change);
        });
    }

    public event EventHandler<SettingsChange>? Changed;

    public T Value => this.value ??= this.storage.Current(this.registration).Deserialize(this.json) ?? new T();

    public async Task UpdateAsync(Func<T, T> change)
    {
        // In memory first, so a read straight after the change (a setter, then a getter) sees it; then to the file.
        var next = change(this.Value);
        this.value = next;
        var saving = this.storage.SaveAsync(this.registration, (JsonObject)JsonSerializer.SerializeToNode(next, this.json)!);
        this.Changed?.Invoke(this, new SettingsChange(SettingsChangeReason.Edited));
        await saving;
    }
}

/// <summary>Today's key/value settings, for each chip's first migration.</summary>
public sealed class LegacySettings : ILegacySettings
{
    readonly IKeyValueStore store;

    public LegacySettings(IKeyValueStore store) => this.store = store;

    public string? Text(string key) => this.store.Contains(key) ? this.store.Get<string?>(key, null) : null;
    public double? Number(string key) => this.store.Contains(key) ? this.store.Get(key, 0d) : null;
    public bool? Flag(string key) => this.store.Contains(key) ? this.store.Get(key, false) : null;
    public string[]? List(string key) => this.store.Contains(key) ? this.store.Get<string[]?>(key, null) : null;
}
