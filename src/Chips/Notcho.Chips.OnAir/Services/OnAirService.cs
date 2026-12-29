using Microsoft.Maui.Controls.Shapes;
using Notcho.Chips;
using Notcho.Platform;
using Notcho.Views;

namespace Notcho.Services;

/// <summary>
/// The two cards for a stream or a recording, each a desktop widget window floated over apps (so every head that has those
/// has them, and they're in screen shares): the lower third, a name and a title on a banner low on the main display; and
/// the be-right-back card, filling the main display's work area with a message and a countdown. Shown and put away only by
/// the person (the tab, a Deck key, a quick tool, a shortcut), never by itself; whether one is up is never a setting. They
/// stay up in presentation mode: they're for the people watching.
/// </summary>
/// <remarks>
/// The lower third is another feature's too, through <see cref="ILowerThird"/>: Presentation puts a question from the
/// audience on it, with words of its own for that showing (<see cref="ILowerThird.Show"/>), wrapping to a few lines, while
/// Settings' name and title wait for the next time it's put up from here.
/// </remarks>
public sealed class OnAirService : IChipLifecycle, ILowerThird
{
    public const string LowerThirdKeyOwner = "OnAir.LowerThird";
    public const string BrbKeyOwner = "OnAir.Brb";

    readonly OnAirSettings settings;
    readonly IDesktopWidgetWindows? platform;
    readonly IGlobalKey? keys;
    readonly IDispatcher dispatcher;
    readonly TimeProvider time;
    readonly OnAirServiceLocalized l;
    Window? lowerThird;
    /// <summary>Another feature's words on the lower third while it's up (see <see cref="ILowerThird.Show"/>); null for Settings'.</summary>
    (string Title, string Line)? asked;
    Window? brb;
    Label? countdown;
    IDispatcherTimer? ticker;

    /// <param name="bubbles">The camera bubble (the Mirror's), offered on the tab beside the cards; none without one.</param>
    public OnAirService(OnAirSettings settings, IEnumerable<IDesktopWidgetWindows> platforms, IEnumerable<IGlobalKey> keys, IDispatcher dispatcher, Notcho.Services.OnAirServiceLocalized l, TimeProvider? time = null, IEnumerable<ICameraBubble>? bubbles = null)
    {
        this.Bubble = bubbles?.FirstOrDefault(b => b.IsSupported);
        this.settings = settings;
        this.platform = platforms.FirstOrDefault();
        this.keys = keys.FirstOrDefault();
        this.dispatcher = dispatcher;
        this.l = l;
        this.time = time ?? TimeProvider.System;
    }

    /// <summary>This computer can float the cards over its apps.</summary>
    public bool IsSupported => this.platform != null;

    /// <summary>The head can watch a shortcut in other apps.</summary>
    public bool CanWatchKeys => this.keys is { CanWatchShortcuts: true };

    /// <summary>A shortcut another feature watches, so Settings doesn't offer it to <paramref name="owner"/>.</summary>
    public bool KeyTaken(string shortcut, string owner)
        => this.keys?.Watched.Any(w => w.Key != owner && KeyShortcuts.Normalise(w.Value) == KeyShortcuts.Normalise(shortcut)) == true;

    /// <summary>The camera bubble, for the tab; null where there's none.</summary>
    public ICameraBubble? Bubble { get; }

    public bool LowerThirdShown => this.lowerThird != null;

    public bool BrbShown => this.brb != null;

    /// <summary>When the be-right-back card's countdown ends; null with none, or the card down.</summary>
    public DateTimeOffset? BackAt { get; private set; }

    /// <summary>A card came or went, or what the tab shows of them changed. On the main thread.</summary>
    public event EventHandler? Changed;

    public Task StartAsync(CancellationToken ct)
    {
        // The tab shows the bubble, so it's built again as that comes and goes.
        this.Bubble?.Changed += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
        if (this.platform == null)
            return Task.CompletedTask;
        if (this.keys != null)
            this.keys.Changed += this.OnKey;
        this.settings.Changed += (_, name) => this.dispatcher.Dispatch(() => this.OnSetting(name));
        this.WatchKeys();
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken ct)
    {
        this.keys?.Stop(LowerThirdKeyOwner);
        this.keys?.Stop(BrbKeyOwner);
        this.dispatcher.Dispatch(() =>
        {
            this.HideLowerThird();
            this.HideBrb();
        });
        return Task.CompletedTask;
    }

