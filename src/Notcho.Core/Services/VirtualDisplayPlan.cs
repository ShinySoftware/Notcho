using System.Globalization;
using Notcho.Platform;

namespace Notcho.Services;

/// <summary>
/// The decisions about virtual displays, apart from the system so they're tested: the sizes offered, the serial a
/// new one gets, and how they're kept in settings (one line each, "serial|width|height|hidpi").
/// </summary>
public static class VirtualDisplayPlan
{
    /// <summary>The sizes the Display tab offers, in points, smallest first.</summary>
    public static readonly IReadOnlyList<(int Width, int Height)> Sizes = [(1280, 720), (1920, 1080), (2560, 1440), (3840, 2160)];

    /// <summary>The sizes this platform can make: plain within its maximum, or HiDPI where it offers that size.</summary>
    public static IReadOnlyList<(int Width, int Height)> Offered(VirtualDisplayAbilities abilities, bool hiDpi)
        => hiDpi
            ? Sizes.Where(s => abilities.HiDpiSizes.Contains(s) && Fits(abilities, s.Width * 2, s.Height * 2)).ToList()
            : Sizes.Where(s => Fits(abilities, s.Width, s.Height)).ToList();

    static bool Fits(VirtualDisplayAbilities abilities, int width, int height) => width <= abilities.MaxWidth && height <= abilities.MaxHeight;

    /// <summary>The display can be made as asked.</summary>
    public static bool CanMake(VirtualDisplayAbilities abilities, int width, int height, bool hiDpi)
        => width > 0 && height > 0 && Offered(abilities, hiDpi).Contains((width, height));

    /// <summary>The smallest serial from 1 that none of these has.</summary>
    public static uint NextSerial(IEnumerable<VirtualDisplaySpec> existing)
    {
        var used = existing.Select(d => d.Serial).ToHashSet();
        var serial = 1u;
        while (used.Contains(serial))
            serial++;
        return serial;
    }

    /// <summary>"1920 × 1080", with "HiDPI" after it when it's drawn at two pixels a point.</summary>
    public static string Describe(VirtualDisplaySpec spec) => $"{spec.Width} × {spec.Height}{(spec.HiDpi ? " HiDPI" : "")}";

    public static string Serialize(VirtualDisplaySpec spec)
        => string.Join('|', spec.Serial.ToString(CultureInfo.InvariantCulture), spec.Width.ToString(CultureInfo.InvariantCulture), spec.Height.ToString(CultureInfo.InvariantCulture), spec.HiDpi ? "1" : "0");

    /// <summary>A display from <see cref="Serialize"/>; null when the line isn't one.</summary>
    public static VirtualDisplaySpec? Parse(string line)
    {
        var parts = line.Split('|');
        if (parts.Length != 4
            || !uint.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var serial) || serial == 0
            || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var width) || width <= 0
            || !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var height) || height <= 0
            || parts[3] is not ("0" or "1"))
            return null;
        return new VirtualDisplaySpec(serial, width, height, parts[3] == "1");
    }

    /// <summary>The displays kept in settings, each serial once (the first wins), lines that aren't one left out.</summary>
    public static IReadOnlyList<VirtualDisplaySpec> Load(IEnumerable<string> lines)
        => lines.Select(Parse).OfType<VirtualDisplaySpec>().DistinctBy(d => d.Serial).ToList();
}
