using System.Globalization;
using Microsoft.Maui.Controls.Shapes;
using Notcho.Chips;
using Notcho.Services;

namespace Notcho.Views;

/// <summary>
/// Today: the date and the weather along the top; what's wrong, in red, and what's running under them; then the day down
/// the left (all day first, then by the clock, with a line where now falls) with tomorrow under it and, down the right,
/// what's to do and a few headlines. In the panel the two columns are one list fitted to its height; on the desktop they
/// show whole. Everything opens its own tab, or its story, with a click; joining a meeting, checking a task off and
/// pausing a timer are buttons of their own. Late in the day, in the panel, a card offers to wrap the day up
/// (<see cref="TodayWrapUp"/>): pressed, it shows what got done, the meetings and what's still open, with a few sentences
/// about it when there's an AI service, and buttons to move what's open on to tomorrow and to copy it all. The same view
/// is its desktop widget, at the same width, without the wrap-up: the desktop is anyone's to see.
/// </summary>
sealed class TodayTab : VerticalStackLayout
{
    readonly ILauncher launcher;
    const double RightWidth = 220;
    const double TimeWidth = 62;

    /// <summary>The height of the columns before the panel fits them: what's left of its usual height under the top.</summary>
    const double ColumnsHeight = 300;

    /// <summary>Tomorrow's entries shown before the rest are counted: the Calendar has them all.</summary>
    const int TomorrowRows = 8;

    /// <summary>Each of the wrap-up's lists shown before the rest are counted.</summary>
    const int WrapUpRows = 8;

    readonly ChipTabHost host;
    readonly TodayTabLocalized l;
    readonly CultureInfo culture = CultureInfo.CurrentCulture;
    readonly DateTime now;

    public TodayTab(TodayService today, TodayWrapUp wrapUp, ChipTabHost host, TimeProvider time, TodayTabLocalized l, ILauncher launcher)
    {
        this.launcher = launcher;
        this.host = host;
        this.l = l;
        this.now = time.GetLocalNow().DateTime;
        this.Spacing = 10;

        var plan = today.Plan();
        today.Shown(plan);

        this.Children.Add(this.Header(plan.Glances));
        if (plan.Alerts.Count > 0)
            this.Children.Add(this.Alerts(plan.Alerts));
        if (plan.Running.Count > 0)
            this.Children.Add(this.Running(plan.Running));
        if (host.InPanel && wrapUp.Stage != WrapUpStage.Closed)
            this.Children.Add(this.WrapUp(wrapUp));
        else if (host.InPanel && wrapUp.IsOffered)
            this.Children.Add(this.OfferWrapUp(wrapUp));

        var left = new VerticalStackLayout { Spacing = 10, Children = { this.Day(plan, today), this.Tomorrow(plan.Tomorrow) } };
        var right = new VerticalStackLayout { Spacing = 10 };
        if (plan.ToDo.Count > 0)
            right.Children.Add(this.Section(this.l.ToDo, plan.ToDo.Select(e => this.Row(e, compact: true, narrow: true))));
        if (plan.Markets.Count > 0)
            right.Children.Add(this.Section(this.l.Markets, plan.Markets.Select(this.Market)));
        if (plan.Headlines.Count > 0)
            right.Children.Add(this.Section(this.l.Headlines, plan.Headlines.Select(this.Headline)));

        var columns = new Grid { ColumnSpacing = 10, ColumnDefinitions = [new ColumnDefinition(GridLength.Star)], Children = { left.At(column: 0) } };
        if (right.Children.Count > 0)
        {
            columns.ColumnDefinitions.Add(new ColumnDefinition(RightWidth));
            columns.Children.Add(right.At(column: 1));
        }
        this.Children.Add(host.InPanel ? GrowingList.Attach(this, columns, ColumnsHeight) : columns);
    }

    /// <summary>Tomorrow: the first few, then how many more, which the Calendar has.</summary>
    View Tomorrow(IReadOnlyList<TodayEntry> tomorrow)
    {
        if (tomorrow.Count == 0)
            return this.Section(this.l.Tomorrow, [this.Quiet(this.l.NothingTomorrow)]);
        var rows = tomorrow.Take(TomorrowRows).Select(e => this.Row(e, compact: true)).ToList();
        if (tomorrow.Count > TomorrowRows)
        {
            var more = Ui.Label(this.l.MoreFormat(tomorrow.Count - TomorrowRows), 11, color: Ui.Blue);
            more.Margin = new Thickness(TimeWidth + 17, 2, 0, 0);
            rows.Add(Pressable(more, () => this.host.OpenTab("Calendar")));
        }
        return this.Section(this.l.Tomorrow, rows);
    }

