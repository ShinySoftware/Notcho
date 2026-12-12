using Notcho.Services;
using Notcho.Views;

namespace Notcho.Views;

/// <summary>
/// A ring that drains as the countdown runs, the time in its middle, and beside it either the plain countdown's presets
/// and controls or a focus session's: work and breaks in turn, the ring coloured by phase, and today's tally.
/// </summary>
sealed class TimerTab : Grid, ILiveView
{
    const double RingSize = 124;
    readonly CountdownService countdown;
    readonly FocusSessionService focus;
    readonly TimerTabLocalized l;
    readonly RingDrawable ring = new() { Fill = Ui.Orange, Thickness = 8 };
    readonly GraphicsView ringView;
    readonly Label remaining;
    readonly Label caption;
    readonly bool focusShown;

    public TimerTab(CountdownService countdown, FocusSessionService focus, ChipTabHost host, TimerTabLocalized l)
    {
        this.countdown = countdown;
        this.focus = focus;
        this.l = l;
        this.focusShown = focus.Shown;
        this.ColumnSpacing = 16;
        this.ColumnDefinitions = [new ColumnDefinition(RingSize), new ColumnDefinition(GridLength.Star)];

        this.ringView = Drawing.View(this.ring, RingSize, RingSize);
        this.remaining = Ui.Label("", 26, bold: true).Centered();
        this.caption = Ui.Caption("").Centered();
        var dial = new Grid
        {
            WidthRequest = RingSize,
            HeightRequest = RingSize,
            Children =
            {
                this.ringView,
                new VerticalStackLayout { Spacing = 0, VerticalOptions = LayoutOptions.Center, Children = { this.remaining, this.caption } }
            }
        };
        this.Children.Add(dial.At(column: 0));

        var side = new VerticalStackLayout { Spacing = 12, VerticalOptions = LayoutOptions.Center };
        // Which of the two: only while neither runs, as a running one is what the tab shows.
        if (!countdown.IsActive && !focus.IsActive)
            side.Children.Add(this.Modes());
        if (this.focusShown)
            this.AddFocus(side, host);
        else
            this.AddCountdown(side);
        this.Children.Add(side.At(column: 1));
        this.Tick();
    }

    View Modes() => new HorizontalStackLayout
    {
        Spacing = 8,
        Children =
        {
            Ui.Chip(this.l.Countdown, () => this.focus.Show(false), selected: !this.focusShown, tint: Ui.Orange, symbol: "timer"),
            Ui.Chip(this.l.Focus, () => this.focus.Show(true), selected: this.focusShown, tint: Ui.Red, symbol: "lightbulb.fill")
        }
    };

