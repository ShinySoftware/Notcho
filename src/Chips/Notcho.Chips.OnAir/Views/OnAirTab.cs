using Notcho.Chips;
using Notcho.Services;

namespace Notcho.Views;

/// <summary>
/// The two cards, each with what it says and a press to put it up or away: the lower third, and be right back with its
/// countdown's length; and the camera bubble with its size, where there's one. What they say is written in Settings (the
/// panel can't be typed in everywhere), which a link opens.
/// </summary>
sealed class OnAirTab : VerticalStackLayout
{
    public OnAirTab(OnAirService onAir, OnAirSettings settings, ChipTabHost host, OnAirTabLocalized l)
    {
        this.Spacing = 12;
        var accent = Color.FromArgb(settings.OnAirColour);

        // The lower third.
        var name = Ui.Label(onAir.Name, 15, bold: true);
        name.LineBreakMode = LineBreakMode.TailTruncation;
        var title = Ui.Label(settings.OnAirTitle.Length > 0 ? settings.OnAirTitle : l.NoTitle, 12, color: Ui.Secondary);
        title.LineBreakMode = LineBreakMode.TailTruncation;
        var lowerShown = onAir.LowerThirdShown;
        var lowerThird = Ui.Chip(lowerShown ? l.Hide : l.Show, onAir.ToggleLowerThird, selected: lowerShown, tint: accent, symbol: "rectangle.bottomthird.inset.filled", id: "OnAirLowerThird");
        this.Children.Add(Ui.Card(new VerticalStackLayout
        {
            Spacing = 8,
            Children =
            {
                Ui.Caption(l.LowerThird),
                new Grid
                {
                    ColumnSpacing = 10,
                    ColumnDefinitions = [new ColumnDefinition(4), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
                    Children =
                    {
                        new BoxView { Color = accent, CornerRadius = 2 }.At(column: 0),
                        new VerticalStackLayout { Spacing = 2, VerticalOptions = LayoutOptions.Center, Children = { name, title } }.At(column: 1),
                        lowerThird.At(column: 2)
                    }
                }
            }
        }));

        // Be right back.
        var brbShown = onAir.BrbShown;
        var message = Ui.Label(onAir.BrbMessage, 15, bold: true);
        message.LineBreakMode = LineBreakMode.TailTruncation;
        var brb = Ui.Chip(brbShown ? l.Hide : l.Show, () => onAir.ToggleBrb(null), selected: brbShown, tint: accent, symbol: "cup.and.saucer.fill", id: "OnAirBrb");
        var lengths = new HorizontalStackLayout { Spacing = 6 };
        lengths.Children.Add(Ui.Symbol("timer", 12, Ui.Tertiary).CenteredVertically());
        foreach (var minutes in OnAirSettings.BrbMinuteChoices)
        {
            var text = minutes == 0 ? l.NoCountdown : l.MinutesFormat(minutes);
            lengths.Children.Add(Ui.Chip(text, () => settings.OnAirBrbMinutes = minutes, settings.OnAirBrbMinutes == minutes, accent));
        }
        this.Children.Add(Ui.Card(new VerticalStackLayout
        {
            Spacing = 8,
            Children =
            {
                Ui.Caption(l.BeRightBack),
                new Grid
                {
                    ColumnSpacing = 10,
                    ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
                    Children = { message.CenteredVertically().At(column: 0), brb.At(column: 1) }
                },
                lengths
            }
        }));

        if (onAir.Bubble is { } bubble && host.InPanel)
            this.Children.Add(BubbleCard(bubble, l));

        var edit = Ui.Chip(l.EditWords, host.OpenSettings, symbol: "gearshape").Named("onair.edit");
        edit.HorizontalOptions = LayoutOptions.Start;
        this.Children.Add(edit);
    }

    /// <summary>The camera bubble (the Mirror's): lit while it floats over every app, a press putting it up or away; and its size.</summary>
    static View BubbleCard(ICameraBubble bubble, OnAirTabLocalized l)
    {
        var open = bubble.IsOpen;
        var toggle = Ui.Chip(open ? l.HideBubble : l.ShowBubble, bubble.Toggle, selected: open, tint: Ui.Pink, symbol: "person.crop.circle", id: "OnAirBubble");
        var hint = Ui.Label(l.BubbleHint, 11, color: Ui.Secondary);
        hint.LineBreakMode = LineBreakMode.WordWrap;
        var sizes = new HorizontalStackLayout { Spacing = 6 };
        foreach (var (size, text) in new[] { (CameraBubbleSizes.Small, l.BubbleSmall), (CameraBubbleSizes.Medium, l.BubbleMedium), (CameraBubbleSizes.Large, l.BubbleLarge) })
            sizes.Children.Add(Ui.Chip(text, () => bubble.Size = size, bubble.Size == size, Ui.Pink).Named($"onair.bubble.{size.ToLowerInvariant()}"));
        return Ui.Card(new VerticalStackLayout
        {
            Spacing = 8,
            Children =
            {
                Ui.Caption(l.CameraBubble),
                new Grid
                {
                    ColumnSpacing = 10,
                    ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
                    Children = { hint.CenteredVertically().At(column: 0), toggle.At(column: 1) }
                },
                sizes
            }
        });
    }
}
