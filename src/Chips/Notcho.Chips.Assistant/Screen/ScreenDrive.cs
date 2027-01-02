using Notcho.Deck;
using Notcho.Platform;

namespace Notcho.Screen;

/// <summary>
/// The real mouse and keyboard for the Assistant's Drive steps (<see cref="ScreenStep.Drives"/>), through the head's
/// <see cref="IRemoteInput"/>: the pointer glides to a place in a few steps so the person can follow it, clicks, drags,
/// turns the wheel there, presses keys and shortcuts and types. Everything pressed is held in a <see cref="HeldInput"/>
/// and let go of at the batch's end whatever happens (<see cref="Finish"/>), and the pointer goes back where the person
/// left it unless the batch ended on a hover. One batch's worth: <see cref="ScreenTools"/> makes one per batch.
/// </summary>
/// <remarks>
/// Places come in the desktop's points (as the screen tools measure it) and are turned into the head's own units with
/// <see cref="IRemoteInput.UnitsPerPoint"/> for the display the look was of. What's posted carries the head's mark
/// (a Mac's source user data, Windows' <c>dwExtraInfo</c>), so the person's own hands are told from it.
/// </remarks>
sealed class ScreenDrive
{
    /// <summary>How long the pointer takes to glide to a place, and how many moves that is.</summary>
    public static readonly TimeSpan GlideFor = TimeSpan.FromMilliseconds(150);
    public const int GlideMoves = 6;

    /// <summary>The moves of a glide when the person asked the system for less motion: nearly a jump.</summary>
    public const int StillMoves = 2;

    /// <summary>A drag goes more slowly than a glide, so what's dragged keeps up with the pointer.</summary>
    public const int DragMoves = 12;

    /// <summary>How long a button is held for a click, and between a double-click's two.</summary>
    static readonly TimeSpan ClickHold = TimeSpan.FromMilliseconds(40);
    static readonly TimeSpan BetweenKeys = TimeSpan.FromMilliseconds(30);

    readonly IRemoteInput input;
    readonly TimeProvider time;
    readonly ScreenDisplay display;
    readonly bool still;
    readonly HeldInput held;
    readonly bool returns;
    readonly long started;
    DrawPoint? where;
    DrawPoint? leftAt;

    /// <param name="returns">
    /// Whether the pointer goes back where the person left it at the end: yes for a batch of <c>screen_act</c>; no for a
    /// computer use action, whose model keeps track of where it put the pointer from one action to the next.
    /// </param>
    public ScreenDrive(IRemoteInput input, TimeProvider time, ScreenDisplay display, DrawPoint? pointer, bool still, bool returns = true)
    {
        this.returns = returns;
        this.input = input;
        this.time = time;
        this.display = display;
        this.still = still;
        this.started = time.GetTimestamp();
        this.held = new HeldInput(input, () => (long)time.GetElapsedTime(this.started).TotalMilliseconds);
        var units = input.UnitsPerPoint(display);
        this.leftAt = input.PointerAt is { } now ? new DrawPoint(now.X / units, now.Y / units) : pointer;
        this.where = this.leftAt;
    }

    /// <summary>Where the pointer is now, in the desktop's points, as far as this batch knows.</summary>
    public DrawPoint? Pointer => this.where;

    /// <summary>Whether the last step left the pointer where it was meant to stay (a hover).</summary>
    public bool StaysPut { get; private set; }

    /// <summary>Keys and buttons this batch holds now.</summary>
    public HeldInput Held => this.held;

