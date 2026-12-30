using Microsoft.Maui.Controls.Shapes;
using Shiny.Maui.Controls;
using Notcho.Deck;
using Notcho.Services.Deck;
using Slider = Shiny.Maui.Controls.Slider;
using Notcho.Services;

namespace Notcho.Views;

/// <summary>How a deck grid behaves: keys run, or keys are arranged.</summary>
enum DeckGridMode
{
    Play,
    Edit
}

/// <summary>
/// One key, drawn from the deck's style (see <see cref="DeckStyle"/>): a square, near-black face with a
/// faint highlight along its top, the icon (or a picture) and a label. Its look changes in place - colours,
/// icon, text - as its state does; nothing is added to it once it's built.
/// </summary>
sealed class DeckKeyView : Border
{
    static readonly Dictionary<string, ImageSource?> Pictures = new();
    /// <summary>Its strings: built by the grid, in the notch and in Settings, with nothing to inject them from.</summary>
    static readonly DeckKeyViewLocalized L = new(Strings.For<DeckKeyView>());

    readonly DeckService deck;
    readonly MotionIconView icon;
    readonly Image picture;
    readonly Label label;
    /// <summary>A live value (a temperature, a city's time), drawn large in place of the icon while the action gives one.</summary>
    readonly Label value;
    readonly Label badge;
    readonly double size;
    string? shownPicture;
    string? message;
    int messageToken;
    bool armed;
    int armToken;

    /// <param name="automationId">
    /// Its automation id when it isn't the key's label (the back key's, the same in every language). Given here because an
    /// automation id can be set only once: setting it again after this constructor threw, and the notch couldn't draw a folder.
    /// </param>
    public DeckKeyView(DeckService deck, DeckKey? key, DeckSlot slot, double size, string? automationId = null)
    {
        this.deck = deck;
        this.Key = key;
        this.Slot = slot;
        this.size = size;
        this.WidthRequest = size;
        this.HeightRequest = size;
        this.StrokeShape = new RoundRectangle { CornerRadius = size * DeckStyle.CornerRatio };
        this.StrokeThickness = 0;
        this.Stroke = Colors.Transparent;
        this.Padding = 0;
        this.AutomationId = automationId ?? key?.Label ?? key?.ActionId ?? $"Slot{slot.Index}";

        this.icon = new MotionIconView
        {
            WidthRequest = size * DeckStyle.IconRatio,
            HeightRequest = size * DeckStyle.IconRatio,
            HorizontalOptions = LayoutOptions.Center,
            InputTransparent = true
        };
        this.picture = new Image
        {
            WidthRequest = size * DeckStyle.IconRatio,
            HeightRequest = size * DeckStyle.IconRatio,
            Aspect = Aspect.AspectFit,
            HorizontalOptions = LayoutOptions.Center,
            InputTransparent = true,
            IsVisible = false
        };
        this.label = new Label
        {
            FontSize = Math.Max(9, size / 72 * DeckStyle.LabelSize),
            FontAttributes = FontAttributes.Bold,
            TextColor = Colors.White,
            HorizontalTextAlignment = TextAlignment.Center,
            LineBreakMode = LineBreakMode.TailTruncation,
            MaxLines = 2,
            HorizontalOptions = LayoutOptions.Center,
            InputTransparent = true
        };
        this.value = new Label
        {
            FontSize = size * DeckStyle.ValueRatio,
            FontAttributes = FontAttributes.Bold,
            TextColor = Colors.White,
            HorizontalTextAlignment = TextAlignment.Center,
            LineBreakMode = LineBreakMode.NoWrap,
            MaxLines = 1,
            HorizontalOptions = LayoutOptions.Center,
            InputTransparent = true,
            IsVisible = false
        };
        this.badge = new Label
        {
            Text = "🔒",
            FontSize = 9,
            HorizontalOptions = LayoutOptions.End,
            VerticalOptions = LayoutOptions.Start,
            Margin = new Thickness(0, 3, 5, 0),
            InputTransparent = true,
            IsVisible = false
        };

        var face = new VerticalStackLayout
        {
            Spacing = 3,
            VerticalOptions = LayoutOptions.Center,
            HorizontalOptions = LayoutOptions.Center,
            Padding = new Thickness(5, 0),
            InputTransparent = true,
            Children = { this.icon, this.picture, this.value, this.label }
        };
        // The highlight along the top edge, so a key reads as a key whatever colour it is.
        var highlight = new BoxView
        {
            HeightRequest = 1,
            VerticalOptions = LayoutOptions.Start,
            Margin = new Thickness(size * DeckStyle.CornerRatio, 0),
            Color = Colors.White.WithAlpha((float)DeckStyle.HighlightOpacity),
            InputTransparent = true
        };
        // An empty slot shows none of it, and never will (a key put there builds the grid again), so it gets no native views:
        // most of a new deck's slots are empty.
        if (key != null)
            this.Content = new Grid { Children = { highlight, face, this.badge } };
        this.Show();
    }

