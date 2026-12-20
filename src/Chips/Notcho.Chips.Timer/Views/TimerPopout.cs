using Notcho.Services;

namespace Notcho.Views;

/// <summary>
/// What drops down from a running countdown on the notch: how long is left, and the buttons for it. Starting another, and
/// focus sessions, are the tab's.
/// </summary>
sealed class TimerPopout : VerticalStackLayout, ILiveView
{
    public const double PopoutWidth = 320;

    readonly CountdownService countdown;
    readonly Label remaining;
    readonly ProgressBar left;

    public TimerPopout(CountdownService countdown, TimerTabLocalized l, Action openTab)
    {
        this.countdown = countdown;
        this.Spacing = 12;
        var colour = countdown.IsPaused ? Ui.Secondary : Ui.Orange;
        this.remaining = Ui.Label("", 28, bold: true);
        this.remaining.TextColor = colour;
        this.left = new ProgressBar { ProgressColor = colour };
        var caption = Ui.Caption(countdown.IsPaused ? l.Paused : l.OfDurationFormat(CountdownService.Format(countdown.Duration)));
        caption.VerticalOptions = LayoutOptions.Center;
        var top = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto)],
            ColumnSpacing = 8
        };
        top.Children.Add(this.remaining.At(column: 0));
        top.Children.Add(caption.At(column: 1));
        top.Children.Add(Ui.SymbolButton("timer", openTab, 14, Ui.Secondary, l.Timer).At(column: 2));
        this.Children.Add(top);
        this.Children.Add(this.left);
        this.Children.Add(new HorizontalStackLayout
        {
            Spacing = 8,
            Children =
            {
                Ui.Chip(countdown.IsPaused ? l.Resume : l.Pause, countdown.TogglePause, selected: true, tint: Ui.Orange, symbol: countdown.IsPaused ? "play.fill" : "pause.fill"),
                Ui.Chip(l.MinutesFormat(1), () => countdown.Add(TimeSpan.FromMinutes(1)), symbol: "plus"),
                Ui.Chip(l.Cancel, countdown.Cancel, tint: Ui.Red, symbol: "xmark")
            }
        });
        this.Tick();
    }

    public void Tick()
    {
        this.remaining.Text = CountdownService.Format(this.countdown.Remaining);
        this.left.Progress = this.countdown.Fraction;
    }
}
