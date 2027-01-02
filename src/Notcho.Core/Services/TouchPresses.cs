using Microsoft.Extensions.Logging;
using Shiny;
using Notcho.Chips;
using Notcho.Platform;
using Notcho.Services.Deck;
using Notcho.Views;

namespace Notcho.Services;

/// <summary>What the slide pill shows: the symbol, its tint, how full (null for none) and the words.</summary>
public sealed record SlideShown(string Symbol, Color Tint, double? Level, string Text);

/// <summary>
/// The trackpad's (and a Magic Mouse's) bindings pressed: edges slid along and corners tapped twice, from the head's
/// <see cref="ITouchSource"/> through <see cref="TouchGestures"/>. An edge is bound to a dial (an absolute one moved by how
/// far the finger slides, a relative one stepped) or to a pair of actions, one each way; a corner to an action, tapped.
/// It reads the pads only while something is bound to them, and never while presenting or while Keyboard and Mouse drives
/// another computer (a slide meant for it mustn't change this one). Core knows no chip: dials and actions are found by id.
/// </summary>
[Singleton(AsSelf = true)]
public sealed class TouchPresses : IChipLifecycle
{
    /// <summary>What an edge binding's <c>slide</c> parameter says it moves: a dial, or the action for one way.</summary>
    public const string SlideParameter = "slide";
    public const string SlideDial = "dial";
    public const string SlideMore = "more";
    public const string SlideLess = "less";

    /// <summary>How long the pill stays after the finger lifts.</summary>
    public static readonly TimeSpan PillLinger = TimeSpan.FromMilliseconds(500);

    readonly ITouchSource? source;
    readonly Presses presses;
    readonly AppSettings settings;
    readonly IChipHost chips;
    readonly IDispatcher dispatcher;
    readonly IPresentationMode? presentation;
    readonly IReadOnlyList<IInputCapture> captures;
    readonly ILogger logger;
    readonly TouchGestures gestures = new();
    readonly object gate = new();
    IDisposable? watching;
    TouchFeel trackpad = TouchFeel.Nothing, mouse = TouchFeel.Nothing;
    Slide? slide;
    bool started;

    public TouchPresses(IEnumerable<ITouchSource> sources, Presses presses, AppSettings settings, IChipHost chips, IDispatcher dispatcher,
        IEnumerable<IPresentationMode> presentation, IEnumerable<IInputCapture> captures, ILogger<TouchPresses> logger)
    {
        this.source = sources.FirstOrDefault(s => s.IsSupported);
        this.presses = presses;
        this.settings = settings;
        this.chips = chips;
        this.dispatcher = dispatcher;
        this.presentation = presentation.FirstOrDefault();
        this.captures = captures.ToList();
        this.logger = logger;
        presses.Changed += (_, _) => this.Follow();
        settings.Changed += (_, name) =>
        {
            if (name.StartsWith("Touch", StringComparison.Ordinal))
                this.Follow();
        };
    }

    /// <summary>This head reads a trackpad.</summary>
    public bool IsSupported => this.source != null;

    /// <summary>A Magic Mouse's back can be read here.</summary>
    public bool ReadsMagicMouse => this.source?.ReadsMagicMouse == true;

    /// <summary>A tap clicks here, so corners aren't offered (a corner's taps would click too).</summary>
    public bool TapsClick => this.source?.TapsClick != false;

    /// <summary>A slide or a corner wants the pill shown; raised on the main thread.</summary>
    public event EventHandler<SlideShown>? Shown;

    /// <summary>The pill's slide ended: it goes after <see cref="PillLinger"/>.</summary>
    public event EventHandler? Ended;

    public Task StartAsync(CancellationToken ct)
    {
        this.started = true;
        this.Follow();
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken ct)
    {
        this.started = false;
        this.Follow();
        return Task.CompletedTask;
    }

    /// <summary>A binding's trigger for a pad of this kind, an edge or a corner.</summary>
    public static string TriggerOf(TouchPadKind kind, bool corner)
        => kind == TouchPadKind.MagicMouse ? corner ? PressTriggers.MouseCorner : PressTriggers.MouseEdge : corner ? PressTriggers.Corner : PressTriggers.Edge;

    /// <summary>An edge's or a corner's place as a binding stores it: <c>left</c>, <c>top-right</c>.</summary>
    public static string PlaceOf(TouchEdge edge) => edge.ToString().ToLowerInvariant();

    public static string PlaceOf(TouchCorner corner) => corner switch
    {
        TouchCorner.TopLeft => "top-left",
        TouchCorner.TopRight => "top-right",
        TouchCorner.BottomLeft => "bottom-left",
        _ => "bottom-right"
    };

