using System.Globalization;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Layouts;
using Notcho.Services;
using Shiny.Maui.Controls.Scheduler;

namespace Notcho.Views;

/// <summary>
/// The Calendar tab's agenda: a day (or three) of hours, each event a block in its calendar's colour from its start to its
/// end, ones at the same time side by side, all-day events in a band over the hours, a line at now, and Join on meetings
/// with a link that haven't ended. It's Shiny Controls' <see cref="SchedulerAgendaView"/>, fed from what
/// <see cref="CalendarService"/> already holds so it's built whole before it's on screen (the AppKit head never shows a
/// view added to a layout after that). It opens scrolled to an hour before now, or to the day's first event, and grows
/// with the panel's handle, up to the whole day.
/// </summary>
sealed class CalendarAgenda : Border
{
    /// <summary>An hour's height: a half-hour meeting is a line of title with a Join beside it.</summary>
    public const double HourHeight = 52;
    /// <summary>The scheduler's own column of hours, which the three-day headings line up past.</summary>
    const double HoursColumn = 56;
    /// <summary>The scheduler's room over midnight and under the last hour.</summary>
    const double TimelinePadding = 20;
    /// <summary>The scheduler's all-day band, when there are all-day events.</summary>
    const double AllDayBand = 32;

    readonly SchedulerAgendaView agenda;
    readonly double height;
    readonly double fullHeight;
    readonly TimeSpan scrollTo;
    readonly bool today;
    readonly TimeProvider time;
    ScrollView? scroller;
    bool scrolled;
    View? nowLine;
    IDispatcherTimer? clock;

    /// <param name="day">The first day shown.</param>
    /// <param name="days">How many days, side by side.</param>
    /// <param name="height">Its height at the tab's own size, before the panel is dragged taller.</param>
    /// <param name="join">Joins a meeting by its link; null when Settings has turned Join off.</param>
    public CalendarAgenda(CalendarService calendar, DateTime day, int days, TimeProvider time, double height, Action<MeetingLink>? join, CalendarTabLocalized l)
    {
        var now = time.GetLocalNow().DateTime;
        this.time = time;
        this.height = height;
        this.today = day.Date == now.Date;
        var shown = calendar.EventsBetween(day, day.AddDays(days));
        this.fullHeight = 24 * HourHeight + TimelinePadding + (shown.Any(e => e.AllDay) ? AllDayBand : 0);
        this.scrollTo = AgendaPlan.ScrollTo(day, now, shown.Select(e => (e.Start, e.AllDay)));

        // The template and colours first: the scheduler reads them only when it lays out its days, so any set after the
        // first property that lays them out (the days shown, the hour's height) would be missed until the next.
        this.agenda = new SchedulerAgendaView
        {
            EventItemTemplate = new DataTemplate(() => new AgendaBlock(now, join, l)),
            TimezoneColor = Ui.Tertiary,
            DefaultEventColor = Ui.Blue,
            AutomationId = "CalendarAgenda",
            // Notcho's own week strip and title pick the day, with the dots and the culture's first day of the week.
            DatePickerMode = AgendaDatePickerMode.None,
            ShowCarouselDatePicker = false,
            UseFeedback = false,
            DaysToShow = days,
            TimeSlotHeight = HourHeight,
            Use24HourTime = CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern.Contains('H'),
            SeparatorColor = Ui.Separator,
            CurrentTimeMarkerColor = Ui.Red,
            SelectedDate = DateOnly.FromDateTime(day),
            HeightRequest = height
        };
        // Last, so the events are read once, with everything above in place; the provider answers at once, so they're laid
        // out now, before the agenda is on screen.
        this.agenda.Provider = new AgendaProvider(calendar);
        // The scheduler rebuilds itself every minute to move its line at now, which leaves nothing on the AppKit head (it
        // never shows views added after it's on screen) and scrolls back to now as it goes. With this off it lays out
        // only when told to; the line is moved in place below instead.
        this.agenda.ShowCurrentTimeMarker = false;
        this.Tidy();

        View content = this.agenda;
        if (days > 1)
            content = new VerticalStackLayout { Spacing = 0, Children = { DayHeadings(day, days, now, l), this.agenda } };

        this.StrokeThickness = 0;
        this.StrokeShape = new RoundRectangle { CornerRadius = Ui.CardRadius };
        this.BackgroundColor = Ui.Surface;
        this.Padding = new Thickness(0, 4, 4, 4);
        this.Content = content;

        this.Loaded += (_, _) => this.Shown();
        // Loaded can come before the hours have a size to scroll in (and on AppKit it's not always raised for a tab built
        // again), so the first size they're given counts as shown too.
        if (this.scroller != null)
            this.scroller.SizeChanged += (_, _) => this.Shown();
        if (this.scroller?.Content is { } hours)
            hours.SizeChanged += (_, _) => this.Shown();
        this.Unloaded += (_, _) =>
        {
            this.clock?.Stop();
            this.clock = null;
        };
    }

    /// <summary>How much taller it can usefully get: the rest of the day.</summary>
    public double MaxExtra => Math.Max(0, this.fullHeight - this.height);

    /// <summary>Makes it <paramref name="extra"/> taller than its own size, showing more of the day.</summary>
    public double Grow(double extra)
    {
        this.agenda.HeightRequest = this.height + extra;
        return extra;
    }

