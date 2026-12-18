using Microsoft.Maui.Controls.Shapes;
using Notcho.Chips;
using Notcho.Platform;
using Notcho.Services;
using Notcho.Views;
using static Notcho.Chips.SettingsKit;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;
using Slider = Shiny.Maui.Controls.Slider;

namespace Notcho.Pages;

/// <summary>
/// Settings ▸ Live captions: the switch and a preview of how they look, where the words come from, the text, the
/// background, where they sit and on which display, and a shortcut. Every choice acts at once, and the preview follows.
/// </summary>
sealed class CaptionsPage : ChipSettingsPage
{
    /// <summary>The text colours offered: the ones captions are usually shown in, all easy to read.</summary>
    static readonly IReadOnlyList<(string Name, Color Color)> TextSwatches =
    [
        ("White", Colors.White),
        ("Yellow", Color.FromArgb("#FFE135")),
        ("Cyan", Color.FromArgb("#5CE1E6")),
        ("Green", Color.FromArgb("#7CFC7C")),
        ("Black", Colors.Black),
        ("Navy", Color.FromArgb("#0B1F4B"))
    ];

    /// <summary>The background colours offered.</summary>
    static readonly IReadOnlyList<(string Name, Color Color)> BackgroundSwatches =
    [
        ("Black", Colors.Black),
        ("Charcoal", Color.FromArgb("#2B2B2B")),
        ("Navy", Color.FromArgb("#0B1F4B")),
        ("Plum", Color.FromArgb("#3B1F4B")),
        ("White", Colors.White),
        ("Yellow", Color.FromArgb("#FFE135"))
    ];

    readonly CaptionsService captions;
    readonly CaptionsSettings settings;
    readonly CaptionsStart start;
    readonly SpeechSettingsPlace speech;
    readonly CaptionsPageLocalized l;
    CaptionPreview? preview;
    SettingsPageHost? host;
    /// <summary>What the top of the page said when it was last built.</summary>
    string? built;

    public CaptionsPage(CaptionsService captions, CaptionsSettings settings, CaptionsStart start, SpeechSettingsPlace speech, CaptionsPageLocalized l)
    {
        this.captions = captions;
        this.settings = settings;
        this.start = start;
        this.speech = speech;
        this.l = l;
    }

    public override string Id => CaptionsService.PageId;
    public override string Title => this.l.Title;
    public override string Keywords => this.l.Keywords;
    public override string? Description => this.l.Description;
    public override SettingsGroup Group => SettingsGroup.Presenting;
    public override int Order => 30;
    public override string? Symbol => "captions.bubble";
    public override bool IsShown => this.captions.IsSupported;

    public override void Appearing(SettingsPageHost page)
    {
        this.host = page;
        this.captions.Changed += this.OnCaptionsChanged;
        this.settings.Changed += this.OnSettingChanged;
    }

    public override void Disappearing()
    {
        this.captions.Changed -= this.OnCaptionsChanged;
        this.settings.Changed -= this.OnSettingChanged;
        this.host = null;
    }

    /// <summary>
    /// On or off, hearing or waiting: the switch and the line under it are built again, only when what they say has
    /// changed (a retry that fails the same way again leaves the page, and a slider being dragged, alone).
    /// </summary>
    void OnCaptionsChanged(object? sender, EventArgs e)
    {
        if (this.host is not { } page)
            return;
        page.Dispatcher.Dispatch(() =>
        {
            if (this.Shown != this.built)
                page.RebuildPage();
        });
    }

    /// <summary>What the top of the page says: the switch and the status line.</summary>
    string Shown => $"{this.captions.IsOn}|{this.Status()}";

    /// <summary>Any choice made: the preview shows it at once, without building the page again (a slider keeps its drag).</summary>
    void OnSettingChanged(object? sender, string name)
    {
        if (this.host is { } page)
            page.Dispatcher.Dispatch(() => this.preview?.Show(this.settings.Style));
    }

