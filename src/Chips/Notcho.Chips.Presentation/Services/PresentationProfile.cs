using Notcho.Platform;

namespace Notcho.Services;

/// <summary>What presentation mode does to the appearance: nothing, or light, or dark.</summary>
public enum PresentAppearance
{
    Leave,
    Light,
    Dark
}

/// <summary>
/// Presentation mode's decisions about the desktop, and its summary line, kept apart from the system so they can be tested.
/// </summary>
public static class PresentationPlan
{
    static readonly PresentationProfileLocalized L = new(Strings.For<PresentationProfile>());

    /// <summary>
    /// The appearance to set on start: the one asked for, unless it can't be set or it's already so. Auto showing dark is
    /// still changed to Dark: Auto would turn it light again mid-talk.
    /// </summary>
    public static DesktopAppearance? AppearanceToSet(PresentAppearance asked, DesktopAppearance? before, bool canSet)
    {
        DesktopAppearance? appearance = asked switch
        {
            PresentAppearance.Light => DesktopAppearance.Light,
            PresentAppearance.Dark => DesktopAppearance.Dark,
            _ => null
        };
        return !canSet || appearance == before ? null : appearance;
    }

    /// <summary>What stopping puts back: the appearance from before, unless it's already back.</summary>
    public static DesktopAppearance? AppearanceToRestore(DesktopAppearance? was, DesktopAppearance? now)
        => was is { } original && now != original ? original : null;

    /// <summary>Focus is turned on unless it's known to be on already (macOS can't say, so it's turned on regardless).</summary>
    public static bool TurnOnFocus(bool? before) => FocusHolds.TurnOn(before);

    /// <summary>Focus it turned on is turned off again, unless it's known to be off already.</summary>
    public static bool TurnOffFocus(bool? now) => FocusHolds.TurnOff(now);

    /// <summary>
    /// What starting the mode does, as a sentence, from each step's phrase in order: "Turns on Remote, hides the desktop
    /// icons and the Dock and keeps the screen on." For a tooltip where the profile itself isn't shown.
    /// </summary>
    public static string Summary(IReadOnlyList<string> phrases)
    {
        if (phrases.Count == 0)
            return L.NothingInProfile;
        var list = phrases.Count == 1 ? phrases[0] : L.AndFormat(String.Join(L.ListSeparator, phrases.Take(phrases.Count - 1)), phrases[^1]);
        return L.SummaryFormat(Char.ToUpper(list[0]) + list[1..]);
    }

    /// <summary>"hides the desktop icons and the Dock", or either alone; null for neither.</summary>
    public static string? Hides(bool icons, bool dock, string dockName)
    {
        var hides = new List<string>();
        if (icons)
            hides.Add(L.TheDesktopIcons);
        if (dock)
            hides.Add(DockPhrase(dockName));
        return hides.Count == 0 ? null : L.HidesFormat(hides.Count == 1 ? hides[0] : L.AndFormat(hides[0], hides[1]));
    }

    /// <summary>"turns on dark mode" or light; null to leave it.</summary>
    public static string? Appearance(PresentAppearance appearance) => appearance switch
    {
        PresentAppearance.Dark => L.TurnsOnDark,
        PresentAppearance.Light => L.TurnsOnLight,
        _ => null
    };

    /// <summary>"turns on Focus", or Do Not Disturb where that's what it's called.</summary>
    public static string Focus(DesktopFocus focus) => focus == DesktopFocus.DoNotDisturb ? L.TurnsOnDoNotDisturb : L.TurnsOnFocus;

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
}