    public DeckKey? Key { get; }

    public DeckSlot Slot { get; }

    /// <summary>Drawn picked (edit mode) or as a drop target.</summary>
    public bool IsSelected
    {
        set
        {
            this.Stroke = value ? Ui.Blue : Colors.Transparent;
            this.StrokeThickness = value ? 2 : 0;
        }
    }

    /// <summary>Draws the key as it is now: its face for the state it's in.</summary>
    /// <summary>
    /// The label's size: the key's own, or smaller until its longest word fits across the key, so a long word
    /// ("Presentation" on a small key) shrinks a little rather than breaking in the middle. Never under a readable size.
    /// </summary>
    double LabelFontSize(string? text)
    {
        var size = Math.Max(9, this.size / 72 * DeckStyle.LabelSize);
        if (String.IsNullOrEmpty(text))
            return size;
        // Inside the face's padding (5 a side), less a margin: the label wraps a little before the text measures full.
        var room = (this.size - 10) * 0.8;
        var widest = text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Max(w => Ui.Platform.TextWidth(w, size, true));
        return widest <= room ? size : Math.Max(6, Math.Floor(size * room / widest * 2) / 2);
    }

    public void Show()
    {
        if (this.Key == null)
        {
            this.BackgroundColor = Color.FromArgb(DeckStyle.EmptyColor);
            this.icon.IsVisible = false;
            this.picture.IsVisible = false;
            this.value.IsVisible = false;
            this.label.IsVisible = false;
            return;
        }

        var face = this.deck.CurrentFace(this.Key);
        var status = this.deck.StatusOf(this.Key);
        this.BackgroundColor = Color.FromArgb(face.BackgroundColor);

        var text = this.message ?? (this.armed ? L.TapAgain : status.LabelOverride ?? face.Label);
        this.label.Text = text;
        this.label.IsVisible = !String.IsNullOrEmpty(text);
        this.label.FontSize = this.LabelFontSize(text);
        var iconSize = this.size * (this.label.IsVisible ? DeckStyle.IconWithLabelRatio : DeckStyle.IconRatio);

        // A live value takes the icon's place; a long one is drawn smaller so it fits across the key.
        this.value.IsVisible = status.Value != null;
        if (status.Value is { } live)
        {
            this.value.Text = live;
            this.value.TextColor = Color.FromArgb(face.IconColor);
            this.value.FontSize = this.size * DeckStyle.ValueSize(live.Length);
            this.icon.IsVisible = false;
            this.picture.IsVisible = false;
        }
        else if (face.Image is { } path && Picture(path) is { } source)
        {
            this.icon.IsVisible = false;
            this.picture.IsVisible = true;
            this.picture.WidthRequest = this.picture.HeightRequest = iconSize;
            if (this.shownPicture != path)
            {
                this.shownPicture = path;
                this.picture.Source = source;
            }
        }
        else
        {
            this.picture.IsVisible = false;
            this.icon.IsVisible = face.Icon != null;
            this.icon.WidthRequest = this.icon.HeightRequest = iconSize;
            if (face.Icon != null && this.icon.Icon != face.Icon)
                this.icon.Icon = face.Icon;
            this.icon.Color = Color.FromArgb(face.IconColor);
        }

        this.badge.IsVisible = !status.Enabled;
        this.Opacity = status.Enabled ? 1 : 0.45;
        if (this.armed)
        {
            this.Stroke = Color.FromArgb(DeckStyle.FailureColor);
            this.StrokeThickness = 2;
        }
    }

