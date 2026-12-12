using Notcho.Services;

namespace Notcho.Views;

/// <summary>
/// The World Clock tab: here first, then each city with its time, its day and offset from here and the sun or the moon;
/// under them a slider that moves every clock to a time here, greening the cities where that's working hours. The clocks
/// move on the minute while the tab (or its desktop widget) is on screen, in place rather than by rebuilding.
/// </summary>
sealed class WorldClockTab : VerticalStackLayout
{
    const double ListHeight = 300;
    const double RowHeight = 40;

    readonly WorldClockService clocks;
    readonly WorldClockTabLocalized l;
    readonly List<ClockRow> rows = [];
    Shiny.Maui.Controls.Slider? slider;
    Label? when;
    View? now;
    bool listening;
    // The slider moved by the tab itself (to now, or with the clock), which isn't someone planning a meeting.
    bool moving;

    public WorldClockTab(WorldClockService clocks, ChipTabHost host, WorldClockTabLocalized l)
    {
        this.clocks = clocks;
        this.l = l;
        this.Spacing = 10;

        var places = clocks.Places;
        if (places.Count == 0)
        {
            this.Children.Add(TabParts.Empty("globe", Ui.Indigo, l.WorldClock, l.EmptyText, l.AddCitiesInSettings, host.OpenSettings));
            return;
        }

        this.Children.Add(new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children =
            {
                new HorizontalStackLayout
                {
                    Spacing = 6,
                    VerticalOptions = LayoutOptions.Center,
                    Children = { Ui.Symbol("globe", 13, Ui.Indigo), Ui.Label(l.WorldClock, 12, bold: true) }
                }.At(column: 0),
                Ui.SymbolButton("square.and.pencil", host.OpenSettings, 13, Ui.Secondary, l.ChooseInSettings, Ui.Raised, new Thickness(7, 5)).At(column: 1)
            }
        });

        var list = new VerticalStackLayout { Spacing = 2 };
        this.rows.Add(new ClockRow(clocks.HerePlace, true, l));
        this.rows.AddRange(places.Select(p => new ClockRow(p, false, l)));
        foreach (var row in this.rows)
            list.Children.Add(row.View);
        var height = Math.Min(ListHeight, this.rows.Count * (RowHeight + 12) + 12);
        this.Children.Add(Ui.Card(GrowingList.Attach(this, list, height), new Thickness(6, 6)));
        this.Children.Add(this.Planner());

