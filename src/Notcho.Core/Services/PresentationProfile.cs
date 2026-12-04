using System.Globalization;
using Notcho.Platform;

namespace Notcho.Services;

/// <summary>Light or dark for the whole desktop, as the system's own appearance setting has it.</summary>
public enum DesktopAppearance
{
    Light,
    Dark,

    /// <summary>macOS's Auto: light by day and dark by night. Never asked for; only ever put back.</summary>
    Auto
}

/// <summary>What the system calls silencing notifications, where Notcho can turn it on.</summary>
public enum DesktopFocus
{
    None,

    /// <summary>macOS's Focus, turned on and off by the user's own shortcuts.</summary>
    Focus,

    /// <summary>GNOME's Do Not Disturb.</summary>
    DoNotDisturb
}

/// <summary>What presentation mode does to the appearance: nothing, or light, or dark.</summary>
public enum PresentAppearance
{
    Leave,
    Light,
    Dark
}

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

/// <summary>
/// Presentation mode as a profile: which pieces it includes, and what each is set to. Every piece is off
/// unless it's turned on, apart from the ones presentation mode always had (icons, the Dock, keep awake).
/// </summary>
public sealed record PresentationProfile(
    bool Remote = false,
    bool Displays = false,
    IReadOnlyList<SavedDisplayMode>? Modes = null,
    PresentAppearance Appearance = PresentAppearance.Leave,
    bool HideIcons = false,
    bool HideDock = false,
    bool KeepAwake = false,
    bool SlideKeys = false,
    bool PhoneInput = false,
    bool Focus = false)
{
    public IReadOnlyList<SavedDisplayMode> DisplayModes => this.Modes ?? [];
}

/// <summary>How things are before presentation mode starts: what it reads to know what to change.</summary>
public sealed record PresentationBefore(
    bool RemoteOn = false,
    bool InputEnabled = false,
    DesktopAppearance? Appearance = null,
    bool IconsHidden = false,
    bool DockHidden = false,
    bool AwakeActive = false,
    bool? FocusOn = null);

/// <summary>What this computer can do, of what a profile might ask.</summary>
public sealed record PresentationAbilities(
    bool CanHideIcons = true,
    bool CanHideDock = true,
    bool CanSetAppearance = true,
    bool CanUseInput = true,
    bool CanChangeDisplays = true,
    bool CanSetFocus = true);

/// <summary>
/// What starting presentation mode changes: each piece the profile includes that isn't already the way a
/// presentation wants it. Anything already that way is left alone, so stopping leaves it alone too.
/// </summary>
public sealed record PresentationSteps(
    bool TurnOnRemote,
    bool EnableInput,
    DesktopAppearance? SetAppearance,
    bool HideIcons,
    bool HideDock,
    bool StartAwake,
    bool SlideKeys,
    bool ChangeDisplays,
    bool TurnOnFocus = false);

/// <summary>A connected monitor, as matching saved resolutions needs it: its id, name and every mode it offers.</summary>
public sealed record ConnectedMonitor(string Id, string Name, IReadOnlyList<DisplayMode> Modes)
{
    public DisplayMode? Current => this.Modes.FirstOrDefault(m => m.IsCurrent);
}

/// <summary>A monitor presentation mode moves from one mode to another, and back afterwards.</summary>
public sealed record DisplayChange(string MonitorId, string MonitorName, DisplayMode Previous, DisplayMode Target);

/// <summary>The resolutions to set, and why any saved one won't be.</summary>
public sealed record DisplayMatch(IReadOnlyList<DisplayChange> Changes, IReadOnlyList<string> Problems, IReadOnlyList<string> Skipped);

/// <summary>What presentation mode changed, and so what stopping it puts back.</summary>
public sealed record PresentationChanges
{
    public bool RemoteTurnedOn { get; init; }
    public bool InputTurnedOn { get; init; }

    /// <summary>The appearance before presentation mode set one; null when it didn't.</summary>
    public DesktopAppearance? AppearanceWas { get; init; }

    /// <summary>The appearance presentation mode set.</summary>
    public DesktopAppearance? AppearanceSet { get; init; }

    public bool IconsHidden { get; init; }
    public bool DockHidden { get; init; }
    public bool AwakeStarted { get; init; }
    public bool FocusTurnedOn { get; init; }

    /// <summary>The slide keys were opened in the notch; it goes back to the folder it showed before (null is the deck's first page).</summary>
    public bool OpenedSlideKeys { get; init; }

    public string? NotchFolderWas { get; init; }

    public IReadOnlyList<DisplayChange> Displays { get; init; } = [];
}

/// <summary>How things are when presentation mode stops: what's already back to its original needs nothing done.</summary>
public sealed record PresentationNow(
    bool RemoteOn = false,
    bool InputEnabled = false,
    DesktopAppearance? Appearance = null,
    bool AwakeActive = false,
    bool AwakeIndefinite = false,
    IReadOnlyList<ConnectedMonitor>? Monitors = null,
    bool? FocusOn = null);

/// <summary>What stopping presentation mode does.</summary>
public sealed record PresentationRestore(
    bool TurnOffRemote,
    bool DisableInput,
    DesktopAppearance? SetAppearance,
    bool ShowIcons,
    bool ShowDock,
    bool StopAwake,
    IReadOnlyList<(string MonitorId, string MonitorName, DisplayMode Mode)> Displays,
    bool TurnOffFocus = false);

/// <summary>
/// Presentation mode's decisions, kept apart from the system so they can be tested: what starting changes
/// given how things are, which saved resolution goes on which monitor, what stopping puts back, and the
/// leftover records a crash leaves for the next start.
/// </summary>
public static class PresentationPlan
{
    static readonly PresentationProfileLocalized L = new(Strings.For<PresentationProfile>());