    /// <summary>A picture for a key: the image itself, or the file manager's icon for an app or file.</summary>
    static ImageSource? Picture(string path)
    {
        if (Pictures.TryGetValue(path, out var cached))
            return cached;

        ImageSource? source = null;
        var extension = System.IO.Path.GetExtension(path).ToLowerInvariant();
        if (extension is ".png" or ".jpg" or ".jpeg" or ".gif" or ".webp" && File.Exists(path))
            source = ImageSource.FromFile(path);
        else if (Ui.Platform.FileIcon(path, 128) is { } png)
            source = ImageSource.FromStream(() => new MemoryStream(png));
        Pictures[path] = source;
        return source;
    }

    /// <summary>A key marked Confirm runs on a second tap within a few seconds; the first only arms it.</summary>
    public bool Arm()
    {
        if (this.armed)
        {
            this.armed = false;
            this.IsSelected = false;
            return true;
        }

        this.armed = true;
        var token = ++this.armToken;
        this.Show();
        this.Dispatcher.DispatchDelayed(TimeSpan.FromSeconds(3), () =>
        {
            if (token != this.armToken || !this.armed)
                return;
            this.armed = false;
            this.IsSelected = false;
            this.Show();
        });
        return false;
    }

    /// <summary>Shows a word on the key for a moment (why it didn't run).</summary>
    public void Say(string text)
    {
        this.message = text;
        var token = ++this.messageToken;
        this.Show();
        this.Dispatcher.DispatchDelayed(TimeSpan.FromSeconds(2), () =>
        {
            if (token != this.messageToken)
                return;
            this.message = null;
            this.Show();
        });
    }

    /// <summary>The press's outcome, as a brief coloured edge: green it ran, red it didn't.</summary>
    public void Flash(bool ran)
    {
        this.Stroke = Color.FromArgb(ran ? DeckStyle.SuccessColor : DeckStyle.FailureColor);
        this.StrokeThickness = 2;
        this.Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(450), () =>
        {
            this.Stroke = Colors.Transparent;
            this.StrokeThickness = 0;
        });
    }

    public void PlayIcon()
    {
        if (this.icon.IsVisible)
            this.icon.Play();
    }
}

/// <summary>A face on its own, as Settings previews it: no state, nothing to press.</summary>
sealed class DeckFacePreview : Border
{
    public DeckFacePreview(ResolvedFace face, double size, string? labelOverride = null)
    {
        this.WidthRequest = size;
        this.HeightRequest = size;
        this.StrokeShape = new RoundRectangle { CornerRadius = size * DeckStyle.CornerRatio };
        this.StrokeThickness = 0;
        this.BackgroundColor = Color.FromArgb(face.BackgroundColor);
        var text = labelOverride ?? face.Label;
        var iconSize = size * (String.IsNullOrEmpty(text) ? DeckStyle.IconRatio : DeckStyle.IconWithLabelRatio);

        var stack = new VerticalStackLayout { Spacing = 3, VerticalOptions = LayoutOptions.Center, HorizontalOptions = LayoutOptions.Center, Padding = new Thickness(5, 0) };
        if (face.Image is { } picture && IsPicture(picture))
            stack.Children.Add(new Image { Source = ImageSource.FromFile(picture), WidthRequest = iconSize, HeightRequest = iconSize, Aspect = Aspect.AspectFit, HorizontalOptions = LayoutOptions.Center });
        else if (face.Image is { } path && Ui.Platform.FileIcon(path, 128) is { } png)
            stack.Children.Add(new Image { Source = ImageSource.FromStream(() => new MemoryStream(png)), WidthRequest = iconSize, HeightRequest = iconSize, HorizontalOptions = LayoutOptions.Center });
        else if (face.Icon != null)
            stack.Children.Add(new MotionIconView { Icon = face.Icon, Color = Color.FromArgb(face.IconColor), WidthRequest = iconSize, HeightRequest = iconSize, HorizontalOptions = LayoutOptions.Center });
        if (!String.IsNullOrEmpty(text))
        {
            stack.Children.Add(new Label
            {
                Text = text,
                FontSize = Math.Max(9, size / 72 * DeckStyle.LabelSize),
                FontAttributes = FontAttributes.Bold,
                TextColor = Colors.White,
                HorizontalTextAlignment = TextAlignment.Center,
                LineBreakMode = LineBreakMode.TailTruncation,
                MaxLines = 2
            });
        }
        this.Content = stack;
    }