    /// <summary>
    /// What the pads are read for, from the bindings that are on: the edges and corners bound on each kind of pad. Corners
    /// only while a tap doesn't click (a Magic Mouse's back never taps a click), a Magic Mouse only while Settings says so.
    /// </summary>
    public static (TouchFeel Trackpad, TouchFeel Mouse) FeelOf(IEnumerable<PressBinding> bindings, AppSettings settings, bool tapsClick)
    {
        var on = bindings.Where(b => b.On && PressTriggers.IsGesture(b.Trigger)).ToList();
        TouchFeel Of(string edge, string corner, bool allowed) => !allowed ? TouchFeel.Nothing : new TouchFeel(
            Enum.GetValues<TouchEdge>().Where(e => on.Any(b => b.Trigger == edge && b.Place == PlaceOf(e))).ToList(),
            tapsClick && corner == PressTriggers.Corner ? [] : Enum.GetValues<TouchCorner>().Where(c => on.Any(b => b.Trigger == corner && b.Place == PlaceOf(c))).ToList(),
            Enum.TryParse<EdgePart>(settings.TouchLeftPart, out var left) ? left : EdgePart.Anywhere,
            Enum.TryParse<EdgePart>(settings.TouchRightPart, out var right) ? right : EdgePart.Anywhere,
            settings.TouchGated);
        return (Of(PressTriggers.Edge, PressTriggers.Corner, true), Of(PressTriggers.MouseEdge, PressTriggers.MouseCorner, settings.TouchMagicMouse));
    }

    /// <summary>Reads the pads while something's bound to them, and stops when nothing is.</summary>
    public void Follow()
    {
        if (this.source == null)
            return;
        var (trackpad, mouse) = FeelOf(this.presses.All, this.settings, this.source.TapsClick);
        var wanted = this.started && (HasAny(trackpad) || HasAny(mouse));
        lock (this.gate)
        {
            this.trackpad = trackpad;
            this.mouse = mouse;
            if (wanted && this.watching == null)
                this.watching = this.source.Watch(this.OnFrame);
            if (wanted || this.watching == null)
                return;
            this.watching.Dispose();
            this.watching = null;
            this.gestures.Reset();
        }
        this.EndSlide(cancelled: true);
    }

    static bool HasAny(TouchFeel feel) => feel.Edges.Count > 0 || feel.Corners.Count > 0;

    bool Paused => this.presentation?.IsOn == true || this.captures.Any(c => c.IsCapturing);

    /// <summary>A pad's frame, on the head's thread: read here, acted on on the main thread.</summary>
    void OnFrame(TouchFrame frame)
    {
        IReadOnlyList<TouchGesture> said;
        var modifiers = this.source!.Modifiers;
        lock (this.gate)
        {
            if (this.Paused)
            {
                said = this.gestures.Reset();
            }
            else
            {
                var feel = frame.Kind == TouchPadKind.MagicMouse ? this.mouse : this.trackpad;
                said = this.gestures.Feed(frame, feel with { GateHeld = modifiers.HasFlag(TouchModifiers.Gate) });
            }
        }
        if (said.Count > 0)
            this.dispatcher.Dispatch(() => this.Act(said, modifiers.HasFlag(TouchModifiers.Fine)));
    }

    void Act(IReadOnlyList<TouchGesture> said, bool fine)
    {
        foreach (var gesture in said)
        {
            try
            {
                this.Act(gesture, fine);
            }
            catch (Exception ex)
            {
                this.logger.LogWarning(ex, "A trackpad gesture failed");
            }
        }
    }

    void Act(TouchGesture gesture, bool fine)
    {
        switch (gesture)
        {
            case SlideBegan began:
                this.BeginSlide(began);
                break;
            case Slid slid when this.slide is { } going && going.Edge == slid.Edge:
                this.Move(going, slid.By, fine);
                break;
            case SlideEnded ended when this.slide?.Edge == ended.Edge:
                this.EndSlide(ended.Cancelled);
                break;
            case CornerTapped tapped:
                this.Tap(tapped);
                break;
        }
    }

    IEnumerable<PressBinding> BoundTo(string trigger, string place) => this.presses.All.Where(b => b.On && b.Trigger == trigger && b.Place == place);

    void BeginSlide(SlideBegan began)
    {
        var bound = this.BoundTo(TriggerOf(began.Kind, corner: false), PlaceOf(began.Edge)).ToList();
        var dial = bound.FirstOrDefault(b => b.Parameter(SlideParameter) == SlideDial) is { } d ? this.Dial(d.ActionId) : null;
        var more = bound.FirstOrDefault(b => b.Parameter(SlideParameter) == SlideMore) is { } m ? (m, this.presses.Find(m.ActionId)) : default;
        var less = bound.FirstOrDefault(b => b.Parameter(SlideParameter) == SlideLess) is { } l ? (l, this.presses.Find(l.ActionId)) : default;
        if (dial is { IsAvailable: false })
            dial = null;
        if (dial == null && more.Item2 == null && less.Item2 == null)
            return;

        var value = dial is { IsRelative: false } ? dial.Value() : null;
        var edgeSlide = value is { } v ? new EdgeSlide(v, dial!.Minimum(), dial.Maximum()) : new EdgeSlide();
        this.slide = new Slide(began.Edge, dial, more.Item1, more.Item2, less.Item1, less.Item2, edgeSlide);
        Usage.Action("deck/" + (dial?.Id ?? more.Item2?.Id ?? less.Item2!.Id), ("from", began.Kind == TouchPadKind.MagicMouse ? "mouse" : "trackpad"));
        // A trackpad's finger moves the pointer, a Magic Mouse's scrolls: whichever it is waits for the slide to end.
        if (began.Kind == TouchPadKind.MagicMouse)
            this.source?.HoldScroll(true);
        else if (this.settings.TouchHoldsPointer)
            this.source?.HoldPointer(true);
        this.ShowPill(this.slide);
    }

