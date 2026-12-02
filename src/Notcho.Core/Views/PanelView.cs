using Microsoft.Maui.Controls.Shapes;
using Path = Microsoft.Maui.Controls.Shapes.Path;
using Notcho.Services;

namespace Notcho.Views;

public enum NotchTab
{
    Media,
    Deck,
    Weather,
    Sports,
    Stocks,
    News,
    Rss,
    Social,
    Code,
    Tray,
    Stats,
    Processes,
    Capture,
    Mirror,
    Notes,
    Tasks,
    Clipboard,
    Calendar,
    Contacts,
    Timer,
    Awake,
    Calculator,
    Units,
    Converter,
    Passwords,
    Share,
    Prompter,
    /// <summary>Not a tab of its own: the launcher of every tab, opened from the end of the strip. Never kept as the last tab.</summary>
    AllTabs
}

/// <summary>A tab as the strip and Settings show it.</summary>
public sealed record NotchTabInfo(NotchTab Tab, string Symbol, string Name)
{
    /// <summary>Every tab, in strip order. Whether one shows depends on the platform and on Settings.</summary>
    public static readonly IReadOnlyList<NotchTabInfo> All =
    [
        new(NotchTab.Media, "music.note", "Now Playing"),
        new(NotchTab.Deck, "square.grid.2x2.fill", "Deck"),
        new(NotchTab.Weather, "cloud.sun.fill", "Weather"),
        new(NotchTab.Sports, "sportscourt.fill", "Sports"),
        new(NotchTab.Stocks, "chart.line.uptrend.xyaxis", "Stocks"),
        new(NotchTab.News, "newspaper.fill", "News"),
        new(NotchTab.Rss, "dot.radiowaves.up.forward", "RSS"),
        new(NotchTab.Social, "bubble.left.and.bubble.right.fill", "Social"),
        new(NotchTab.Code, "chevron.left.forwardslash.chevron.right", "Code"),
        new(NotchTab.Tray, "tray.and.arrow.down.fill", "File Tray"),
        new(NotchTab.Stats, "cpu", "System"),
        new(NotchTab.Processes, "list.bullet.rectangle", "Processes"),
        new(NotchTab.Capture, "camera.viewfinder", "Capture"),
        new(NotchTab.Mirror, "person.crop.square.fill", "Mirror"),
        new(NotchTab.Notes, "waveform", "Voice Notes"),
        new(NotchTab.Tasks, "checklist", "Tasks"),
        new(NotchTab.Clipboard, "doc.on.clipboard", "Clipboard"),
        new(NotchTab.Calendar, "calendar", "Calendar"),
        new(NotchTab.Contacts, "person.crop.circle", "Contacts"),
        new(NotchTab.Timer, "timer", "Timer"),
        new(NotchTab.Awake, "cup.and.saucer.fill", "Keep Awake"),
        new(NotchTab.Calculator, "plus.forwardslash.minus", "Calculator"),
        new(NotchTab.Units, "ruler", "Units"),
        new(NotchTab.Converter, "arrow.triangle.2.circlepath", "Converter"),
        new(NotchTab.Passwords, "key.fill", "Passwords"),
        new(NotchTab.Share, "folder.badge.person.crop", "Share"),
        new(NotchTab.Prompter, "text.alignleft", "Teleprompter")
    ];

    /// <summary>The launcher's button at the end of the strip.</summary>
    public static readonly NotchTabInfo AllTabs = new(NotchTab.AllTabs, "square.grid.3x3", "All tabs");

    /// <summary>
    /// How All tabs groups them, in its order. A tab missing here (one added later) lands in the last group,
    /// so nothing is ever left out of the launcher.
    /// </summary>
    public static readonly IReadOnlyList<(string Name, IReadOnlyList<NotchTab> Tabs)> Groups =
    [
        ("Now", [NotchTab.Media, NotchTab.Deck, NotchTab.Weather, NotchTab.Calendar, NotchTab.Sports, NotchTab.Timer, NotchTab.Awake]),
        ("Info", [NotchTab.Stocks, NotchTab.News, NotchTab.Rss, NotchTab.Social, NotchTab.Code, NotchTab.Contacts]),
        ("Tools", [NotchTab.Calculator, NotchTab.Units, NotchTab.Converter, NotchTab.Passwords, NotchTab.Prompter]),
        ("Files", [NotchTab.Tray, NotchTab.Share, NotchTab.Clipboard, NotchTab.Notes, NotchTab.Tasks]),
        ("System", [NotchTab.Stats, NotchTab.Processes, NotchTab.Capture, NotchTab.Mirror])
    ];
}

