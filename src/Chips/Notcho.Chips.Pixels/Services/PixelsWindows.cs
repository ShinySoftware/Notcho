using Microsoft.Maui.Controls.Shapes;
using Notcho.Chips;
using Notcho.Platform;
using Notcho.Views;
using Shiny;

namespace Notcho.Services;

/// <summary>
/// Pixel Pals on the desktop, where Settings puts it: a card behind app windows (the widget), a band along the bottom of
/// the main display (the strip), or a card floating over app windows (the panel). All three are desktop widget windows
/// (<see cref="IDesktopWidgetWindows"/>); the panel is then floated. Without that platform service there's only the tab.
/// </summary>
[Singleton]
sealed class PixelsWindows : IChipLifecycle
{
    /// <summary>The widget's and the panel's scene, in its own pixels across.</summary>
    const int CardPixels = 160;
    const double CardPadding = 8;
    const double HeaderHeight = 18;
    const double HeaderGap = 6;
    /// <summary>A new card's distance in from the corner of the work area.</summary>
    const double Inset = 40;
    static readonly TimeSpan KeepPlaceEvery = TimeSpan.FromSeconds(2);

    readonly PixelsSettings settings;
    readonly PixelWorlds worlds;
    readonly IDesktopWidgetWindows? platform;
    readonly IDispatcher dispatcher;
    readonly PixelsWindowsLocalized l;
    readonly IPresentationMode? presentation;
    /// <summary>Presentation mode is on: Pixel Pals is off the desktop until it stops (its tab carries on).</summary>
    bool presenting;
    Window? window;
    PixelSceneView? view;
    PixelPlacement showing;
    IDispatcherTimer? keeper;
    bool ready;
    int tries;

    /// <param name="presentation">Presentation mode, where a chip gives one: Pixel Pals leaves the desktop while it's on.</param>
    public PixelsWindows(PixelsSettings settings, PixelWorlds worlds, IEnumerable<IDesktopWidgetWindows> platforms, IDispatcher dispatcher, Notcho.Services.PixelsWindowsLocalized l, IEnumerable<IPresentationMode> presentation)
    {
        this.presentation = presentation.FirstOrDefault();
        this.settings = settings;
        this.worlds = worlds;
        this.platform = platforms.FirstOrDefault();
        this.dispatcher = dispatcher;
        this.l = l;
    }

    /// <summary>This computer can put Pixel Pals on the desktop.</summary>
    public bool IsSupported => this.platform != null;

    public Task StartAsync(CancellationToken ct)
    {
        if (this.platform == null)
            return Task.CompletedTask;
        this.settings.Changed += (_, key) =>
        {
            if (key is nameof(PixelsSettings.PixelsPlacement) or nameof(PixelsSettings.PixelsTheme) or nameof(PixelsSettings.PixelsSize))
                this.dispatcher.Dispatch(this.Reconcile);
        };
        if (this.presentation != null)
        {
            this.presenting = this.presentation.IsOn;
            this.presentation.Changed += (_, _) => this.dispatcher.Dispatch(() =>
            {
                var on = this.presentation.IsOn;
                if (on == this.presenting)
                    return;
                this.presenting = on;
                this.Reconcile();
            });
        }
        // Chips start before the app has a window of its own; a window opened then never shows.
        this.dispatcher.DispatchDelayed(TimeSpan.FromSeconds(2), this.WhenReady);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken ct)
    {
        this.dispatcher.Dispatch(this.Close);
        return Task.CompletedTask;
    }

    void WhenReady()
    {
        if (Application.Current?.Windows.Count > 0)
        {
            this.ready = true;
            this.Reconcile();
            return;
        }
        if (++this.tries < 60)
            this.dispatcher.DispatchDelayed(TimeSpan.FromSeconds(1), this.WhenReady);
    }

    /// <summary>
    /// Opens the window Settings asks for, in place of any other: a new theme or size is a new window. None in
    /// presentation mode, so nothing of Notcho's is on a shared or projected screen.
    /// </summary>
    void Reconcile()
    {
        if (!this.ready)
            return;
        this.Close();
        var placement = this.settings.PixelsPlacement;
        if (placement != PixelPlacement.Off && !this.presenting && this.platform != null)
            this.Open(placement, this.platform);
    }