    void AddCountdown(VerticalStackLayout side)
    {
        var presets = new Grid
        {
            ColumnSpacing = 8,
            RowSpacing = 8,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star)],
            RowDefinitions = [new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto)]
        };
        var minutes = new[] { 1, 5, 10, 15, 25, 45 };
        for (var i = 0; i < minutes.Length; i++)
        {
            var m = minutes[i];
            presets.Children.Add(Ui.Chip(this.l.MinutesFormat(m), () => this.countdown.Start(TimeSpan.FromMinutes(m))).At(row: i / 3, column: i % 3));
        }
        side.Children.Add(Ui.Caption(this.l.StartATimer));
        side.Children.Add(presets);
        if (!this.countdown.IsActive)
            return;
        side.Children.Add(new HorizontalStackLayout
        {
            Spacing = 8,
            Children =
            {
                Ui.Chip(this.countdown.IsPaused ? this.l.Resume : this.l.Pause, this.countdown.TogglePause, selected: true, tint: Ui.Orange, symbol: this.countdown.IsPaused ? "play.fill" : "pause.fill"),
                Ui.Chip(this.l.MinutesFormat(1), () => this.countdown.Add(TimeSpan.FromMinutes(1)), symbol: "plus"),
                Ui.Chip(this.l.Cancel, this.countdown.Cancel, tint: Ui.Red, symbol: "xmark")
            }
        });
    }

    void AddFocus(VerticalStackLayout side, ChipTabHost host)
    {
        var f = this.focus;
        if (!f.IsActive)
        {
            var plan = f.Plan;
            side.Children.Add(Ui.Caption(this.l.FocusPlanFormat(Math.Round(plan.Work.TotalMinutes), Math.Round(plan.ShortBreak.TotalMinutes))));
            side.Children.Add(new HorizontalStackLayout
            {
                Spacing = 8,
                Children =
                {
                    Ui.Chip(this.l.StartFocus, f.Start, selected: true, tint: Ui.Red, symbol: "play.fill"),
                    Ui.Chip(this.l.FocusSettings, host.OpenSettings, symbol: "gearshape.fill")
                }
            });
        }
        else
        {
            side.Children.Add(new HorizontalStackLayout
            {
                Spacing = 8,
                Children =
                {
                    Ui.Chip(this.PrimaryText(), f.TogglePause, selected: true, tint: PhaseColour(f.Phase), symbol: f.IsRunning ? "pause.fill" : "play.fill"),
                    Ui.Chip(this.l.Skip, f.Skip, symbol: "forward.fill"),
                    Ui.Chip(this.l.Stop, f.Stop, tint: Ui.Red, symbol: "xmark")
                }
            });
            var (done, every) = f.Cycle;
            side.Children.Add(Ui.Caption(this.l.CycleFormat(done, every)));
        }
        if (f.FocusProblem is { } problem)
            side.Children.Add(Ui.Caption(this.l.FocusProblemFormat(problem), Ui.Orange));
        side.Children.Add(Ui.Caption(this.TodayText()));
    }

    /// <summary>The first button: pause or resume a phase part way, or start the one waiting.</summary>
    string PrimaryText()
    {
        var f = this.focus;
        if (f.IsWaiting)
            return f.Phase == FocusPhase.Work ? this.l.StartWork : this.l.StartBreak;
        return f.IsPaused ? this.l.Resume : this.l.Pause;
    }

    string TodayText()
    {
        var today = this.focus.Today;
        var minutes = Math.Round(today.Minutes);
        return today.Sessions switch
        {
            0 when minutes < 1 => this.l.TodayNone,
            0 => this.l.TodayMinutesFormat(minutes),
            1 => this.l.TodayOneFormat(minutes),
            var n => this.l.TodayManyFormat(n, minutes)
        };
    }

    string PhaseText(FocusPhase phase) => phase switch
    {
        FocusPhase.Work => this.l.PhaseWork,
        FocusPhase.ShortBreak => this.l.PhaseShortBreak,
        _ => this.l.PhaseLongBreak
    };

    /// <summary>Each phase's colour, in the ring, the peek and the plate: work red, a short break green, a long one teal.</summary>
    public static Color PhaseColour(FocusPhase phase) => phase switch
    {
        FocusPhase.Work => Ui.Red,
        FocusPhase.ShortBreak => Ui.Green,
        _ => Ui.Teal
    };

    /// <summary>Each phase's symbol: work a lit bulb, a break a cup.</summary>
    public static string PhaseSymbol(FocusPhase phase) => phase == FocusPhase.Work ? "lightbulb.fill" : "cup.and.saucer.fill";

    public void Tick()
    {
        if (this.focusShown)
            this.TickFocus();
        else
            this.TickCountdown();
        this.ringView.Invalidate();
    }

    void TickCountdown()
    {
        var active = this.countdown.IsActive;
        this.remaining.Text = active ? CountdownService.Format(this.countdown.Remaining) : "0:00";
        this.remaining.TextColor = active ? Ui.Text : Ui.Tertiary;
        this.caption.Text = !active ? this.l.Ready : this.countdown.IsPaused ? this.l.Paused : this.l.OfDurationFormat(CountdownService.Format(this.countdown.Duration));
        this.ring.Value = active ? this.countdown.Fraction : 0;
        this.ring.Fill = this.countdown.IsPaused ? Ui.Secondary : Ui.Orange;
    }

    void TickFocus()
    {
        var f = this.focus;
        if (!f.IsActive)
        {
            this.remaining.Text = CountdownService.Format(f.Plan.Work);
            this.remaining.TextColor = Ui.Tertiary;
            this.caption.Text = this.l.Ready;
            this.ring.Value = 0;
            return;
        }
        this.remaining.Text = CountdownService.Format(f.Remaining);
        this.remaining.TextColor = f.IsRunning ? Ui.Text : Ui.Tertiary;
        this.caption.Text = f.IsWaiting ? this.l.UpNextFormat(this.PhaseText(f.Phase)) : f.IsPaused ? this.l.Paused : this.PhaseText(f.Phase);
        this.ring.Value = f.Fraction;
        this.ring.Fill = f.IsRunning ? PhaseColour(f.Phase) : Ui.Secondary;
    }
}