    static bool IsPicture(string path) => System.IO.Path.GetExtension(path).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".gif" or ".webp";
}

/// <summary>
/// A dial tile: icon, label and value along the top, a slider along the bottom. Dragging the slider turns
/// it; tapping the top runs its press. The value follows the computer, except just after a turn here. A relative dial
/// (a jog wheel) has a thumb wheel in place of the slider, turned by dragging across it or scrolling over the tile, a
/// notch at a time.
/// </summary>
sealed class DeckDialView : Border
{
    static readonly TimeSpan EchoWindow = TimeSpan.FromMilliseconds(800);
    static readonly TimeSpan SendEvery = TimeSpan.FromMilliseconds(50);

    readonly DeckService deck;
    readonly MotionIconView icon;
    readonly Label label;
    readonly Label value;
    readonly Slider slider;
    readonly Grid head;
    /// <summary>A relative dial's wheel, and how it's drawn; null for a slider.</summary>
    readonly GraphicsView? wheel;
    readonly DeckWheelDrawable? wheelDrawing;
    /// <summary>A drag across the wheel: a notch every rib that passes the mark.</summary>
    readonly NotchCounter dragNotches = new(1);
    /// <summary>A scroll over the tile: a notch every notch of the mouse wheel, or a trackpad's worth.</summary>
    readonly NotchCounter scrollNotches = new(1);
    double dragFrom;
    /// <summary>Notches turned here and not yet sent.</summary>
    int turned;
    bool syncing;
    DateTime lastLocal = DateTime.MinValue;
    double? pending;
    bool sendScheduled;

    public DeckDialView(DeckService deck, DeckDial? dial, DeckSlot slot, double width, double height)
    {
        this.deck = deck;
        this.Dial = dial;
        this.Slot = slot;
        this.WidthRequest = width;
        this.HeightRequest = height;
        this.StrokeShape = new RoundRectangle { CornerRadius = height * DeckStyle.CornerRatio };
        this.StrokeThickness = 0;
        this.Padding = new Thickness(10, 6, 10, 4);
        this.AutomationId = dial?.Label ?? dial?.ActionId ?? $"Dial{slot.Index}";

        this.icon = new MotionIconView { WidthRequest = 20, HeightRequest = 20, InputTransparent = true, VerticalOptions = LayoutOptions.Center };
        this.label = Ui.Label("", 12, bold: true);
        this.label.InputTransparent = true;
        this.value = Ui.Label("", 11, color: Ui.Secondary);
        this.value.InputTransparent = true;
        this.value.HorizontalTextAlignment = TextAlignment.End;

        this.head = new Grid
        {
            ColumnSpacing = 6,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            BackgroundColor = Colors.Transparent,
            Children = { this.icon.At(column: 0), this.label.At(column: 1), this.value.At(column: 2) }
        };

        var state = dial != null ? deck.DialStateOf(dial) : null;
        var track = Color.FromArgb(dial?.TrackColor ?? DeckStyle.DefaultTrackColor);
        this.slider = Ui.Slider(state?.Minimum ?? 0, state?.Maximum ?? 1, state?.Value ?? state?.Minimum ?? 0, dial != null ? deck.StepOf(dial) : 1, track, track);
        this.slider.ValueChangedEvent += (_, v) =>
        {
            if (!this.syncing)
                this.Turn(v);
        };

        if (dial != null && deck.Catalog.Dial(dial.ActionId) is { IsRelative: true })
        {
            this.wheelDrawing = new DeckWheelDrawable { Mark = track };
            this.wheel = new GraphicsView { Drawable = this.wheelDrawing, HeightRequest = 24, BackgroundColor = Colors.Transparent };
            var pan = new PanGestureRecognizer();
            pan.PanUpdated += (_, e) => this.OnWheelPan(e);
            this.wheel.GestureRecognizers.Add(pan);
            Ui.Platform.TrackScroll(this, notches => this.TurnBy(this.scrollNotches.Add(notches), notches * this.RibWidth));
        }

        View control = this.wheel ?? (View)this.slider;
        this.Content = dial == null
            ? new Grid()
            : new Grid
            {
                RowDefinitions = [new RowDefinition(GridLength.Star), new RowDefinition(GridLength.Auto)],
                RowSpacing = this.wheel != null ? 3 : 0,
                Children = { this.head.At(row: 0), control.At(row: 1) }
            };
        this.Show();
    }