    public override void Build(IList<TableSection> sections, SettingsPageHost page)
    {
        this.built = this.Shown;
        sections.Add(this.ShowSection());
        sections.Add(this.SourceSection(page));
        sections.Add(this.TextSection());
        sections.Add(this.BackgroundSection(page));
        sections.Add(this.PlaceSection());
        if (this.start.CanWatch)
            sections.Add(this.KeySection());
    }

    /// <summary>The switch, what captions are doing now, and the preview.</summary>
    TableSection ShowSection()
    {
        var section = Section(this.l.CaptionsTitle, this.Status());
        section.Cells.Add(Switch(this.l.ShowCaptions, "captions.bubble", Ui.Yellow, this.captions.IsOn, on =>
        {
            if (on)
                _ = this.captions.TurnOnAsync(CaptionsFrom.Person);
            else
                _ = this.captions.TurnOffAsync();
        }));
        this.preview = new CaptionPreview(this.l.PreviewText, CellContentWidth);
        this.preview.Show(this.settings.Style);
        section.Cells.Add(Captioned(this.l.Preview, this.preview));
        return section;
    }

    /// <summary>A line on what captions are doing: off, hearing, or what they're waiting for.</summary>
    string Status()
    {
        if (!this.captions.IsOn)
            return this.l.OffFooter;
        if (this.captions.Problem is { } problem)
            return problem;
        if (this.captions.IsHearing)
            return this.captions.FromPhone ? this.l.HearingPhone : this.l.HearingComputer;
        return this.settings.CaptionsSource == CaptionsSource.Phone ? this.l.WaitingForPhone : this.l.WaitingForMicrophone;
    }

    /// <summary>Where the words come from: this computer's microphone, or a phone on NotchoDeck's Microphone page.</summary>
    TableSection SourceSection(SettingsPageHost page)
    {
        var phone = this.settings.CaptionsSource == CaptionsSource.Phone;
        var section = Section(this.l.SourceTitle, phone ? this.l.PhoneFooter : this.l.ComputerFooter);
        section.Cells.Add(ChoiceCell(this.l.Source, "mic.fill", Ui.Red,
            [(CaptionsSource.Computer, this.l.ThisComputer), (CaptionsSource.Phone, this.l.APhone)],
            this.settings.CaptionsSource, source =>
            {
                this.settings.CaptionsSource = source;
                page.RebuildPage();
            }));
        if (!phone)
            section.Cells.Add(Button(this.l.SpeechSettings, () => page.ShowPage(this.speech.PageId)));
        return section;
    }

    /// <summary>The words: their size, font, weight, colour and how many lines show.</summary>
    TableSection TextSection()
    {
        var section = Section(this.l.TextTitle, null);
        List<Slider> sliders = [];
        section.Cells.Add(SliderCell(this.l.Size, "textformat.size", Ui.Blue, this.settings.CaptionsSize, CaptionsSettings.LargestSize, sliders,
            size => this.settings.CaptionsSize = size, CaptionsSettings.SmallestSize));
        section.Cells.Add(ChoiceCell(this.l.Font, "textformat", Ui.Blue,
            [(CaptionFont.System, this.l.SystemFont), (CaptionFont.Verdana, "Verdana"), (CaptionFont.Georgia, "Georgia"), (CaptionFont.Trebuchet, "Trebuchet")],
            this.settings.CaptionsFont, font => this.settings.CaptionsFont = font));
        section.Cells.Add(Switch(this.l.Bold, "bold", Ui.Blue, this.settings.CaptionsBold, bold => this.settings.CaptionsBold = bold));
        var (colour, _) = ColorCell(this.l.TextColour, Color.FromUint(CaptionsSettings.Argb(this.settings.CaptionsTextColour, 0xFFFFFFFF)),
            picked => this.settings.CaptionsTextColour = picked.ToArgbHex(), this.l.ColourHint, TextSwatches);
        section.Cells.Add(colour);
        section.Cells.Add(ChoiceCell(this.l.Lines, "text.alignleft", Ui.Blue,
            Enumerable.Range(1, CaptionsSettings.MostLines).Select(n => (n, n.ToString())).ToList(),
            this.settings.CaptionsLines, lines => this.settings.CaptionsLines = lines));
        return section;
    }

