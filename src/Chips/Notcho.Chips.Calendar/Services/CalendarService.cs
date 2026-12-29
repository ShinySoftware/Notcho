using System.Globalization;
using Shiny;
using Shiny.Calendar;

namespace Notcho.Services;

/// <summary>An event as the calendar shows it.</summary>
/// <param name="Location">Where it is, tidied: a bare meeting link reads as its service's name (see <see cref="MeetingLinks.Tidy"/>).</param>
/// <param name="Join">The link to join it by, from its URL, where it is or its notes; null when it has none.</param>
/// <param name="Organizer">Who organised it, by name or address, for the agenda's second line when it has no place; null when unknown.</param>
public sealed record CalendarItem(string Title, DateTime Start, DateTime End, bool AllDay, Color Color, string? Location, MeetingLink? Join = null, string? Organizer = null);

/// <summary>A calendar a new event can go in.</summary>
public sealed record WritableCalendar(string Id, string Name, Color Color);

/// <summary>Upcoming events from every calendar the user has, and new ones added, through Shiny.Calendar.</summary>
[Singleton]
public sealed class CalendarService
{
    static readonly Color DefaultColor = Color.FromArgb("#22D3EE");

    readonly ICalendarStore store;
    readonly IDispatcher dispatcher;
    readonly TimeProvider time;
    readonly CalendarServiceLocalized l;
    int refreshVersion;
    /// <summary>
    /// Access was asked for and given. Windows can't say whether it has been without asking again (it
    /// reports Unknown), so a grant is remembered here.
    /// </summary>
    bool granted;

    public bool IsAuthorized => this.granted || this.store.GetCurrentAccess() == AccessState.Available;

    public bool IsDenied => this.store.GetCurrentAccess() is AccessState.Denied or AccessState.Restricted;

    /// <summary>The platform has no calendar to read: the tab says so, and Settings has nothing to ask.</summary>
    public bool IsSupported => this.store.GetCurrentAccess() != AccessState.NotSupported;

    IReadOnlyList<CalendarItem> fetched = [];
    IReadOnlyList<CalendarItem> selectedEvents = [];
    int selectVersion;
    /// <summary>Every event in <see cref="AgendaPlan.Range"/> of the day showing, for the agenda and the strip's dots.</summary>
    IReadOnlyList<CalendarItem> inRange = [];
    HashSet<DateTime> busyDays = [];
    IReadOnlyList<CalendarItem> samples = [];

    /// <summary>The day picked in the week strip; null is today, which shows <see cref="Upcoming"/> instead.</summary>
    public DateTime? SelectedDate { get; private set; }

    /// <summary>
    /// The strip under the tab's title shows the picked day's month rather than its week. Not a setting: like the day
    /// picked, it's put back (to the week) when the tab is opened again.
    /// </summary>
    public bool MonthShown { get; private set; }

