using System.Globalization;
using Microsoft.Maui.Controls.Shapes;
using Notcho.Platform;
using Notcho.Services;

namespace Notcho.Views;

/// <summary>
/// The week across the top with today in red and the picked day ringed, then what's left of today and
/// tomorrow - or, with another day picked, everything on that day. With access, + adds an event on the
/// picked day. Dragging the panel taller shows more of the events, up to all of them.
/// </summary>
sealed class CalendarTab : VerticalStackLayout
{
    /// <summary>Events shown at the tab's own size.</summary>
    const int MaxShown = 5;
    const double Gap = 8;

    /// <summary>The events past the first few, each with the day's heading it starts (if any): hidden until the panel is dragged taller.</summary>
    readonly List<View[]> more = [];
    /// <summary>An event and a day's heading that show, to measure the hidden ones by: they're all one line, so all one height.</summary>
    View? eventShown;
    View? headingShown;
    readonly CalendarTabLocalized l;
    /// <summary>Joins a meeting by its link; null when Settings has turned Join off.</summary>
    readonly Action<MeetingLink>? join;

    /// <param name="addEvent">Opens the new event form on a day.</param>
    /// <param name="join">Joins a meeting by its link; null when Settings has turned Join off.</param>
    public CalendarTab(CalendarService calendar, TimeProvider time, IPlatformShell shell, Action rebuild, Action<DateTime> addEvent, Action<MeetingLink>? join, CalendarTabLocalized l)
    {
        this.l = l;
        this.join = join;
        this.Spacing = Gap;
        var now = time.GetLocalNow().DateTime;

        var selected = calendar.SelectedDate ?? now.Date;
        this.Children.Add(this.Week(now, selected, date => _ = calendar.SelectAsync(date), calendar.IsAuthorized ? () => addEvent(selected) : null));

        if (!calendar.IsAuthorized)
        {
            var message = new VerticalStackLayout { Spacing = 8 };
            if (!calendar.IsSupported)
            {
                message.Children.Add(Ui.Label(l.NoCalendar, 13, color: Ui.Secondary));
            }
            else if (calendar.IsDenied)
            {
                message.Children.Add(Ui.Label(l.AccessOff, 13, color: Ui.Secondary));
                message.Children.Add(Ui.Chip(l.OpenPrivacySettings, () => shell.OpenCalendarPrivacySettings(), selected: true, symbol: "gearshape.fill"));
            }
            else
            {
                message.Children.Add(Ui.Label(l.SeeNextEvents, 13, color: Ui.Secondary));
                message.Children.Add(Ui.Chip(l.AllowAccess, async () =>
                {
                    await calendar.RequestAccessAsync();
                    rebuild();
                }, selected: true, symbol: "calendar.badge.plus"));
            }
            this.Children.Add(Ui.Card(message, new Thickness(14, 12)));
            return;
        }

        if (calendar.SelectedDate is { } date)
        {
            this.Children.Add(this.Day(calendar.SelectedEvents, date, now));
            this.Grows();
            return;
        }

        var events = calendar.Upcoming;
        if (events.Count == 0)
        {
            this.Children.Add(Ui.Card(new HorizontalStackLayout
            {
                Spacing = 10,
                Children = { Ui.Symbol("checkmark.circle.fill", 16, Ui.Green), Ui.Label(l.NothingElse, 13, color: Ui.Secondary) }
            }, new Thickness(14, 12)));
            return;
        }

        DateTime? day = null;
        for (var i = 0; i < events.Count; i++)
        {
            var e = events[i];
            var group = new List<View>();
            if (day != e.Start.Date)
            {
                day = e.Start.Date;
                var header = e.Start.Date <= now.Date ? l.Today : e.Start.Date == now.Date.AddDays(1) ? l.Tomorrow : e.Start.ToString("dddd");
                var caption = Ui.Caption(header);
                caption.Margin = new Thickness(4, 4, 0, 0);
                group.Add(caption);
            }
            group.Add(this.Event(e, now));
            this.Place(this, group, i < MaxShown);
        }
        this.Grows();
    }

    /// <summary>Adds an event (with its day's heading) to <paramref name="into"/>, showing or kept for a taller panel.</summary>
    void Place(Layout into, IReadOnlyList<View> group, bool shown)
    {
        foreach (var view in group)
        {
            view.IsVisible = shown;
            into.Children.Add(view);
        }
        if (shown)
        {
            this.headingShown ??= group.FirstOrDefault(v => v is Label);
            this.eventShown ??= group.FirstOrDefault(v => v is not Label);
        }
        else
        {
            this.more.Add([.. group]);
        }
    }

