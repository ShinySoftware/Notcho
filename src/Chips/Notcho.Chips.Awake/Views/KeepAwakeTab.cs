using Microsoft.Maui.Controls.Shapes;
using Notcho.Chips;
using Notcho.Pages;
using Notcho.Services;

namespace Notcho.Views;

/// <summary>
/// A ring with a cup in it, the switch for keeping awake until it's stopped: full while on, draining as a
/// timed session runs. Session lengths, more time and stop sit beside it, and its settings under it in the notch's panel;
/// on the desktop, only whether the screen stays on.
/// </summary>
sealed class KeepAwakeTab : Grid, ILiveView
{
    const double RingSize = 124;
    static readonly TimeSpan[] Presets = [TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(30), TimeSpan.FromHours(1), TimeSpan.FromHours(2), TimeSpan.FromHours(4)];
    static readonly TimeSpan More = TimeSpan.FromMinutes(15);

    readonly KeepAwakeService awake;
    readonly KeepAwakeTabLocalized l;
    readonly RingDrawable ring = new() { Fill = Ui.Yellow, Thickness = 8 };
    readonly GraphicsView ringView;
    readonly Label remaining;
    readonly Label caption;

    /// <param name="words">The Settings page's own names for its settings.</param>
    public KeepAwakeTab(KeepAwakeService awake, AwakeSettings settings, IPresentationMode presentation, ChipTabHost host, KeepAwakeTabLocalized l, AwakePageLocalized words)
    {
        this.awake = awake;
        this.l = l;
        this.ColumnSpacing = 16;
        this.RowSpacing = 16;
        this.RowDefinitions = [new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto)];
        this.ColumnDefinitions = [new ColumnDefinition(RingSize), new ColumnDefinition(GridLength.Star)];

        this.ringView = Drawing.View(this.ring, RingSize, RingSize);
        this.remaining = Ui.Label("", 22, bold: true).Centered();
        this.caption = Ui.Caption("").Centered();
        var cup = Ui.Symbol("cup.and.saucer.fill", 22, awake.IsActive ? Ui.Yellow : Ui.Tertiary);
        cup.HorizontalOptions = LayoutOptions.Center;
        var dial = new Border
        {
            AutomationId = "KeepAwakeToggle",
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = RingSize / 2 },
            BackgroundColor = Colors.Transparent,
            WidthRequest = RingSize,
            HeightRequest = RingSize,
            Content = new Grid
            {
                Children =
                {
                    this.ringView,
                    new VerticalStackLayout { Spacing = 2, VerticalOptions = LayoutOptions.Center, Children = { cup, this.remaining, this.caption } }
                }
            }
        }.Pressable(awake.Toggle);
        this.Children.Add(dial.At(column: 0));

        var presets = new Grid
        {
            ColumnSpacing = 8,
            RowSpacing = 8,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star)],
            RowDefinitions = [new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto)]
        };
        presets.Children.Add(Ui.Chip(l.UntilIStop, () => awake.Start(null), selected: awake.IsIndefinite, tint: Ui.Yellow, symbol: "infinity").At(row: 0, column: 0));
        for (var i = 0; i < Presets.Length; i++)
        {
            var length = Presets[i];
            var cell = i + 1;
            presets.Children.Add(Ui.Chip(this.Name(length), () => awake.Start(length), selected: awake.Duration == length && awake.IsActive, tint: Ui.Yellow).At(row: cell / 3, column: cell % 3));
        }

        var options = new HorizontalStackLayout { Spacing = 8 };
        if (awake.IsActive && !awake.IsIndefinite)
            options.Children.Add(Ui.Chip(this.Name(More), () => awake.Add(More), symbol: "plus"));
        if (awake.IsActive)
            options.Children.Add(Ui.Chip(l.Stop, awake.Stop, tint: Ui.Red, symbol: "xmark"));
        // The same profile as the Deck tab's Present card and the deck's key; edited on that card.
        var present = Ui.Chip(presentation.IsOn ? l.Presenting : l.Present, presentation.Toggle, selected: presentation.IsOn, tint: Ui.Orange, symbol: "play.rectangle.fill");
        ToolTipProperties.SetText(present, presentation.IsOn ? l.StopPresenting : presentation.Summary);
        options.Children.Add(present);
        if (!host.InPanel)
            options.Children.Add(Ui.Chip(l.ScreenStaysOn, () => settings.AwakeKeepDisplayOn = !settings.AwakeKeepDisplayOn, selected: settings.AwakeKeepDisplayOn, tint: Ui.Yellow, symbol: "display"));

        var side = new VerticalStackLayout
        {
            Spacing = 12,
            VerticalOptions = LayoutOptions.Center,
            Children = { Ui.Caption(l.KeepAwake), presets, options }
        };
        this.Children.Add(side.At(column: 1));
        if (host.InPanel)
        {
            this.Children.Add(TabSettings.Card(
            [
                TabSettings.Switch(words.KeepScreenOn, "display", Ui.Yellow, settings.AwakeKeepDisplayOn, on => settings.AwakeKeepDisplayOn = on),
                TabSettings.Switch(words.AwakeOnLaunch, "power", Ui.Green, settings.AwakeOnLaunch, on => settings.AwakeOnLaunch = on),
                TabSettings.Switch(words.AwakeCup, "cup.and.saucer.fill", Ui.Yellow, settings.AwakeShowInPeek, on => settings.AwakeShowInPeek = on)
            ]).At(row: 1, columnSpan: 2));
        }

        this.Tick();
    }

    public void Tick()
    {
        var on = this.awake.IsActive;
        this.remaining.Text = !on ? this.l.Off : this.awake.IsIndefinite ? this.l.On : Notcho.Services.Deck.Durations.Format(this.awake.Remaining);
        this.remaining.TextColor = on ? Ui.Text : Ui.Tertiary;
        this.caption.Text = !on ? this.l.ClickToStart
            : this.awake.EndsAt is { } ends ? this.l.UntilFormat(ends.ToString("t")).ToUpper()
            : this.l.UntilYouStop;

        this.ring.Value = this.awake.Fraction;
        this.ringView.Invalidate();
    }

    /// <summary>A session's length the way the presets name it: "15 min", "1 hour", "2 hours".</summary>
    string Name(TimeSpan t)
        => t.TotalHours >= 1
            ? t.TotalHours == 1 ? this.l.OneHour : this.l.HoursFormat(t.TotalHours.ToString("0.#"))
            : this.l.MinutesFormat(t.TotalMinutes.ToString("0"));
}
