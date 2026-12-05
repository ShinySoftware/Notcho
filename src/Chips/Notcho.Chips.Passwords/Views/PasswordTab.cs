using Microsoft.Maui.Controls.Shapes;
using Notcho.Services;

namespace Notcho.Views;

/// <summary>
/// A password generator. Normally: the password on the left, digits and symbols in their own colours so it
/// reads back easily, with how strong it is and buttons to make another or copy it; the options on the
/// right - the length, and each kind of character turned on or off with at least (or exactly) how many it
/// must have. Excluding characters swaps the whole tab for a picker of every character, clicked to leave
/// out or put back - the notch never takes the keyboard, and clicking beats typing a list anyway.
/// </summary>
/// <remarks>
/// Stepping a number redraws in place; anything that changes the controls builds the tab again.
/// </remarks>
sealed class PasswordTab : Grid
{
    const double TabHeight = 5 * 34 + 4 * 6;
    const double RowHeight = 26;
    const double OptionsWidth = 300;
    const double ScreenHeight = 124;
    const int PickerColumns = 26;

    static readonly string Monospace = OperatingSystem.IsWindows() ? "Consolas" : OperatingSystem.IsLinux() ? "Monospace" : "Menlo";

    readonly PasswordService passwords;
    readonly PasswordTabLocalized l;
    readonly Label password;
    readonly Label? strength;
    readonly Border? meter;
    readonly BoxView? meterFill;
    readonly Label? length;
    readonly Shiny.Maui.Controls.Slider? slider;
    readonly Dictionary<PasswordClass, Label> counts = new();
    bool refreshing;

    public PasswordTab(PasswordService passwords, PasswordTabLocalized l)
    {
        this.passwords = passwords;
        this.l = l;
        this.HeightRequest = TabHeight;
        this.password = new Label
        {
            AutomationId = "password",
            FontFamily = Monospace,
            FontSize = 17,
            FontAttributes = FontAttributes.Bold,
            TextColor = Ui.Text,
            LineBreakMode = LineBreakMode.CharacterWrap,
            MaxLines = 5,
            VerticalOptions = LayoutOptions.Center,
            HorizontalTextAlignment = TextAlignment.Center
        };

        if (passwords.Picking)
        {
            this.BuildPicker();
            this.Refresh();
            return;
        }

        this.ColumnSpacing = 14;
        this.ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(OptionsWidth)];

        var screen = Ui.Card(this.password, new Thickness(12, 8));
        screen.HeightRequest = ScreenHeight;

