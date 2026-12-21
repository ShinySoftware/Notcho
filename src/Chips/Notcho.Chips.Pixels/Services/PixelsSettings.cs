using Notcho.Chips;
using Notcho.Pixels;

namespace Notcho.Services;

/// <summary>Where Pixel Pals sits on the desktop. Stored by name: never renamed.</summary>
public enum PixelPlacement
{
    /// <summary>Only on its tab in the notch.</summary>
    Off,
    /// <summary>A card on the desktop, behind app windows, dragged where it's wanted.</summary>
    Widget,
    /// <summary>A band along the bottom of the main display, behind app windows.</summary>
    Strip,
    /// <summary>A card that floats over app windows, dragged where it's wanted.</summary>
    Panel
}

/// <summary>How big the pixels are: each of the scene's pixels is two, three or four points square.</summary>
public enum PixelSize { Small, Medium, Large }

/// <summary>Pixel Pals' settings.</summary>
public sealed class PixelsSettings : ChipSettings
{
    /// <summary>
    /// Backed up but never synced: where the scene sits and its size fit this computer's displays, and a place
    /// on one computer's desktop is nowhere in particular on another's.
    /// </summary>
    static readonly HashSet<string> ThisComputer = [nameof(PixelsPlacement), nameof(PixelsSize), nameof(PixelsWidgetAt), nameof(PixelsPanelAt)];

    public override IReadOnlySet<string> MachineKeys => ThisComputer;

    /// <summary>Which scene: the room, the town or the campsite.</summary>
    public PixelTheme PixelsTheme
    {
        get => Enum.TryParse<PixelTheme>(this.Text(nameof(this.PixelsTheme)), out var theme) ? theme : PixelTheme.Room;
        set => this.Set(nameof(this.PixelsTheme), value.ToString());
    }

    /// <summary>The characters say things now and then, and when they're clicked.</summary>
    public bool PixelsChatter
    {
        get => this.Bool(nameof(this.PixelsChatter), true);
        set => this.Set(nameof(this.PixelsChatter), value);
    }

    /// <summary>They mention what happens on the computer: a timer running out, a new song, a low battery.</summary>
    public bool PixelsMentions
    {
        get => this.Bool(nameof(this.PixelsMentions), true);
        set => this.Set(nameof(this.PixelsMentions), value);
    }

    /// <summary>Where it sits on the desktop, besides its tab: nowhere until it's asked for.</summary>
    public PixelPlacement PixelsPlacement
    {
        get => Enum.TryParse<PixelPlacement>(this.Text(nameof(this.PixelsPlacement)), out var placement) ? placement : PixelPlacement.Off;
        set => this.Set(nameof(this.PixelsPlacement), value.ToString());
    }

    /// <summary>How big its pixels are on the desktop.</summary>
    public PixelSize PixelsSize
    {
        get => Enum.TryParse<PixelSize>(this.Text(nameof(this.PixelsSize)), out var size) ? size : PixelSize.Medium;
        set => this.Set(nameof(this.PixelsSize), value.ToString());
    }

    /// <summary>Where the widget was left, "x,y" in points from the main display's top left; empty for the first time.</summary>
    public string PixelsWidgetAt
    {
        get => this.Text(nameof(this.PixelsWidgetAt)) ?? "";
        set => this.Set(nameof(this.PixelsWidgetAt), value);
    }

    /// <summary>Where the floating panel was left, as <see cref="PixelsWidgetAt"/>.</summary>
    public string PixelsPanelAt
    {
        get => this.Text(nameof(this.PixelsPanelAt)) ?? "";
        set => this.Set(nameof(this.PixelsPanelAt), value);
    }

    /// <summary>Whether a theme can be picked on this day: Christmas only in December, the rest always.</summary>
    public static bool IsOffered(PixelTheme theme, DateTime today) => theme != PixelTheme.Christmas || today.Month == 12;

    /// <summary>
    /// The scene shown for the theme picked: Christmas, picked in December, is Notcho's own party again once December's
    /// over, and comes back with it next year.
    /// </summary>
    public static PixelTheme Showing(PixelTheme picked, DateTime today) => IsOffered(picked, today) ? picked : PixelTheme.Notcho;

    /// <summary>Points to a pixel of the scene at a size.</summary>
    public static int ScaleOf(PixelSize size) => size switch
    {
        PixelSize.Small => 2,
        PixelSize.Large => 4,
        _ => 3
    };

    /// <summary>A place saved as "x,y", or null when there's none (or it can't be read).</summary>
    public static Point? ReadPlace(string saved)
    {
        var parts = saved.Split(',');
        if (parts.Length != 2)
            return null;
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        if (!double.TryParse(parts[0], culture, out var x) || !double.TryParse(parts[1], culture, out var y))
            return null;
        return new Point(x, y);
    }

    public static string WritePlace(Point at) => FormattableString.Invariant($"{Math.Round(at.X)},{Math.Round(at.Y)}");
}
