using System.Globalization;
using Notcho.Platform;

namespace Notcho.Services;

/// <summary>What it takes for the pointer to go over an edge onto another computer. Stored by name: never renamed.</summary>
public enum KvmCross
{
    /// <summary>As soon as it reaches the edge.</summary>
    Straight,
    /// <summary>Pushed on against the edge a little way, so a window dragged to it doesn't fly off.</summary>
    Push,
    /// <summary>Pushed against the edge twice, quickly.</summary>
    Twice
}

/// <summary>Keyboard and Mouse's settings.</summary>
public sealed class KvmSettings : ChipSettings
{
    /// <summary>The shortcut that brings the pointer home from wherever it is, out of the box.</summary>
    public const string DefaultHomeKey = "Control+Option+Command+H";

    /// <summary>The shortcut that takes the pointer to the next computer along, out of the box.</summary>
    public const string DefaultNextKey = "Control+Option+Command+Right";

    /// <summary>The shortcut that keeps the pointer on this computer (and lets it go again), out of the box.</summary>
    public const string DefaultLockKey = "Control+Option+Command+L";

    /// <summary>
    /// Backed up but never synced: where each computer is put fits this computer's displays, and the switches are about
    /// the other computers as this one sees them. Another computer reading them would take itself for one of them.
    /// </summary>
    static readonly HashSet<string> ThisComputer = [nameof(KvmPlaces), nameof(KvmSwaps), nameof(KvmLocked)];

    public override IReadOnlySet<string> MachineKeys => ThisComputer;

    /// <summary>What it takes to cross: a short push, to start with.</summary>
    public KvmCross KvmCrossWhen
    {
        get => Enum.TryParse<KvmCross>(this.Text(nameof(this.KvmCrossWhen)), out var when) ? when : KvmCross.Push;
        set => this.Set(nameof(this.KvmCrossWhen), value.ToString());
    }

    /// <summary>Each computer put beside this one: <c>id|edge|offset</c>, the offset in points (see <see cref="KvmPlacement"/>).</summary>
    public IReadOnlyList<string> KvmPlaces
    {
        get => this.List(nameof(this.KvmPlaces)) ?? [];
        set => this.Set(nameof(this.KvmPlaces), value.ToList());
    }

    /// <summary>Each computer's ⌘ and Ctrl switch where it's been set: <c>id|1</c> swapped, <c>id|0</c> not.</summary>
    public IReadOnlyList<string> KvmSwaps
    {
        get => this.List(nameof(this.KvmSwaps)) ?? [];
        set => this.Set(nameof(this.KvmSwaps), value.ToList());
    }

    /// <summary>The pointer is kept on this computer: no edge crosses until it's let go.</summary>
    public bool KvmLocked
    {
        get => this.Bool(nameof(this.KvmLocked), false);
        set => this.Set(nameof(this.KvmLocked), value);
    }

    /// <summary>
    /// The clipboard goes with the pointer: sent to a computer as the pointer crosses onto it, and back as it leaves, when
    /// it's changed. On to start with: copy here, paste there is half of what one keyboard and mouse are for.
    /// </summary>
    public bool KvmShareClipboard
    {
        get => this.Bool(nameof(this.KvmShareClipboard), true);
        set => this.Set(nameof(this.KvmShareClipboard), value);
    }

    /// <summary>
    /// Files dragged to an edge onto another computer go across with the pointer, into its File Tray through Notcho Drop.
    /// On to start with.
    /// </summary>
    public bool KvmSendDraggedFiles
    {
        get => this.Bool(nameof(this.KvmSendDraggedFiles), true);
        set => this.Set(nameof(this.KvmSendDraggedFiles), value);
    }

    /// <summary>The shortcut home (<see cref="KeyShortcuts"/>), or empty for none.</summary>
    public string KvmHomeKey
    {
        get => this.Text(nameof(this.KvmHomeKey)) ?? DefaultHomeKey;
        set => this.Set(nameof(this.KvmHomeKey), value);
    }

    /// <summary>The shortcut to the next computer, or empty for none.</summary>
    public string KvmNextKey
    {
        get => this.Text(nameof(this.KvmNextKey)) ?? DefaultNextKey;
        set => this.Set(nameof(this.KvmNextKey), value);
    }

    /// <summary>The shortcut that keeps the pointer here, or empty for none.</summary>
    public string KvmLockKey
    {
        get => this.Text(nameof(this.KvmLockKey)) ?? DefaultLockKey;
        set => this.Set(nameof(this.KvmLockKey), value);
    }

    /// <summary>The places as stored, a line that can't be read left out, the last for a computer winning.</summary>
    public IReadOnlyList<KvmPlacement> Placements => ParsePlaces(this.KvmPlaces);

    internal static IReadOnlyList<KvmPlacement> ParsePlaces(IEnumerable<string> lines)
        => lines
            .Select(l => l.Split('|'))
            .Where(p => p.Length == 3 && p[0].Length > 0 && Enum.TryParse<KvmEdge>(p[1], out _) && System.Double.TryParse(p[2], NumberStyles.Float, CultureInfo.InvariantCulture, out _))
            .Select(p => new KvmPlacement(p[0], Enum.Parse<KvmEdge>(p[1]), System.Double.Parse(p[2], NumberStyles.Float, CultureInfo.InvariantCulture)))
            .Reverse()
            .DistinctBy(p => p.ComputerId)
            .Reverse()
            .ToList();

    internal static string Format(KvmPlacement place)
        => $"{place.ComputerId}|{place.Edge}|{Math.Round(place.Offset).ToString(CultureInfo.InvariantCulture)}";

    /// <summary>A computer put somewhere, or taken away (null): the others kept as they are.</summary>
    public void Place(string computerId, KvmPlacement? place)
    {
        var others = this.Placements.Where(p => p.ComputerId != computerId);
        this.KvmPlaces = (place == null ? others : others.Append(place)).Select(Format).ToList();
    }

    /// <summary>Whether ⌘ and Ctrl are swapped for a computer: as set, else as <paramref name="byDefault"/>.</summary>
    public bool Swapped(string computerId, bool byDefault)
    {
        var line = this.KvmSwaps.LastOrDefault(l => l.StartsWith(computerId + "|", StringComparison.Ordinal));
        return line == null ? byDefault : line.EndsWith("|1", StringComparison.Ordinal);
    }

    public void SetSwapped(string computerId, bool on)
        => this.KvmSwaps = this.KvmSwaps.Where(l => !l.StartsWith(computerId + "|", StringComparison.Ordinal)).Append($"{computerId}|{(on ? 1 : 0)}").ToList();
}
