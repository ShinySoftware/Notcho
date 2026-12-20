using System.Globalization;

namespace Notcho.Services;

/// <summary>What a change to a setting means for a plate.</summary>
public enum PlateChange
{
    /// <summary>Nothing of this plate's.</summary>
    None,
    /// <summary>Turned on or off.</summary>
    OnOff,
    /// <summary>Moved to another edge or place: it comes up again from hidden.</summary>
    Moved,
    /// <summary>Its tiles, look, display or window mode: built again.</summary>
    Restyled
}

/// <summary>
/// One plate's settings: today's plate reads the settings it always had (<see cref="FirstPlateSettings"/>), and each added
/// one a line of its own (<see cref="AddedPlateSettings"/>), so a plate is the same code whichever it is.
/// </summary>
public interface IPlateSettings
{
    /// <summary>Stored, never renamed: <see cref="PlateSettings.FirstId"/> for today's plate.</summary>
    string Id { get; }
    bool On { get; set; }
    IReadOnlyList<string> Items { get; set; }
    PlatePosition Position { get; set; }
    PlateEdge Edge { get; set; }
    PlateWindowMode WindowMode { get; set; }
    PlateSize Size { get; set; }
    NotchFill Fill { get; set; }
    bool TileBackgrounds { get; set; }
    /// <summary>The display, by id; empty for the main one.</summary>
    string Display { get; set; }
    double ShowDelay { get; set; }
    double HideDelay { get; set; }
    bool HideInFullScreen { get; set; }
    /// <summary>Where it was left floating, by display.</summary>
    IReadOnlyDictionary<string, Point> FloatingPositions { get; set; }
    /// <summary>What a change to the setting with this name means for it.</summary>
    PlateChange ChangeOf(string key);
}

/// <summary>Today's plate, over the settings it has always had, so nothing about it changes with several plates.</summary>
public sealed class FirstPlateSettings(AppSettings settings) : IPlateSettings
{
    public string Id => PlateSettings.FirstId;
    public bool On { get => settings.PlateOn; set => settings.PlateOn = value; }
    public IReadOnlyList<string> Items { get => settings.PlateItems; set => settings.PlateItems = value; }
    public PlatePosition Position { get => settings.PlatePosition; set => settings.PlatePosition = value; }
    public PlateEdge Edge { get => settings.PlateEdge; set => settings.PlateEdge = value; }
    public PlateWindowMode WindowMode { get => settings.PlateWindowMode; set => settings.PlateWindowMode = value; }
    public PlateSize Size { get => settings.PlateSize; set => settings.PlateSize = value; }
    public NotchFill Fill { get => settings.PlateFill; set => settings.PlateFill = value; }
    public bool TileBackgrounds { get => settings.PlateTileBackgrounds; set => settings.PlateTileBackgrounds = value; }
    public string Display { get => settings.PlateDisplay; set => settings.PlateDisplay = value; }
    public double ShowDelay { get => settings.PlateShowDelay; set => settings.PlateShowDelay = value; }
    public double HideDelay { get => settings.PlateHideDelay; set => settings.PlateHideDelay = value; }
    public bool HideInFullScreen { get => settings.PlateHideInFullScreen; set => settings.PlateHideInFullScreen = value; }

    public IReadOnlyDictionary<string, Point> FloatingPositions
    {
        get => settings.PlateFloatingPositions.Where(kv => !kv.Key.Contains('@')).ToDictionary(kv => kv.Key, kv => kv.Value);
        set => settings.PlateFloatingPositions = settings.PlateFloatingPositions.Where(kv => kv.Key.Contains('@')).Concat(value).ToDictionary(kv => kv.Key, kv => kv.Value);
    }

    public PlateChange ChangeOf(string key) => key switch
    {
        nameof(AppSettings.PlateOn) => PlateChange.OnOff,
        nameof(AppSettings.PlatePosition) or nameof(AppSettings.PlateEdge) => PlateChange.Moved,
        nameof(AppSettings.PlateItems) or nameof(AppSettings.PlateSize) or nameof(AppSettings.PlateFill) or nameof(AppSettings.PlateTileBackgrounds)
            or nameof(AppSettings.PlateDisplay) or nameof(AppSettings.PlateWindowMode) or nameof(AppSettings.PlateHideInFullScreen) => PlateChange.Restyled,
        _ => PlateChange.None
    };
}