    /// <summary>
    /// One step with the mouse or the keyboard: <paramref name="at"/> and <paramref name="to"/> are desktop points for the
    /// steps that need them. The keys pressed are said to <paramref name="posting"/> first, for a head whose key watch
    /// can't tell Notcho's own keys by their mark.
    /// </summary>
    public async Task RunAsync(ScreenStep step, DrawPoint? at, DrawPoint? to, Action<string>? posting, CancellationToken ct)
    {
        this.StaysPut = false;
        switch (step.Kind)
        {
            case ScreenStepKind.Click or ScreenStepKind.DoubleClick or ScreenStepKind.RightClick or ScreenStepKind.MiddleClick when at is { } place:
                await this.GlideAsync(place, this.still ? StillMoves : GlideMoves, ct).ConfigureAwait(false);
                var button = step.Kind switch
                {
                    ScreenStepKind.RightClick => 1,
                    ScreenStepKind.MiddleClick => 2,
                    _ => 0
                };
                // A double-click is two, and a triple-click (computer use's) a double-click's Amount of 3.
                var clicks = step.Kind == ScreenStepKind.DoubleClick ? Math.Clamp(step.Amount, 2, 3) : 1;
                for (var i = 0; i < clicks; i++)
                    await this.ClickAsync(button, ct).ConfigureAwait(false);
                break;
            case ScreenStepKind.Drag when at is { } from && to is { } end:
                await this.GlideAsync(from, this.still ? StillMoves : GlideMoves, ct).ConfigureAwait(false);
                this.held.Button(0, true);
                await Task.Delay(ClickHold, this.time, ct).ConfigureAwait(false);
                await this.GlideAsync(end, DragMoves, ct).ConfigureAwait(false);
                await Task.Delay(ClickHold, this.time, ct).ConfigureAwait(false);
                this.held.Button(0, false);
                break;
            case ScreenStepKind.Hover when at is { } place:
                await this.GlideAsync(place, this.still ? StillMoves : GlideMoves, ct).ConfigureAwait(false);
                this.StaysPut = true;
                break;
            case ScreenStepKind.ScrollAt when at is { } place:
                await this.GlideAsync(place, this.still ? StillMoves : GlideMoves, ct).ConfigureAwait(false);
                var (dx, dy) = step.Direction switch
                {
                    ScrollDirection.Up => (0.0, -step.Amount),
                    ScrollDirection.Left => (-step.Amount, 0.0),
                    ScrollDirection.Right => (step.Amount, 0.0),
                    _ => (0.0, (double)step.Amount)
                };
                this.input.Scroll(dx, dy, lines: true);
                break;
            case ScreenStepKind.Key when step.Combo is { } combo:
                for (var i = 0; i < step.Amount; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    posting?.Invoke(StrokeName(combo.Code));
                    this.Press(combo);
                    await Task.Delay(BetweenKeys, this.time, ct).ConfigureAwait(false);
                }
                break;
            case ScreenStepKind.Write when step.Text is { Length: > 0 } text:
                posting?.Invoke("");
                this.input.Text(text);
                break;
            case ScreenStepKind.Hold when step.Combo is { } modifier && InputKeys.Find(modifier.Code) is { } key:
                this.held.Press(key, true);
                break;
            case ScreenStepKind.LetGo when step.Combo is { } modifier && InputKeys.Find(modifier.Code) is { } key:
                this.held.Press(key, false);
                break;
        }
    }

    /// <summary>
    /// The batch is over (done, stopped, paused or failed): everything held is let go of, and the pointer goes back where
    /// the person left it, unless the last step was a hover. Where it ended, in the desktop's points.
    /// </summary>
    public DrawPoint? Finish()
    {
        this.held.LetGo();
        if (this.returns && !this.StaysPut && this.leftAt is { } back && this.where is { } now && back != now)
            this.Put(back);
        return this.where;
    }

    async Task ClickAsync(int button, CancellationToken ct)
    {
        this.held.Button(button, true);
        await Task.Delay(ClickHold, this.time, ct).ConfigureAwait(false);
        this.held.Button(button, false);
        await Task.Delay(ClickHold, this.time, ct).ConfigureAwait(false);
    }

    /// <summary>A key with its modifiers held round it, each through <see cref="HeldInput"/> so a stop lets go of them.</summary>
    void Press(KeyCombo combo)
    {
        if (InputKeys.Find(combo.Code) is not { } key)
            return;
        var modifiers = combo.Modifiers.Select(InputKeys.Modifier).ToList();
        foreach (var modifier in modifiers)
            this.held.Press(modifier, true);
        this.held.Press(key, true);
        this.held.Press(key, false);
        foreach (var modifier in Enumerable.Reverse(modifiers))
            this.held.Press(modifier, false);
    }

    /// <summary>The pointer moved to a place in <paramref name="moves"/> even steps over <see cref="GlideFor"/>.</summary>
    async Task GlideAsync(DrawPoint to, int moves, CancellationToken ct)
    {
        var from = this.where ?? to;
        var pause = TimeSpan.FromTicks(GlideFor.Ticks / Math.Max(1, moves));
        for (var i = 1; i <= moves; i++)
        {
            ct.ThrowIfCancellationRequested();
            var t = Ease(i / (double)moves);
            this.Put(new DrawPoint(from.X + (to.X - from.X) * t, from.Y + (to.Y - from.Y) * t));
            if (i < moves)
                await Task.Delay(pause, this.time, ct).ConfigureAwait(false);
        }
    }

    void Put(DrawPoint at)
    {
        var units = this.input.UnitsPerPoint(this.display);
        if (this.where is { } before)
            this.held.Moved((at.X - before.X) * units, (at.Y - before.Y) * units);
        this.input.MoveTo(at.X * units, at.Y * units);
        this.where = at;
    }

    /// <summary>Quick to start and gentle to land, so the eye follows it to where it stops.</summary>
    internal static double Ease(double t) => 1 - Math.Pow(1 - Math.Clamp(t, 0, 1), 3);

    /// <summary>The name a key watch gives a key (<see cref="KeyStroke.Key"/>), by its DOM code.</summary>
    internal static string StrokeName(string code) => code switch
    {
        "Enter" or "NumpadEnter" => "Return",
        "Backspace" => "Delete",
        "Delete" => "ForwardDelete",
        "ArrowLeft" => "Left",
        "ArrowRight" => "Right",
        "ArrowUp" => "Up",
        "ArrowDown" => "Down",
        _ when code.StartsWith("Key", StringComparison.Ordinal) => code[3..],
        _ when code.StartsWith("Digit", StringComparison.Ordinal) => code[5..],
        _ => code
    };
}
