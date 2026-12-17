using System.Globalization;
using Microsoft.Maui.Controls.Shapes;
using Notcho.Services;
using Shiny.Maui.Controls.Scheduler;

namespace Notcho.Views;

/// <summary>
/// The Calendar tab's agenda: a day (or three) of hours, each event a block in its calendar's colour from its start to its
/// end, ones at the same time side by side, all-day events in a band over the hours, a line at now behind the blocks, and
/// Join on meetings with a link that haven't ended. It's Shiny Controls' <see cref="SchedulerAgendaView"/>, fed from what
/// <see cref="CalendarService"/> already holds so it's built whole before it's on screen (the AppKit head never shows a
/// view added to a layout after that). It opens scrolled to an hour before now on today, or to just before the first event
/// on another day, and grows with the panel's handle, up to the whole day.
/// </summary>
sealed class CalendarAgenda : Border
{
    /// <summary>An hour's height: a half-hour meeting is a line of title with a Join beside it.</summary>
    public const double HourHeight = 52;
    /// <summary>The scheduler's all-day band, when there are all-day events; it has no public value for it.</summary>
    const double AllDayBand = 32;

    readonly SchedulerAgendaView agenda;
    readonly double height;
    readonly double fullHeight;

    /// <param name="day">The first day shown.</param>
    /// <param name="days">How many days, side by side.</param>
    /// <param name="height">Its height at the tab's own size, before the panel is dragged taller.</param>
    /// <param name="join">Joins a meeting by its link; null when Settings has turned Join off.</param>
    public CalendarAgenda(CalendarService calendar, DateTime day, int days, TimeProvider time, double height, Action<MeetingLink>? join, CalendarTabLocalized l)
    {
        var now = time.GetLocalNow().DateTime;
        this.height = height;
        var shown = calendar.EventsBetween(day, day.AddDays(days));
        // The hours keep clear of a scroll bar that's always shown, as the panel's lists do.
        var padding = new Thickness(0, 10, Ui.Platform?.ScrollBarRoom ?? 0, 10);
        this.fullHeight = 24 * HourHeight + padding.VerticalThickness + (shown.Any(e => e.AllDay) ? AllDayBand : 0);

        this.agenda = new SchedulerAgendaView
        {
            AutomationId = "CalendarAgenda",
            EventItemTemplate = new DataTemplate(() => new AgendaBlock(now, join, l)),
            TimezoneColor = Ui.Tertiary,
            DefaultEventColor = Ui.Blue,
            // Notcho's own week strip and title pick the day, with the dots and the culture's first day of the week.
            DatePickerMode = AgendaDatePickerMode.None,
            ShowCarouselDatePicker = false,
            UseFeedback = false,
            DaysToShow = days,
            TimeSlotHeight = HourHeight,
            TimelinePadding = padding,
            Use24HourTime = CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern.Contains('H'),
            SeparatorColor = Ui.Separator,
            CurrentTimeMarkerColor = Ui.Red,
            // Behind the events rather than over them: the blocks are washed, so the line shows through, under their titles.
            CurrentTimeMarkerBehindEvents = true,
            // The tab's title says the day; over three days, each column has its short name, today's in red.
            ShowDayHeaders = days > 1,
            DayHeaderFormat = l.ColumnDayPattern,
            DayHeaderFontSize = 12,
            DayHeaderTextColor = Ui.Secondary,
            CurrentDayHeaderTextColor = Ui.Red,
            InitialScroll = AgendaInitialScroll.Auto,
            InitialScrollOffset = day.Date == now.Date ? AgendaPlan.BeforeNow : AgendaPlan.BeforeFirst,
            InitialScrollTime = TimeSpan.FromHours(AgendaPlan.DefaultHour),
            SelectedDate = DateOnly.FromDateTime(day),
            HeightRequest = height,
            Provider = new AgendaProvider(calendar)
        };

        this.StrokeThickness = 0;
        this.StrokeShape = new RoundRectangle { CornerRadius = Ui.CardRadius };
        this.BackgroundColor = Ui.Surface;
        this.Padding = new Thickness(0, 4, 4, 4);
        this.Content = this.agenda;
    }

    /// <summary>How much taller it can usefully get: the rest of the day.</summary>
    public double MaxExtra => Math.Max(0, this.fullHeight - this.height);

    /// <summary>Makes it <paramref name="extra"/> taller than its own size, showing more of the day.</summary>
    public double Grow(double extra)
    {
        this.agenda.HeightRequest = this.height + extra;
        return extra;
    }
}

/// <summary>An event as the scheduler holds it, carrying the calendar's own for the block drawn for it.</summary>
sealed class AgendaEvent : SchedulerEvent
{
    public AgendaEvent(CalendarItem item, int index)
    {
        this.Item = item;
        this.Identifier = $"{item.Start:yyyyMMddHHmm}-{index}";
        this.Title = item.Title;
        this.Color = item.Color;
        this.IsAllDay = item.AllDay;
        this.Start = new DateTimeOffset(item.Start);
        this.End = new DateTimeOffset(item.End);
    }

    public CalendarItem Item { get; }
}

/// <summary>
/// The scheduler's events, from what the calendar service already holds for the day showing: answered at once, so the
/// agenda lays them out as it's built. Nothing is picked or moved through it; Join is a button on the block.
/// </summary>
sealed class AgendaProvider(CalendarService calendar) : ISchedulerEventProvider
{
    public Task<IReadOnlyList<SchedulerEvent>> GetEvents(DateTimeOffset start, DateTimeOffset end)
        => Task.FromResult<IReadOnlyList<SchedulerEvent>>(calendar
            .EventsBetween(start.LocalDateTime, end.LocalDateTime)
            .Select((e, i) => (SchedulerEvent)new AgendaEvent(e, i))
            .ToList());

