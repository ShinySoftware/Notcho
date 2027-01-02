using System.Globalization;
using Notcho.Platform;

namespace Notcho.Services;

/// <summary>A window as a set keeps it: its app (by where it is on disk, and its name), which of that app's windows it was, and its frame.</summary>
/// <param name="Index">Its place among its app's windows when the set was saved, front to back.</param>
/// <param name="Frame">In the head's units, as <see cref="IWindowSnapper"/> has them: points on a Mac, pixels on Windows.</param>
public sealed record SetWindow(string App, string? AppPath, int Index, Rect Frame);

/// <summary>A saved set of windows, by the name it was given.</summary>
public sealed record WindowSet(string Name, IReadOnlyList<SetWindow> Windows);

/// <summary>What opening a set does: the windows to move where they were, and the apps to open first.</summary>
/// <param name="Moves">Each open window and the frame it goes to.</param>
/// <param name="Missing">The set's windows with no window open for them now.</param>
/// <param name="Launch">The apps to open for those (each once, by path), as they aren't running or have too few windows.</param>
public sealed record WindowSetPlan(IReadOnlyList<(SnapWindow Window, Rect Frame)> Moves, IReadOnlyList<SetWindow> Missing, IReadOnlyList<string> Launch);

/// <summary>
/// The rules of window sets, with no windows or clock: how a set is written and read, which open window is which of a set's,
/// and the next name. Tested.
/// </summary>
public static class WindowSetRules
{
    /// <summary>Sets kept at most.</summary>
    public const int MostSets = 20;

    /// <summary>Windows a set keeps at most, the front ones.</summary>
    public const int MostWindows = 24;

    /// <summary>An app's windows by where it is on disk when known, else by its name.</summary>
    static string AppKey(string app, string? path) => path is { Length: > 0 } ? "p:" + path : "n:" + app;

    /// <summary>What's open, as a set: each window with its place among its app's.</summary>
    public static WindowSet Capture(string name, IReadOnlyList<SnapWindow> open)
    {
        var counts = new Dictionary<string, int>();
        var windows = new List<SetWindow>();
        foreach (var window in open.Take(MostWindows))
        {
            var key = AppKey(window.App, window.AppPath);
            counts.TryGetValue(key, out var index);
            counts[key] = index + 1;
            windows.Add(new SetWindow(window.App, window.AppPath, index, window.Frame));
        }
        return new WindowSet(name, windows);
    }

    /// <summary>
    /// Which open window goes where: each of the set's windows takes its app's window at the same place among that app's open
    /// ones. What has none is missing, and its app is opened (once, when it has a path).
    /// </summary>
    public static WindowSetPlan Plan(WindowSet set, IReadOnlyList<SnapWindow> open)
    {
        var byApp = open.GroupBy(w => AppKey(w.App, w.AppPath)).ToDictionary(g => g.Key, g => g.ToList());
        var moves = new List<(SnapWindow, Rect)>();
        var missing = new List<SetWindow>();
        foreach (var saved in set.Windows)
        {
            var key = AppKey(saved.App, saved.AppPath);
            if (byApp.TryGetValue(key, out var windows) && saved.Index < windows.Count)
                moves.Add((windows[saved.Index], saved.Frame));
            else
                missing.Add(saved);
        }
        var launch = missing.Select(m => m.AppPath).OfType<string>().Where(p => p.Length > 0).Distinct().ToList();
        return new WindowSetPlan(moves, missing, launch);
    }

    /// <summary>A name not taken yet: "Set 1", "Set 2", in the words given.</summary>
    public static string NextName(IReadOnlyList<WindowSet> sets, Func<int, string> named)
    {
        var taken = sets.Select(s => s.Name).ToHashSet(StringComparer.CurrentCultureIgnoreCase);
        return Enumerable.Range(1, MostSets + 1).Select(named).First(n => !taken.Contains(n));
    }

    /// <summary>A name made unique among the others, as typed (trimmed); null for an empty one.</summary>
    public static string? CleanName(string typed, IReadOnlyList<WindowSet> sets, string? keeping = null)
    {
        var name = typed.Trim();
        if (name.Length == 0)
            return null;
        var taken = sets.Where(s => s.Name != keeping).Select(s => s.Name).ToHashSet(StringComparer.CurrentCultureIgnoreCase);
        var candidate = name;
        var n = 2;
        while (taken.Contains(candidate))
            candidate = $"{name} {n++}";
        return candidate;
    }

    // A set is a line: its name, a tab, then each window as app|path|index|x|y|w|h with ';' between. The names and paths are
    // escaped so they can hold any of those.

    public static string Write(WindowSet set)
        => Escape(set.Name) + "\t" + String.Join(";", set.Windows.Select(w => String.Join("|",
            Escape(w.App), Escape(w.AppPath ?? ""), w.Index.ToString(CultureInfo.InvariantCulture),
            N(w.Frame.X), N(w.Frame.Y), N(w.Frame.Width), N(w.Frame.Height))));

    /// <summary>A set read back; null for a line that isn't one (a newer Notcho's, a damaged one).</summary>
    public static WindowSet? Read(string line)
    {
        var tab = line.IndexOf('\t');
        if (tab <= 0)
            return null;
        var windows = new List<SetWindow>();
        var body = line[(tab + 1)..];
        foreach (var part in body.Split(';').Where(p => p.Length > 0))
        {
            var f = part.Split('|');
            if (f.Length >= 7
                && Int32.TryParse(f[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var index)
                && D(f[3]) is { } x && D(f[4]) is { } y && D(f[5]) is { } w && D(f[6]) is { } h && w > 0 && h > 0)
            {
                var path = Unescape(f[1]);
                windows.Add(new SetWindow(Unescape(f[0]), path.Length > 0 ? path : null, Math.Max(0, index), new Rect(x, y, w, h)));
            }
        }
        return new WindowSet(Unescape(line[..tab]), windows);
    }

    static string N(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    static double? D(string text) => System.Double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : null;

    static string Escape(string text) => Uri.EscapeDataString(text);

    static string Unescape(string text) => Uri.UnescapeDataString(text);
}