    /// <summary>With events past the first few, the panel dragged taller shows them, as many as fit whole.</summary>
    void Grows()
    {
        if (this.more.Count == 0)
            return;
        GrowingList.Attach(this, () => this.more.Sum(this.HeightOf), extra =>
        {
            var used = 0.0;
            var fits = true;
            foreach (var group in this.more)
            {
                var height = this.HeightOf(group);
                fits = fits && height > 0 && used + height <= extra + 0.5;
                if (fits)
                    used += height;
                foreach (var view in group)
                    view.IsVisible = fits;
            }
            return used;
        });
    }

    /// <summary>What a hidden event (and its heading) adds when it shows, going by the ones that show; nothing until they've been measured.</summary>
    double HeightOf(View[] group)
    {
        var heading = Measured(this.headingShown);
        var item = Measured(this.eventShown);
        if (item <= 0)
            return 0;
        return group.Sum(v => (v is Label ? heading : item) + Gap);
    }

    static double Measured(View? view) => view == null ? 0 : view.Measure(Ui.ContentWidth, Double.PositiveInfinity).Height;

    /// <summary>Everything on a day other than today, under its date.</summary>
    View Day(IReadOnlyList<CalendarItem> events, DateTime date, DateTime now)
    {
        var stack = new VerticalStackLayout { Spacing = Gap };
        var caption = Ui.Caption(date == now.Date.AddDays(1) ? this.l.Tomorrow : date == now.Date.AddDays(-1) ? this.l.Yesterday : date.ToString(this.l.DayPattern));
        caption.Margin = new Thickness(4, 4, 0, 0);
        stack.Children.Add(caption);
        this.headingShown = caption;

        if (events.Count == 0)
        {
            stack.Children.Add(Ui.Card(new HorizontalStackLayout
            {
                Spacing = 10,
                Children = { Ui.Symbol("calendar", 16, Ui.Tertiary), Ui.Label(this.l.NoEvents, 13, color: Ui.Secondary) }
            }, new Thickness(14, 12)));
            return stack;
        }

        for (var i = 0; i < events.Count; i++)
            this.Place(stack, [this.Event(events[i], now)], i < MaxShown);
        return stack;
    }

    /// <summary>
    /// Seven days from Sunday (or the culture's first day) around the picked day. Today's date is red,
    /// the picked one sits in a filled circle; arrows step a week either way.
    /// </summary>
    /// <param name="add">Adds an event; null without access to the calendar.</param>
    View Week(DateTime now, DateTime selected, Action<DateTime> select, Action? add)
    {
        var first = CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek;
        var start = selected.AddDays(-(((int)selected.DayOfWeek - (int)first + 7) % 7));

        var grid = new Grid { RowSpacing = 2 };
        for (var i = 0; i < 7; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            var date = start.AddDays(i);
            var today = date == now.Date;
            var picked = date == selected;

            grid.Children.Add(Ui.Label(date.ToString("ddd")[..1].ToUpper(), 10, bold: true, color: today ? Ui.Red : Ui.Tertiary).Centered().At(row: 0, column: i));

            // The circle and the number are siblings, each centred in the cell: a label filling a Border
            // draws its text at the top on AppKit, which left the number sitting high in the circle.
            var number = Ui.Label(date.Day.ToString(), 13, bold: true, color: picked ? (today ? Ui.Text : Colors.Black) : today ? Ui.Red : date < now.Date ? Ui.Tertiary : Ui.Text).Centered();
            number.VerticalOptions = LayoutOptions.Center;
            number.InputTransparent = true;
            var cell = new Grid
            {
                HeightRequest = 28,
                BackgroundColor = Colors.Transparent,
                Children =
                {
                    new Border
                    {
                        StrokeThickness = 0,
                        StrokeShape = new RoundRectangle { CornerRadius = 14 },
                        BackgroundColor = picked ? (today ? Ui.Red : Ui.Text) : Colors.Transparent,
                        WidthRequest = 28,
                        HeightRequest = 28,
                        HorizontalOptions = LayoutOptions.Center,
                        VerticalOptions = LayoutOptions.Center,
                        InputTransparent = true
                    },
                    number
                }
            };
            cell.GestureRecognizers.Add(new TapGestureRecognizer { Command = new Command(() => select(date)) });
            grid.Children.Add(cell.At(row: 1, column: i));
        }
        grid.RowDefinitions = [new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto)];