/// <summary>
/// A plate added beside today's: what syncs (on, tiles, look) a line in <see cref="AppSettings.AddedPlates"/>, and what fits
/// this computer (display, edge, place, window mode, size) a line in <see cref="AppSettings.AddedPlatePlaces"/>. A line that's
/// missing or unreadable reads as the defaults.
/// </summary>
public sealed class AddedPlateSettings(AppSettings settings, string id) : IPlateSettings
{
    public string Id => id;

    /// <summary>The synced line: id, on, tile cards, hide in full screen, show and hide delays, tiles, fill (which has bars of its own).</summary>
    string[] Line => Find(settings.AddedPlates, 8) ?? [id, "1", "1", "1", "150", "500", "", NotchFill.Frosted.Serialize()];

    /// <summary>This computer's line: id, display, edge, place, window mode, size.</summary>
    string[] Place => Find(settings.AddedPlatePlaces, 6) ?? [id, "", nameof(PlateEdge.Bottom), nameof(PlatePosition.AboveDock), nameof(PlateWindowMode.KeepClear), nameof(PlateSize.Medium)];

    /// <summary>This plate's line, split into its parts, the last taking what's left.</summary>
    string[]? Find(IReadOnlyList<string> lines, int parts) => lines
        .Select(l => l.Split('|', parts))
        .FirstOrDefault(p => p.Length == parts && p[0] == id);

    void SetLine(int index, string value)
    {
        var line = this.Line;
        // The fill is last, and has bars of its own.
        line[index] = index == 7 ? value : value.Replace("|", "", StringComparison.Ordinal);
        settings.AddedPlates = PlateSettings.Replace(settings.AddedPlates, id, String.Join('|', line));
    }

    void SetPlace(int index, string value)
    {
        var line = this.Place;
        line[index] = value.Replace("|", "", StringComparison.Ordinal);
        settings.AddedPlatePlaces = PlateSettings.Replace(settings.AddedPlatePlaces, id, String.Join('|', line));
    }

    static double Number(string text, double fallback) => System.Double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : fallback;

    static T Named<T>(string text, T fallback) where T : struct, Enum => Enum.TryParse<T>(text, out var v) ? v : fallback;

    public bool On { get => this.Line[1] == "1"; set => this.SetLine(1, value ? "1" : "0"); }
    public bool TileBackgrounds { get => this.Line[2] == "1"; set => this.SetLine(2, value ? "1" : "0"); }
    public bool HideInFullScreen { get => this.Line[3] == "1"; set => this.SetLine(3, value ? "1" : "0"); }
    public double ShowDelay { get => Number(this.Line[4], 150); set => this.SetLine(4, Math.Clamp(Math.Round(value), 0, AppSettings.MaxPlateDelay).ToString(CultureInfo.InvariantCulture)); }
    public double HideDelay { get => Number(this.Line[5], 500); set => this.SetLine(5, Math.Clamp(Math.Round(value), 0, AppSettings.MaxPlateDelay).ToString(CultureInfo.InvariantCulture)); }

    public IReadOnlyList<string> Items
    {
        get => this.Line[6].Split(',', StringSplitOptions.RemoveEmptyEntries);
        set => this.SetLine(6, String.Join(',', value.Distinct().Select(v => v.Replace(",", "", StringComparison.Ordinal))));
    }

    public NotchFill Fill { get => NotchFill.Parse(this.Line[7]); set => this.SetLine(7, value.Serialize()); }

    public string Display { get => this.Place[1]; set => this.SetPlace(1, value); }
    public PlateEdge Edge { get => Named(this.Place[2], PlateEdge.Bottom); set => this.SetPlace(2, value.ToString()); }
    public PlatePosition Position { get => Named(this.Place[3], PlatePosition.AboveDock); set => this.SetPlace(3, value.ToString()); }
    public PlateWindowMode WindowMode { get => Named(this.Place[4], PlateWindowMode.KeepClear); set => this.SetPlace(4, value.ToString()); }
    public PlateSize Size { get => Named(this.Place[5], PlateSize.Medium); set => this.SetPlace(5, value.ToString()); }

