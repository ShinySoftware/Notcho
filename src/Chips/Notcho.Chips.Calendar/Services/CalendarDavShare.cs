using Microsoft.Extensions.Logging;
using Shiny.Net.HttpServer.CalDav;
using DeviceCalendars = Shiny.Calendar.ICalendarStore;

namespace Notcho.Services;

/// <summary>
/// CalendarDAV: this computer's calendars, served over CalDAV by the server ContactDAV shares (<see cref="DavService"/>),
/// while its switch in Settings ▸ Calendar is on.
/// </summary>
[Singleton]
public sealed class CalendarDavShare(CalendarService calendar, DeviceCalendars store, DavSettings settings, DavNameMap names, ILogger<CalendarDavShare> logger) : IDavShare
{
    public bool CanShare => calendar.IsSupported;

    public bool IsOn => settings.DavCalendars;

    public IDisposable Serve(CalDavOptions options)
    {
        var served = new DavCalendarStore(store, settings, names, logger);
        options.CalendarStore = served;
        return served;
    }
}
