using Notcho.Platform;
using Notcho.Services;
using Notcho.Views;

namespace Notcho.Chips;

/// <summary>
/// The calendar: its tab, a meeting about to start at the closed notch's right end (in the timer's place on the plate),
/// and the access it needs. The head registers an <c>ICalendarStore</c>.
/// </summary>
public sealed class CalendarChip : NotchoChip
{
    public override string Id => "calendar";

    public override void Configure(ChipBuilder chip)
    {
        chip.Services.AddCalendarChipServices();
        chip.Services.AddStronglyTypedLocalizations();
        chip.Tab((sp, host) => new CalendarTab(
            sp.GetRequiredService<CalendarService>(), sp.GetRequiredService<TimeProvider>(), sp.GetRequiredService<IPlatformShell>(),
            host.Rebuild, sp.GetRequiredService<EventEntry>().Show, sp.GetRequiredService<CalendarTabLocalized>()), t =>
        {
            t.Id = "Calendar";
            t.Symbol = "calendar";
            t.Name = sp => sp.GetRequiredService<CalendarChipLocalized>().Calendar;
            t.Keywords = sp => sp.GetRequiredService<CalendarChipLocalized>().CalendarKeywords;
            t.Group = TabGroup.Now;
            t.GroupOrder = 3;
            t.StripByDefault = 3;
            t.RebuildOn<CalendarService>((s, h) => s.Changed += h, (s, h) => s.Changed -= h);
            // Coming back to the calendar starts on today, not whatever day was last picked.
            t.OnOpen = sp =>
            {
                var calendar = sp.GetRequiredService<CalendarService>();
                if (calendar.SelectedDate != null)
                    _ = calendar.SelectAsync(null);
            };
        });
        chip.Notch<CalendarNotch>();
        chip.Item<MeetingItem>();
        chip.Permission<CalendarPermission>();
        // The store says when events change; this only catches the day moving on.
        chip.Services.AddSingleton<CalendarRefresh>();
        chip.Refresh<CalendarRefresh>(TimeSpan.FromMinutes(15));
        chip.Lifecycle<CalendarRefresh>();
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
/// within the hour, in the timer's tile while no countdown runs.
/// </summary>
sealed class MeetingItem : NotchItem
{
    readonly CalendarService calendar;
    readonly TimeProvider time;
    readonly CalendarChipLocalized l;

    public MeetingItem(CalendarService calendar, TimeProvider time, CalendarChipLocalized l)
    {
        this.calendar = calendar;
        this.time = time;
        this.l = l;
        calendar.Changed += (_, _) => this.RaiseChanged();
    }

    public override string Id => "Meeting";
    public override string Name => this.l.Calendar;
    public override string Symbol => "calendar";
    public override Color Color => Ui.Red;
    public override string Tab => "Calendar";
    public override bool AlwaysInPeek => true;
    public override int? RightEndPriority => 2;
    public override string? PlateStandsInFor => "Timer";

    CalendarItem? Soon => this.calendar.StartingWithin(TimeSpan.FromMinutes(15));

    public override string Key => $"{this.Soon?.Title}|{this.calendar.StartingWithin(TimeSpan.FromMinutes(60))?.Title}|{this.calendar.StartingWithin(TimeSpan.FromMinutes(60))?.Start}";

    string Minutes(CalendarItem next) => this.l.InMinutesFormat(Math.Max(1, (int)Math.Ceiling((next.Start - this.time.GetLocalNow().DateTime).TotalMinutes)));

    public override PeekPart? Peek(PeekKit kit)
    {
        if (this.Soon is not { } next)
            return null;
        var part = PeekKit.RightEnd("calendar", false, this.Minutes(next), next.Color, out var label);
        kit.Follow(() => label.Text = this.Soon is { } now ? this.Minutes(now) : label.Text);
        return part;
    }

    public override View? Plate(PlateKit kit)
    {
        if (this.calendar.StartingWithin(TimeSpan.FromMinutes(60)) is not { } meeting)
            return null;
        string When() => Math.Ceiling((meeting.Start - this.time.GetLocalNow().DateTime).TotalMinutes) is var minutes && minutes > 0 ? this.l.InMinutesFormat((int)minutes) : this.l.Now;
        var title = kit.Main(meeting.Title);
        title.MaximumWidthRequest = kit.TitleWidth;
        var when = kit.Sub(When(), meeting.Color);
        kit.Tick(() => when.Text = When());
        // In the timer's tile, as the timer.
        return kit.Tile("Timer", this.l.ItemTimer, "Calendar", kit.Row(kit.Symbol("calendar", meeting.Color), kit.Lines(title, when)));
    }
}

/// <summary>Calendar access, in Settings ▸ General ▸ Permissions.</summary>
sealed class CalendarPermission(CalendarService calendar, CalendarChipLocalized l) : IChipPermission
{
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