        // How strong: a bar filling as it gets harder to guess, and the bits behind it.
        this.meterFill = new BoxView { CornerRadius = 3, HorizontalOptions = LayoutOptions.Start };
        this.meter = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 3 },
            BackgroundColor = Ui.Separator,
            HeightRequest = 6,
            VerticalOptions = LayoutOptions.Center,
            Content = this.meterFill
        };
        this.meter.SizeChanged += (_, _) => this.RefreshMeter();
        this.strength = Ui.Label("", 11, color: Ui.Secondary);
        var gauge = new Grid
        {
            ColumnSpacing = 8,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children = { this.meter.At(column: 0), this.strength.At(column: 1) }
        };

        var regenerate = Ui.Chip(l.New, () =>
        {
            this.passwords.Regenerate();
            this.Refresh();
        }, symbol: "arrow.clockwise");
        var copy = Ui.Chip(l.Copy, passwords.Copy, selected: true, tint: Ui.Teal, symbol: "doc.on.doc");
        SemanticProperties.SetDescription(regenerate, l.NewHint);
        SemanticProperties.SetDescription(copy, l.CopyHint);
        var buttons = new Grid
        {
            ColumnSpacing = 8,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star)],
            Children = { regenerate.At(column: 0), copy.At(column: 1) }
        };

        this.Children.Add(new VerticalStackLayout { Spacing = 10, Children = { screen, gauge, buttons } }.At(column: 0));

        // The options: the length, a row per kind of character, then look-alikes and the picker.
        var options = new Grid
        {
            RowSpacing = 6,
            ColumnSpacing = 8,
            VerticalOptions = LayoutOptions.Start,
            ColumnDefinitions = [new ColumnDefinition(96), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)]
        };
        for (var r = 0; r < 6; r++)
            options.RowDefinitions.Add(new RowDefinition(RowHeight));

        // With every kind on set to "exactly", the length is their counts added up: shown, not set.
        var fixedLength = passwords.LengthFixed;
        this.slider = Ui.Slider(PasswordService.MinLength, 64, Math.Clamp(passwords.Length, PasswordService.MinLength, 64), 1, Ui.Teal, Ui.Green);
        this.slider.AutomationId = "password-length-slider";
        this.slider.ValueChangedEvent += (_, v) => this.OnSlider(v);
        if (fixedLength)
        {
            this.slider.Opacity = 0.35;
            this.slider.InputTransparent = true;
        }
        this.length = StepperValue();
        options.Children.Add(Ui.Label(l.Length, 12, bold: true).At(row: 0, column: 0));
        options.Children.Add(this.slider.At(row: 0, column: 1));
        options.Children.Add(this.Stepper(this.length, l.LengthName, d => passwords.SetLength(passwords.Length + d), !fixedLength).At(row: 0, column: 2));

        var row = 1;
        foreach (var rule in passwords.Rules)
        {
            var (name, sample) = this.Describe(rule.Class);
            var chip = Ui.Chip(sample, () => passwords.Toggle(rule.Class), selected: rule.Included, tint: Ui.Teal, symbol: rule.Included ? "checkmark" : null);
            SemanticProperties.SetDescription(chip, rule.Included ? l.IncludedFormat(name) : l.LeftOutFormat(name));

            // Every one of its characters left out: it's on, but has nothing to give.
            var exhausted = passwords.IsExhausted(rule.Class);
            var usable = rule.Included && !exhausted;
            View mode = exhausted
                ? Ui.Label(l.AllExcluded, 11, color: Ui.Orange)
                : this.ModeToggle(rule, name, usable);
            mode.HorizontalOptions = LayoutOptions.End;
            mode.VerticalOptions = LayoutOptions.Center;

            var value = StepperValue();
            this.counts[rule.Class] = value;
            options.Children.Add(chip.At(row: row, column: 0));
            options.Children.Add(mode.At(row: row, column: 1));
            options.Children.Add(this.Stepper(value, name, d => passwords.SetCount(rule.Class, passwords.Rules.First(x => x.Class == rule.Class).Count + d), usable).At(row: row, column: 2));
            row++;
        }

        var lookAlikes = Ui.Chip(l.NoLookAlikes,
 passwords.ToggleLookAlikes, selected: passwords.AvoidLookAlikes, tint: Ui.Teal, symbol: passwords.AvoidLookAlikes ? "checkmark" : null);
        SemanticProperties.SetDescription(lookAlikes, passwords.AvoidLookAlikes ? l.LookAlikesOn : l.LookAlikesOff);
        var excludedCount = passwords.Excluded.Length;
        var exclude = Ui.Chip(excludedCount == 0 ? l.Exclude : l.ExcludingFormat(excludedCount), () => passwords.SetPicking(true), selected: excludedCount > 0, tint: Ui.Orange, symbol: "minus.circle");
        SemanticProperties.SetDescription(exclude, excludedCount == 0 ? l.PickToExclude : l.ExcludingChangeFormat(passwords.Excluded));
        options.Children.Add(new HorizontalStackLayout { Spacing = 6, Children = { lookAlikes, exclude } }.At(row: 5, columnSpan: 3));

        this.Children.Add(options.At(column: 1));

        this.Refresh();
    }

    /// <summary>
    /// The picker: every character the generator knows, a row per kind (digits and symbols sharing the
    /// last two), clicked to leave out or put back; and the password as it now comes out, beneath.
    /// </summary>
    void BuildPicker()
    {
        this.RowSpacing = 8;
        this.RowDefinitions = [new RowDefinition(RowHeight), new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star)];

        var excluded = this.passwords.Excluded.Length;
        var title = Ui.Label(excluded == 0 ? this.l.ClickToLeaveOut : this.l.LeavingOutFormat(excluded), 12, bold: true);
        var header = new Grid
        {
            ColumnSpacing = 6,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto)],
            Children = { title.At(column: 0) }
        };
        if (excluded > 0)
            header.Children.Add(Ui.Chip(this.l.PutAllBack, () => this.passwords.SetExcluded(""), symbol: "arrow.counterclockwise").At(column: 1));
        header.Children.Add(Ui.Chip(this.l.Done, () => this.passwords.SetPicking(false), selected: true, tint: Ui.Teal, symbol: "checkmark").At(column: 2));
        this.Children.Add(header.At(row: 0));

        var grid = new Grid { RowSpacing = 4, ColumnSpacing = 3 };
        for (var c = 0; c < PickerColumns; c++)
            grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));

        var characters = Enum.GetValues<PasswordClass>()
            .SelectMany(kind => PasswordService.CharactersIn(kind).Select(ch => (Kind: kind, Char: ch)))
            .ToList();
        var included = this.passwords.Rules.Where(r => r.Included).Select(r => r.Class).ToHashSet();
        for (var i = 0; i < characters.Count; i++)
        {
            if (i % PickerColumns == 0)
                grid.RowDefinitions.Add(new RowDefinition(RowHeight));
            var (kind, ch) = characters[i];
            grid.Children.Add(this.CharacterTile(ch, included.Contains(kind)).At(row: i / PickerColumns, column: i % PickerColumns));
        }
        this.Children.Add(grid.At(row: 1));

        this.password.FontSize = 14;
        this.password.MaxLines = 2;
        this.Children.Add(Ui.Card(this.password, new Thickness(12, 4)).At(row: 2));
    }

    /// <summary>
    /// One character: plain when it's used, orange and struck through when left out, faint when it can't
    /// come up anyway (its kind is off, or it's a look-alike being avoided).
    /// </summary>
    View CharacterTile(char ch, bool kindOn)
    {
        var excluded = this.passwords.IsExcluded(ch);
        var unused = !kindOn || this.passwords.IsLookAlikeAvoided(ch);
        var label = new Label
        {
            Text = ch.ToString(),
            FontFamily = Monospace,
            FontSize = 13,
            FontAttributes = FontAttributes.Bold,
            TextColor = excluded ? Colors.Black : unused ? Ui.Tertiary : Ui.Text,
            TextDecorations = excluded ? TextDecorations.Strikethrough : TextDecorations.None,
            HorizontalTextAlignment = TextAlignment.Center,
            VerticalTextAlignment = TextAlignment.Center
        };
        var tile = new Border
        {
            AutomationId = $"char-{(int)ch}",
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 5 },
            BackgroundColor = excluded ? Ui.Orange : unused ? Colors.Transparent : Ui.Raised,
            Content = label
        }.Pressable(() => this.passwords.ToggleExcluded(ch));
        SemanticProperties.SetDescription(tile, excluded ? this.l.CharExcludedFormat(ch) : this.l.CharUsedFormat(ch));
        return tile;
    }

    /// <summary>"at least" or "exactly", clicked to switch.</summary>
    View ModeToggle(PasswordRule rule, string name, bool usable)
    {
        var label = Ui.Label(rule.Exact ? this.l.Exactly : this.l.AtLeast, 11, bold: rule.Exact, color: rule.Exact ? Ui.Teal : Ui.Secondary).Centered();
        label.VerticalOptions = LayoutOptions.Center;
        var toggle = new Border
        {
            AutomationId = $"mode-{rule.Class}",
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 10 },
            BackgroundColor = rule.Exact ? Ui.Teal.WithAlpha(0.18f) : Ui.Raised,
            HeightRequest = 20,
            Padding = new Thickness(9, 0),
            Content = label
        }.Pressable(() => this.passwords.ToggleExact(rule.Class));
        SemanticProperties.SetDescription(toggle, rule.Exact ? this.l.ExactlyHintFormat(name) : this.l.AtLeastHintFormat(name));
        if (!usable)
        {
            toggle.Opacity = 0.35;
            toggle.InputTransparent = true;
        }
        return toggle;
    }

    (string Name, string Sample) Describe(PasswordClass kind) => kind switch
    {
        PasswordClass.Uppercase => (this.l.Uppercase, "A–Z"),
        PasswordClass.Lowercase => (this.l.Lowercase, "a–z"),
        PasswordClass.Digits => (this.l.Digits, "0–9"),
        _ => (this.l.Symbols, "!@#")
    };

    static Label StepperValue()
    {
        var label = Ui.Label("", 13, bold: true, width: 30).Centered();
        label.VerticalOptions = LayoutOptions.Center;
        return label;
    }

    /// <summary>[−] n [+], dimmed when what it counts can't be changed.</summary>
    View Stepper(Label value, string name, Action<int> step, bool enabled)
    {
        var minus = Ui.SymbolButton("minus", () => this.Step(step, -1), 10, Ui.Text, this.l.FewerFormat(name), Ui.Raised, new Thickness(7));
        var plus = Ui.SymbolButton("plus", () => this.Step(step, 1), 10, Ui.Text, this.l.MoreFormat(name), Ui.Raised, new Thickness(7));
        minus.StrokeShape = new RoundRectangle { CornerRadius = 7 };
        plus.StrokeShape = new RoundRectangle { CornerRadius = 7 };
        var stepper = new HorizontalStackLayout
        {
            Spacing = 2,
            VerticalOptions = LayoutOptions.Center,
            Children = { minus, value, plus }
        };
        if (!enabled)
        {
            stepper.Opacity = 0.35;
            stepper.InputTransparent = true;
        }
        return stepper;
    }

    void Step(Action<int> step, int by)
    {
        step(by);
        this.Refresh();
    }

    void OnSlider(double value)
    {
        if (this.refreshing)
            return;
        this.passwords.SetLength((int)Math.Round(value));
        this.Refresh();
    }

    /// <summary>The password, the numbers and the meter, redrawn in place.</summary>
    void Refresh()
    {
        this.refreshing = true;
        this.password.FormattedText = this.passwords.Password.Length == 0
            ? new FormattedString { Spans = { new Span { Text = this.l.NothingLeft, TextColor = Ui.Secondary, FontSize = 13 } } }
            : Colour(this.passwords.Password, this.password.FontSize);
        if (this.length != null)
            this.length.Text = this.passwords.Length.ToString();
        if (this.slider != null)
            this.slider.Value = Math.Clamp(this.passwords.Length, this.slider.Minimum, this.slider.Maximum);
        foreach (var rule in this.passwords.Rules.Where(r => this.counts.ContainsKey(r.Class)))
            this.counts[rule.Class].Text = rule.Count.ToString();

        if (this.strength != null)
        {
            var (name, _) = this.passwords.Strength;
            this.strength.Text = this.l.StrengthBitsFormat(name, Math.Round(this.passwords.Entropy))
;
        }
        this.RefreshMeter();
        this.refreshing = false;
    }

    void RefreshMeter()
    {
        if (this.meter == null || this.meterFill == null)
            return;
        var (_, level) = this.passwords.Strength;
        this.meterFill.Color = level switch
        {
            < 0.3 => Ui.Red,
            < 0.5 => Ui.Orange,
            < 0.8 => Ui.Yellow,
            _ => Ui.Green
        };
        var width = this.meter.Width;
        this.meterFill.WidthRequest = width > 0 ? width * level : 0;
    }

    /// <summary>Letters white, digits teal, symbols orange: easier to read back, as password managers show them.</summary>
    static FormattedString Colour(string text, double size)
    {
        var formatted = new FormattedString();
        var runs = text.Aggregate(new List<(Color Ink, string Text)>(), (list, c) =>
        {
            var ink = Char.IsAsciiDigit(c) ? Ui.Teal : Char.IsAsciiLetter(c) ? Ui.Text : Ui.Orange;
            if (list.Count > 0 && list[^1].Ink == ink)
                list[^1] = (ink, list[^1].Text + c);
            else
                list.Add((ink, c.ToString()));
            return list;
        });
        foreach (var (ink, run) in runs)
            formatted.Spans.Add(new Span { Text = run, TextColor = ink, FontFamily = Monospace, FontSize = size, FontAttributes = FontAttributes.Bold });
        return formatted;
    }
}
