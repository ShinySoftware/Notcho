namespace Notcho.Platform;

/// <summary>
/// Light or dark mode for the whole desktop: the system's real setting, the one a person would change by hand. Presentation
/// mode sets it for a talk and puts it back afterwards; the Deck's keys switch it. Each head that can has one (macOS,
/// Windows, and GNOME and the desktops built on it); a head that registers none hides whatever offers it. On the main thread.
/// </summary>
public interface IDesktopAppearance
{
    /// <summary>Light or dark mode can be read and set here.</summary>
    bool CanSetAppearance { get; }

    /// <summary>The desktop's appearance now, read from the system; null when it can't be read.</summary>
    DesktopAppearance? Appearance { get; }

    /// <summary>
    /// Whether the desktop is dark now, read from the system, with Auto taken as what it shows at the moment (a key lit
    /// in dark mode must light at sunset too); null when it can't be read. Only a system with Auto needs its own.
    /// </summary>
    bool? IsDark => this.Appearance is { } appearance ? appearance == DesktopAppearance.Dark : null;

    /// <summary>
    /// Sets the desktop's appearance (<see cref="DesktopAppearance.Auto"/> only where the system has it).
    /// Throws with a sentence to show when the system won't, such as a permission it needs.
    /// </summary>
    void SetAppearance(DesktopAppearance appearance);
}

/// <summary>Light or dark for the whole desktop, as the system's own appearance setting has it.</summary>
public enum DesktopAppearance
{
    Light,
    Dark,

    /// <summary>macOS's Auto: light by day and dark by night. Never asked for; only ever put back.</summary>
    Auto
}
