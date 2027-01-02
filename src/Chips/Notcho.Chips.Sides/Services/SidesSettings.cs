using Notcho.Views;
using System.Globalization;
using Notcho.Chips;
using Notcho.Platform;

namespace Notcho.Services;

/// <summary>
/// The side notches' settings: which edges have one and on which displays, the lip, the rest that opens a side, what
/// each edge holds, and the shortcuts.
/// </summary>
public sealed class SidesSettings : ChipSettings
{
    /// <summary>The shortcuts offered for each side, none to start with.</summary>
    public static readonly IReadOnlyList<string> LeftKeyChoices = ["Control+Option+Command+[", "Control+Option+Command+,"];
    public static readonly IReadOnlyList<string> RightKeyChoices = ["Control+Option+Command+]", "Control+Option+Command+."];

    /// <summary>What each edge holds until it's picked: what lands.</summary>
    public const string DefaultShelf = "landed";

    /// <summary>
    /// Backed up but never synced: the edges, the displays and where the lip was put fit this computer's displays and its
    /// Dock, and the shortcuts its keyboard.
    /// </summary>
    static readonly HashSet<string> ThisMachine =
    [
        nameof(SideNotchEdges), nameof(SideNotchDisplays), nameof(SideNotchPlaces), nameof(SideNotchLeftKey), nameof(SideNotchRightKey)
    ];

    public override IReadOnlySet<string> MachineKeys => ThisMachine;

    /// <summary>The edges with a side, by <see cref="NotchSide"/> name. None to start with: a side is turned on in Settings.</summary>
    public IReadOnlyList<NotchSide> SideNotchEdges
    {
        get => (this.List(nameof(this.SideNotchEdges)) ?? [])
            .Select(name => Enum.TryParse<NotchSide>(name, out var side) ? (NotchSide?)side : null)
            .OfType<NotchSide>()
            .Distinct()
            .ToList();
        set => this.Set(nameof(this.SideNotchEdges), value.Distinct().Select(s => s.ToString()).ToArray());
    }

    /// <summary>Turns one edge's side on or off, leaving the other as it is.</summary>
    public void SetEdge(NotchSide side, bool on)
    {
        var others = this.SideNotchEdges.Where(s => s != side);
        this.SideNotchEdges = on ? others.Append(side).ToList() : others.ToList();
    }

    /// <summary>
    /// The displays with sides, by their ids (<see cref="SideDisplay.Id"/>). Empty, or none of them connected, is the primary
    /// display alone, as the top notch's list is.
    /// </summary>
    public IReadOnlyList<string> SideNotchDisplays
    {
        get => this.List(nameof(this.SideNotchDisplays)) ?? [];
        set => this.Set(nameof(this.SideNotchDisplays), value.Distinct().ToArray());
    }

    /// <summary>The lip shows at each side's edge; off, the edge still opens at a rest, with nothing drawn.</summary>
    public bool SideNotchLip
    {
        get => this.Bool(nameof(this.SideNotchLip), true);
        set => this.Set(nameof(this.SideNotchLip), value);
    }

    /// <summary>How long the pointer rests at the edge before a side opens, in milliseconds (<see cref="SideEdge.Rests"/>).</summary>
    public int SideNotchRest
    {
        get => (int)Math.Clamp(this.Double(nameof(this.SideNotchRest), SideEdge.DefaultRest), 100, 2000);
        set => this.Set(nameof(this.SideNotchRest), (double)value);
    }

    /// <summary>
    /// Where each lip sits along its edge, as "display|side|fraction": the fraction of the usable height at its centre. A
    /// lip not listed is centred.
    /// </summary>
    public IReadOnlyList<string> SideNotchPlaces
    {
        get => this.List(nameof(this.SideNotchPlaces)) ?? [];
        set => this.Set(nameof(this.SideNotchPlaces), value.ToArray());
    }