        var header = new Grid
        {
            ColumnSpacing = 2,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto)],
            Children =
            {
                Ui.Caption(selected.ToString(this.l.MonthPattern), Ui.Red).At(column: 0),
                Ui.SymbolButton("chevron.left", () => select(selected.AddDays(-7)), 11, Ui.Secondary, this.l.PreviousWeek, padding: new Thickness(6, 2)).At(column: 2),
                Ui.SymbolButton("chevron.right", () => select(selected.AddDays(7)), 11, Ui.Secondary, this.l.NextWeek, padding: new Thickness(6, 2)).At(column: 3)
            }
        };
        if (add != null)
            header.Children.Add(Ui.SymbolButton("plus", add, 12, Ui.Red, this.l.NewEvent, padding: new Thickness(6, 2)).At(column: 4));
        if (selected != now.Date)
        {
            var back = Ui.Caption(this.l.Today, Ui.Red);
            back.Margin = new Thickness(0, 0, 6, 0);
            back.GestureRecognizers.Add(new TapGestureRecognizer { Command = new Command(() => select(now.Date)) });
            header.Children.Add(back.At(column: 1));
        }

        return Ui.Card(new VerticalStackLayout { Spacing = 6, Children = { header, grid } }, new Thickness(12, 10));
    }

    View Event(CalendarItem e, DateTime now)
    {
        var happening = !e.AllDay && e.Start <= now && e.End > now;
        var when = e.AllDay ? this.l.AllDay : this.l.TimeRangeFormat(e.Start.ToString("t"), e.End.ToString("t"));
        var detail = e.Location == null ? when : $"{when}  ·  {e.Location}";

        var row = new Grid
        {
            ColumnSpacing = 10,
            ColumnDefinitions = [new ColumnDefinition(4), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children =
            {
                new BoxView { Color = e.Color, CornerRadius = 2, HeightRequest = 30, VerticalOptions = LayoutOptions.Center }.At(column: 0),
                new VerticalStackLayout
                {
                    Spacing = 1,
                    VerticalOptions = LayoutOptions.Center,
                    Children = { Ui.Label(e.Title, 13, bold: true), Ui.Label(detail, 11, color: Ui.Secondary) }
                }.At(column: 1)
            }
        };

        var soon = !e.AllDay && (happening || (e.Start > now && e.Start - now <= TimeSpan.FromHours(1)));
        var end = new HorizontalStackLayout { Spacing = 6, VerticalOptions = LayoutOptions.Center };
        if (soon)
        {
            var text = happening ? this.l.Now : this.l.InMinutesFormat(Math.Max(1, (int)Math.Ceiling((e.Start - now).TotalMinutes)));
            end.Children.Add(new Border
            {
                StrokeThickness = 0,
                StrokeShape = new RoundRectangle { CornerRadius = 9 },
                BackgroundColor = e.Color.WithAlpha(0.22f),
                Padding = new Thickness(8, 2),
                HeightRequest = 18,
                VerticalOptions = LayoutOptions.Center,
                Content = Ui.Label(text, 10, bold: true, color: e.Color)
            });
        }
        if (this.join is { } join && e.Join is { } link && e.End > now)
            end.Children.Add(this.JoinButton(link, join, soon));
        if (end.Children.Count > 0)
            row.Children.Add(end.At(column: 2));

        return Ui.Card(row, new Thickness(10, 8));
    }

    /// <summary>
    /// Join, for an event with a meeting link that hasn't ended: a green Join for one happening or within the hour, a
    /// smaller camera for one later on, so a day of meetings isn't a column of buttons.
    /// </summary>
    View JoinButton(MeetingLink link, Action<MeetingLink> join, bool soon)
    {
        var hint = this.l.JoinOnFormat(link.ServiceName);
        if (!soon)
            return Ui.SymbolButton("video.fill", () => join(link), 12, Ui.Green, hint, padding: new Thickness(4));
        var chip = Ui.Chip(this.l.Join, () => join(link), selected: true, tint: Ui.Green, symbol: "video.fill");
        ToolTipProperties.SetText(chip, hint);
        return chip;
    }
}