    /// <summary>How far across the wheel one rib (and one notch) is, at the middle, in points.</summary>
    double RibWidth => Math.Max(6, (this.WidthRequest - 20) / 2 * DeckWheelDrawable.RibAngle);

    void OnWheelPan(PanUpdatedEventArgs e)
    {
        switch (e.StatusType)
        {
            case GestureStatus.Started:
                this.dragFrom = 0;
                this.dragNotches.Reset();
                break;
            case GestureStatus.Running:
                // Right is forward, as the page moves under a wheel turned towards you.
                var moved = e.TotalX - this.dragFrom;
                this.dragFrom = e.TotalX;
                this.TurnBy(this.dragNotches.Add(moved / this.RibWidth), moved);
                break;
        }
    }

    /// <summary>The wheel moved by some points: it's drawn turned, and whole notches go to the computer.</summary>
    void TurnBy(int notches, double points)
    {
        if (this.wheel == null || this.wheelDrawing == null || this.Dial == null || !this.wheelDrawing.Enabled)
            return;
        this.wheelDrawing.Angle += points / Math.Max(1, (this.WidthRequest - 20) / 2);
        this.wheel.Invalidate();
        if (notches == 0)
            return;
        this.turned += notches;
        if (this.sendScheduled)
            return;
        this.sendScheduled = true;
        this.Dispatcher.DispatchDelayed(SendEvery, async () =>
        {
            this.sendScheduled = false;
            var send = this.turned;
            this.turned = 0;
            if (send != 0 && this.Dial != null)
                await this.deck.TurnDialAsync(this.Dial.Id, send);
        });
    }

    public DeckDial? Dial { get; }

    public DeckSlot Slot { get; }

    /// <summary>The part a tap presses (the slider takes its own drags).</summary>
    public View Head => this.head;

    public bool IsSelected
    {
        set
        {
            this.Stroke = value ? Ui.Blue : Colors.Transparent;
            this.StrokeThickness = value ? 2 : 0;
        }
    }

    public void Show()
    {
        if (this.Dial == null)
        {
            this.BackgroundColor = Color.FromArgb(DeckStyle.EmptyColor);
            return;
        }

        var face = this.deck.CurrentFace(this.Dial);
        this.BackgroundColor = Color.FromArgb(face.BackgroundColor);
        this.label.Text = face.Label ?? "";
        if (face.Icon != null && this.icon.Icon != face.Icon)
            this.icon.Icon = face.Icon;
        this.icon.Color = Color.FromArgb(face.IconColor);
        this.icon.IsVisible = face.Icon != null;
        this.ShowValue(this.deck.DialStateOf(this.Dial));
    }

    public void ShowValue(DialEvent state)
    {
        this.value.Text = state.Display;
        this.slider.IsEnabled = state.Enabled;
        this.Opacity = state.Enabled ? 1 : 0.5;
        if (this.wheelDrawing != null && this.wheelDrawing.Enabled != state.Enabled)
        {
            this.wheelDrawing.Enabled = state.Enabled;
            this.wheel?.Invalidate();
        }
        if (DateTime.UtcNow - this.lastLocal < EchoWindow)
            return;

        this.syncing = true;
        if (this.slider.Minimum != state.Minimum)
            this.slider.Minimum = state.Minimum;
        if (this.slider.Maximum != state.Maximum)
            this.slider.Maximum = state.Maximum;
        if (state.Value is { } v && Math.Abs(this.slider.Value - v) > 1e-6)
            this.slider.Value = v;
        this.syncing = false;
    }

    /// <summary>Sends the newest value at most every <see cref="SendEvery"/>, the last one always.</summary>
    void Turn(double next)
    {
        this.lastLocal = DateTime.UtcNow;
        this.pending = next;
        if (this.sendScheduled || this.Dial == null)
            return;
        this.sendScheduled = true;
        this.Dispatcher.DispatchDelayed(SendEvery, async () =>
        {
            this.sendScheduled = false;
            if (this.pending is not { } value || this.Dial == null)
                return;
            this.pending = null;
            await this.deck.SetDialAsync(this.Dial.Id, value);
        });
    }

    public void PlayIcon() => this.icon.Play();
}