    void OnSetting(string name)
    {
        if (name is nameof(OnAirSettings.OnAirLowerThirdKey) or nameof(OnAirSettings.OnAirBrbKey))
            this.WatchKeys();
        // What a card shows changed while it's up: it's made again, as it's sized to its words.
        if (name is nameof(OnAirSettings.OnAirName) or nameof(OnAirSettings.OnAirTitle) or nameof(OnAirSettings.OnAirSide) or nameof(OnAirSettings.OnAirColour) && this.LowerThirdShown)
        {
            this.HideLowerThird(quietly: true);
            this.ShowLowerThird(quietly: true);
        }
        if (name is nameof(OnAirSettings.OnAirBrbMessage) or nameof(OnAirSettings.OnAirColour) && this.BrbShown)
        {
            var back = this.BackAt;
            this.HideBrb(quietly: true);
            this.ShowBrb(null, quietly: true, backAt: back);
        }
        // What the tab shows of them.
        if (name is nameof(OnAirSettings.OnAirName) or nameof(OnAirSettings.OnAirTitle) or nameof(OnAirSettings.OnAirColour) or nameof(OnAirSettings.OnAirBrbMessage) or nameof(OnAirSettings.OnAirBrbMinutes))
            this.Changed?.Invoke(this, EventArgs.Empty);
    }

    void WatchKeys()
    {
        if (this.keys is not { CanWatchShortcuts: true } global)
            return;
        Watch(global, LowerThirdKeyOwner, this.settings.OnAirLowerThirdKey);
        Watch(global, BrbKeyOwner, this.settings.OnAirBrbKey);
    }

    static void Watch(IGlobalKey global, string owner, string key)
    {
        if (KeyShortcuts.Normalise(key) is { } shortcut)
            global.Watch(owner, shortcut);
        else
            global.Stop(owner);
    }

    void OnKey(object? sender, GlobalKeyEventArgs e)
    {
        if (e.Event != GlobalKeyEvent.Down)
            return;
        if (e.Owner == LowerThirdKeyOwner)
            this.dispatcher.Dispatch(this.ToggleLowerThird);
        else if (e.Owner == BrbKeyOwner)
            this.dispatcher.Dispatch(() => this.ToggleBrb(null));
    }

    public void ToggleLowerThird()
    {
        if (this.LowerThirdShown)
            this.HideLowerThird();
        else
            this.ShowLowerThird();
    }

    bool ILowerThird.IsAvailable => this.IsSupported;

    bool ILowerThird.IsShowing => this.LowerThirdShown;

    /// <summary>The lower third with another feature's words, in place of what it showed, made again to fit them.</summary>
    void ILowerThird.Show(string title, string line)
    {
        if (this.platform == null)
            return;
        var was = this.LowerThirdShown;
        this.HideLowerThird(quietly: true);
        this.asked = (title, line);
        this.ShowLowerThird(quietly: was);
        // Shown again over what was up: the change is said once, as the card's words changed.
        if (was)
            this.Changed?.Invoke(this, EventArgs.Empty);
    }

    void ILowerThird.Hide() => this.HideLowerThird();

    /// <summary>Shows or hides the be-right-back card; <paramref name="minutes"/> is its countdown, Settings' when null.</summary>
    public void ToggleBrb(int? minutes)
    {
        if (this.BrbShown)
            this.HideBrb();
        else
            this.ShowBrb(minutes);
    }

    /// <summary>The name the lower third shows: Settings', else the card's own word for it, so it never comes up empty.</summary>
    public string Name => this.settings.OnAirName is { Length: > 0 } name ? name : this.l.YourName;

    /// <summary>What the be-right-back card says: Settings', else its own words.</summary>
    public string BrbMessage => this.settings.OnAirBrbMessage is { Length: > 0 } message ? message : this.l.BeRightBack;