    /// <summary>
    /// Fits the scheduler's parts to the panel where it has no setting for them: its heading of the day goes (the tab's
    /// title says the day, and over three days its long dates wouldn't fit, so the tab draws short ones), its hours keep
    /// clear of a scroll bar that's always shown, events at the same time sit side by side rather than over each other (see
    /// <see cref="SideBySide"/>), and its line at now goes behind the events and is found to be moved each minute.
    /// </summary>
    void Tidy()
    {
        if (this.agenda.Content is Grid root)
        {
            foreach (var heading in root.Children.OfType<Grid>().Where(g => Grid.GetRow(g) == 2))
                heading.IsVisible = false;
        }

        var parts = this.agenda.GetVisualTreeDescendants().OfType<View>().ToList();
        this.scroller = parts.OfType<ScrollView>().FirstOrDefault(s => s.Orientation == ScrollOrientation.Vertical);
        if (this.scroller?.Content is Grid hours && Ui.Platform?.ScrollBarRoom is > 0 and var room)
            hours.Padding = new Thickness(hours.Padding.Left, hours.Padding.Top, hours.Padding.Right + room, hours.Padding.Bottom);
        this.nowLine = parts.FirstOrDefault(v => v.GetType().Name == "CurrentTimeIndicator");
        // Behind the events rather than over them: the blocks are washed, so the line shows through, under their titles.
        if (this.nowLine is { Parent: AbsoluteLayout behind } line)
        {
            behind.Children.Remove(line);
            behind.Children.Insert(0, line);
        }
        foreach (var layer in parts.OfType<AbsoluteLayout>())
            SideBySide(layer);
    }

    /// <summary>
    /// Puts events at the same time side by side. The scheduler places the one in column c of n at a proportional x of c/n,
    /// but an <see cref="AbsoluteLayout"/> takes a proportional x as a share of the room the view leaves (x·(W−w)), so
    /// the second of three started under the first. Each is moved to c/(n−1), which lands it at c/n of the width.
    /// </summary>
    static void SideBySide(AbsoluteLayout layer)
    {
        var placed = layer.Children
            .OfType<View>()
            .Where(v => AbsoluteLayout.GetLayoutFlags(v).HasFlag(AbsoluteLayoutFlags.XProportional))
            .Select(v => (View: v, Bounds: AbsoluteLayout.GetLayoutBounds(v)))
            .Where(p => p.Bounds.Width is > 0 and < 1)
            .ToList();
        foreach (var (view, bounds) in placed)
        {
            var columns = (int)Math.Round(1 / bounds.Width);
            var column = (int)Math.Round(bounds.X * columns);
            var x = columns > 1 ? (double)column / (columns - 1) : 0;
            AbsoluteLayout.SetLayoutBounds(view, new Rect(x, bounds.Y, bounds.Width, bounds.Height));
        }
    }

    /// <summary>
    /// Scrolls to where the day's worth looking, the first time the hours have a size: never again after, so growing the
    /// panel or the line at now moving doesn't take the day away from where it was scrolled to.
    /// </summary>
    void ScrollOnce()
    {
        if (this.scrolled || this.scroller is not { Height: > 0 } scroller)
            return;
        this.scrolled = true;
        var y = this.scrollTo.TotalHours * HourHeight;
        // Asked again over the first moments: on AppKit a scroll asked for while the panel is still opening is taken (ScrollY
        // says so) but not shown. Each is a hair off the last, so it's not skipped as already done; none once it's been
        // scrolled by hand.
        var asked = y;
        foreach (var (wait, at) in new[] { (150, y), (600, y + 0.5), (1500, y) })
        {
            this.Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(wait), () =>
            {
                if (Math.Abs(scroller.ScrollY - asked) > 1 && wait > 150)
                    return;
                asked = at;
                _ = scroller.ScrollToAsync(0, at, false);
            });
        }
    }

    /// <summary>On screen: scrolled to where the day's worth looking, and the line at now kept moving.</summary>
    void Shown()
    {
        this.ScrollOnce();

        if (!this.today || this.nowLine == null || this.clock != null)
            return;
        this.clock = this.Dispatcher.CreateTimer();
        this.clock.Interval = TimeSpan.FromMinutes(1);
        this.clock.Tick += (_, _) => this.MoveNowLine();
        this.clock.Start();
    }

    /// <summary>Moves the scheduler's line at now to the minute, in place, with the time on it.</summary>
    void MoveNowLine()
    {
        if (this.nowLine is not { } line)
            return;
        var now = this.time.GetLocalNow().DateTime;
        AbsoluteLayout.SetLayoutBounds(line, new Rect(0, now.TimeOfDay.TotalHours * HourHeight, 1, 16));
        var label = line.GetVisualTreeDescendants().OfType<Label>().FirstOrDefault();
        if (label != null)
            label.Text = now.ToString(this.agenda.Use24HourTime ? "HH:mm" : "h:mm tt", CultureInfo.CurrentCulture);
    }

    /// <summary>The three days' short names over their columns, past the scheduler's hours; today's in red.</summary>
    static View DayHeadings(DateTime day, int days, DateTime now, CalendarTabLocalized l)
    {
        var grid = new Grid { Padding = new Thickness(0, 2, 0, 4) };
        grid.ColumnDefinitions.Add(new ColumnDefinition(HoursColumn));
        for (var i = 0; i < days; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            var date = day.Date.AddDays(i);
            var heading = Ui.Label(date.ToString(l.ColumnDayPattern), 12, bold: true, color: date == now.Date ? Ui.Red : Ui.Secondary);
            heading.Margin = new Thickness(6, 0, 0, 0);
            grid.Children.Add(heading.At(column: i + 1));
        }
        return grid;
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
        this.End = new DateTimeOffset(AgendaPlan.AgendaEnd(item.Start, item.End));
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