    /// <summary>The weekday big and the date under it, then each figure (the weather now, tomorrow's) beside them.</summary>
    /// <summary>
    /// The date and the glances: beside it, two at most, or with three, the date on a line of its own over three cards
    /// that each have their value above their words.
    /// </summary>
    View Header(IReadOnlyList<TodayGlance> glances)
    {
        var weekday = this.now.ToString("dddd", this.culture);
        weekday = weekday.Length > 0 ? Char.ToUpper(weekday[0], this.culture) + weekday[1..] : weekday;
        var monthDay = this.now.ToString(this.culture.DateTimeFormat.MonthDayPattern, this.culture);
        if (glances.Count > 2)
        {
            var line = new HorizontalStackLayout
            {
                Spacing = 8,
                Children = { Ui.Label(weekday, 24, bold: true), Ui.Label(monthDay, 13, color: Ui.Secondary).CenteredVertically() }
            };
            var cards = new Grid { ColumnSpacing = 10 };
            foreach (var (glance, i) in glances.Take(3).Select((g, i) => (g, i)))
            {
                cards.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
                cards.Children.Add(this.Glance(glance, stacked: true).At(column: i));
            }
            return new VerticalStackLayout { Spacing = 8, Children = { line, cards } };
        }
        var date = new VerticalStackLayout
        {
            Spacing = 0,
            VerticalOptions = LayoutOptions.Center,
            Children =
            {
                Ui.Label(weekday, 24, bold: true),
                Ui.Label(monthDay, 13, color: Ui.Secondary)
            }
        };

        var header = new Grid { ColumnSpacing = 10, ColumnDefinitions = [new ColumnDefinition(GridLength.Auto)], Children = { date.At(column: 0) } };
        foreach (var (glance, i) in glances.Take(2).Select((g, i) => (g, i)))
        {
            header.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            header.Children.Add(this.Glance(glance).At(column: i + 1));
        }
        return header;
    }