    /// <summary>Behind the words: a colour and how solid it is, or none (the words get a shadow instead).</summary>
    TableSection BackgroundSection(SettingsPageHost page)
    {
        var section = Section(this.l.BackgroundTitle, this.l.BackgroundFooter);
        section.Cells.Add(Switch(this.l.Background, "circle.lefthalf.filled", Ui.Purple, this.settings.CaptionsBackgroundOn, on =>
        {
            this.settings.CaptionsBackgroundOn = on;
            page.RebuildPage();
        }));
        if (!this.settings.CaptionsBackgroundOn)
            return section;
        var (colour, _) = ColorCell(this.l.BackgroundColour, Color.FromUint(CaptionsSettings.Argb(this.settings.CaptionsBackground, 0xFF000000)),
            picked => this.settings.CaptionsBackground = picked.ToArgbHex(), this.l.ColourHint, BackgroundSwatches);
        section.Cells.Add(colour);
        section.Cells.Add(StepperCell(this.l.Opacity, "circle.lefthalf.filled", Ui.Purple, this.settings.CaptionsBackgroundOpacity, 10, 100, 10, "%",
            opacity => this.settings.CaptionsBackgroundOpacity = opacity));
        return section;
    }

    /// <summary>Where they sit: the row and column, how far in, which display, and coming on with a slide show.</summary>
    TableSection PlaceSection()
    {
        var section = Section(this.l.PlaceTitle, this.l.PlaceFooter);
        var position = this.settings.CaptionsPosition;
        section.Cells.Add(ChoiceCell(this.l.Vertical, "arrow.up.and.down.square", Ui.Green,
            [(0, this.l.Top), (1, this.l.Middle), (2, this.l.Bottom)], CaptionLayout.Row(position),
            row => this.settings.CaptionsPosition = CaptionLayout.At(row, CaptionLayout.Column(this.settings.CaptionsPosition))));
        section.Cells.Add(ChoiceCell(this.l.Horizontal, "arrow.left.and.right.square", Ui.Green,
            [(0, this.l.Left), (1, this.l.Centre), (2, this.l.Right)], CaptionLayout.Column(position),
            column => this.settings.CaptionsPosition = CaptionLayout.At(CaptionLayout.Row(this.settings.CaptionsPosition), column)));
        List<Slider> sliders = [];
        section.Cells.Add(SliderCell(this.l.Margin, "arrow.up.left.and.arrow.down.right", Ui.Green, this.settings.CaptionsMargin, 240, sliders,
            margin => this.settings.CaptionsMargin = margin));

        var displays = this.captions.Displays;
        if (displays.Count > 1)
        {
            List<(string Value, string Text)> choices = [("", this.l.MainDisplay)];
            choices.AddRange(displays.Where(d => !d.IsPrimary).Select(d => (d.Id, d.Name)));
            var picked = this.settings.CaptionsDisplay;
            // A display picked that isn't plugged in now stays a choice, so picking it again isn't needed.
            if (picked.Length > 0 && choices.All(c => c.Value != picked))
                choices.Add((picked, this.l.NotConnected));
            section.Cells.Add(ChoiceCell(this.l.Display, "display", Ui.Blue, choices, picked, id => this.settings.CaptionsDisplay = id));
        }
        section.Cells.Add(Switch(this.l.WithShow, "play.rectangle.fill", Ui.Orange, this.settings.CaptionsWithShow, on => this.settings.CaptionsWithShow = on));
        return section;
    }

