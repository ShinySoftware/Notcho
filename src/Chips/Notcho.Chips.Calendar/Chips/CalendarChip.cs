using Notcho.Pages;
using Notcho.Platform;
using Notcho.Services;
using Notcho.Views;
using Shiny.Calendar.Extensions.AI;

namespace Notcho.Chips;

/// <summary>
/// The calendar: its tab, a meeting about to start at the closed notch's right end (in the timer's place on the plate),
/// the access it needs, and CalendarDAV (its calendars served to phones from the server it shares with ContactDAV). The
/// head registers an <c>ICalendarStore</c>.
/// </summary>
public sealed class CalendarChip : NotchoChip
{
    public override string Id => "calendar";

    public override void Configure(ChipBuilder chip)
    {
        chip.Services.AddCalendarChipServices();
        chip.Services.AddStronglyTypedLocalizations();
        // CalendarDAV's server, its devices and its switch are the DAV library's, shared with ContactDAV.
        chip.Requires(DavLibrary.ChipId);
        chip.Settings<CalendarSettings>();
        chip.SettingsPage<CalendarPage>();
        chip.Tab((sp, host) => new CalendarTab(
            sp.GetRequiredService<CalendarService>(), sp.GetRequiredService<CalendarSettings>(), sp.GetRequiredService<TimeProvider>(), sp.GetRequiredService<IPlatformShell>(),
            host.Rebuild, sp.GetRequiredService<EventEntry>().Show,
            sp.GetRequiredService<CalendarSettings>().CalendarShowJoin ? sp.GetRequiredService<MeetingJoin>().Join : null,
            sp.GetRequiredService<CalendarTabLocalized>()), t =>
        {
            t.Id = "Calendar";
            t.Symbol = "calendar";
            t.Name = sp => sp.GetRequiredService<CalendarChipLocalized>().Calendar;
            t.Keywords = sp => sp.GetRequiredService<CalendarChipLocalized>().CalendarKeywords;
            t.About = sp => sp.GetRequiredService<CalendarChipLocalized>().CalendarAbout;
            t.Group = TabGroup.Now;
            t.GroupOrder = 3;
            t.StripByDefault = 3;
            t.RebuildOn<CalendarService>((s, h) => s.Changed += h, (s, h) => s.Changed -= h);
            t.RebuildOnSettings<CalendarSettings>(nameof(CalendarSettings.CalendarShowJoin), nameof(CalendarSettings.CalendarView));
            // Coming back to the calendar starts on today's week, not whatever day was last picked or the month.
            t.OnOpen = sp =>
            {
                var calendar = sp.GetRequiredService<CalendarService>();
                if (calendar.SelectedDate != null || calendar.MonthShown)
                    _ = calendar.SelectAsync(null);
            };
        });
        chip.Notch<CalendarNotch>();
        chip.DayRecap<CalendarRecap>();
        chip.Item<MeetingItem>();
        chip.DeckActions<CalendarDeckActions>();
        chip.Permission<CalendarPermission>();
        // The store says when events change; this only catches the day moving on.
        chip.Services.AddSingleton<CalendarRefresh>();
        chip.Refresh<CalendarRefresh>(TimeSpan.FromMinutes(15));
        chip.Lifecycle<CalendarRefresh>();
        chip.Lifecycle<MeetingFocus>();
        // Everything Shiny.Calendar's tools can do; Settings ▸ Assistant decides whether the writing ones are given.
        chip.Services.AddCalendarAITools(t => t.AddCalendar(CalendarAICapabilities.All));
        chip.AiTools<CalendarAiTools>();
        chip.Today<CalendarToday>();
    }
}

/// <summary>Adding an event holds the panel open behind the popup.</summary>
sealed class CalendarNotch(EventEntry entry) : NotchBehaviour
{
    public override void Attach(INotch notch) { }

    public override bool HoldsOpen(INotch notch) => entry.IsOpen;
}

/// <summary>Today's events, read at launch and every 15 minutes.</summary>
sealed class CalendarRefresh(CalendarService calendar) : IRefreshable, IChipLifecycle
{
    public Task RefreshAsync(CancellationToken ct) => calendar.RefreshAsync();

    public Task StartAsync(CancellationToken ct)
    {
        _ = calendar.RefreshAsync();
        return Task.CompletedTask;
    }
}

/// <summary>
/// A meeting starting within 15 minutes, at the right end of the closed notch when no countdown runs; on the plate, one
/// within the hour, in the timer's tile while no countdown runs. A meeting with a link to join it by has a Join button
/// (on the closed notch only when it opens on a click, as a hover would open it first), and stays a few minutes after it
/// starts, for whoever's late.
/// </summary>
sealed class MeetingItem : NotchItem
{
    /// <summary>How long a meeting that has started stays, with its Join, for whoever's late.</summary>
    static readonly TimeSpan LateGrace = TimeSpan.FromMinutes(5);
    const double JoinSize = 11;
    static readonly Thickness JoinPadding = new(5, 4);

