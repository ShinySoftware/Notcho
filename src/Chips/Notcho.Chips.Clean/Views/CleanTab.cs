using Notcho.Chips;
using Notcho.Platform;
using Notcho.Services;
using Notcho.Services.Deck;

namespace Notcho.Views;

/// <summary>
/// The Clean tab: a big button for each mode (the keyboard alone, the screen black too, or everything, the mouse and
/// trackpad as well), each starting a clean at once, and how long it lasts beneath. While one runs, the time it started
/// with and Finish instead. Accessibility, where it's needed and not allowed yet, is said above the hint with a way to
/// allow it.
/// </summary>
/// <remarks>Built again whole when a clean starts or ends, or its length changes.</remarks>
sealed class CleanTab : VerticalStackLayout
{
    readonly CleanService clean;
    readonly ChipTabHost host;
    readonly CleanTabLocalized l;

    public CleanTab(CleanService clean, ChipTabHost host, CleanTabLocalized l)
    {
        this.clean = clean;
        this.host = host;
        this.l = l;
        this.Spacing = 10;

        if (clean.IsRunning)
        {
            this.Children.Add(this.Running());
            this.Children.Add(this.Footer(l.RunningHint));
            return;
        }

        this.Children.Add(this.Modes());
        this.Children.Add(this.Lengths());
        if (!clean.IsTrusted)
            this.Children.Add(this.Warning(l.NeedsAccess, l.Allow, clean.RequestTrust));
        if (clean.StartFailed)
            this.Children.Add(this.Warning(l.CouldNotStart, null, null));
        this.Children.Add(this.Footer(l.Hint));
    }

    /// <summary>The three modes side by side, each a tile that starts a clean.</summary>
    Grid Modes()
    {
        var grid = new Grid { ColumnSpacing = 8 };
        var modes = CleanModes.All;
        for (var i = 0; i < modes.Count; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            grid.Children.Add(this.ModeButton(modes[i]).At(column: i));
        }
        return grid;
    }

    Border ModeButton(CleanMode mode)
    {
        var (name, blurb) = mode switch
        {
            CleanMode.Keyboard => (this.l.Keyboard, this.l.KeyboardBlurb),
            CleanMode.Screen => (this.l.Screen, this.l.ScreenBlurb),
            _ => (this.l.Everything, this.l.EverythingBlurb)
        };
        var title = Ui.Label(name, 13, bold: true, color: Ui.Text).Centered();
        title.MaxLines = 1;
        title.LineBreakMode = LineBreakMode.TailTruncation;
        var detail = Ui.Label(blurb, 10, color: Ui.Secondary).Centered();
        detail.MaxLines = 2;
        detail.LineBreakMode = LineBreakMode.WordWrap;
        var symbol = Ui.Symbol(Symbol(mode), 24, Tint(mode));
        symbol.HorizontalOptions = LayoutOptions.Center;
        var tile = new Border
        {
            AutomationId = $"Clean {mode}",
            StrokeThickness = 0,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 12 },
            BackgroundColor = Ui.Raised,
            Padding = new Thickness(6, 12, 6, 10),
            Content = new VerticalStackLayout { Spacing = 4, Children = { symbol, title, detail } }
        };
        SemanticProperties.SetDescription(tile, name);
        ToolTipProperties.SetText(tile, blurb);
        return tile.Pressable(() =>
        {
            if (!this.clean.IsTrusted)
            {
                this.clean.RequestTrust();
                return;
            }
            // The notch folds away first, so what's being wiped is the screen, not the panel.
            this.host.FoldAway();
            this.clean.Start(mode);
        });
    }

    /// <summary>How long a clean lasts: a chip for each length, the one Settings has picked.</summary>
    View Lengths()
    {
        var current = this.clean.Duration;
        var chips = new HorizontalStackLayout { Spacing = 6, VerticalOptions = LayoutOptions.Center };
        foreach (var length in CleanSession.Durations)
            chips.Children.Add(Ui.Chip(this.Length(length), () => this.clean.Duration = length, length == current, Ui.Blue));
        var caption = Ui.Label(this.l.For, 11, color: Ui.Secondary);
        caption.VerticalOptions = LayoutOptions.Center;
        return new HorizontalStackLayout { Spacing = 10, Children = { caption, chips } };
    }

    string Length(TimeSpan length) => length.TotalSeconds < 60
        ? this.l.SecondsFormat(length.TotalSeconds)
        : this.l.MinutesFormat(length.TotalMinutes);

    /// <summary>A clean running (this tab can be seen in Keyboard mode): what it is, and Finish.</summary>
    View Running()
    {
        var mode = this.clean.Session?.Mode ?? CleanMode.Keyboard;
        var icon = Ui.Symbol(Symbol(mode), 20, Tint(mode));
        icon.VerticalOptions = LayoutOptions.Center;
        var text = Ui.Label(this.l.CleaningFormat(Durations.Format(this.clean.Remaining)), 13, bold: true, color: Ui.Text);
        text.VerticalOptions = LayoutOptions.Center;
        return new Grid
        {
            ColumnSpacing = 10,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children = { icon.At(column: 0), text.At(column: 1), Ui.Chip(this.l.Finish, this.clean.Finish, selected: true, Ui.Blue).At(column: 2) }
        };
    }

    /// <summary>Something that stops a clean starting, with the way to allow it where there is one.</summary>
    View Warning(string text, string? action, Action? tapped)
    {
        var label = Ui.Label(text, 11, color: Ui.Secondary);
        label.LineBreakMode = LineBreakMode.WordWrap;
        label.MaxLines = 3;
        label.VerticalOptions = LayoutOptions.Center;
        var icon = Ui.Symbol("lock.fill", 12, Ui.Orange);
        icon.VerticalOptions = LayoutOptions.Center;
        var grid = new Grid
        {
            ColumnSpacing = 8,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children = { icon.At(column: 0), label.At(column: 1) }
        };
        if (action != null && tapped != null)
            grid.Children.Add(Ui.Chip(action, tapped, selected: true).At(column: 2));
        return grid;
    }

    /// <summary>How to finish, and the way to Settings.</summary>
    View Footer(string text)
    {
        var hint = Ui.Label(text, 11, color: Ui.Secondary);
        hint.LineBreakMode = LineBreakMode.WordWrap;
        hint.MaxLines = 3;
        hint.VerticalOptions = LayoutOptions.Center;
        var gear = Ui.SymbolButton("gearshape.fill", () => this.host.OpenSettings(), 13, Ui.Secondary, this.l.Settings, Ui.Raised, new Thickness(7, 5));
        return new Grid
        {
            ColumnSpacing = 8,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children = { hint.At(column: 0), gear.At(column: 1) }
        };
    }

    public static string Symbol(CleanMode mode) => mode switch
    {
        CleanMode.Keyboard => "keyboard",
        CleanMode.Screen => "display",
        _ => "hand.raised.fill"
    };

    static Color Tint(CleanMode mode) => mode switch
    {
        CleanMode.Keyboard => Ui.Blue,
        CleanMode.Screen => Ui.Teal,
        _ => Ui.Purple
    };
}