/// <summary>
/// A folder of the deck as a grid of keys on the black bezel, with its dials underneath. In play mode keys
/// run; in edit mode a tap picks a slot (the owner decides what that means) and a key can be dragged onto
/// another slot. Keys redraw themselves in place as their state changes.
/// </summary>
sealed class DeckGridView : Border, IDisposable
{
    /// <summary>Its strings: built in the notch and in Settings, with nothing to inject them from.</summary>
    static readonly DeckGridViewLocalized L = new(Strings.For<DeckGridView>());
    /// <summary>The deck's own reasons, to tell "off in Settings" from the rest in any language.</summary>
    static readonly DeckServiceLocalized DeckReasons = new(Strings.For<DeckService>());

    readonly DeckService deck;
    readonly DeckFolder folder;
    readonly DeckGridMode mode;
    readonly Action<DeckSlot>? tapped;
    readonly Dictionary<string, DeckKeyView> keyViews = new();
    readonly Dictionary<string, DeckDialView> dialViews = new();
    readonly List<DeckKeyView> slots = [];
    readonly List<DeckDialView> dialSlots = [];
    readonly double keySize;
    readonly int columns;
    // A drag in progress.
    DeckKeyView? dragging;
    DeckSlot? hovered;
    DateTime hoveredSince;
    bool subscribed;
    bool disposed;

    /// <param name="width">The room across, bezel included.</param>
    /// <param name="selected">A slot to draw picked.</param>
    /// <param name="tapped">Edit mode: a slot was tapped.</param>
    public DeckGridView(DeckService deck, DeckFolder folder, double width, DeckGridMode mode, DeckSlot? selected = null, Action<DeckSlot>? tapped = null)
    {
        this.deck = deck;
        this.folder = folder;
        this.mode = mode;
        this.tapped = tapped;
        var layout = deck.Layout;
        var (columns, rows) = DeckGrid.Dimensions(layout.GridSize);
        this.columns = columns;
        const double bezel = 12;
        this.keySize = Math.Floor(Math.Min(DeckStyle.KeySize, (width - 2 * bezel - (columns - 1) * DeckStyle.Gap) / columns));

        this.BackgroundColor = Color.FromArgb(DeckStyle.BezelColor);
        this.StrokeShape = new RoundRectangle { CornerRadius = 18 };
        this.StrokeThickness = 1;
        this.Stroke = Ui.Separator;
        this.Padding = bezel;
        this.HorizontalOptions = LayoutOptions.Center;

        var grid = new Grid { ColumnSpacing = DeckStyle.Gap, RowSpacing = DeckStyle.Gap, HorizontalOptions = LayoutOptions.Center };
        for (var c = 0; c < columns; c++)
            grid.ColumnDefinitions.Add(new ColumnDefinition(this.keySize));
        for (var r = 0; r < rows; r++)
            grid.RowDefinitions.Add(new RowDefinition(this.keySize));

        for (var i = 0; i < folder.Keys.Count; i++)
        {
            var slot = new DeckSlot(folder.Id, i);
            var key = i == 0 && !folder.IsRoot
                ? new DeckKey { Id = $"back.{folder.Id}", ActionId = DeckActionIds.Back, Label = L.Back }
                : folder.Keys[i];
            // The back key's automation id stays the same in every language.
            var back = i == 0 && !folder.IsRoot;
            var view = new DeckKeyView(deck, key, slot, this.keySize, back ? "Back" : null) { IsSelected = selected == slot };

            this.Wire(view);
            this.slots.Add(view);
            if (key != null)
                this.keyViews[key.Id] = view;
            grid.Children.Add(view.At(row: i / columns, column: i % columns));
        }

        var stack = new VerticalStackLayout { Spacing = DeckStyle.Gap, Children = { grid } };
        if (layout.DialCount > 0)
        {
            var gridWidth = columns * this.keySize + (columns - 1) * DeckStyle.Gap;
            var dialWidth = Math.Floor((gridWidth - (layout.DialCount - 1) * DeckStyle.Gap) / layout.DialCount);
            var dials = new HorizontalStackLayout { Spacing = DeckStyle.Gap, HorizontalOptions = LayoutOptions.Center };
            for (var i = 0; i < folder.Dials.Count; i++)
            {
                var slot = new DeckSlot(folder.Id, i, IsDial: true);
                var dial = folder.Dials[i];
                var view = new DeckDialView(deck, dial, slot, dialWidth, Math.Max(56, Math.Min(DeckStyle.DialHeight, this.keySize))) { IsSelected = selected == slot };
                this.WireDial(view);
                this.dialSlots.Add(view);
                if (dial != null)
                    this.dialViews[dial.Id] = view;
                dials.Children.Add(view);
            }
            stack.Children.Add(dials);
        }
        this.Content = stack;

        // Listening only while on screen: a grid that's been swapped out stops, one put back starts again. Just drawn, so
        // there's nothing to catch up with yet.
        this.Subscribe(true, catchUp: false);
        this.Loaded += (_, _) => this.Subscribe(true);
        this.Unloaded += (_, _) => this.Subscribe(false);
    }