    /// <summary>A shortcut from any app, none to start with.</summary>
    TableSection KeySection()
    {
        var section = Section(this.l.KeyTitle, this.l.KeyFooter);
        List<(string Value, string Text)> choices = [("", this.l.NoKey)];
        var mac = OperatingSystem.IsMacOS();
        choices.AddRange(CaptionsSettings.KeyChoices.Select(k => (k, KeyShortcuts.Parse(k) is { } shortcut ? KeyShortcuts.Label(shortcut, mac) : k)));
        var current = this.settings.CaptionsKey;
        section.Cells.Add(ChoiceCell(this.l.Key, "keyboard", Ui.Purple, choices, choices.Any(c => c.Value == current) ? current : "", value => this.settings.CaptionsKey = value));
        return section;
    }
}

/// <summary>
/// A small screen with a line of captions on it, in the style picked and where it would sit: the overlay itself scaled
/// down to the page, as a display about 1440 points wide would show it. Changed in place as choices are made.
/// </summary>
sealed class CaptionPreview : ContentView
{
    /// <summary>The width of the display the preview stands for, in points.</summary>
    const double DisplayWidth = 1440;

    readonly Label words;
    readonly Border box;
    readonly Grid screen;
    readonly double scale;

    public CaptionPreview(string text, double width)
    {
        var shown = Math.Max(240, width);
        this.scale = shown / DisplayWidth;
        this.words = new Label { Text = text, LineBreakMode = LineBreakMode.WordWrap };
        this.box = new Border { StrokeThickness = 0, Content = this.words };
        this.screen = new Grid
        {
            WidthRequest = shown,
            HeightRequest = Math.Round(shown * 9 / 16),
            Children = { this.box }
        };
        this.Content = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 8 },
            Background = new LinearGradientBrush(
                [new GradientStop(Color.FromArgb("#3A6073"), 0), new GradientStop(Color.FromArgb("#16222A"), 1)],
                new Point(0, 0), new Point(1, 1)),
            Content = this.screen,
            HorizontalOptions = LayoutOptions.Start
        };
    }

    /// <summary>Drawn in a style: its font, size, colours and place, all scaled to the preview.</summary>
    public void Show(CaptionStyle style)
    {
        var column = CaptionLayout.Column(style.Position);
        var row = CaptionLayout.Row(style.Position);
        this.words.FontSize = Math.Max(8, style.Size * this.scale);
        this.words.FontFamily = style.FamilyName;
        this.words.FontAttributes = style.Bold ? FontAttributes.Bold : FontAttributes.None;
        this.words.TextColor = Color.FromUint(style.Text);
        this.words.MaxLines = style.MaxLines;
        this.words.HorizontalTextAlignment = column switch { 0 => TextAlignment.Start, 1 => TextAlignment.Center, _ => TextAlignment.End };
        this.words.Shadow = style.HasBackground ? null! : new Shadow { Brush = Colors.Black, Offset = new Point(1, 1), Radius = 3, Opacity = 0.9f };

        var padding = Math.Max(2, style.Padding * this.scale);
        this.box.Padding = new Thickness(padding * 1.4, padding);
        this.box.StrokeShape = new RoundRectangle { CornerRadius = style.CornerRadius * this.scale };
        this.box.BackgroundColor = style.HasBackground ? Color.FromUint(style.Background) : Colors.Transparent;
        this.box.MaximumWidthRequest = this.screen.WidthRequest * CaptionStyle.WidthShare;
        this.box.HorizontalOptions = column switch { 0 => LayoutOptions.Start, 1 => LayoutOptions.Center, _ => LayoutOptions.End };
        this.box.VerticalOptions = row switch { 0 => LayoutOptions.Start, 1 => LayoutOptions.Center, _ => LayoutOptions.End };
        this.screen.Padding = new Thickness(style.Margin * this.scale);
    }
}