    public void OnEventSelected(SchedulerEvent selectedEvent) { }

    public bool CanCalendarSelect(DateOnly selectedDate) => false;

    public void OnCalendarDateSelected(DateOnly selectedDate) { }

    public void OnAgendaTimeSelected(DateTimeOffset selectedTime) { }

    public bool CanSelectAgendaTime(DateTimeOffset selectedTime) => false;
}

/// <summary>
/// An event's block on the agenda: washed in its calendar's colour with a bar of it down the left, its title, and under
/// it where it is (or who organised it) when the block is tall enough; Join on a meeting with a link that hasn't ended.
/// An all-day event is a chip in the band over the hours. One that's over is dimmed. Built when the scheduler hands it
/// its event, before it's on screen.
/// </summary>
sealed class AgendaBlock : Border
{
    /// <summary>The block's height from which there's room for a second line under the title.</summary>
    const double TwoLines = 36;
    /// <summary>The block's height under which its title is a size smaller, to fit a quarter of an hour.</summary>
    const double OneSmallLine = 20;

    readonly DateTime now;
    readonly Action<MeetingLink>? join;
    readonly CalendarTabLocalized l;
    bool built;

    public AgendaBlock(DateTime now, Action<MeetingLink>? join, CalendarTabLocalized l)
    {
        this.now = now;
        this.join = join;
        this.l = l;
        this.StrokeThickness = 0;
        this.StrokeShape = new RoundRectangle { CornerRadius = 5 };
        this.Padding = 0;
    }

    protected override void OnBindingContextChanged()
    {
        base.OnBindingContextChanged();
        if (this.built || this.BindingContext is not AgendaEvent e)
            return;
        this.built = true;
        if (e.Item.AllDay)
            this.BuildAllDay(e.Item);
        else
            this.BuildTimed(e.Item);
    }

    void BuildAllDay(CalendarItem item)
    {
        this.BackgroundColor = item.Color.WithAlpha(0.35f);
        this.Padding = new Thickness(8, 2);
        this.HeightRequest = 22;
        this.Content = Ui.Label(item.Title, 11, bold: true);
        ToolTipProperties.SetText(this, $"{item.Title}\n{this.l.AllDay}");
    }

    void BuildTimed(CalendarItem item)
    {
        var dayEnd = item.Start.Date.AddDays(1);
        var minutes = Math.Max(15, ((item.End < dayEnd ? item.End : dayEnd) - item.Start).TotalMinutes);
        var tall = minutes / 60 * CalendarAgenda.HourHeight;
        var when = this.l.TimeRangeFormat(item.Start.ToString("t"), item.End.ToString("t"));

        this.BackgroundColor = item.Color.WithAlpha(0.3f);
        this.Margin = new Thickness(1, 1, 2, 1);
        if (item.End <= this.now)
            this.Opacity = 0.55;

        var text = new VerticalStackLayout { Spacing = 0, Margin = new Thickness(6, tall < OneSmallLine ? 0 : 3, 4, 0), VerticalOptions = LayoutOptions.Start };
        text.Children.Add(Ui.Label(item.Title, tall < OneSmallLine ? 10 : 12, bold: true));
        if (tall >= TwoLines)
            text.Children.Add(Ui.Label(AgendaPlan.SecondLine(item.Location, item.Organizer) ?? when, 11, color: Ui.Secondary));

        var row = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(3), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children =
            {
                new BoxView { Color = item.Color }.At(column: 0),
                text.At(column: 1)
            }
        };
        if (this.join is { } joinIt && item.Join is { } link && item.End > this.now)
            row.Children.Add(this.JoinButton(link, joinIt, tall).At(column: 2));
        this.Content = row;

        var tip = AgendaPlan.SecondLine(item.Location, item.Organizer) is { } where ? $"{item.Title}\n{when}\n{where}" : $"{item.Title}\n{when}";
        ToolTipProperties.SetText(this, tip);
    }

    /// <summary>A small green Join at the block's top right; just the camera when the block is too short for the word.</summary>
    View JoinButton(MeetingLink link, Action<MeetingLink> joinIt, double tall)
    {
        var hint = this.l.JoinOnFormat(link.ServiceName);
        var small = tall < OneSmallLine;
        var row = new HorizontalStackLayout { Spacing = 3, VerticalOptions = LayoutOptions.Center };
        row.Children.Add(Ui.Symbol("video.fill", small ? 8 : 9, Colors.Black));
        if (!small)
            row.Children.Add(new Label { Text = this.l.Join, FontSize = 10, FontAttributes = FontAttributes.Bold, TextColor = Colors.Black, VerticalTextAlignment = TextAlignment.Center });
        var button = new Border
        {
            AutomationId = "CalendarJoin",
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = small ? 6 : 9 },
            BackgroundColor = Ui.Green,
            HeightRequest = small ? 12 : 18,
            Padding = new Thickness(small ? 4 : 7, 0),
            Margin = new Thickness(0, small ? 1 : 3, 4, 0),
            VerticalOptions = LayoutOptions.Start,
            Content = row
        };
        SemanticProperties.SetDescription(button, hint);
        ToolTipProperties.SetText(button, hint);
        return button.Pressable(() => joinIt(link));
    }
}