    /// <summary>The lower third with Settings' name and title.</summary>
    public void ShowLowerThird() => this.ShowLowerThird(quietly: false, settingsWords: true);

    /// <param name="settingsWords">Settings' words, in place of another feature's that were on it.</param>
    void ShowLowerThird(bool quietly, bool settingsWords = false)
    {
        if (this.lowerThird != null || this.platform is not { } platform)
            return;
        if (settingsWords)
            this.asked = null;
        var area = platform.WorkArea;
        var name = this.asked?.Title ?? this.Name;
        var title = this.asked?.Line ?? this.settings.OnAirTitle;
        var hasTitle = title.Length > 0;
        var nameWidth = Ui.Platform.TextWidth(name, OnAirRules.NameSize, true);
        // Settings' name is a line, cut if it must be; another feature's words (a question) wrap to a few.
        var nameLines = this.asked != null ? OnAirRules.NameLines(nameWidth, area) : 1;
        var size = OnAirRules.LowerThirdSize(
            nameWidth,
            hasTitle ? Ui.Platform.TextWidth(title, OnAirRules.TitleSize, false) : 0,
            hasTitle, area, nameLines);
        var accent = Color.FromArgb(this.settings.OnAirColour);

        var nameLabel = Ui.Label(name, OnAirRules.NameSize, bold: true, color: Colors.White);
        nameLabel.LineBreakMode = nameLines > 1 ? LineBreakMode.WordWrap : LineBreakMode.TailTruncation;
        nameLabel.MaxLines = nameLines;
        var lines = new VerticalStackLayout { Spacing = 0, VerticalOptions = LayoutOptions.Center, Children = { nameLabel } };
        if (hasTitle)
        {
            var titleLabel = Ui.Label(title, OnAirRules.TitleSize, color: Color.FromArgb("#D8D8DE"));
            titleLabel.LineBreakMode = LineBreakMode.TailTruncation;
            titleLabel.MaxLines = 1;
            lines.Children.Add(titleLabel);
        }
        var bar = new BoxView { Color = accent, WidthRequest = OnAirRules.Bar, CornerRadius = OnAirRules.Bar / 2, VerticalOptions = LayoutOptions.Fill };
        // Nothing to drag it by: it sits where Settings puts it.
        var handle = new BoxView { WidthRequest = 1, HeightRequest = 1, Color = Colors.Transparent, HorizontalOptions = LayoutOptions.Start, VerticalOptions = LayoutOptions.Start };
        var banner = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 10 },
            BackgroundColor = Color.FromArgb("#EB16161A"),
            Padding = new Thickness(OnAirRules.PadAcross, OnAirRules.PadDown),
            WidthRequest = size.Width,
            HeightRequest = size.Height,
            Content = new Grid
            {
                ColumnSpacing = OnAirRules.BarGap,
                ColumnDefinitions = [new ColumnDefinition(OnAirRules.Bar), new ColumnDefinition(GridLength.Star)],
                Children = { bar.At(column: 0), lines.At(column: 1), handle }
            }
        };
        this.Open("Notcho Lower Third", banner, handle, size, full => OnAirRules.LowerThirdPlace(full, area, this.settings.OnAirSide), w => this.lowerThird = w);
        if (!quietly)
        {
            Usage.Action("onair.lowerthird.on");
            this.Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    public void HideLowerThird() => this.HideLowerThird(false);

    void HideLowerThird(bool quietly)
    {
        if (this.lowerThird is not { } open)
            return;
        this.lowerThird = null;
        Application.Current?.CloseWindow(open);
        if (quietly)
            return;
        this.asked = null;
        Usage.Action("onair.lowerthird.off");
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    public void ShowBrb(int? minutes) => this.ShowBrb(minutes, false, null);

    void ShowBrb(int? minutes, bool quietly, DateTimeOffset? backAt)
    {
        if (this.brb != null || this.platform is not { } platform)
            return;
        var area = platform.WorkArea;
        var length = minutes ?? this.settings.OnAirBrbMinutes;
        this.BackAt = backAt ?? (length > 0 ? this.time.GetUtcNow().AddMinutes(length) : null);
        var accent = Color.FromArgb(this.settings.OnAirColour);

        var cup = Ui.Symbol("cup.and.saucer.fill", 72, accent);
        cup.HorizontalOptions = LayoutOptions.Center;
        var message = Ui.Label(this.BrbMessage, 60, bold: true, color: Colors.White).Centered();
        message.HorizontalTextAlignment = TextAlignment.Center;
        message.LineBreakMode = LineBreakMode.WordWrap;
        message.MaximumWidthRequest = area.Width * 0.8;
        this.countdown = Ui.Label("", 30, color: Color.FromArgb("#C8C8D0")).Centered();
        this.countdown.IsVisible = this.BackAt != null;
        var handle = new BoxView { WidthRequest = 1, HeightRequest = 1, Color = Colors.Transparent, HorizontalOptions = LayoutOptions.Start, VerticalOptions = LayoutOptions.Start };
        var card = new Grid
        {
            BackgroundColor = Color.FromArgb("#F20E0E12"),
            WidthRequest = area.Width,
            HeightRequest = area.Height,
            Children =
            {
                new VerticalStackLayout
                {
                    Spacing = 22,
                    VerticalOptions = LayoutOptions.Center,
                    HorizontalOptions = LayoutOptions.Center,
                    Children = { cup, message, this.countdown }
                },
                handle
            }
        };
        this.Open("Notcho Be Right Back", card, handle, area.Size, _ => area.Location, w => this.brb = w);
        this.Tick(null, EventArgs.Empty);
        if (this.BackAt != null)
        {
            this.ticker ??= this.dispatcher.CreateTimer();
            this.ticker.Interval = TimeSpan.FromSeconds(1);
            this.ticker.Tick -= this.Tick;
            this.ticker.Tick += this.Tick;
            this.ticker.Start();
        }
        if (!quietly)
        {
            Usage.Action("onair.brb.on", ("countdown", length > 0 ? "yes" : "no"));
            this.Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>The countdown's words, set in place each second; once it's over, the card says they're on their way.</summary>
    void Tick(object? sender, EventArgs e)
    {
        if (this.countdown == null || this.BackAt is not { } back)
            return;
        var left = OnAirRules.Left(back, this.time.GetUtcNow());
        var text = left > TimeSpan.Zero ? this.l.BackInFormat(OnAirRules.Clock(left)) : this.l.BackAnyMoment;
        if (this.countdown.Text != text)
            this.countdown.Text = text;
        if (left == TimeSpan.Zero)
            this.ticker?.Stop();
    }

    public void HideBrb() => this.HideBrb(false);

    void HideBrb(bool quietly)
    {
        if (this.brb is not { } open)
            return;
        this.ticker?.Stop();
        this.brb = null;
        this.countdown = null;
        this.BackAt = null;
        Application.Current?.CloseWindow(open);
        if (quietly)
            return;
        Usage.Action("onair.brb.off");
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// A card in a floated desktop widget window, sized and placed once it has its native window. <paramref name="keep"/>
    /// is told of the window before it opens, as the handler can come while it's opening.
    /// </summary>
    void Open(string title, View content, View handle, Size size, Func<Size, Point> place, Action<Window> keep)
    {
        var platform = this.platform!;
        var page = new ContentPage
        {
            BackgroundColor = Colors.Transparent,
            Padding = 0,
            SafeAreaEdges = SafeAreaEdges.None,
            Content = new VerticalStackLayout { SafeAreaEdges = SafeAreaEdges.None, Children = { content } }
        };
        var opened = new Window(page) { Title = title, Width = size.Width, Height = size.Height };
        opened.HandlerChanged += (_, _) =>
        {
            if (opened.Handler?.PlatformView == null || (opened != this.lowerThird && opened != this.brb))
                return;
            platform.Configure(opened, handle);
            var full = new Size(size.Width, size.Height + platform.TopInset(opened));
            platform.SetSize(opened, full);
            platform.SetPosition(opened, place(full));
            platform.Float(opened);
        };
        keep(opened);
        Application.Current?.OpenWindow(opened);
    }
}
