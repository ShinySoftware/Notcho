using System.Globalization;
using Notcho.Platform;

namespace Notcho.Services;

/// <summary>
/// A monitor's resolution for presentation mode, saved by the monitor's id (and its name, in case the id moves).
/// Stored as one line: the id, the mode's numbers, then the name, which is the only part that may hold a bar.
/// </summary>
public sealed record SavedDisplayMode(string MonitorId, string MonitorName, int Width, int Height, int PixelWidth, int PixelHeight, double RefreshRate)
{
    public static SavedDisplayMode From(string monitorId, string monitorName, DisplayMode mode)
        => new(monitorId, monitorName, mode.Width, mode.Height, mode.PixelWidth, mode.PixelHeight, mode.RefreshRate);

    /// <summary>The mode as a <see cref="DisplayMode"/>, none of its flags set.</summary>
    public DisplayMode Mode => new(this.Width, this.Height, this.PixelWidth, this.PixelHeight, this.RefreshRate, false, false, false);

    public string Serialize()
        => String.Create(CultureInfo.InvariantCulture, $"{this.MonitorId}|{this.Width}|{this.Height}|{this.PixelWidth}|{this.PixelHeight}|{this.RefreshRate:0.##}|{this.MonitorName}");

    /// <summary>A line written by <see cref="Serialize"/>, or null when it isn't one.</summary>
    public static SavedDisplayMode? Parse(string line)
    {
        var parts = line.Split('|', 7);
        if (parts.Length < 6 || parts[0].Length == 0)
            return null;
        var numbers = parts.Skip(1).Take(4).Select(p => Int32.TryParse(p, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : -1).ToArray();
        if (numbers.Any(n => n <= 0) || !Double.TryParse(parts[5], NumberStyles.Float, CultureInfo.InvariantCulture, out var rate))
            return null;
        return new SavedDisplayMode(parts[0], parts.Length > 6 ? parts[6] : "", numbers[0], numbers[1], numbers[2], numbers[3], rate);
    }

    public static IReadOnlyList<SavedDisplayMode> ParseAll(IEnumerable<string> lines)
        => lines.Select(Parse).OfType<SavedDisplayMode>().DistinctBy(m => m.MonitorId).ToList();
}

/// <summary>A connected monitor, as matching saved resolutions needs it: its id, name and every mode it offers.</summary>
public sealed record ConnectedMonitor(string Id, string Name, IReadOnlyList<DisplayMode> Modes)
{
    public DisplayMode? Current => this.Modes.FirstOrDefault(m => m.IsCurrent);
}

/// <summary>A monitor presentation mode moves from one mode to another, and back afterwards.</summary>
public sealed record DisplayChange(string MonitorId, string MonitorName, DisplayMode Previous, DisplayMode Target);

/// <summary>The resolutions to set, and why any saved one won't be.</summary>
public sealed record DisplayMatch(IReadOnlyList<DisplayChange> Changes, IReadOnlyList<string> Problems, IReadOnlyList<string> Skipped);

/// <summary>
/// Presentation mode's decisions about monitors, kept apart from the system so they can be tested: which saved resolution
/// goes on which monitor, what stopping puts back, and the leftover records a crash leaves for the next start.
/// </summary>
public static class DisplayPlan
{
    static readonly DisplayPlanTextLocalized L = new(Strings.For<DisplayPlanText>());

    /// <summary>
    /// Finds each saved resolution's monitor (by id, or by name when that names one monitor and its id has
    /// moved) and the monitor's own mode for it (the same size at the nearest rate, when the rate itself is
    /// gone). A monitor not connected is skipped; a mode it doesn't offer any more is a problem to show.
    /// </summary>
    public static DisplayMatch MatchDisplays(IReadOnlyList<SavedDisplayMode> saved, IReadOnlyList<ConnectedMonitor> monitors)
    {
        var changes = new List<DisplayChange>();
        var problems = new List<string>();
        var skipped = new List<string>();
        var claimed = new HashSet<string>();

        // Exact ids first, so a name match can't take a monitor another saved mode names by id.
        var byId = saved.Where(s => monitors.Any(m => m.Id == s.MonitorId)).ToList();
        foreach (var s in byId)
            claimed.Add(s.MonitorId);

        var pairs = byId.Select(s => (Saved: s, Monitor: (ConnectedMonitor?)monitors.First(m => m.Id == s.MonitorId))).ToList();
        foreach (var s in saved.Where(s => !byId.Contains(s)))
        {
            var named = monitors.Where(m => !claimed.Contains(m.Id) && s.MonitorName.Length > 0 && String.Equals(m.Name, s.MonitorName, StringComparison.OrdinalIgnoreCase)).ToList();
            var monitor = named.Count == 1 ? named[0] : null;
            if (monitor != null)
                claimed.Add(monitor.Id);
            pairs.Add((s, monitor));
        }

        foreach (var (s, monitor) in pairs)
        {
            var name = s.MonitorName.Length > 0 ? s.MonitorName : s.MonitorId;
            if (monitor == null)
            {
                skipped.Add(L.NotConnectedFormat(name));
            }
            else if (FindMode(monitor.Modes, s.Mode) is not { } target)
            {
                problems.Add(L.ModeUnavailableFormat(DisplayModes.Describe(s.Mode), monitor.Name));
            }
            else if (monitor.Current is not { } current)
            {
                problems.Add(L.ResolutionUnreadFormat(monitor.Name));
            }
            else if (!target.SameAs(current))
            {
                changes.Add(new DisplayChange(monitor.Id, monitor.Name, current, target));
            }
        }
        return new DisplayMatch(changes, problems, skipped);
    }

