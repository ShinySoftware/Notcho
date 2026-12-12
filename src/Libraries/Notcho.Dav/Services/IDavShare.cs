using Shiny.Net.HttpServer.CalDav;

namespace Notcho.Services;

/// <summary>
/// Something a chip serves through the one DAV server (<see cref="DavService"/>): the Calendar chip's calendars over
/// CalDAV, the Contacts chip's contacts over CardDAV. Each chip registers its own, so the server knows nothing of
/// calendars or contacts, and a head without one of them simply never serves it.
/// </summary>
public interface IDavShare
{
    /// <summary>This computer has what it would share (a calendar or contacts store the head can read).</summary>
    bool CanShare { get; }

    /// <summary>Switched on in Settings. The switch is a <see cref="DavSettings"/> setting, so changing it restarts the server.</summary>
    bool IsOn { get; }

    /// <summary>
    /// Puts a fresh store for this run of the server into <paramref name="options"/> (its address book or its calendars).
    /// Returned to be disposed when the server stops: a store listens to the device's own contacts or calendars.
    /// </summary>
    IDisposable Serve(CalDavOptions options);
}