    /// <param name="stacked">Its symbol and value on a line over its words, for a narrower card.</param>
    View Glance(TodayGlance glance, bool stacked = false)
    {
        var title = Ui.Label(glance.Title, 11, bold: true);
        title.LineBreakMode = LineBreakMode.TailTruncation;
        title.MaxLines = 1;
        var detail = Ui.Label(glance.Detail ?? "", 10, color: Ui.Secondary);
        detail.LineBreakMode = LineBreakMode.TailTruncation;
        detail.MaxLines = 2;
        View body = stacked
            ? new VerticalStackLayout
            {
                Spacing = 2,
                Children =
                {
                    new HorizontalStackLayout
                    {
                        Spacing = 8,
                        Children = { Ui.Symbol(glance.Symbol, 20, glance.Tint).CenteredVertically(), Ui.Label(glance.Value, 20, bold: true).CenteredVertically() }
                    },
                    title,
                    detail
                }
            }
            : new Grid
            {
                ColumnSpacing = 8,
                ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)],
                Children =
                {
                    Ui.Symbol(glance.Symbol, 22, glance.Tint).CenteredVertically().At(column: 0),
                    Ui.Label(glance.Value, 22, bold: true).CenteredVertically().At(column: 1),
                    new VerticalStackLayout { Spacing = 0, VerticalOptions = LayoutOptions.Center, Children = { title, detail } }.At(column: 2)
                }
            };
        var card = Ui.Card(body, new Thickness(10, 8));
        return glance.Tab is { } tab ? Pressable(card, () => this.host.OpenTab(tab)) : card;
    }

    /// <summary>What's wrong, each a line in red.</summary>
    View Alerts(IReadOnlyList<TodayEntry> alerts)
    {
        var rows = new VerticalStackLayout { Spacing = 4 };
        foreach (var alert in alerts)
        {
            var text = Ui.Label(alert.Title, 12, bold: true, color: alert.Urgent ? Ui.Red : Ui.Orange);
            text.LineBreakMode = LineBreakMode.TailTruncation;
            var row = new HorizontalStackLayout { Spacing = 8, Children = { Ui.Symbol(alert.Symbol, 12, alert.Urgent ? Ui.Red : Ui.Orange).CenteredVertically(), text } };
            rows.Children.Add(alert.Tab is { } tab ? Pressable(row, () => this.host.OpenTab(tab)) : row);
        }
        return Ui.Card(rows, new Thickness(12, 8), Ui.Red.WithAlpha(0.14f));
    }

    /// <summary>What's running, side by side: what it is, when it ends, and its button.</summary>
    View Running(IReadOnlyList<TodayEntry> running)
    {
        var row = new Grid { ColumnSpacing = 10 };
        foreach (var (entry, i) in running.Select((e, i) => (e, i)))
        {
            row.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            var text = new VerticalStackLayout
            {
                Spacing = 0,
                VerticalOptions = LayoutOptions.Center,
                Children = { Ui.Label(entry.Title, 12, bold: true, color: entry.Tint), Ui.Label(entry.Detail ?? "", 10, color: Ui.Secondary) }
            };
            var body = new Grid
            {
                ColumnSpacing = 8,
                ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
                Children = { Ui.Symbol(entry.Symbol, 16, entry.Tint).CenteredVertically().At(column: 0), text.At(column: 1) }
            };
            if (entry.Action is { } action)
                body.Children.Add(Ui.SymbolButton(action.Symbol, action.Run, 12, entry.Tint, action.Label, Ui.Separator, new Thickness(7)).At(column: 2));
            var card = Ui.Card(body, new Thickness(10, 6));
            row.Children.Add((entry.Tab is { } tab ? Pressable(card, () => this.host.OpenTab(tab)) : card).At(column: i));
        }
        return row;
    }

    /// <summary>The wrap-up offered: a card that gathers the day when it's pressed.</summary>
    View OfferWrapUp(TodayWrapUp wrapUp)
    {
        var about = Ui.Label(this.l.WrapUpAbout, 10, color: Ui.Secondary);
        about.LineBreakMode = LineBreakMode.TailTruncation;
        about.MaxLines = 1;
        var body = new Grid
        {
            ColumnSpacing = 10,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)],
            Children =
            {
                Ui.Symbol("moon.stars.fill", 16, Ui.Purple).CenteredVertically().At(column: 0),
                new VerticalStackLayout { Spacing = 0, VerticalOptions = LayoutOptions.Center, Children = { Ui.Label(this.l.WrapUp, 12, bold: true), about } }.At(column: 1)
            }
        };
        var card = Ui.Card(body, new Thickness(12, 8), Ui.Purple.WithAlpha(0.14f));
        return Pressable(card, () => _ = wrapUp.StartAsync()).Named("today.wrapup");
    }

    /// <summary>
    /// The wrap-up: its title with Copy and Close, the AI service's few sentences (or what it's doing), then what got done,
    /// the meetings with what was said, and what's still open with the button that moves it on to tomorrow.
    /// </summary>
    View WrapUp(TodayWrapUp wrapUp)
    {
        var stage = wrapUp.Stage;
        var recap = wrapUp.Recap;
        var header = new Grid
        {
            ColumnSpacing = 6,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto)],
            Children =
            {
                Ui.Symbol("moon.stars.fill", 13, Ui.Purple).CenteredVertically().At(column: 0),
                Ui.Label(this.l.WrapUpTitle, 13, bold: true).CenteredVertically().At(column: 1),
                Ui.SymbolButton("xmark", wrapUp.Close, 11, Ui.Secondary, this.l.Close, padding: new Thickness(5)).Named("today.wrapup.close").At(column: 3)
            }
        };
        if (stage is (WrapUpStage.Writing or WrapUpStage.Ready) && !recap.IsEmpty)
            header.Children.Add(Ui.SymbolButton(wrapUp.Copied ? "checkmark" : "doc.on.doc", wrapUp.Copy, 11, wrapUp.Copied ? Ui.Green : Ui.Secondary, this.l.Copy, padding: new Thickness(5)).Named("today.wrapup.copy").At(column: 2));

        var stack = new VerticalStackLayout { Spacing = 6, Children = { header } };
        if (stage == WrapUpStage.Gathering)
            stack.Children.Add(this.Quiet(this.l.Gathering));
        else if (recap.IsEmpty)
            stack.Children.Add(this.Quiet(this.l.QuietDay));
        else
        {
            if (stage == WrapUpStage.Writing)
                stack.Children.Add(this.Quiet(this.l.Writing));
            else if (wrapUp.Summary is { } summary)
                stack.Children.Add(Ui.Label(summary, 12));
            else if (wrapUp.Unwritten)
                stack.Children.Add(this.Quiet(this.l.Unwritten));
            if (recap.Done.Count > 0)
                stack.Children.Add(this.RecapList(this.l.Done, recap.Done, "checkmark.circle.fill", Ui.Green));
            if (recap.Meetings.Count > 0)
                stack.Children.Add(this.RecapList(this.l.Meetings, recap.Meetings, "calendar", Ui.Blue));
            if (recap.Open.Count > 0)
                stack.Children.Add(this.OpenList(wrapUp, recap.Open));
        }
        return Ui.Card(stack, new Thickness(12, 8), Ui.Purple.WithAlpha(0.10f));
    }

    /// <summary>What's still open, and the button that moves it on to tomorrow, or that it was moved.</summary>
    View OpenList(TodayWrapUp wrapUp, IReadOnlyList<DayRecapItem> open)
    {
        var list = (VerticalStackLayout)this.RecapList(this.l.StillOpen, open, "circle", Ui.Orange);
        if (wrapUp.Moved)
        {
            list.Children.Add(new HorizontalStackLayout
            {
                Spacing = 6,
                Margin = new Thickness(0, 2, 0, 0),
                Children = { Ui.Symbol("checkmark", 10, Ui.Green).CenteredVertically(), Ui.Label(this.l.Moved, 11, color: Ui.Secondary).CenteredVertically() }
            });
        }
        else if (wrapUp.Movable > 0)
        {
            var move = Ui.Chip(this.l.MoveToTomorrow, wrapUp.MoveOpenToTomorrow, tint: Ui.Orange, symbol: "arrow.right").Named("today.wrapup.move");
            move.HorizontalOptions = LayoutOptions.Start;
            move.Margin = new Thickness(0, 2, 0, 0);
            list.Children.Add(move);
        }
        return list;
    }

    /// <summary>One of the wrap-up's lists under its caption: the first few, then how many more.</summary>
    View RecapList(string caption, IReadOnlyList<DayRecapItem> items, string symbol, Color tint)
    {
        var stack = new VerticalStackLayout { Spacing = 3, Children = { Ui.Caption(caption) } };
        foreach (var item in items.Take(WrapUpRows))
            stack.Children.Add(this.RecapRow(item, symbol, tint));
        if (items.Count > WrapUpRows)
        {
            var more = Ui.Label(this.l.MoreFormat(items.Count - WrapUpRows), 10, color: Ui.Tertiary);
            more.Margin = new Thickness(20, 0, 0, 0);
            stack.Children.Add(more);
        }
        return stack;
    }

    /// <summary>A thing from the day: its symbol, its words, and under them its time, that it's overdue, or what was said.</summary>
    View RecapRow(DayRecapItem item, string symbol, Color tint)
    {
        var title = Ui.Label(item.Title, 11, bold: true, color: item.Overdue ? Ui.Red : Ui.Text);
        title.LineBreakMode = LineBreakMode.TailTruncation;
        title.MaxLines = 2;
        var text = new VerticalStackLayout { Spacing = 0, Children = { title } };
        var when = item.Overdue ? this.l.Overdue : item.At is { } at ? this.Time(at) : null;
        if (when != null)
            text.Children.Add(Ui.Label(when, 10, color: item.Overdue ? Ui.Red : Ui.Tertiary));
        if (item.Detail is { } detail)
        {
            var said = Ui.Label(detail.ReplaceLineEndings(" "), 10, color: Ui.Secondary);
            said.LineBreakMode = LineBreakMode.TailTruncation;
            said.MaxLines = 3;
            text.Children.Add(said);
        }
        return new Grid
        {
            ColumnSpacing = 6,
            ColumnDefinitions = [new ColumnDefinition(14), new ColumnDefinition(GridLength.Star)],
            Children = { Ui.Symbol(symbol, 10, item.Overdue ? Ui.Red : tint).At(column: 0), text.At(column: 1) }
        };
    }

    /// <summary>The day: what's all day, then by the clock with the line for now, or that there's nothing on.</summary>
    View Day(TodayPlan plan, TodayService today)
    {
        var rows = new List<View>();
        rows.AddRange(plan.AllDay.Select(e => this.Row(e, compact: false)));
        foreach (var (entry, i) in plan.Timeline.Select((e, i) => (e, i)))
        {
            if (i == plan.NowAt)
                rows.Add(this.NowLine());
            rows.Add(this.Row(entry, compact: false));
        }
        if (plan.NowAt == plan.Timeline.Count && plan.Timeline.Count > 0)
            rows.Add(this.NowLine());

        if (plan.AllDay.Count == 0 && plan.Timeline.Count == 0)
            rows.Add(this.Quiet(plan.ToDo.Count > 0 ? this.l.NothingOnButTasks : this.l.NothingToday));

        // The calendar is most of a day: say how to have it, where there's one to have.
        if (today.Has("calendar") && !today.IsAvailable("calendar"))
        {
            var ask = Ui.Chip(this.l.OpenCalendar, () => this.host.OpenTab("Calendar"), tint: Ui.Blue, symbol: "calendar");
            ask.HorizontalOptions = LayoutOptions.Start;
            rows.Add(new VerticalStackLayout { Spacing = 6, Margin = new Thickness(4, 8, 0, 0), Children = { Ui.Label(this.l.AllowCalendar, 11, color: Ui.Secondary), ask } });
        }
        return this.Section(this.l.Today, rows);
    }

    /// <summary>A red line with the time: everything above it has started.</summary>
    View NowLine()
    {
        var label = Ui.Label(this.l.NowFormat(this.Time(this.now)), 10, bold: true, color: Ui.Red);
        label.VerticalOptions = LayoutOptions.Center;
        var line = new BoxView { Color = Ui.Red, HeightRequest = 1.5, VerticalOptions = LayoutOptions.Center };
        return new Grid
        {
            Margin = new Thickness(0, 2),
            ColumnSpacing = 6,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)],
            Children = { label.At(column: 0), line.At(column: 1) }
        };
    }

    /// <summary>
    /// One thing on the day: when (its start and end, all day, or nothing), a bar in its colour, what and where, and its button.
    /// Compact rows, in the right-hand column, leave the end out.
    /// </summary>
    /// <param name="narrow">In the narrow column: no column for the time, which goes under the title, and the title on up to two lines.</param>
    View Row(TodayEntry entry, bool compact, bool narrow = false)
    {
        var tint = entry.Urgent ? Ui.Red : entry.Tint;
        var when = new VerticalStackLayout { Spacing = 0, VerticalOptions = LayoutOptions.Center, WidthRequest = TimeWidth };
        if (entry.Start is { } start)
        {
            var past = entry.Day < DateOnly.FromDateTime(this.now);
            when.Children.Add(Ui.Label(past ? this.ShortDay(entry.Day) : this.Time(start), 11, bold: true, color: entry.Urgent ? Ui.Red : Ui.Text));
            if (!compact && entry.End is { } end && end > start)
                when.Children.Add(Ui.Label(this.Time(end), 10, color: Ui.Tertiary));
        }
        else if (entry.Kind == TodayKind.Task && entry.Day < DateOnly.FromDateTime(this.now))
        {
            when.Children.Add(Ui.Label(this.ShortDay(entry.Day), 11, bold: true, color: Ui.Red));
        }
        else if (entry.Kind is TodayKind.Event or TodayKind.Birthday)
        {
            when.Children.Add(Ui.Label(this.l.AllDay, 10, color: Ui.Secondary));
        }

        var title = Ui.Label(entry.Title, 12, bold: true, color: entry.Urgent ? Ui.Red : Ui.Text);
        title.LineBreakMode = LineBreakMode.TailTruncation;
        title.MaxLines = narrow ? 2 : 1;
        var text = new VerticalStackLayout { Spacing = 0, VerticalOptions = LayoutOptions.Center, Children = { title } };
        // Narrow, the time or the day it was due is said under the title instead, beside any detail.
        var said = narrow ? String.Join(" · ", when.Children.OfType<Label>().Take(1).Select(t => t.Text).Append(entry.Detail).Where(t => !String.IsNullOrWhiteSpace(t))) : entry.Detail;
        if (!String.IsNullOrWhiteSpace(said))
        {
            var detail = Ui.Label(said, 10, color: narrow && entry.Urgent ? Ui.Red : Ui.Secondary);
            detail.LineBreakMode = LineBreakMode.TailTruncation;
            detail.MaxLines = 1;
            text.Children.Add(detail);
        }

        when.IsVisible = !narrow;
        var grid = new Grid
        {
            ColumnSpacing = 7,
            MinimumHeightRequest = 30,
            ColumnDefinitions = [new ColumnDefinition(narrow ? 0 : GridLength.Auto), new ColumnDefinition(3), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children =
            {
                when.At(column: 0),
                new BoxView { Color = tint, CornerRadius = 1.5, Margin = new Thickness(0, 3) }.At(column: 1),
                text.At(column: 2)
            }
        };
        // Its button, or else its symbol (a birthday's present) in the same place.
        if (entry.Action is { } action)
            grid.Children.Add(Ui.SymbolButton(action.Symbol, action.Run, 12, entry.Kind == TodayKind.Event ? Ui.Green : tint, action.Label, padding: new Thickness(5)).At(column: 3));
        else if (entry.Kind == TodayKind.Birthday)
            grid.Children.Add(Ui.Symbol(entry.Symbol, 11, tint).CenteredVertically().At(column: 3));

        return this.Open(grid, entry);
    }

    /// <summary>A story: its headline over two lines, and the paper.</summary>
    View Headline(TodayEntry entry)
    {
        var title = Ui.Label(entry.Title, 11, bold: true);
        title.LineBreakMode = LineBreakMode.TailTruncation;
        title.MaxLines = 2;
        var body = new VerticalStackLayout { Spacing = 1, Padding = new Thickness(0, 2), Children = { title, Ui.Label(entry.Detail ?? "", 10, color: Ui.Tertiary) } };
        return this.Open(body, entry);
    }

    /// <summary>A market that moved: its arrow, its name over what it's at, and how far it moved at the end, in its colour.</summary>
    View Market(TodayEntry entry)
    {
        var title = Ui.Label(entry.Title, 11, bold: true);
        title.LineBreakMode = LineBreakMode.TailTruncation;
        var detail = Ui.Label(entry.Detail ?? "", 10, color: Ui.Tertiary);
        detail.LineBreakMode = LineBreakMode.TailTruncation;
        var figure = Ui.Label(entry.Figure ?? "", 12, bold: true, color: entry.Tint);
        figure.VerticalOptions = LayoutOptions.Center;
        var row = new Grid
        {
            ColumnSpacing = 6,
            Padding = new Thickness(0, 2),
            ColumnDefinitions = [new ColumnDefinition(14), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children =
            {
                Ui.Symbol(entry.Symbol, 10, entry.Tint).CenteredVertically().At(column: 0),
                new VerticalStackLayout { Spacing = 0, Children = { title, detail } }.At(column: 1),
                figure.At(column: 2)
            }
        };
        return this.Open(row, entry);
    }

    /// <summary>A click opens the entry's story, else its tab.</summary>
    View Open(View content, TodayEntry entry)
    {
        if (entry.Url is { } url)
            return Pressable(content, () => TabParts.Open(this.launcher, url));
        if (entry.Tab is { } tab)
            return Pressable(content, () => this.host.OpenTab(tab));
        return content;
    }

    View Section(string caption, IEnumerable<View> rows)
    {
        var stack = new VerticalStackLayout { Spacing = 4, Children = { Ui.Caption(caption) } };
        foreach (var row in rows)
            stack.Children.Add(row);
        return Ui.Card(stack, new Thickness(10, 8));
    }

    View Quiet(string text)
    {
        var label = Ui.Label(text, 11, color: Ui.Tertiary);
        label.Margin = new Thickness(0, 4);
        return label;
    }

    string Time(DateTime at) => at.ToString(this.culture.DateTimeFormat.ShortTimePattern, this.culture);

    static Border Pressable(View content, Action tapped)
        => new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 8 },
            BackgroundColor = Colors.Transparent,
            Content = content
        }.Pressable(tapped);

    /// <summary>A day short, "Fri 19", for an overdue task.</summary>
    string ShortDay(DateOnly day) => day.ToString("ddd d", this.culture);
}