    /// <summary>What to change on start: only what the profile includes, the computer can do, and isn't already so.</summary>
    public static PresentationSteps Steps(PresentationProfile profile, PresentationBefore before, PresentationAbilities abilities)
    {
        DesktopAppearance? appearance = profile.Appearance switch
        {
            PresentAppearance.Light => DesktopAppearance.Light,
            PresentAppearance.Dark => DesktopAppearance.Dark,
            _ => null
        };
        // Auto showing dark is still changed to Dark: Auto would turn it light again mid-talk.
        if (!abilities.CanSetAppearance || appearance == before.Appearance)
            appearance = null;

        return new PresentationSteps(
            TurnOnRemote: profile.Remote && !before.RemoteOn,
            EnableInput: profile.PhoneInput && abilities.CanUseInput && !before.InputEnabled,
            SetAppearance: appearance,
            HideIcons: profile.HideIcons && abilities.CanHideIcons && !before.IconsHidden,
            HideDock: profile.HideDock && abilities.CanHideDock && !before.DockHidden,
            StartAwake: profile.KeepAwake && !before.AwakeActive,
            SlideKeys: profile.SlideKeys,
            ChangeDisplays: profile.Displays && abilities.CanChangeDisplays && profile.DisplayModes.Count > 0,
            // Where the system can't say whether Focus is on (macOS), it's turned on regardless.
            TurnOnFocus: profile.Focus && abilities.CanSetFocus && before.FocusOn != true);
    }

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
    /// What stopping puts back: every setting presentation mode changed goes back to what it was before it
    /// started, even if it was changed again during the talk (a resolution or appearance picked by hand, Keep
    /// Awake given an hour). Only what's already back the way it was is left alone. Settings the mode didn't
    /// change, because they were already the way a presentation wants them, were never touched and stay as
    /// they are. Icons and the Dock go back by their leftover records.
    /// </summary>
    public static PresentationRestore Restore(PresentationChanges changes, PresentationNow now)
    {
        var displays = changes.Displays
            .Where(c => now.Monitors?.FirstOrDefault(m => m.Id == c.MonitorId)?.Current is { } current && !current.SameAs(c.Previous))
            .Select(c => (c.MonitorId, c.MonitorName, c.Previous))
            .ToList();
        var appearance = changes.AppearanceWas is { } was && now.Appearance != was ? was : (DesktopAppearance?)null;

        return new PresentationRestore(
            TurnOffRemote: changes.RemoteTurnedOn && now.RemoteOn,
            DisableInput: changes.InputTurnedOn && now.InputEnabled,
            SetAppearance: appearance,
            ShowIcons: changes.IconsHidden,
            ShowDock: changes.DockHidden,
            StopAwake: changes.AwakeStarted && now.AwakeActive,
            Displays: displays,
            TurnOffFocus: changes.FocusTurnedOn && now.FocusOn != false);
    }

    /// <summary>
    /// What starting the mode does, as a sentence: "Turns on Remote, hides the desktop icons and the Dock and
    /// keeps the screen on." For a tooltip where the profile itself isn't shown.
    /// </summary>
    /// <param name="dockName">What the system calls its Dock: "Dock", "taskbar", "dock" or "panel".</param>
    /// <param name="focus">What the system calls Focus.</param>
    public static string Describe(PresentationProfile profile, string dockName, DesktopFocus focus = DesktopFocus.Focus)
    {
        var parts = new List<string>();
        if (profile.Remote)
            parts.Add(L.TurnsOnRemote);
        var modes = profile.DisplayModes.Count;
        if (profile.Displays && modes > 0)
            parts.Add(modes == 1 ? L.SetsOneResolution : L.SetsResolutionsFormat(modes));
        if (profile.Appearance != PresentAppearance.Leave)
            parts.Add(profile.Appearance == PresentAppearance.Dark ? L.TurnsOnDark : L.TurnsOnLight);
        var hides = new List<string>();
        if (profile.HideIcons)
            hides.Add(L.TheDesktopIcons);
        if (profile.HideDock)
            hides.Add(DockPhrase(dockName));
        if (hides.Count > 0)
            parts.Add(L.HidesFormat(hides.Count == 1 ? hides[0] : L.AndFormat(hides[0], hides[1])));
        if (profile.Focus)
            parts.Add(focus == DesktopFocus.DoNotDisturb ? L.TurnsOnDoNotDisturb : L.TurnsOnFocus);
        if (profile.KeepAwake)
            parts.Add(L.KeepsScreenOn);
        if (profile.SlideKeys)
            parts.Add(L.OpensSlideKeys);
        if (profile.PhoneInput)
            parts.Add(L.LetsPhonesInput);

        if (parts.Count == 0)
            return L.NothingInProfile;
        var list = parts.Count == 1 ? parts[0] : L.AndFormat(String.Join(L.ListSeparator, parts.Take(parts.Count - 1)), parts[^1]);
        return L.SummaryFormat(Char.ToUpper(list[0]) + list[1..]);
    }

    /// <summary>
    /// The Dock, taskbar or panel with its article, in the language Notcho is shown in: "the Dock", "la barre
    /// des tâches". Anything else the system calls it is taken as a dock.
    /// </summary>
    public static string DockPhrase(string dockName) => dockName switch
    {
        "taskbar" => L.TheTaskbar,
        "panel" => L.ThePanel,
        _ => L.TheDockFormat(dockName)
    };

    /// <summary>A leftover appearance record: empty when there's nothing to put back.</summary>
    public static string AppearanceRecord(DesktopAppearance? appearance) => appearance?.ToString() ?? "";

    public static DesktopAppearance? ParseAppearance(string? record)
        => Enum.TryParse<DesktopAppearance>(record, out var appearance) && Enum.IsDefined(appearance) ? appearance : null;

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