    /// <summary>The monitor's own mode that is <paramref name="wanted"/>: exactly, or the same size at the nearest refresh rate.</summary>
    public static DisplayMode? FindMode(IReadOnlyList<DisplayMode> modes, DisplayMode wanted)
        => modes.FirstOrDefault(m => m.SameAs(wanted))
            ?? modes
                .Where(m => m.Width == wanted.Width && m.Height == wanted.Height && m.PixelWidth == wanted.PixelWidth && m.PixelHeight == wanted.PixelHeight)
                .OrderBy(m => Math.Abs(m.RefreshRate - wanted.RefreshRate))
                .FirstOrDefault();


    /// <summary>
    /// What stopping puts back: each monitor the mode changed goes back to the mode it had before, even if it was changed
    /// again during the talk. One that's already back, or gone, is left alone.
    /// </summary>
    public static IReadOnlyList<(string MonitorId, string MonitorName, DisplayMode Mode)> Restore(IReadOnlyList<DisplayChange> changes, IReadOnlyList<ConnectedMonitor> monitors)
        => changes
            .Where(c => monitors.FirstOrDefault(m => m.Id == c.MonitorId)?.Current is { } current && !current.SameAs(c.Previous))
            .Select(c => (c.MonitorId, c.MonitorName, c.Previous))
            .ToList();

    /// <summary>
    /// Leftover resolution records: the mode each changed monitor goes back to. Only written where a mode set
    /// for the session outlives the app (Windows, Linux); macOS undoes it itself when Notcho quits or crashes.
    /// </summary>
    public static string[] DisplayRecords(IEnumerable<DisplayChange> changes)
        => changes.Select(c => SavedDisplayMode.From(c.MonitorId, c.MonitorName, c.Previous).Serialize()).ToArray();

    /// <summary>The leftover records still worth putting back: those whose monitor is connected, offers the mode, and isn't in it already.</summary>
    public static IReadOnlyList<(ConnectedMonitor Monitor, DisplayMode Mode)> LeftoverDisplays(IEnumerable<string> records, IReadOnlyList<ConnectedMonitor> monitors)
        => SavedDisplayMode.ParseAll(records)
            .Select(s => (Monitor: monitors.FirstOrDefault(m => m.Id == s.MonitorId), Saved: s))
            .Where(p => p.Monitor != null)
            .Select(p => (Monitor: p.Monitor!, Mode: FindMode(p.Monitor!.Modes, p.Saved.Mode)))
            .Where(p => p.Mode != null && p.Monitor.Current is { } current && !current.SameAs(p.Mode))
            .Select(p => (p.Monitor, p.Mode!))
            .ToList();

    /// <summary>The saved resolutions with one monitor's changed: stepped to <paramref name="mode"/>, or dropped when null.</summary>
    public static IReadOnlyList<SavedDisplayMode> WithMode(IReadOnlyList<SavedDisplayMode> saved, string monitorId, string monitorName, DisplayMode? mode)
    {
        var others = saved.Where(s => s.MonitorId != monitorId).ToList();
        if (mode != null)
            others.Add(SavedDisplayMode.From(monitorId, monitorName, mode));
        return others;
    }

    /// <summary>
    /// The next choice when a monitor's chip is tapped: leave it, then each of its offered modes in turn, then
    /// leave it again.
    /// </summary>
    public static DisplayMode? NextMode(IReadOnlyList<DisplayMode> offered, SavedDisplayMode? saved)
    {
        if (offered.Count == 0)
            return null;
        if (saved == null)
            return offered[0];
        var index = offered.ToList().FindIndex(m => m.SameAs(saved.Mode));
        return index < 0 ? offered[0] : index + 1 < offered.Count ? offered[index + 1] : null;
    }
}