    /// <summary>Kept with today's plate's, by <c>id@display</c>.</summary>
    public IReadOnlyDictionary<string, Point> FloatingPositions
    {
        get => settings.PlateFloatingPositions
            .Where(kv => kv.Key.StartsWith(id + "@", StringComparison.Ordinal))
            .ToDictionary(kv => kv.Key[(id.Length + 1)..], kv => kv.Value);
        set => settings.PlateFloatingPositions = settings.PlateFloatingPositions
            .Where(kv => !kv.Key.StartsWith(id + "@", StringComparison.Ordinal))
            .Concat(value.Select(kv => new KeyValuePair<string, Point>($"{id}@{kv.Key}", kv.Value)))
            .ToDictionary(kv => kv.Key, kv => kv.Value);
    }

    /// <summary>Either list may have changed this plate's line: the on and off is sorted out by its host, and it's built again.</summary>
    public PlateChange ChangeOf(string key) => key is nameof(AppSettings.AddedPlates) or nameof(AppSettings.AddedPlatePlaces) ? PlateChange.Restyled : PlateChange.None;
}

/// <summary>The rules for several plates, apart from any window, so they're tested.</summary>
public static class PlateSettings
{
    /// <summary>Today's plate's id.</summary>
    public const string FirstId = "plate";

    /// <summary>A list with this plate's line replaced, or added at the end.</summary>
    public static IReadOnlyList<string> Replace(IReadOnlyList<string> lines, string id, string line)
    {
        var others = lines.Where(l => l.Split('|')[0] != id).ToList();
        var at = lines.ToList().FindIndex(l => l.Split('|')[0] == id);
        others.Insert(at < 0 ? others.Count : at, line);
        return others;
    }

    /// <summary>The added plates' ids, in the order they were added.</summary>
    public static IReadOnlyList<string> AddedIds(IReadOnlyList<string> lines) => lines.Select(l => l.Split('|')[0]).Where(i => i.Length > 0).Distinct().ToList();

    /// <summary>The next added plate's id: <c>plate-2</c>, then the first number free.</summary>
    public static string NextId(IReadOnlyList<string> ids)
        => Enumerable.Range(2, ids.Count + 1).Select(n => $"plate-{n}").First(candidate => !ids.Contains(candidate));

    /// <summary>
    /// The edges a plate may take on its display: never the top (the notch's plate is there) unless it's already there,
    /// and never one another plate, docked or revealed on the same display, already has. Floating plates take no edge.
    /// </summary>
    public static IReadOnlyList<PlateEdge> FreeEdges(IPlateSettings plate, IEnumerable<IPlateSettings> all)
    {
        var taken = all
            .Where(p => p.Id != plate.Id && p.On && p.Position != PlatePosition.Floating && p.Display == plate.Display)
            .Select(p => p.Edge)
            .ToHashSet();
        return new[] { PlateEdge.Bottom, PlateEdge.Top, PlateEdge.Left, PlateEdge.Right }
            .Where(e => e == plate.Edge || (e != PlateEdge.Top && !taken.Contains(e)))
            .ToList();
    }

    /// <summary>Where a new plate goes: the first edge free of the bottom, left and right on the main display, else floating.</summary>
    public static (PlateEdge Edge, PlatePosition Position) PlaceForNew(IEnumerable<IPlateSettings> all)
    {
        var taken = all.Where(p => p.On && p.Position != PlatePosition.Floating && p.Display.Length == 0).Select(p => p.Edge).ToHashSet();
        var free = new[] { PlateEdge.Bottom, PlateEdge.Left, PlateEdge.Right }.Where(e => !taken.Contains(e)).Select(e => (PlateEdge?)e).FirstOrDefault();
        return free is { } edge ? (edge, PlatePosition.AboveDock) : (PlateEdge.Bottom, PlatePosition.Floating);
    }
}
