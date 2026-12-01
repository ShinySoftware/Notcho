using System.Text.Json.Serialization;

namespace Notcho.Deck;

/// <summary>The grid sizes a deck comes in.</summary>
public enum DeckGridSize
{
    /// <summary>3 × 2.</summary>
    Small,

    /// <summary>5 × 3, the default.</summary>
    Standard,

    /// <summary>8 × 4.</summary>
    Large
}

public static class DeckGrid
{
    public static (int Columns, int Rows) Dimensions(DeckGridSize size) => size switch
    {
        DeckGridSize.Small => (3, 2),
        DeckGridSize.Large => (8, 4),
        _ => (5, 3)
    };

    public static int SlotCount(DeckGridSize size)
    {
        var (columns, rows) = Dimensions(size);
        return columns * rows;
    }

    public static string Name(DeckGridSize size)
    {
        var (columns, rows) = Dimensions(size);
        return $"{columns} × {rows}";
    }

    /// <summary>The dial counts a deck can have.</summary>
    public static readonly IReadOnlyList<int> DialCounts = [0, 2, 3, 4];
}

/// <summary>
/// One of a key's (or a dial's) three looks. Every field is optional: what isn't set falls back, field by
/// field (see <see cref="KeyFaces.Resolve"/>).
/// </summary>
/// <param name="Icon">A Motion Icons name.</param>
/// <param name="Image">A picture instead of the icon: a file on the computer (an app's icon is read from the app).</param>
/// <param name="IconColor">#RRGGBB.</param>
/// <param name="BackgroundColor">#RRGGBB.</param>
/// <param name="Label">Replaces the key's label while this face shows.</param>
public sealed record KeyFace(string? Icon = null, string? Image = null, string? IconColor = null, string? BackgroundColor = null, string? Label = null)
{
    public static readonly KeyFace Empty = new();

    [JsonIgnore]
    public bool IsEmpty => this.Icon == null && this.Image == null && this.IconColor == null && this.BackgroundColor == null && this.Label == null;
}

/// <summary>Which face shows.</summary>
public enum KeyState
{
    /// <summary>Resting; for actions with an on/off state, while it's off.</summary>
    Inactive,

    /// <summary>While the action's state is on: playing, muted, a timer running, a script running.</summary>
    Active,

    /// <summary>While the key is held down, and until the press has finished.</summary>
    Pressed
}

/// <summary>A key on the deck: an action, how it's set up, and its three faces.</summary>
public sealed record DeckKey
{
    public required string Id { get; init; }

    /// <summary>The action it runs (see Notcho's catalogue), or <see cref="DeckActionIds.Folder"/>.</summary>
    public required string ActionId { get; init; }

    public string? Label { get; init; }

    /// <summary>The action's settings, by name: timer minutes, a URL, a script path. Text, parsed by the action.</summary>
    public IReadOnlyDictionary<string, string> Parameters { get; init; } = new Dictionary<string, string>();

    /// <summary>Asks "Run …?" before running.</summary>
    public bool Confirm { get; init; }

    public KeyFace Inactive { get; init; } = KeyFace.Empty;

    public KeyFace? Active { get; init; }

    public KeyFace? Pressed { get; init; }

    /// <summary>For a folder key: the folder it opens.</summary>
    public string? FolderId { get; init; }

    /// <summary>For a multi action key: what it runs, in order.</summary>
    public IReadOnlyList<DeckStep> Steps { get; init; } = [];

    public string? Parameter(string name) => this.Parameters.TryGetValue(name, out var value) && !String.IsNullOrWhiteSpace(value) ? value : null;

    public KeyFace Face(KeyState state) => state switch
    {
        KeyState.Active => this.Active ?? KeyFace.Empty,
        KeyState.Pressed => this.Pressed ?? KeyFace.Empty,
        _ => this.Inactive
    };

    public DeckKey WithFace(KeyState state, KeyFace face) => state switch
    {
        KeyState.Active => this with { Active = face.IsEmpty ? null : face },
        KeyState.Pressed => this with { Pressed = face.IsEmpty ? null : face },
        _ => this with { Inactive = face }
    };
}

/// <summary>One step of a multi action key: an action with its settings, then an optional pause.</summary>
/// <param name="DelayMs">How long to wait after this step before the next, in milliseconds.</param>
public sealed record DeckStep(string ActionId, IReadOnlyDictionary<string, string> Parameters, int DelayMs = 0)
{
    public string? Parameter(string name) => this.Parameters.TryGetValue(name, out var value) && !String.IsNullOrWhiteSpace(value) ? value : null;