/// <summary>
/// The expanded notch. The collapsed notch stays in the band beside the camera exactly as it was - its
/// size and what it shows - and the panel hangs below it, as wide as it needs. So however wide the panel,
/// what's in the menu bar is no wider than the closed notch: either side of that neck the window is
/// see-through. The tab strip heads the panel (pin and settings close it), the selected tab's body follows,
/// and the <see cref="ControlsBar"/> closes every tab.
/// </summary>
sealed class PanelView : Grid, ILiveView, IDisposable
{
    const double TabSymbol = 16;
    const double TabText = 12;
    const double TabTextGap = 6;
    /// <summary>The selected tab's pill's padding either side.</summary>
    const double SelectedPadding = 8;
    const double MaxTabInset = 6;
    const double MinTabInset = 1;
    /// <summary>Below this, All tabs gives up its name so the favourites keep their room.</summary>
    const double ComfortableTabInset = 4;
    /// <summary>As small as a tab's symbol gets, with every tab on.</summary>
    const double MinTabSymbol = 10;
    /// <summary>A divider's room: a hairline with space either side, before a visiting tab and before All tabs.</summary>
    const double DividerWidth = 13;
    const double CornerRadius = 22;
    /// <summary>The curves the neck's sides flare out on into the panel's top edge.</summary>
    const double FlareRadius = 12;