    void Move(Slide going, double by, bool fine)
    {
        var steps = going.Along.Move(by, fine);
        if (going.Dial is { } dial)
        {
            if (!going.Along.IsValue && steps != 0 && dial.Turn is { } turn)
                _ = turn(steps * (int)Math.Max(1, dial.DefaultStep));
            if (going.Along.IsValue)
                going.Set(going.Along.Value);
        }
        else
        {
            var (binding, action) = steps > 0 ? (going.MoreBinding, going.More) : (going.LessBinding, going.Less);
            for (var i = 0; i < Math.Abs(steps) && action is { IsAvailable: true }; i++)
                _ = action.Run(binding!.Key, CancellationToken.None);
        }
        this.ShowPill(going);
    }

    void EndSlide(bool cancelled)
    {
        if (this.slide == null)
            return;
        this.slide = null;
        this.source?.HoldPointer(false);
        this.source?.HoldScroll(false);
        this.Ended?.Invoke(this, EventArgs.Empty);
    }

    void Tap(CornerTapped tapped)
    {
        var binding = this.BoundTo(TriggerOf(tapped.Kind, corner: true), PlaceOf(tapped.Corner)).FirstOrDefault();
        if (binding == null || this.presses.Find(binding.ActionId) is not { IsAvailable: true } action)
            return;
        Usage.Action("deck/" + action.Id, ("from", tapped.Kind == TouchPadKind.MagicMouse ? "mouse" : "trackpad"));
        // A tap, whatever the action's style: its down and up through its own press, as a key's quick press is.
        var press = new DeckPress(action, binding.Key, logger: this.logger);
        _ = press.DownAsync().ContinueWith(_ => this.dispatcher.Dispatch(() => _ = press.UpAsync()), TaskScheduler.Default);
        var look = QuickToolsService.Look(binding, action);
        this.Shown?.Invoke(this, new SlideShown(look.Symbol ?? "square.grid.3x3", look.Tint, null, Presses.DescriptionOf(action, binding)));
        this.Ended?.Invoke(this, EventArgs.Empty);
    }

    void ShowPill(Slide going)
    {
        if (going.Dial is { } dial)
        {
            var level = going.Along.IsValue ? (going.Along.Value - dial.Minimum()) / Math.Max(1e-9, dial.Maximum() - dial.Minimum()) : (double?)null;
            var text = going.Along.IsValue ? dial.Format(going.Along.Value) : dial.Reading();
            this.Shown?.Invoke(this, new SlideShown("slider.horizontal.3", Ui.Blue, level, String.IsNullOrEmpty(text) ? dial.Name : $"{dial.Name} {text}"));
            return;
        }
        var action = going.More ?? going.Less!;
        var binding = going.More != null ? going.MoreBinding! : going.LessBinding!;
        var look = QuickToolsService.Look(binding, action);
        var state = action.State(binding.Key);
        this.Shown?.Invoke(this, new SlideShown(look.Symbol ?? "slider.horizontal.3", look.Tint, null, state.Label ?? action.Name));
    }

    DeckDialAction? Dial(string id) => this.chips.DeckSources.SelectMany(s => s.Dials).FirstOrDefault(d => d.Id == id);

    /// <summary>Every dial a slide can move, in the deck's order.</summary>
    public IReadOnlyList<DeckDialAction> Dials() => this.chips.DeckSources.OrderBy(s => s.Order).SelectMany(s => s.Dials).Where(d => d.IsAvailable).ToList();

    /// <summary>One slide under way: what it's bound to and how far it's gone. An absolute dial is set one value at a time, the newest waiting.</summary>
    sealed class Slide(TouchEdge edge, DeckDialAction? dial, PressBinding? moreBinding, DeckAction? more, PressBinding? lessBinding, DeckAction? less, EdgeSlide along)
    {
        double? waiting;
        bool setting;

        public TouchEdge Edge => edge;
        public DeckDialAction? Dial => dial;
        public PressBinding? MoreBinding => moreBinding;
        public DeckAction? More => more;
        public PressBinding? LessBinding => lessBinding;
        public DeckAction? Less => less;
        public EdgeSlide Along => along;

        public void Set(double value)
        {
            this.waiting = value;
            if (!this.setting)
                _ = this.SetAsync();
        }

        async Task SetAsync()
        {
            this.setting = true;
            try
            {
                while (this.waiting is { } next)
                {
                    this.waiting = null;
                    await dial!.Set(next).ConfigureAwait(true);
                }
            }
            finally
            {
                this.setting = false;
            }
        }
    }
}