    void Open(PixelPlacement placement, IDesktopWidgetWindows platform)
    {
        var scale = PixelsSettings.ScaleOf(this.settings.PixelsSize);
        var area = platform.WorkArea;
        var scene = this.worlds.For("desktop");
        View content;
        View handle;
        Size size;
        if (placement == PixelPlacement.Strip)
        {
            this.view = new PixelSceneView(scene, scale, (int)area.Width);
            // Nothing to drag it by: it stays along the bottom.
            handle = new BoxView { WidthRequest = 1, HeightRequest = 1, Color = Colors.Transparent, HorizontalOptions = LayoutOptions.Start, VerticalOptions = LayoutOptions.Start };
            content = new Grid { Children = { this.view, handle } };
            size = new Size(area.Width, this.view.HeightRequest);
        }
        else
        {
            this.view = new PixelSceneView(scene, scale, CardPixels * scale);
            content = this.Card(this.view, placement, out handle);
            size = new Size(this.view.WidthRequest + CardPadding * 2, CardPadding + HeaderHeight + HeaderGap + this.view.HeightRequest + CardPadding);
        }

        var page = new ContentPage
        {
            BackgroundColor = Colors.Transparent,
            Padding = 0,
            SafeAreaEdges = SafeAreaEdges.None,
            Content = new VerticalStackLayout { SafeAreaEdges = SafeAreaEdges.None, Children = { content } }
        };
        var opened = new Window(page) { Title = "Notcho Pixel Pals", Width = size.Width, Height = size.Height };
        opened.HandlerChanged += (_, _) =>
        {
            if (opened.Handler?.PlatformView == null || opened != this.window)
                return;
            platform.Configure(opened, handle);
            // AppKit keeps the hidden title bar's room above the page: the window is that much taller than its content.
            var full = new Size(size.Width, size.Height + platform.TopInset(opened));
            platform.SetSize(opened, full);
            platform.SetPosition(opened, this.PlaceFor(placement, full, area));
            if (placement == PixelPlacement.Panel)
                platform.Float(opened);
        };
        this.window = opened;
        this.showing = placement;
        Application.Current?.OpenWindow(opened);

        if (placement != PixelPlacement.Strip)
        {
            this.keeper ??= this.dispatcher.CreateTimer();
            this.keeper.Interval = KeepPlaceEvery;
            this.keeper.Tick -= this.KeepPlace;
            this.keeper.Tick += this.KeepPlace;
            this.keeper.Start();
        }
    }

    /// <summary>
    /// The scene on a card of the notch's colour, under a header it's dragged by, with a pin that keeps it over app
    /// windows (the panel) or puts it back behind them (the widget), as every desktop widget's does, and a button to put
    /// it away.
    /// </summary>
    View Card(PixelSceneView scene, PixelPlacement placement, out View handle)
    {
        var title = Ui.Label(this.l.PixelPals, 11, bold: true, color: Ui.Secondary);
        title.VerticalOptions = LayoutOptions.Center;
        var symbol = Ui.Symbol("gamecontroller.fill", 12, Ui.Secondary);
        symbol.VerticalOptions = LayoutOptions.Center;
        // Laid out in columns of its own, the width given: a stack in a star column was never measured on the AppKit head,
        // leaving the title out.
        handle = new Grid
        {
            BackgroundColor = Colors.Transparent,
            ColumnSpacing = 6,
            WidthRequest = scene.WidthRequest - 56,
            HeightRequest = HeaderHeight,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)],
            Children = { symbol.At(column: 0), title.At(column: 1) }
        };
        var onTop = placement == PixelPlacement.Panel;
        var pin = Ui.SymbolButton(onTop ? "pin.fill" : "pin", () => this.settings.PixelsPlacement = onTop ? PixelPlacement.Widget : PixelPlacement.Panel, 9,
            onTop ? Ui.Yellow : Ui.Tertiary, onTop ? this.l.PutBehind : this.l.KeepOnTop, padding: new Thickness(4));
        var close = Ui.SymbolButton("xmark", () => this.settings.PixelsPlacement = PixelPlacement.Off, 9, Ui.Tertiary, this.l.PutAway, padding: new Thickness(4));
        var header = new Grid
        {
            HeightRequest = HeaderHeight,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto)],
            Children = { handle.At(column: 0), pin.At(column: 1), close.At(column: 2) }
        };
        var card = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = OperatingSystem.IsWindows() ? 0 : 14 },
            Padding = new Thickness(CardPadding),
            HorizontalOptions = LayoutOptions.Start,
            VerticalOptions = LayoutOptions.Start,
            Content = new VerticalStackLayout { Spacing = HeaderGap, Children = { header, scene } }
        };
        Ui.Paint(card, Ui.OpenFill);
        return card;
    }

    /// <summary>
    /// Where the window goes: the strip along the bottom of the work area; a card where it was left, or else near the
    /// top right (the widget) or the bottom right (the panel), clear of the desktop's icons and the Dock.
    /// </summary>
    Point PlaceFor(PixelPlacement placement, Size size, Rect area)
    {
        if (placement == PixelPlacement.Strip)
            return new Point(area.X, area.Y + area.Height - size.Height);
        var saved = PixelsSettings.ReadPlace(placement == PixelPlacement.Panel ? this.settings.PixelsPanelAt : this.settings.PixelsWidgetAt);
        if (saved is { } at)
            return at;
        var right = area.X + area.Width - size.Width - Inset;
        return placement == PixelPlacement.Panel
            ? new Point(right, area.Y + area.Height - size.Height - Inset)
            : new Point(right, area.Y + Inset);
    }

    /// <summary>Remembers where a card is, once it's been dragged somewhere new.</summary>
    void KeepPlace(object? sender, EventArgs e)
    {
        if (this.window == null || this.platform?.GetPosition(this.window) is not { } at)
            return;
        var place = PixelsSettings.WritePlace(at);
        if (this.showing == PixelPlacement.Widget && place != this.settings.PixelsWidgetAt)
            this.settings.PixelsWidgetAt = place;
        if (this.showing == PixelPlacement.Panel && place != this.settings.PixelsPanelAt)
            this.settings.PixelsPanelAt = place;
    }

    void Close()
    {
        this.keeper?.Stop();
        if (this.window == null)
            return;
        this.KeepPlace(null, EventArgs.Empty);
        var closing = this.window;
        this.window = null;
        this.view?.Dispose();
        this.view = null;
        Application.Current?.CloseWindow(closing);
    }
}
