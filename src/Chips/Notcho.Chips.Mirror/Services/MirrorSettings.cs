using System.Globalization;
using Notcho.Chips;

namespace Notcho.Services;

/// <summary>Mirror's settings, under the names they always had.</summary>
public sealed class MirrorSettings : ChipSettings
{
    /// <summary>Never backed up: what names things on this computer, what you've made rather than chosen, and bookkeeping.</summary>
    static readonly HashSet<string> NotBackedUp = [nameof(MirrorCamera), nameof(MirrorBubblePlace)];

    /// <summary>Backed up but not synced: the bubble's size fits this computer's displays.</summary>
    static readonly HashSet<string> ThisMachine = [nameof(MirrorBubbleSize)];

    public override IReadOnlySet<string> LocalKeys => NotBackedUp;

    public override IReadOnlySet<string> MachineKeys => ThisMachine;

    /// <summary>The camera the mirror shows, by its id; null is the default camera.</summary>
    public string? MirrorCamera
    {
        get => this.Text(nameof(this.MirrorCamera)) is { Length: > 0 } id ? id : null;
        set => this.Set(nameof(this.MirrorCamera), value ?? "", notify: false);
    }

    /// <summary>The mirror's look, a <c>CameraFilter</c> name.</summary>
    public string MirrorFilter
    {
        get => this.Text(nameof(this.MirrorFilter)) ?? "None";
        set => this.Set(nameof(this.MirrorFilter), value, notify: false);
    }

    /// <summary>How big the camera bubble is, across: <see cref="BubbleSizes"/>'s small, medium or large.</summary>
    public string MirrorBubbleSize
    {
        get => this.Text(nameof(this.MirrorBubbleSize)) is { Length: > 0 } size && BubbleSizes.ContainsKey(size) ? size : "Medium";
        set => this.Set(nameof(this.MirrorBubbleSize), value);
    }

    /// <summary>Where the camera bubble was last left: its top left, "x,y" in points; empty before it's been shown.</summary>
    public string MirrorBubblePlace
    {
        get => this.Text(nameof(this.MirrorBubblePlace)) ?? "";
        set => this.Set(nameof(this.MirrorBubblePlace), value, notify: false);
    }

    /// <summary>The bubble's sizes, across in points, by name (stored: never renamed).</summary>
    public static readonly IReadOnlyDictionary<string, double> BubbleSizes = new Dictionary<string, double> { ["Small"] = 150, ["Medium"] = 210, ["Large"] = 300 };

    /// <summary>The bubble's side for a size's name; the medium one for a name that isn't one.</summary>
    public static double BubbleSide(string size) => BubbleSizes.TryGetValue(size, out var side) ? side : BubbleSizes["Medium"];

    /// <summary>A point as stored, "x,y".</summary>
    public static string WritePoint(Point p) => String.Create(CultureInfo.InvariantCulture, $"{p.X:0.#},{p.Y:0.#}");

    /// <summary>A stored point, or null when there's none or it can't be read.</summary>
    public static Point? ReadPoint(string text)
    {
        var parts = text.Split(',');
        return parts.Length == 2
            && double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var x)
            && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var y)
            ? new Point(x, y)
            : null;
    }

    /// <summary>
    /// A window of <paramref name="size"/> at <paramref name="topLeft"/> is at least half on <paramref name="area"/>, so a
    /// place kept on a display that's since gone isn't used.
    /// </summary>
    public static bool Fits(Point topLeft, Size size, Rect area)
    {
        var centre = new Point(topLeft.X + size.Width / 2, topLeft.Y + size.Height / 2);
        return area.Contains(centre);
    }
}
