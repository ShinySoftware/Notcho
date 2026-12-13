using Notcho.Platform;

namespace Notcho.Services;

/// <summary>
/// Snap's settings: whether its shortcuts are watched and what each layout's is, the room between windows, the key held to
/// drag a window from anywhere in it, and whether windows dragged by their title bars snap too.
/// </summary>
public sealed class SnapSettings : ChipSettings
{
    /// <summary>The modifiers every shortcut starts with: ⌃⌥ on a Mac, Ctrl+Alt on Windows, which neither system uses itself.</summary>
    public const KeyStrokeModifiers DefaultModifiers = KeyStrokeModifiers.Control | KeyStrokeModifiers.Option;

    /// <summary>
    /// Each layout's key to start with, held with <see cref="DefaultModifiers"/>: the arrows for the halves, the keys round
    /// I and J for the quarters (in the shape of the screen), D, F and G for the thirds with E and T for two of them, Return
    /// to maximise, = for almost, C to centre, the delete key to restore, and the brackets for the displays either side.
    /// </summary>
    public static readonly IReadOnlyDictionary<SnapLayout, string> DefaultKeys = new Dictionary<SnapLayout, string>
    {
        [SnapLayout.LeftHalf] = "Left",
        [SnapLayout.RightHalf] = "Right",
        [SnapLayout.TopHalf] = "Up",
        [SnapLayout.BottomHalf] = "Down",
        [SnapLayout.TopLeft] = "U",
        [SnapLayout.TopRight] = "I",
        [SnapLayout.BottomLeft] = "J",
        [SnapLayout.BottomRight] = "K",
        [SnapLayout.LeftThird] = "D",
        [SnapLayout.CentreThird] = "F",
        [SnapLayout.RightThird] = "G",
        [SnapLayout.LeftTwoThirds] = "E",
        [SnapLayout.RightTwoThirds] = "T",
        [SnapLayout.Maximise] = "Return",
        [SnapLayout.AlmostMaximise] = "=",
        [SnapLayout.Centre] = "C",
        [SnapLayout.Restore] = "Delete",
        [SnapLayout.NextDisplay] = "]",
        [SnapLayout.PreviousDisplay] = "["
    };

    /// <summary>A layout's shortcut to start with.</summary>
    public static KeyStroke DefaultShortcut(SnapLayout layout) => new(DefaultModifiers, DefaultKeys[layout]);

    /// <summary>The shortcuts are watched. Off until it's turned on, so no key is taken from other apps unasked.</summary>
    public bool SnapKeysOn
    {
        get => this.Bool(nameof(this.SnapKeysOn), false);
        set => this.Set(nameof(this.SnapKeysOn), value);
    }

    /// <summary>
    /// Each layout's shortcut, one line each: the layout's name, an equals sign, and its shortcut as
    /// <see cref="KeyShortcuts.Format"/> writes it, or nothing for none. A layout with no line has its default.
    /// </summary>
    public string[] SnapKeys
    {
        get => this.List(nameof(this.SnapKeys)) ?? [];
        set => this.Set(nameof(this.SnapKeys), value);
    }

    /// <summary>The room between windows, and between a window and the display's edges, in points.</summary>
    public double SnapGap
    {
        get => Math.Clamp(this.Double(nameof(this.SnapGap), SnapGeometry.DefaultGap), 0, SnapGeometry.MaxGap);
        set => this.Set(nameof(this.SnapGap), Math.Clamp(value, 0, SnapGeometry.MaxGap));
    }

    /// <summary>The key held to drag a window from anywhere in it (a <see cref="SnapDragKey"/>'s name). Off to start with.</summary>
    public string SnapDragKey
    {
        get => this.Text(nameof(this.SnapDragKey)) ?? nameof(Platform.SnapDragKey.Off);
        set => this.Set(nameof(this.SnapDragKey), value);
    }

    /// <summary>A window dragged by its title bar snaps too, where the head can follow one. Off to start with.</summary>
    public bool SnapTitleBars
    {
        get => this.Bool(nameof(this.SnapTitleBars), false);
        set => this.Set(nameof(this.SnapTitleBars), value);
    }

    /// <summary>The key held to drag a window from anywhere in it; Off for one that can't be read.</summary>
    public Platform.SnapDragKey DragKey
    {
        get => Enum.TryParse<Platform.SnapDragKey>(this.SnapDragKey, out var key) ? key : Platform.SnapDragKey.Off;
        set => this.SnapDragKey = value.ToString();
    }

    /// <summary>Every layout's shortcut, or null for one that has none: as stored, and its default where nothing is.</summary>
    public IReadOnlyDictionary<SnapLayout, KeyStroke?> Shortcuts
    {
        get
        {
            var stored = this.SnapKeys
                .Select(line => line.Split('=', 2))
                .Where(parts => parts.Length == 2 && Enum.TryParse<SnapLayout>(parts[0], out _))
                .GroupBy(parts => Enum.Parse<SnapLayout>(parts[0]))
                .ToDictionary(g => g.Key, g => KeyShortcuts.Parse(g.Last()[1]));
            return SnapGeometry.All.ToDictionary(l => l, l => stored.TryGetValue(l, out var shortcut) ? shortcut : DefaultShortcut(l));
        }
        set => this.SnapKeys = [.. SnapGeometry.All.Select(l => $"{l}={(value.TryGetValue(l, out var s) && s != null ? KeyShortcuts.Format(s) : "")}")];
    }
}