    /// <summary>
    /// Starts or stops listening to the deck, for a page that keeps the grid while it's put away and shown again: Loaded and
    /// Unloaded aren't promised on every head. Does nothing once disposed.
    /// </summary>
    public void Listen(bool on) => this.Subscribe(on);

    void Subscribe(bool on, bool catchUp = true)
    {
        if (on == this.subscribed || (on && this.disposed))
            return;
        this.subscribed = on;
        if (on)
        {
            this.deck.KeyChanged += this.OnKeyChanged;
            this.deck.DialChanged += this.OnDialChanged;
            if (!catchUp)
                return;
            // Anything that changed while it was away.
            foreach (var key in this.keyViews.Values)
                key.Show();
            foreach (var dial in this.dialViews.Values)
                dial.Show();
        }
        else
        {
            this.deck.KeyChanged -= this.OnKeyChanged;
            this.deck.DialChanged -= this.OnDialChanged;
        }
    }

    void OnKeyChanged(object? sender, string id)
    {
        if (this.keyViews.TryGetValue(id, out var key))
            key.Show();
        else if (this.dialViews.TryGetValue(id, out var dial))
            dial.Show();
    }

    void OnDialChanged(object? sender, DialEvent e)
    {
        if (this.dialViews.TryGetValue(e.Id, out var dial))
            dial.ShowValue(e);
    }

    void Wire(DeckKeyView view)
    {
        view.GestureRecognizers.Add(new TapGestureRecognizer { Command = new Command(() =>
        {
            Breadcrumbs.Tapped("deck.key", ("action", view.Key?.ActionId), ("editing", this.mode == DeckGridMode.Edit ? "yes" : null));
            this.OnTapped(view);
        }) });
        if (this.mode == DeckGridMode.Edit && view.Key != null && view.Key.ActionId != DeckActionIds.Back)
        {
            var pan = new PanGestureRecognizer();
            pan.PanUpdated += (_, e) => this.OnPan(view, e);
            view.GestureRecognizers.Add(pan);
        }
    }

    void WireDial(DeckDialView view)
    {
        if (this.mode == DeckGridMode.Edit)
            view.GestureRecognizers.Add(new TapGestureRecognizer { Command = new Command(() =>
            {
                Breadcrumbs.Tapped("deck.dial", ("editing", "yes"));
                this.tapped?.Invoke(view.Slot);
            }) });
        else if (view.Dial != null)
            view.Head.GestureRecognizers.Add(new TapGestureRecognizer { Command = new Command(() =>
            {
                Breadcrumbs.Tapped("deck.dial");
                _ = this.PressDialAsync(view);
            }) });
    }

    async void OnTapped(DeckKeyView view)
    {
        if (this.mode == DeckGridMode.Edit)
        {
            this.tapped?.Invoke(view.Slot);
            return;
        }
        if (view.Key is not { } key)
            return;

        switch (key.ActionId)
        {
            case DeckActionIds.Folder:
                this.deck.OpenNotchFolder(key.FolderId);
                return;
            case DeckActionIds.Back:
                this.deck.OpenNotchFolder(this.folder.ParentId);
                return;
        }

        var action = this.deck.Catalog.Action(key.ActionId);
        if (this.deck.WhyNot(action, key) is { } reason)
        {
            view.Say(reason == DeckReasons.ScriptsOff ? L.OffInSettings : L.NotHere);

            return;
        }
        if (key.Confirm && !view.Arm())
            return;

        view.PlayIcon();
        view.Scale = DeckStyle.PressedScale;
        var since = DateTime.UtcNow;
        var result = await this.deck.PressAsync(key.Id);
        var left = TimeSpan.FromMilliseconds(DeckStyle.MinPressedMs) - (DateTime.UtcNow - since);
        if (left > TimeSpan.Zero)
            await Task.Delay(left);
        view.Scale = 1;
        view.Flash(result.Status == Notcho.Services.Deck.PressStatus.Ok);
        if (result.Status != Notcho.Services.Deck.PressStatus.Ok)
            view.Say(L.DidntWork);

    }