    readonly CalendarService calendar;
    readonly CalendarSettings settings;
    readonly MeetingJoin join;
    readonly TimeProvider time;
    readonly CalendarChipLocalized l;

    public MeetingItem(CalendarService calendar, CalendarSettings settings, MeetingJoin join, TimeProvider time, CalendarChipLocalized l)
    {
        this.calendar = calendar;
        this.settings = settings;
        this.join = join;
        this.time = time;
        this.l = l;
        calendar.Changed += (_, _) => this.RaiseChanged();
        settings.Changed += (_, key) =>
        {
            if (key == nameof(CalendarSettings.CalendarShowJoin))
                this.RaiseChanged();
        };
    }

    bool ShowJoin => this.settings.CalendarShowJoin;

    /// <summary>A meeting about to start, or one with a Join that started moments ago.</summary>
    CalendarItem? Upcoming(TimeSpan window) => this.calendar.StartingWithin(window) ?? (this.ShowJoin ? this.calendar.JoinableNow(LateGrace) : null);

    bool Started(CalendarItem meeting) => meeting.Start <= this.time.GetLocalNow().DateTime;

    /// <summary>The Join button for a meeting, or null when it has no link or Settings has turned Join off.</summary>
    View? JoinButton(CalendarItem meeting, Action? pressed = null)
    {
        if (!this.ShowJoin || meeting.Join is not { } link)
            return null;
        return Ui.SymbolButton("video.fill", () =>
        {
            pressed?.Invoke();
            this.join.Join(link);
        }, JoinSize, Ui.Green, this.l.JoinOnFormat(link.ServiceName), padding: JoinPadding);
    }

    public override string Id => "Meeting";
    public override string Name => this.l.Calendar;
    public override string Symbol => "calendar";
    public override Color Color => Ui.Red;
    public override string Tab => "Calendar";
    public override bool AlwaysInPeek => true;
    public override int? RightEndPriority => 2;
    public override string? PlateStandsInFor => "Timer";

    CalendarItem? Soon => this.Upcoming(TimeSpan.FromMinutes(15));

    CalendarItem? WithinHour => this.Upcoming(TimeSpan.FromMinutes(60));

    /// <summary>Which meetings show, whether each has started (its text changes width) and whether it has a Join.</summary>
    public override string Key
    {
        get
        {
            var soon = this.Soon;
            var hour = this.WithinHour;
            return $"{soon?.Title}|{soon is { } s && this.Started(s)}|{hour?.Title}|{hour?.Start}|{hour is { } h && this.Started(h)}|{this.ShowJoin && soon?.Join != null}|{this.ShowJoin && hour?.Join != null}";
        }
    }

    string Minutes(CalendarItem next) => this.Started(next)
        ? this.l.Now
        : this.l.InMinutesFormat(Math.Max(1, (int)Math.Ceiling((next.Start - this.time.GetLocalNow().DateTime).TotalMinutes)));

    public override PeekPart? Peek(PeekKit kit)
    {
        if (this.Soon is not { } next)
            return null;
        var part = PeekKit.RightEnd("calendar", false, this.Minutes(next), next.Color, out var label);
        kit.Follow(() => label.Text = this.Soon is { } now ? this.Minutes(now) : label.Text);
        // A button only where the notch opens on a click: a hover would open the panel before it could be reached.
        var button = kit.ClickToOpen ? this.JoinButton(next, kit.Pressed) : null;
        if (button == null || part.View is not Layout row)
            return part;
        row.Add(button);
        return part with { Width = part.Width + PeekKit.IconSpacing + Ui.SymbolBox(JoinSize) + JoinPadding.HorizontalThickness };
    }

    public override View? Plate(PlateKit kit)
    {
        if (this.WithinHour is not { } meeting)
            return null;
        var title = kit.Main(meeting.Title);
        title.MaximumWidthRequest = kit.TitleWidth;
        var when = kit.Sub(this.Minutes(meeting), meeting.Color);
        kit.Tick(() => when.Text = this.Minutes(meeting));
        var body = kit.Row(kit.Symbol("calendar", meeting.Color), kit.Lines(title, when));
        // In the timer's tile, as the timer.
        var button = this.JoinButton(meeting);
        return button != null
            ? kit.Tile("Timer", this.l.ItemTimer, "Calendar", body, null, button)
            : kit.Tile("Timer", this.l.ItemTimer, "Calendar", body);
    }
}

/// <summary>Calendar access, at the top of Settings ▸ Calendar, beside the Join button and CalendarDAV that need it.</summary>
sealed class CalendarPermission(CalendarService calendar, CalendarChipLocalized l) : IChipPermission
{
    public bool OnChipPage => true;
    public int Order => 0;
    public string Name => l.Calendar;
    public string Symbol => "calendar";
    public Color Tint => Ui.Red;
    public bool IsSupported => calendar.IsSupported;
    public bool IsAuthorized => calendar.IsAuthorized;
    public bool IsDenied => calendar.IsDenied;
    public string AskTitle => l.AllowCalendar;
    public Task RequestAsync() => calendar.RequestAccessAsync();
}