    readonly Action<NotchTab> select;
    readonly Action<NotchTab> toggleStrip;
    readonly Action togglePin;
    readonly Action openSettings;
    // Concave: black in the corner between the neck's side and the panel's top, cut away by a quarter circle.
    readonly Border leftFlare = Flare($"M {FlareRadius},0 L {FlareRadius},{FlareRadius} L 0,{FlareRadius} A {FlareRadius},{FlareRadius} 0 0 0 {FlareRadius},0 Z", LayoutOptions.Start);
    readonly Border rightFlare = Flare($"M 0,0 A {FlareRadius},{FlareRadius} 0 0 0 {FlareRadius},{FlareRadius} L 0,{FlareRadius} Z", LayoutOptions.End);
    readonly Grid card = new()
    {
        RowDefinitions = [new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto)],
        RowSpacing = 10,
        Padding = new Thickness(Ui.PanelPadding / 2, 8, Ui.PanelPadding / 2, 16)
    };
    readonly Border surface;
    double width;
    View neck;
    View? strip;

    public View Body { get; private set; } = null!;

    public ControlsBar Controls { get; private set; } = null!;

    /// <param name="neck">What the panel hangs from: the collapsed notch, or just the camera.</param>
    /// <param name="toggleStrip">Puts a tab on the strip (a visiting tab's star), or takes it off.</param>
    public PanelView(View neck, Action<NotchTab> select, Action<NotchTab> toggleStrip, Action togglePin, Action openSettings)
    {
        this.neck = neck;
        this.select = select;
        this.toggleStrip = toggleStrip;
        this.togglePin = togglePin;
        this.openSettings = openSettings;
        this.RowDefinitions = [new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto)];
        this.Children.Add(this.leftFlare.At(row: 0));
        this.Children.Add(this.rightFlare.At(row: 0));
        this.Children.Add(this.neck.At(row: 0));

        // The neck runs straight on into the top edge, so the top corners are the closed notch's.
        this.surface = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(PeekView.CornerRadius, PeekView.CornerRadius, CornerRadius, CornerRadius) },
            HorizontalOptions = LayoutOptions.Center,
            Content = this.card
        };
        Ui.Paint(this.surface, Ui.OpenFill);
        this.Children.Add(this.surface.At(row: 1));
    }

    /// <summary>
    /// Shows a tab, in place. Switching tabs swaps only the strip and the body (and the controls, when
    /// given): the notch around them stays, and reshapes to the new size by itself. Rebuilding the whole
    /// notch instead meant a new window page every time, which took a few hundred milliseconds.
    /// </summary>
    /// <param name="tabs">The favourites on the strip, in their order.</param>
    /// <param name="visiting">The open tab, when it isn't a favourite: it joins the end of the strip while it shows.</param>
    /// <param name="width">The panel's width: <see cref="Ui.PanelWidth"/>, unless the tab asks for more.</param>
    /// <param name="controls">New controls, or null to keep the ones showing.</param>
    public void Show(NotchTab selected, IReadOnlyList<NotchTabInfo> tabs, NotchTabInfo? visiting, View body, ControlsBar? controls, double width, bool pinned)
    {
        this.width = width;
        this.surface.WidthRequest = width;
        this.Fit();

        this.Replace(this.strip, this.strip = this.Strip(selected, tabs, visiting, width, pinned), 0);
        this.Replace(this.Body, this.Body = body, 1);
        if (controls != null)
            this.Replace(this.Controls, this.Controls = controls, 2);
    }

    void Replace(View? old, View now, int row)
    {
        if (old != null)
            this.card.Children.Remove(old);
        this.card.Children.Add(now.At(row: row));
    }

    /// <summary>
    /// The strip: the favourites, then a visiting tab (open, but not a favourite) with a star to keep it,
    /// then All tabs; the pin and Settings at the far end.
    /// </summary>
    View Strip(NotchTab selected, IReadOnlyList<NotchTabInfo> tabs, NotchTabInfo? visiting, double width, bool pinned)
    {
        var selectedInfo = tabs.FirstOrDefault(t => t.Tab == selected);
        var allSelected = selected == NotchTab.AllTabs;
        double NameWidth(string text) => Math.Ceiling(Ui.Platform.TextWidth(text, TabText, bold: true)) + TabTextGap;
        // All tabs carries its name while that leaves the favourites full size; when it's tight (a full strip
        // and a visiting tab) it's just its symbol, unless it's the one open.
        var allLabel = NameWidth(NotchTabInfo.AllTabs.Name);

        // Buttons share the room across the panel, less what has a fixed width (the open tab's pill, a
        // visiting tab and its star, All tabs with its name, the dividers): the more there are, the less
        // padding each gets, and only once that's down to a point do the symbols come down. With up to
        // MaxStripTabs favourites they stay full size.
        // The plain buttons: the favourites not open, the pin and Settings (and All tabs, when it's only a symbol).
        var others = Math.Max(1, tabs.Count - (selectedInfo != null ? 1 : 0) + 2);
        var room = width - Ui.PanelPadding;
        var size = TabSymbol;
        var inset = InsetFor(size);
        var labelAll = allSelected || inset >= ComfortableTabInset;
        if (!labelAll)
        {
            allLabel = 0;
            inset = InsetFor(size);
        }
        while (inset < MinTabInset && size > MinTabSymbol)
        {
            size--;
            inset = InsetFor(size);
        }
        inset = Math.Max(inset, 0);

        // The padding each side of a plain button at this symbol size, once the fixed parts have their room.
        double InsetFor(double symbol)
        {
            var pill = 2 * SelectedPadding + Ui.SymbolBox(symbol);
            var fixedWidth = (selectedInfo != null ? pill + NameWidth(selectedInfo.Name) : 0)
                + (visiting != null ? pill + NameWidth(visiting.Name) + Ui.SymbolBox(symbol) + 2 * MinTabInset + DividerWidth : 0)
                + (allLabel > 0 ? pill + allLabel : 0) + (tabs.Count > 0 && visiting == null ? DividerWidth : 0);
            var plain = others + (allLabel > 0 ? 0 : 1);
            return Math.Min(MaxTabInset, Math.Floor(((room - fixedWidth) / plain - Ui.SymbolBox(symbol)) / 2));
        }

        // The pin only changes colour, since it's a switch, not a place. The others are secondary grey, not
        // tertiary: on black, tertiary was too faint to find.
        View Tab(string symbol, Action tapped, bool on, string hint, Color? onColor = null)
            => Ui.SymbolButton(symbol, tapped, size, on ? onColor ?? Ui.Text : Ui.Secondary, hint, padding: new Thickness(inset, 4));

        // A tab with its name beside the symbol.
        // The open one sits on a pill in light blue (outline, symbol and name), so the strip says where you are.
        View Named(NotchTabInfo t, bool on)
        {
            var ink = on ? Ui.Teal : Ui.Secondary;
            var label = Ui.Label(t.Name, TabText, bold: true, color: ink);
            label.VerticalOptions = LayoutOptions.Center;
            var row = new HorizontalStackLayout { Spacing = TabTextGap, Children = { Ui.Symbol(t.Symbol, size, ink), label } };
            var pill = new Border
            {
                AutomationId = t.Name,
                StrokeThickness = on ? 1 : 0,
                Stroke = on ? Ui.Teal.WithAlpha(0.6f) : Colors.Transparent,
                StrokeShape = new RoundRectangle { CornerRadius = 8 },
                BackgroundColor = on ? Ui.Raised : Colors.Transparent,
                Padding = new Thickness(SelectedPadding, 4),
                VerticalOptions = LayoutOptions.Center,
                Content = row
            };
            return pill.Pressable(() => this.select(t.Tab));
        }

        // Light enough to show on any fill: black, a colour or frosted glass.
        View Divider() => new BoxView { Color = Ui.Secondary.WithAlpha(0.45f), WidthRequest = 1, HeightRequest = 18, Margin = new Thickness((DividerWidth - 1) / 2, 0), VerticalOptions = LayoutOptions.Center };

        // No spacing: the favourites, a visiting tab and All tabs all have to fit across.
        var left = new HorizontalStackLayout { Spacing = 0, HorizontalOptions = LayoutOptions.Start, VerticalOptions = LayoutOptions.Center };
        foreach (var t in tabs)
        {
            var tab = t.Tab;
            left.Children.Add(tab == selected ? Named(t, on: true) : Tab(t.Symbol, () => this.select(tab), false, t.Name));
        }

        // Open from All tabs, not a favourite: here while it shows, outlined, with a star to keep it on the strip.
        if (visiting != null)
        {
            left.Children.Add(Divider());
            left.Children.Add(Named(visiting, on: true));
            var keep = visiting.Tab;
            // The strip's full: nothing more goes on until something comes off (Settings, or a star in All tabs).
            var roomForIt = tabs.Count < AppSettings.MaxStripTabs;
            var star = Ui.SymbolButton("star", () => this.toggleStrip(keep), size - 2, Ui.Teal,
                roomForIt ? $"Keep {visiting.Name} on the strip" : "The strip is full: take a tab off to keep this one", padding: new Thickness(MinTabInset, 4));
            if (!roomForIt)
                star.Opacity = 0.35;
            left.Children.Add(star);
        }

        if (tabs.Count > 0 && visiting == null)
            left.Children.Add(Divider());
        left.Children.Add(labelAll
            ? Named(NotchTabInfo.AllTabs, on: allSelected)
            : Tab(NotchTabInfo.AllTabs.Symbol, () => this.select(NotchTab.AllTabs), false, NotchTabInfo.AllTabs.Name));

        var right = new HorizontalStackLayout { Spacing = 0, HorizontalOptions = LayoutOptions.End, VerticalOptions = LayoutOptions.Center };
        right.Children.Add(Tab(pinned ? "pin.fill" : "pin", this.togglePin, pinned, pinned ? "Unpin" : "Keep open", Ui.Orange));
        right.Children.Add(Tab("gearshape.fill", this.openSettings, false, "Settings"));

        var strip = new Grid { ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)] };
        strip.Children.Add(left.At(column: 0));
        strip.Children.Add(right.At(column: 1));
        return strip;
    }

    /// <summary>
    /// The neck, swapped in place when what the closed notch shows has changed. The panel itself isn't
    /// rebuilt: the window is already as wide as the panel, so only the band changes.
    /// </summary>
    public View Neck
    {
        get => this.neck;
        set
        {
            this.Children.Remove(this.neck);
            this.neck = value;
            this.Children.Add(this.neck.At(row: 0));
            this.Fit();
        }
    }

    /// <summary>
    /// Centred on the camera, like the closed notch; the panel is as wide as the wider of it and the body.
    /// The flares sit either side of the neck's black, which a winged neck draws over only part of its width.
    /// </summary>
    void Fit()
    {
        this.neck.HorizontalOptions = LayoutOptions.Center;
        var wings = this.neck is IWinged winged ? winged.Wings : new Wings(0, 0, this.neck.WidthRequest);
        var whole = Math.Max(this.width, wings.Width);
        this.WidthRequest = whole;

        // From the window's edges to the black's, and to the panel's straight top edge (past its corners).
        var side = (whole - wings.Width) / 2;
        var card = (whole - this.width) / 2 + PeekView.CornerRadius;
        var leftRoom = side + wings.LeftInset - card;
        var rightRoom = side + wings.RightInset - card;
        this.leftFlare.IsVisible = leftRoom >= FlareRadius;
        this.leftFlare.Margin = new Thickness(side + wings.LeftInset - FlareRadius, 0, 0, 0);
        this.rightFlare.IsVisible = rightRoom >= FlareRadius;
        this.rightFlare.Margin = new Thickness(0, 0, side + wings.RightInset - FlareRadius, 0);
    }

    /// <summary>A Border cut to the curve rather than a Path, so frosted glass can blur behind it like the rest.</summary>
    static Border Flare(string data, LayoutOptions side)
    {
        var flare = new Border
        {
            StrokeShape = new Path((Geometry)new PathGeometryConverter().ConvertFromInvariantString(data)!),
            StrokeThickness = 0,
            WidthRequest = FlareRadius,
            HeightRequest = FlareRadius,
            HorizontalOptions = side,
            VerticalOptions = LayoutOptions.End,
            InputTransparent = true
        };
        Ui.Paint(flare, Ui.OpenFill.TopOnly());
        return flare;
    }

    public void Tick()
    {
        (this.neck as ILiveView)?.Tick();
        (this.Body as ILiveView)?.Tick();
        this.Controls.Tick();
    }

    public void Dispose() => (this.Body as IDisposable)?.Dispose();
}
