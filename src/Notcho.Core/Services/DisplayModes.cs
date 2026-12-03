using Notcho.Platform;

namespace Notcho.Services;

/// <summary>Which of a monitor's modes the Display tab offers, and how it names them.</summary>
public static class DisplayModes
{
    const int MaxModes = 8;
    const int MinimumWidth = 800;

    /// <summary>"1512 × 982": the size things look, in points.</summary>
    public static string Describe(DisplayMode mode) => $"{mode.Width} × {mode.Height}";

    /// <summary>
    /// The modes worth offering, the way the system's own settings do: one per size (at the current refresh
    /// rate where it can be, else the nearest), the shape of the panel, nothing tiny, and on a HiDPI display
    /// only the HiDPI ("looks like") sizes. The current, native and default modes are always in. At most
    /// <see cref="MaxModes"/>, spread across the range, smallest first.
    /// </summary>
    public static IReadOnlyList<DisplayMode> Sensible(IReadOnlyList<DisplayMode> modes)
    {
        var current = modes.FirstOrDefault(m => m.IsCurrent);
        var hiDpi = modes.Any(m => m.IsHiDpi);
        var native = modes.Where(m => m.IsNative).OrderByDescending(m => m.PixelWidth * m.PixelHeight).FirstOrDefault()
            ?? modes.OrderByDescending(m => m.PixelWidth * m.PixelHeight).FirstOrDefault();
        var aspect = native is { PixelHeight: > 0 } n ? (double)n.PixelWidth / n.PixelHeight : 0;
        var rate = current?.RefreshRate ?? 0;

        bool Shaped(DisplayMode m) => aspect == 0 || (m.Height > 0 && Math.Abs((double)m.Width / m.Height - aspect) < 0.03);
        bool Wanted(DisplayMode m)
            => m.IsCurrent || m.IsDefault || ((!hiDpi || m.IsHiDpi) && (m.IsNative || (m.Width >= MinimumWidth && Shaped(m))));

        var sizes = modes
            .Where(Wanted)
            .GroupBy(m => (m.Width, m.Height))
            .Select(g => g
                .OrderByDescending(m => m.IsCurrent)
                .ThenByDescending(m => m.IsHiDpi == hiDpi)
                .ThenBy(m => Math.Abs(m.RefreshRate - rate))
                .ThenByDescending(m => m.RefreshRate)
                .ThenByDescending(m => m.PixelWidth)
                .First())
            .OrderBy(m => m.Width)
            .ThenBy(m => m.Height)
            .ToList();
        return Thin(sizes, MaxModes);
    }

    /// <summary>Keeps the current, native and default modes, and as many of the rest as fit, evenly spread.</summary>
    static IReadOnlyList<DisplayMode> Thin(List<DisplayMode> modes, int max)
    {
        if (modes.Count <= max)
            return modes;

        var keep = modes.Where(m => m.IsCurrent || m.IsDefault || m.IsNative).ToHashSet();
        var others = modes.Where(m => !keep.Contains(m)).ToList();
        var room = Math.Max(0, max - keep.Count);
        var picked = room switch
        {
            0 => [],
            1 => [others[others.Count / 2]],
            _ => Enumerable.Range(0, room).Select(i => others[(int)Math.Round(i * (others.Count - 1) / (double)(room - 1))]).ToHashSet()
        };
        return modes.Where(m => keep.Contains(m) || picked.Contains(m)).ToList();
    }
}