    /// <summary>The step as a key of its own, for its action to run.</summary>
    public DeckKey AsKey(string id) => new() { Id = id, ActionId = this.ActionId, Parameters = this.Parameters };
}

/// <summary>A dial under the keys: a value it controls, and something a press does.</summary>
public sealed record DeckDial
{
    public required string Id { get; init; }

    /// <summary>The dial action it controls (see Notcho's catalogue).</summary>
    public required string ActionId { get; init; }

    public string? Label { get; init; }

    public IReadOnlyDictionary<string, string> Parameters { get; init; } = new Dictionary<string, string>();

    /// <summary>How far one step moves it; null for the action's own.</summary>
    public double? Step { get; init; }

    /// <summary>The key action a press runs: null for the dial action's own, <see cref="DeckActionIds.None"/> for nothing.</summary>
    public string? PressActionId { get; init; }

    /// <summary>The slider's colour, #RRGGBB; null for the default.</summary>
    public string? TrackColor { get; init; }

    public KeyFace Inactive { get; init; } = KeyFace.Empty;

    public KeyFace? Active { get; init; }

    public KeyFace? Pressed { get; init; }

    public KeyFace Face(KeyState state) => state switch
    {
        KeyState.Active => this.Active ?? KeyFace.Empty,
        KeyState.Pressed => this.Pressed ?? KeyFace.Empty,
        _ => this.Inactive
    };

    public DeckDial WithFace(KeyState state, KeyFace face) => state switch
    {
        KeyState.Active => this with { Active = face.IsEmpty ? null : face },
        KeyState.Pressed => this with { Pressed = face.IsEmpty ? null : face },
        _ => this with { Inactive = face }
    };
}

/// <summary>
/// A page of keys and dials. The root has no parent; any other folder is opened from a folder key, and
/// its first slot is always its Back key (nothing is stored there).
/// </summary>
public sealed record DeckFolder
{
    public required string Id { get; init; }

    public string Name { get; init; } = "";

    /// <summary>Null for the root.</summary>
    public string? ParentId { get; init; }

    /// <summary>One per grid slot, row by row; null is an empty slot.</summary>
    public IReadOnlyList<DeckKey?> Keys { get; init; } = [];

    /// <summary>One per dial slot; null is an empty dial.</summary>
    public IReadOnlyList<DeckDial?> Dials { get; init; } = [];

    [JsonIgnore]
    public bool IsRoot => this.ParentId == null;
}

/// <summary>The whole deck: the grid, the dial count and every folder (the root first).</summary>
public sealed record DeckLayout
{
    public int Version { get; init; } = 1;

    public DeckGridSize GridSize { get; init; } = DeckGridSize.Standard;

    public int DialCount { get; init; }

    public IReadOnlyList<DeckFolder> Folders { get; init; } = [];

    [JsonIgnore]
    public DeckFolder Root => this.Folders[0];

    public DeckFolder? Folder(string? id) => id == null ? null : this.Folders.FirstOrDefault(f => f.Id == id);

    [JsonIgnore]
    public IEnumerable<DeckKey> AllKeys => this.Folders.SelectMany(f => f.Keys).OfType<DeckKey>();

    [JsonIgnore]
    public IEnumerable<DeckDial> AllDials => this.Folders.SelectMany(f => f.Dials).OfType<DeckDial>();

    public (DeckFolder Folder, int Slot)? FindKey(string keyId)
    {
        foreach (var folder in this.Folders)
        {
            for (var i = 0; i < folder.Keys.Count; i++)
            {
                if (folder.Keys[i]?.Id == keyId)
                    return (folder, i);
            }
        }
        return null;
    }

    public (DeckFolder Folder, int Slot)? FindDial(string dialId)
    {
        foreach (var folder in this.Folders)
        {
            for (var i = 0; i < folder.Dials.Count; i++)
            {
                if (folder.Dials[i]?.Id == dialId)
                    return (folder, i);
            }
        }
        return null;
    }
}

/// <summary>Action ids the deck itself understands, whatever app serves it.</summary>
public static class DeckActionIds
{
    /// <summary>A key that opens a folder.</summary>
    public const string Folder = "deck.folder";

    /// <summary>A folder's Back key. Never stored: drawn in every folder's first slot.</summary>
    public const string Back = "deck.back";

    /// <summary>A dial press that does nothing.</summary>
    public const string None = "none";

    /// <summary>A key that runs several actions, one after another.</summary>
    public const string Multi = "deck.multi";
}