        this.ShowAll();
        // Ticking only while on screen, as the Stats tab does: a tab swapped out stops, one put back starts again.
        this.Listen(true);
        this.Loaded += (_, _) => this.Listen(true);
        this.Unloaded += (_, _) => this.Listen(false);
    }

    /// <summary>The meeting planner: "When it's 14:30 here", a slider through today here, and the way back to now.</summary>
    View Planner()
    {
        var start = this.clocks.PlanMinutes ?? WorldClockMath.QuarterHour(this.clocks.LocalNow);
        this.when = Ui.Label("", 13, bold: true);
        this.when.VerticalOptions = LayoutOptions.Center;
        this.now = Ui.Chip(this.l.Now, this.BackToNow, symbol: "clock.arrow.circlepath");
        this.slider = Ui.Slider(0, WorldClockMath.MinutesInDay - 15, start, 15, Ui.Indigo, Ui.Orange);
        this.slider.ValueChangedEvent += (_, value) =>
        {
            if (this.moving)
                return;
            this.clocks.PlanMinutes = (int)Math.Round(value);
            this.ShowAll();
        };

        var top = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children = { this.when.At(column: 0), this.now.At(column: 1) }
        };
        return Ui.Card(new VerticalStackLayout
        {
            Spacing = 6,
            Children = { top, this.slider, TabParts.Wrapped(Ui.Caption(this.l.WorkingHoursNote), 2) }
        }, new Thickness(12, 10));
    }

    void BackToNow()
    {
        this.clocks.PlanMinutes = null;
        this.ShowAll();
    }

    void Listen(bool on)
    {
        if (on == this.listening)
            return;
        this.listening = on;
        if (on)
        {
            this.clocks.Minute += this.OnMinute;
            // Back on screen after a while away: catch up at once rather than at the next minute.
            this.ShowAll();
        }
        else
        {
            this.clocks.Minute -= this.OnMinute;
        }
    }

    void OnMinute(object? sender, EventArgs e) => this.ShowAll();

    /// <summary>Every clock at the moment shown (now, or the planned time), and the planner's words and slider to match.</summary>
    void ShowAll()
    {
        var planning = this.clocks.PlanMinutes != null;
        var moment = this.clocks.Moment;
        foreach (var row in this.rows)
            row.Show(this.clocks.At(row.Place, moment), planning);

        if (this.when == null || this.slider == null || this.now == null)
            return;
        var here = TimeZoneInfo.ConvertTime(moment, this.clocks.Here);
        this.when.Text = this.l.WhenHereFormat(here.ToString("t"));
        this.now.IsVisible = planning;
        if (!planning)
        {
            this.moving = true;
            this.slider.Value = WorldClockMath.QuarterHour(here);
            this.moving = false;
        }
    }

    /// <summary>One place's row: the sun or moon, its name over its day and offset, and its time.</summary>
    sealed class ClockRow
    {
        readonly bool isHere;
        readonly WorldClockTabLocalized l;
        readonly Image sun;
        readonly Label detail;
        readonly Label clock;

        public ClockRow(WorldClockPlace place, bool isHere, WorldClockTabLocalized l)
        {
            this.Place = place;
            this.isHere = isHere;
            this.l = l;
            this.sun = Ui.Symbol("sun.max.fill", 15, Ui.Yellow);
            this.sun.VerticalOptions = LayoutOptions.Center;
            this.detail = Ui.Label("", 11, color: Ui.Secondary);
            this.clock = Ui.Label("", 18, bold: true);
            this.clock.HorizontalTextAlignment = TextAlignment.End;
            this.clock.VerticalOptions = LayoutOptions.Center;

            var names = new VerticalStackLayout
            {
                Spacing = 1,
                VerticalOptions = LayoutOptions.Center,
                Children = { Ui.Label(isHere ? l.Here : place.Name, 14, bold: true), this.detail }
            };
            this.View = new Grid
            {
                ColumnSpacing = 10,
                HeightRequest = RowHeight,
                Padding = new Thickness(8, 2),
                ColumnDefinitions = [new ColumnDefinition(new GridLength(20)), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
                Children = { this.sun.At(column: 0), names.At(column: 1), this.clock.At(column: 2) }
            };
            if (isHere)
                this.View.BackgroundColor = Ui.Raised.WithAlpha(0.5f);
        }

        public WorldClockPlace Place { get; }

        public Grid View { get; }

        public void Show(PlaceTime? at, bool planning)
        {
            if (at == null)
            {
                this.clock.Text = "--:--";
                this.detail.Text = this.Place.Zone;
                this.sun.IsVisible = false;
                return;
            }

            this.clock.Text = at.Local.ToString("t");
            this.clock.TextColor = !planning ? Ui.Text : at.IsWorkingHours ? Ui.Green : Ui.Orange;
            this.detail.Text = this.isHere ? this.Place.Name : this.Detail(at);

            this.sun.IsVisible = at.SunUp != null;
            if (at.SunUp is { } up)
            {
                this.sun.SetSymbol(up ? "sun.max.fill" : "moon.fill", 15, up ? Ui.Yellow : Ui.Secondary);
                ToolTipProperties.SetText(this.sun, this.SunText(up, at.NextSun, at.Local.Offset));
            }

            var hours = planning ? at.IsWorkingHours ? this.l.WorkingHours : this.l.OutsideWorkingHours : this.detail.Text;
            SemanticProperties.SetDescription(this.View, this.l.RowDescriptionFormat(this.isHere ? this.l.Here : this.Place.Name, this.clock.Text, hours));
        }

        /// <summary>"Tomorrow · +9h", "-5h", "Same time".</summary>
        string Detail(PlaceTime at)
        {
            var day = at.Days > 0 ? this.l.Tomorrow : at.Days < 0 ? this.l.Yesterday : null;
            var offset = at.Offset.Length == 0 ? this.l.SameTime : at.Offset;
            return day == null ? offset : $"{day} · {offset}";
        }

        /// <summary>What the sun or moon says when hovered: the next sunrise or sunset there, in its own time.</summary>
        string SunText(bool up, DateTimeOffset? next, TimeSpan offset)
        {
            if (next is not { } at)
                return up ? this.l.SunUpAllDay : this.l.SunDownAllDay;
            var local = at.ToOffset(offset).ToString("t");
            return up ? this.l.SunsetAtFormat(local) : this.l.SunriseAtFormat(local);
        }
    }
}
