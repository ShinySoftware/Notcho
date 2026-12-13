namespace Notcho.Services;

/// <summary>
/// One library Notcho ships, as Settings ▸ General ▸ Open source licenses lists it. The list itself is generated
/// (<see cref="OpenSourceLicenses"/>, by scripts/licenses.py) from the packages the app references, so it can't drift
/// from what's really in the app.
/// </summary>
/// <param name="Name">The package's id, or the project's own name for a piece that isn't a package.</param>
/// <param name="Version">The version shipped; empty for a piece whose version is its package's.</param>
/// <param name="License">The license as an SPDX id (MIT, Apache-2.0, BSD-3-Clause).</param>
/// <param name="Url">Where its source is: its GitHub repository, or its project page where it has none.</param>
/// <param name="Group">The heading it's listed under.</param>
/// <param name="Note">How it comes with Notcho, when that isn't simply as a package of its own.</param>
/// <param name="Via">The package it comes inside, for <see cref="OpenSourceNote.Through"/>.</param>
public sealed record OpenSourceLibrary(string Name, string Version, string License, string Url, OpenSourceGroup Group, OpenSourceNote Note = OpenSourceNote.None, string? Via = null);

/// <summary>The headings of the licenses page, in the order it shows them.</summary>
public enum OpenSourceGroup
{
    /// <summary>ShinySoft's own libraries, first: Notcho is their showcase.</summary>
    Shiny,
    /// <summary>.NET, MAUI and the rest Microsoft publishes.</summary>
    Microsoft,
    /// <summary>Everyone else's packages.</summary>
    Others,
    /// <summary>Pieces inside or beside the packages: native engines, copied code, a helper program, a tool used if installed.</summary>
    Bundled
}

/// <summary>How a library comes with Notcho, said under its name.</summary>
public enum OpenSourceNote
{
    /// <summary>A package of its own: nothing to say.</summary>
    None,
    /// <summary>Inside another package (<see cref="OpenSourceLibrary.Via"/>).</summary>
    Through,
    /// <summary>Its code copied into Notcho's source and built with it.</summary>
    CopiedIn,
    /// <summary>A separate helper program shipped beside the app.</summary>
    Helper,
    /// <summary>Not shipped: used when it's installed on the computer.</summary>
    IfInstalled
}