    async Task PressDialAsync(DeckDialView view)
    {
        if (view.Dial == null || !this.deck.HasPress(view.Dial))
            return;
        view.PlayIcon();
        view.Scale = 0.97;
        await this.deck.PressAsync(view.Dial.Id);
        await Task.Delay(DeckStyle.MinPressedMs);
        view.Scale = 1;
    }

    // ---------------------------------------------------------------------------------------------
    // Dragging keys (edit mode)
    // ---------------------------------------------------------------------------------------------

    void OnPan(DeckKeyView view, PanUpdatedEventArgs e)
    {
        switch (e.StatusType)
        {
            case GestureStatus.Started:
                this.dragging = view;
                view.ZIndex = 10;
                view.Scale = 1.08;
                view.Shadow = new Shadow { Brush = Colors.Black, Opacity = 0.6f, Radius = 12, Offset = new Point(0, 4) };
                this.hovered = null;
                break;

            case GestureStatus.Running when this.dragging == view:
                view.TranslationX = e.TotalX;
                view.TranslationY = e.TotalY;
                var over = this.SlotAt(view, e.TotalX, e.TotalY);
                if (over != this.hovered)
                {
                    if (this.hovered is { } before)
                        this.slots[before.Index].IsSelected = false;
                    this.hovered = over;
                    this.hoveredSince = DateTime.UtcNow;
                    if (over is { } now && now != view.Slot)
                        this.slots[now.Index].IsSelected = true;
                }
                break;

            case GestureStatus.Completed or GestureStatus.Canceled when this.dragging == view:
                var target = e.StatusType == GestureStatus.Completed ? this.hovered : null;
                var held = DateTime.UtcNow - this.hoveredSince >= TimeSpan.FromMilliseconds(600);
                view.TranslationX = 0;
                view.TranslationY = 0;
                view.Scale = 1;
                view.Shadow = null!;
                view.ZIndex = 0;
                this.dragging = null;
                if (this.hovered is { } last)
                    this.slots[last.Index].IsSelected = false;
                this.hovered = null;
                if (target is { } to && to != view.Slot)
                    this.Drop(view.Slot, to, held);
                break;
        }
    }

    /// <summary>The slot under the middle of a key dragged by (dx, dy).</summary>
    DeckSlot? SlotAt(DeckKeyView view, double dx, double dy)
    {
        var step = this.keySize + DeckStyle.Gap;
        var column = view.Slot.Index % this.columns + (int)Math.Round(dx / step);
        var row = view.Slot.Index / this.columns + (int)Math.Round(dy / step);
        var index = row * this.columns + column;
        if (column < 0 || column >= this.columns || index < 0 || index >= this.slots.Count)
            return null;
        return new DeckSlot(this.folder.Id, index);
    }

    /// <summary>
    /// Moves or swaps; held over a folder key, into that folder; held over the Back key, up a level.
    /// </summary>
    void Drop(DeckSlot from, DeckSlot to, bool held)
    {
        var layout = this.deck.Layout;
        var target = this.slots[to.Index].Key;
        DeckLayout changed;
        if (held && target?.ActionId == DeckActionIds.Folder && target.FolderId is { } folderId)
            changed = DeckLayoutEditor.MoveIntoFolder(layout, from, folderId);
        else if (held && target?.ActionId == DeckActionIds.Back)
            changed = DeckLayoutEditor.MoveUp(layout, from);
        else
            changed = DeckLayoutEditor.Move(layout, from, to);
        if (!ReferenceEquals(changed, layout))
            this.deck.Save(changed);
    }

    public void Dispose()
    {
        if (this.disposed)
            return;
        this.Subscribe(false);
        this.disposed = true;
    }
}