    /// <summary>Where the lip sits on this display's edge (see <see cref="SideNotchPlaces"/>): 0.5, centred, when it was never moved.</summary>
    public double Place(string displayId, NotchSide side)
    {
        var prefix = $"{displayId}|{side}|";
        var saved = this.SideNotchPlaces
            .Where(p => p.StartsWith(prefix, StringComparison.Ordinal))
            .Select(p => System.Double.TryParse(p[prefix.Length..], NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0.5)
            .FirstOrDefault(0.5);
        return Math.Clamp(saved, 0, 1);
    }

    /// <summary>Remembers where a lip was put on a display's edge.</summary>
    public void SetPlace(string displayId, NotchSide side, double place)
    {
        var prefix = $"{displayId}|{side}|";
        var others = this.SideNotchPlaces.Where(p => !p.StartsWith(prefix, StringComparison.Ordinal));
        this.SideNotchPlaces = others.Append(prefix + Math.Clamp(place, 0, 1).ToString("0.###", CultureInfo.InvariantCulture)).ToList();
    }

    /// <summary>
    /// What each edge holds, as "side|shelf id" (an <see cref="ISideShelf.Id"/>), and a second shelf for its bottom half as
    /// "side.Bottom|shelf id". An edge not listed holds <see cref="DefaultShelf"/>, whole; one with a second shelf holds the
    /// first in the top half of its lip.
    /// </summary>
    public IReadOnlyList<string> SideNotchShelves
    {
        get => this.List(nameof(this.SideNotchShelves)) ?? [];
        set => this.Set(nameof(this.SideNotchShelves), value.ToArray());
    }

    static string Prefix(NotchSide side, SideHalf half) => half == SideHalf.Bottom ? $"{side}.Bottom|" : $"{side}|";

    /// <summary>The shelf an edge holds, or its top half (see <see cref="SideNotchShelves"/>).</summary>
    public string Shelf(NotchSide side) => this.Shelf(side, SideHalf.Top);

    /// <summary>The shelf in an edge's half: the top's is the edge's own, the bottom's empty while the edge holds one alone.</summary>
    public string Shelf(NotchSide side, SideHalf half)
    {
        var prefix = Prefix(side, half);
        var found = this.SideNotchShelves.Where(s => s.StartsWith(prefix, StringComparison.Ordinal)).Select(s => s[prefix.Length..]).FirstOrDefault();
        return found ?? (half == SideHalf.Top ? DefaultShelf : "");
    }

    /// <summary>The edge's lip is split between two shelves.</summary>
    public bool IsSplit(NotchSide side) => this.Shelf(side, SideHalf.Bottom).Length > 0;

    /// <summary>Picks what an edge holds.</summary>
    public void SetShelf(NotchSide side, string shelfId) => this.SetShelf(side, SideHalf.Top, shelfId);

    /// <summary>Picks what an edge's half holds; empty for the bottom gives the edge back to one shelf.</summary>
    public void SetShelf(NotchSide side, SideHalf half, string shelfId)
    {
        var prefix = Prefix(side, half);
        var kept = this.SideNotchShelves.Where(s => !s.StartsWith(prefix, StringComparison.Ordinal));
        this.SideNotchShelves = (shelfId.Length == 0 ? kept : kept.Append(prefix + shelfId)).ToList();
    }

    /// <summary>
    /// The sides' look: empty for the open panel's, else a <see cref="NotchFillKind"/>'s name (Black, Clear, Glass, Smoke,
    /// Paper, LiquidGlass), each with its own tint. Synced: a look fits any computer, and one it can't paint is painted as
    /// <see cref="NotchFill.For"/> says.
    /// </summary>
    public string SideNotchLook
    {
        get => this.Text(nameof(this.SideNotchLook)) ?? "";
        set => this.Set(nameof(this.SideNotchLook), value);
    }

    /// <summary>The fill the sides are painted with (see <see cref="SideNotchLook"/>).</summary>
    public NotchFill Look => Enum.TryParse<NotchFillKind>(this.SideNotchLook, out var kind)
        ? kind switch
        {
            NotchFillKind.Black => NotchFill.Black,
            NotchFillKind.Clear => NotchFill.SeeThrough,
            NotchFillKind.Glass => NotchFill.Frosted,
            NotchFillKind.Smoke => NotchFill.Smoked,
            NotchFillKind.Paper => NotchFill.PaperFill,
            NotchFillKind.LiquidGlass => NotchFill.Liquid,
            _ => Ui.OpenFill
        }
        : Ui.OpenFill;

    /// <summary>The shortcut that opens or folds the left side; empty for none.</summary>
    public string SideNotchLeftKey
    {
        get => this.Text(nameof(this.SideNotchLeftKey)) ?? "";
        set => this.Set(nameof(this.SideNotchLeftKey), value);
    }

    /// <summary>The shortcut that opens or folds the right side; empty for none.</summary>
    public string SideNotchRightKey
    {
        get => this.Text(nameof(this.SideNotchRightKey)) ?? "";
        set => this.Set(nameof(this.SideNotchRightKey), value);
    }

    /// <summary>A side's shortcut.</summary>
    public string Key(NotchSide side) => side == NotchSide.Left ? this.SideNotchLeftKey : this.SideNotchRightKey;
}
