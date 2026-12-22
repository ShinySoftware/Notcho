using System.Text.Json.Nodes;

namespace Notcho.Chips;

/// <summary>What a setting is stored as.</summary>
public enum SettingKind { Text, Number, Flag, List }

/// <summary>Where a <see cref="ChipSettings"/> keeps its values: the host's store, or a reader for today's settings.</summary>
public interface IChipSettingsBackend
{
    JsonNode? Get(string key);

    void Set(string key, JsonNode? value);

    /// <summary>A setting was read as <paramref name="kind"/>: what backups check its value against.</summary>
    void Note(string key, SettingKind kind);
}

/// <summary>
/// A chip's settings: one property per setting, written with the same helpers Notcho's settings always used
/// (<see cref="Text"/>, <see cref="Double"/>, <see cref="Bool"/>, <see cref="List"/>, <see cref="Set{T}"/>), so a
/// setting moves into a chip as it was. Kept in the chip's document; read from today's settings the first time.
/// </summary>
/// <remarks>
/// The keys a chip has are learnt by reading every public property once (see <see cref="ChipBuilder.Settings{T}"/>),
/// so a setting added later is moved over, backed up and restored without anyone listing it.
/// </remarks>
public abstract class ChipSettings
{
    static readonly IReadOnlySet<string> None = new HashSet<string>();

    IChipSettingsBackend? backend;

    /// <summary>A setting the user controls changed. The argument is the setting's name.</summary>
    public event EventHandler<string>? Changed;

    /// <summary>
    /// Keys never backed up: what names things on this computer (folders, devices, positions), what you've made
    /// rather than chosen, and the app's own bookkeeping.
    /// </summary>
    public virtual IReadOnlySet<string> LocalKeys => None;

    /// <summary>
    /// Keys backed up, but never synced to the other computers (Settings sync): what fits this computer's screens, desk
    /// and network rather than the person (a window's place, the plate's edge, a port, the last tab). A key in
    /// <see cref="LocalKeys"/> never travels anyway, so it needn't be listed here too.
    /// </summary>
    public virtual IReadOnlySet<string> MachineKeys => None;

    /// <summary>
    /// Keys Settings sync merges rather than taking the latest: a collection changed in parts on several computers at once
    /// (the tasks), where the latest whole would lose what the other computer did. What arrives is put together with
    /// what's here by <see cref="Merge"/>, whichever was written last.
    /// </summary>
    public virtual IReadOnlySet<string> MergedKeys => None;

    /// <summary>
    /// One of <see cref="MergedKeys"/> as it is here, put together with how another computer has it. The answer has to be
    /// the same whichever side does it and in whichever order (so both computers end up with the same value, and the
    /// same again from merging it once more), and changes nothing else.
    /// </summary>
    public virtual JsonNode? Merge(string key, JsonNode? here, JsonNode? there) => there;

    /// <summary>Set by the host once the chip's document is loaded; before then nothing can be read.</summary>
    public void Bind(IChipSettingsBackend backend) => this.backend = backend;

    IChipSettingsBackend Backend => this.backend ?? throw new InvalidOperationException($"{this.GetType().Name} was read before its chip loaded.");

    /// <summary>Raises <see cref="Changed"/>: after a restore, for each setting it put back.</summary>
    public void RaiseChanged(string key) => this.Changed?.Invoke(this, key);

    protected string? Text(string key)
    {
        this.Backend.Note(key, SettingKind.Text);
        return this.Backend.Get(key) is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    }

    protected double Double(string key, double fallback)
    {
        this.Backend.Note(key, SettingKind.Number);
        return this.Backend.Get(key) is JsonValue v && v.TryGetValue<double>(out var d) ? d : fallback;
    }

    protected bool Bool(string key, bool fallback)
    {
        this.Backend.Note(key, SettingKind.Flag);
        return this.Backend.Get(key) is JsonValue v && v.TryGetValue<bool>(out var b) ? b : fallback;
    }

    /// <summary>A list, or null when unset - or unreadable, which is no worse than unset for a list of places.</summary>
    protected string[]? List(string key)
    {
        this.Backend.Note(key, SettingKind.List);
        return this.Backend.Get(key) is JsonArray a ? a.Select(n => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : "").ToArray() : null;
    }

    protected bool Contains(string key) => this.Backend.Get(key) != null;

    /// <summary>Null for an empty string: a setting cleared to "" reads as unset.</summary>
    protected static string? NullIfEmpty(string s) => s.Length == 0 ? null : s;

    /// <param name="notify">
    /// False for bookkeeping the app writes itself (the last tab, the tray list), which nothing needs to react to:
    /// raising Changed for those would rebuild the notch for no reason.
    /// </param>
    protected void Set<T>(string key, T value, bool notify = true)
    {
        var node = ToNode(value);
        // The value it already has: nothing to write, and nothing changed for anyone to react to.
        if (JsonNode.DeepEquals(this.Backend.Get(key), node))
            return;
        this.Backend.Set(key, node);
        if (notify)
            this.Changed?.Invoke(this, key);
    }

    /// <summary>A value as the document stores it: text, a number, a flag or a list of text.</summary>
    public static JsonNode? ToNode<T>(T value) => value switch
    {
        null => null,
        string s => JsonValue.Create(s),
        bool b => JsonValue.Create(b),
        double d => JsonValue.Create(d),
        float f => JsonValue.Create((double)f),
        int i => JsonValue.Create((double)i),
        long l => JsonValue.Create((double)l),
        IEnumerable<string> list => new JsonArray(list.Select(x => (JsonNode?)JsonValue.Create(x)).ToArray()),
        _ => throw new NotSupportedException($"A {typeof(T).Name} can't be a setting: keep text, a number, a flag or a list of text.")
    };

    /// <summary>Whether a stored value holds the kind a setting reads.</summary>
    public static bool IsKind(JsonNode? node, SettingKind kind) => kind switch
    {
        SettingKind.Text => node is JsonValue v && v.GetValueKind() == System.Text.Json.JsonValueKind.String,
        SettingKind.Number => node is JsonValue v && v.GetValueKind() == System.Text.Json.JsonValueKind.Number,
        SettingKind.Flag => node is JsonValue v && v.GetValueKind() is System.Text.Json.JsonValueKind.True or System.Text.Json.JsonValueKind.False,
        _ => node is JsonArray a && a.All(x => x is JsonValue v && v.GetValueKind() == System.Text.Json.JsonValueKind.String)
    };
}