    /// <summary>Shows the month in the strip, or the week again.</summary>
    public void ShowMonth(bool shown)
    {
        if (this.MonthShown == shown)
            return;
        this.MonthShown = shown;
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// The events overlapping <paramref name="from"/> up to <paramref name="to"/>, from those kept for the day showing (its
    /// month and the agenda's days): answered at once, so the agenda is built whole before it's on screen.
    /// </summary>
    public IReadOnlyList<CalendarItem> EventsBetween(DateTime from, DateTime to)
        => this.inRange.Where(e => e.Start < to && (e.End > from || (e.End == e.Start && e.Start >= from))).ToList();

    /// <summary>
    /// Made-up events shown in the agenda and the strip beside the real ones, for this session only and never written to
    /// the calendar: so automation can see a full day (meetings at the same time, links to join) without touching anyone's
    /// calendar. Read again for the day showing.
    /// </summary>
    public Task UseSamplesAsync(IReadOnlyList<CalendarItem> items)
    {
        this.samples = items;
        return this.SelectAsync(this.SelectedDate, keepMonth: true);
    }

    /// <summary>Whether anything is on <paramref name="day"/>, for the dot under it in the strip; false outside the month showing.</summary>
    public bool HasEvents(DateTime day) => this.busyDays.Contains(day.Date);

    /// <summary>Every event on <see cref="SelectedDate"/>, past ones included.</summary>
    public IReadOnlyList<CalendarItem> SelectedEvents => this.selectedEvents;

    /// <summary>
    /// What's left of the last query: events drop off here as they end, so the store only needs asking
    /// again when it changes, or now and then for the day moving on. The tab shows the first few, and the
    /// rest when the panel is dragged taller.
    /// </summary>
    public IReadOnlyList<CalendarItem> Upcoming
    {
        get
        {
            var now = this.time.GetLocalNow().DateTime;
            if (this.samples.Count == 0)
                return this.fetched.Where(e => e.End > now).ToList();
            // Automation's made-up events, beside the real ones here too, in the same order.
            return this.fetched
                .Concat(this.samples.Where(e => e.Start < now.Date.AddDays(2)))
                .Where(e => e.End > now)
                .OrderBy(e => e.AllDay ? 0 : 1)
                .ThenBy(e => e.Start)
                .ToList();
        }
    }

    public event EventHandler? Changed;

    public CalendarService(ICalendarStore store, IDispatcher dispatcher, TimeProvider time, Notcho.Services.CalendarServiceLocalized l)
    {
        this.store = store;
        this.l = l;
        this.dispatcher = dispatcher;
        this.time = time;

        // Edits made in Calendar.app (or synced in) arrive here, possibly off the main thread.
        this.store.Changed += (_, _) => this.dispatcher.Dispatch(() => _ = this.RefreshAsync());
    }

    public async Task<bool> RequestAccessAsync()
    {
        if (this.IsAuthorized)
            return true;

        try
        {
            // Read and write: events can be added from the Calendar tab.
            this.granted = await this.store.RequestAccess(CalendarAccessType.ReadWrite).ConfigureAwait(true) == AccessState.Available;
            if (this.granted)
                await this.RefreshAsync().ConfigureAwait(true);
            return this.granted;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Picks a day to show; today (or null) goes back to the upcoming list.</summary>
    /// <param name="keepMonth">The month stays showing in the strip (stepping a month, a refresh); otherwise picking a day shows its week.</param>
    public async Task SelectAsync(DateTime? date, bool keepMonth = false)
    {
        var today = this.time.GetLocalNow().Date;
        date = date?.Date == today ? null : date?.Date;
        var version = ++this.selectVersion;
        this.SelectedDate = date;
        this.MonthShown = this.MonthShown && keepMonth;
        this.selectedEvents = [];

        if (this.IsAuthorized)
        {
            try
            {
                var colors = await this.GetColorsAsync().ConfigureAwait(true);
                await this.LoadRangeAsync(date ?? today, colors, version).ConfigureAwait(true);
            }
            catch
            {
                // The strip goes without its dots and the agenda without events; the list below still asks for its own.
            }
        }

        if (date is { } day && this.IsAuthorized)
        {
            try
            {
                var colors = await this.GetColorsAsync().ConfigureAwait(true);
                var events = await this.store
                    .Query()
                    .Between(day, day.AddDays(1))
                    .ToListAsync()
                    .ConfigureAwait(true);

                if (version != this.selectVersion)
                    return;

                this.selectedEvents = events
                    .Select(e => ToItem(e, colors))
                    .Where(e => e.End > day && e.Start < day.AddDays(1))
                    .OrderBy(e => e.AllDay ? 0 : 1)
                    .ThenBy(e => e.Start)
                    .ToList();
            }
            catch
            {
                if (version != this.selectVersion)
                    return;
            }
        }

        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// The calendars a new event can go in. None on Windows: an app may only write to calendars it made
    /// itself, so new events go into the app's own (see <see cref="AddEventAsync"/>).
    /// </summary>
    public async Task<IReadOnlyList<WritableCalendar>> GetWritableCalendarsAsync()
    {
        if (!this.IsAuthorized || OperatingSystem.IsWindows())
            return [];

        try
        {
            var calendars = await this.store.GetAll().ConfigureAwait(true);
            return calendars
                .Where(c => !c.IsReadOnly && c.Id is not null)
                .Select(c => new WritableCalendar(c.Id!, c.Name, ToColor(c.Color)))
                .OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }
        catch
        {
            return [];
        }
    }

    /// <summary>
    /// Adds an event, to <paramref name="calendarId"/> or, when null, wherever the system puts new events
    /// (on Windows, a calendar of the app's own). All day runs midnight to midnight of
    /// <paramref name="start"/>'s day. Throws when the store won't take it.
    /// </summary>
    public async Task AddEventAsync(string title, string? location, DateTime start, DateTime end, bool allDay, string? calendarId)
    {
        if (allDay)
        {
            start = start.Date;
            end = start.AddDays(1);
        }

        await this.store.CreateEvent(new CalendarEvent(title, new DateTimeOffset(start), new DateTimeOffset(end))
        {
            Location = String.IsNullOrWhiteSpace(location) ? null : location,
            IsAllDay = allDay,
            CalendarId = calendarId
        }).ConfigureAwait(true);

        // The store's own change notice comes too, but not on every platform.
        await this.RefreshAsync().ConfigureAwait(true);
    }

    /// <summary>
    /// Reads the events of <see cref="AgendaPlan.Range"/> around <paramref name="day"/>, for the agenda and the strip's
    /// dots, unless a newer pick has come along meanwhile (<paramref name="version"/>).
    /// </summary>
    async Task LoadRangeAsync(DateTime day, Dictionary<string, Color> colors, int version)
    {
        var (from, to) = AgendaPlan.Range(day, CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek);
        var events = await this.store
            .Query()
            .Between(from, to)
            .ToListAsync()
            .ConfigureAwait(true);
        if (version != this.selectVersion)
            return;

        this.inRange = events
            .Select(e => ToItem(e, colors))
            .Concat(this.samples)
            .Where(e => e.End > from && e.Start < to)
            .OrderBy(e => e.AllDay ? 0 : 1)
            .ThenBy(e => e.Start)
            .ToList();
        this.busyDays = AgendaPlan.DaysWithEvents(this.inRange.Select(e => (e.Start, e.End)), from, to);
    }

    async Task<Dictionary<string, Color>> GetColorsAsync()
    {
        var calendars = await this.store.GetAll().ConfigureAwait(true);
        return calendars
            .Where(c => c.Id is not null)
            .ToDictionary(c => c.Id!, c => ToColor(c.Color));
    }

    CalendarItem ToItem(CalendarEvent e, Dictionary<string, Color> colors)
    {
        var join = MeetingLinks.Find(e.Url?.ToString(), e.Location, e.Description);
        return new(
            String.IsNullOrWhiteSpace(e.Title) ? this.l.NoTitle : e.Title,
            e.Start.LocalDateTime,
            e.End.LocalDateTime,
            e.IsAllDay,
            e.CalendarId is not null && colors.TryGetValue(e.CalendarId, out var color) ? color : DefaultColor,
            MeetingLinks.Tidy(e.Location, join),
            join,
            String.IsNullOrWhiteSpace(e.Organizer?.Name) ? e.Organizer?.Email : e.Organizer?.Name
        );
    }

    /// <summary>The rest of today and all of tomorrow.</summary>
    public async Task RefreshAsync()
    {
        if (!this.IsAuthorized)
            return;

        // A newer refresh can start while this one awaits; only the latest gets to publish.
        var version = ++this.refreshVersion;
        var now = this.time.GetLocalNow().DateTime;

        Dictionary<string, Color> colors;
        IReadOnlyList<CalendarEvent> events;
        try
        {
            colors = await this.GetColorsAsync().ConfigureAwait(true);
            events = await this.store
                .Query()
                .Between(now, now.Date.AddDays(2))
                .ToListAsync()
                .ConfigureAwait(true);
        }
        catch
        {
            return;
        }

        if (version != this.refreshVersion)
            return;

        this.fetched = events
            .Select(e => ToItem(e, colors))
            .Where(e => e.End > now)
            .OrderBy(e => e.AllDay ? 0 : 1)
            .ThenBy(e => e.Start)
            .Take(24)
            .ToList();

        // A store change can touch the picked day (and the agenda's days) too; re-reading them raises Changed for all.
        await this.SelectAsync(this.SelectedDate, keepMonth: true).ConfigureAwait(true);
    }

    /// <summary>
    /// Every event on <paramref name="day"/>, those already over included (which <see cref="Upcoming"/> has let go of), for
    /// the end of the day's wrap-up. Asked of the store each time, changing nothing shown; empty without access or when
    /// the store fails.
    /// </summary>
    public async Task<IReadOnlyList<CalendarItem>> EventsOnAsync(DateOnly day)
    {
        if (!this.IsAuthorized)
            return [];
        var from = day.ToDateTime(TimeOnly.MinValue);
        var to = from.AddDays(1);
        try
        {
            var colors = await this.GetColorsAsync().ConfigureAwait(true);
            var events = await this.store.Query().Between(from, to).ToListAsync().ConfigureAwait(true);
            return events
                .Select(e => ToItem(e, colors))
                .Concat(this.samples)
                .Where(e => e.End > from && e.Start < to)
                .OrderBy(e => e.AllDay ? 0 : 1)
                .ThenBy(e => e.Start)
                .ToList();
        }
        catch
        {
            return [];
        }
    }

    /// <summary>The next timed event starting within <paramref name="window"/>, for the peek.</summary>
    public CalendarItem? StartingWithin(TimeSpan window)
    {
        var now = this.time.GetLocalNow().DateTime;
        return this.fetched.FirstOrDefault(e => !e.AllDay && e.Start > now && e.Start - now <= window);
    }

    /// <summary>
    /// A timed meeting with a link to join it by that started no longer than <paramref name="grace"/> ago and hasn't ended:
    /// still worth a Join for whoever's late.
    /// </summary>
    public CalendarItem? JoinableNow(TimeSpan grace)
    {
        var now = this.time.GetLocalNow().DateTime;
        return this.fetched.FirstOrDefault(e => !e.AllDay && e.Join != null && e.Start <= now && now - e.Start <= grace && e.End > now);
    }

    static Color ToColor(string? hex)
        => !String.IsNullOrWhiteSpace(hex) && Color.TryParse(hex, out var color) ? color : DefaultColor;
}
