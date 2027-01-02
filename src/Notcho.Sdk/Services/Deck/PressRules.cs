using Microsoft.Extensions.Logging;
using Notcho.Deck;

namespace Notcho.Services.Deck;

/// <summary>
/// How a trigger's down and up are read for an action (<see cref="DeckAction.PressStyle"/>), whatever the trigger is: a
/// key, a button, a gesture, a phone's key. Stored nowhere: an action says its own at each press.
/// </summary>
public enum DeckPressStyle
{
    /// <summary>Only <see cref="DeckAction.Run"/>, on the way down. Everything that isn't held.</summary>
    Tap,

    /// <summary>
    /// <see cref="DeckAction.Run"/> on a tap: down and up with nothing else pressed between, so a modifier used in a
    /// shortcut plays nothing (finding the pointer, the celebrations, the text tool asking for its words).
    /// </summary>
    TapOnUp,

    /// <summary>Held while down, and only that: a short press is a short hold (Draw's drawing tools).</summary>
    Held,

    /// <summary>
    /// Held while down; let go sooner than <see cref="PressRules.TapTime"/> it was a tap, the hold called off and
    /// <see cref="DeckAction.Run"/> run instead. Another key pressed while it's held calls it off (a modifier used in a
    /// shortcut isn't talking). Pressed while it's going from a tap, the press ends it: <see cref="DeckAction.Run"/> on the
    /// way up (push to talk: Dictation's, the Assistant's).
    /// </summary>
    Hold,

    /// <summary>
    /// Held while down, or, with <see cref="DeckAction.Toggles"/>, a press turns it on and the next one off (the pointer
    /// tools and the ruler).
    /// </summary>
    HoldOrToggle,

    /// <summary>
    /// As <see cref="HoldOrToggle"/>, and it pins: held, a tap (shorter than <see cref="PressRules.PinTap"/>) leaves it
    /// where it is and the next press picks it up to follow while held; toggled, a press held for
    /// <see cref="PressRules.LongPress"/> pins or unpins it instead of ending it. Only the magnifier.
    /// </summary>
    HoldTapPins
}

/// <summary>What a press asks of its action, in order (see <see cref="PressRules"/>).</summary>
public enum PressStep
{
    /// <summary>Runs <see cref="DeckAction.Run"/>.</summary>
    Run,

    /// <summary>Starts <see cref="DeckAction.Hold"/>.</summary>
    Begin,

    /// <summary>Lets the hold go: it's disposed. Where nothing of this trigger's is holding it (something else started it), <see cref="DeckAction.Run"/>, its own toggle, ends it.</summary>
    End,

    /// <summary>Calls the hold off: its token cancelled, then disposed.</summary>
    CallOff,

    /// <summary><see cref="DeckAction.Pin"/> with true.</summary>
    Pin,

    /// <summary><see cref="DeckAction.Pin"/> with false.</summary>
    Unpin
}

/// <summary>How the action is pressed now: its style, and whether it's pressed on and off (<see cref="DeckAction.Toggles"/>).</summary>
public readonly record struct PressHow(DeckPressStyle Style, bool Toggles = false)
{
    /// <summary>
    /// The way <paramref name="action"/> is pressed for <paramref name="key"/>, asked now. One with no
    /// <see cref="DeckAction.Hold"/> can't be held, whatever style it says: it's tapped (a play-on-up style stays).
    /// </summary>
    public static PressHow Of(DeckAction action, DeckKey key)
    {
        // A trigger may say how it's pressed itself (a key carried over that always pressed its action on the way down).
        var style = Enum.TryParse<DeckPressStyle>(key.Parameter(PressRules.StyleParameter), true, out var own) && Enum.IsDefined(own) ? own : action.PressStyle(key);
        return new(action.IsHeld || style is DeckPressStyle.Tap or DeckPressStyle.TapOnUp ? style : DeckPressStyle.Tap, action.Toggles(key));
    }
}

/// <summary>
/// One trigger's downs and ups, and the other keys pressed between, turned into what its action is given
/// (<see cref="PressStep"/>s), from the press alone: no clock (each call is given the time) and no platform, so it's
/// tested. <paramref name="active"/> and <paramref name="pinned"/> are the action's state as the trigger moves
/// (<see cref="DeckActionState"/>), as what it does may have been started or stopped by something else meanwhile (the
/// tab, Esc, a right click). Draw's pointer keys' rules came here from Draw, so every held trigger reads alike. One per
/// trigger.
/// </summary>
public sealed class PressRules
{
    /// <summary>
    /// A binding's or a key's own press style, by its name in <see cref="DeckPressStyle"/> (<c>tap</c>): over the action's,
    /// so a key that pressed its action on the way down before it could be held still does.
    /// </summary>
    public const string StyleParameter = "press";

    /// <summary>A <see cref="DeckPressStyle.Hold"/> press let go sooner than this was a tap: push to talk's, as Dictation's key always had.</summary>
    public static readonly TimeSpan TapTime = TimeSpan.FromMilliseconds(250);

    /// <summary>A held <see cref="DeckPressStyle.HoldTapPins"/> press let go sooner than this was a tap: it pins.</summary>
    public static readonly TimeSpan PinTap = TimeSpan.FromMilliseconds(300);

    /// <summary>A toggled <see cref="DeckPressStyle.HoldTapPins"/> press held this long pins or unpins instead of ending it.</summary>
    public static readonly TimeSpan LongPress = TimeSpan.FromMilliseconds(500);

    /// <summary>A trigger that's held and then says nothing for this long (a phone's link dropped) is let go: its hold called off.</summary>
    public static readonly TimeSpan LostHold = TimeSpan.FromSeconds(2);

    static readonly IReadOnlyList<PressStep> Nothing = [];

    DateTimeOffset downAt;
    bool down;
    bool otherKey;
    bool holding;
    bool ending;
    bool shownAtDown;
    bool pinnedAtDown;

    /// <summary>The trigger is down now.</summary>
    public bool IsDown => this.down;

    /// <summary>A <see cref="DeckPressStyle.Held"/> or <see cref="DeckPressStyle.Hold"/> press has begun a hold that hasn't ended yet.</summary>
    public bool IsHolding => this.holding;

    /// <summary>The trigger went down. A second down without an up (a key repeating) is nothing.</summary>
    public IReadOnlyList<PressStep> Down(PressHow how, bool active, bool pinned, DateTimeOffset now)
    {
        if (this.down)
            return Nothing;
        this.down = true;
        this.downAt = now;
        this.otherKey = false;
        this.ending = false;
        switch (how.Style)
        {
            case DeckPressStyle.Tap:
                return [PressStep.Run];
            case DeckPressStyle.TapOnUp:
                return Nothing;
            case DeckPressStyle.Held:
                this.holding = true;
                return [PressStep.Begin];
            case DeckPressStyle.Hold:
                // Going from a tap (hands free): this press is the one that ends it, on the way up.
                if (active)
                {
                    this.ending = true;
                    return Nothing;
                }
                this.holding = true;
                return [PressStep.Begin];
            default:
                this.shownAtDown = active;
                this.pinnedAtDown = active && pinned;
                if (!active)
                    return [PressStep.Begin];
                // Held, the key of a pinned lens picks it up: it follows the pointer for as long as it's held.
                return how.Style == DeckPressStyle.HoldTapPins && !how.Toggles && this.pinnedAtDown ? [PressStep.Unpin] : Nothing;
        }
    }

    /// <summary>The trigger came up.</summary>
    public IReadOnlyList<PressStep> Up(PressHow how, bool active, bool pinned, DateTimeOffset now)
    {
        if (!this.down)
            return Nothing;
        this.down = false;
        var held = now - this.downAt;
        switch (how.Style)
        {
            case DeckPressStyle.Tap:
                return Nothing;
            case DeckPressStyle.TapOnUp:
                return this.otherKey ? Nothing : [PressStep.Run];
            case DeckPressStyle.Held:
                if (!this.holding)
                    return Nothing;
                this.holding = false;
                return [PressStep.End];
            case DeckPressStyle.Hold:
                if (this.ending)
                {
                    this.ending = false;
                    return [PressStep.Run];
                }
                // Called off while it was held (another key): nothing more.
                if (!this.holding)
                    return Nothing;
                this.holding = false;
                return held < TapTime ? [PressStep.CallOff, PressStep.Run] : [PressStep.End];
            default:
                return this.PointerUp(how, active, pinned, held);
        }
    }

    /// <summary>
    /// A held tool's way up, as Draw's pointer keys always were: decided now, so nothing shows that's taken away a moment
    /// later. Stopped meanwhile (Esc, a right click), there's nothing to take away.
    /// </summary>
    IReadOnlyList<PressStep> PointerUp(PressHow how, bool active, bool pinned, TimeSpan held)
    {
        if (!active)
            return Nothing;
        var pins = how.Style == DeckPressStyle.HoldTapPins;
        if (how.Toggles)
        {
            // The press that showed it: it stays until the next.
            if (!this.shownAtDown)
                return Nothing;
            if (pins && held >= LongPress)
                return pinned ? [PressStep.Unpin] : [PressStep.Pin];
            return [PressStep.End];
        }
        // A lens picked up goes when it's let go; one shown with a tap stays where it is.
        return pins && !this.pinnedAtDown && held < PinTap ? [PressStep.Pin] : [PressStep.End];
    }

    /// <summary>Another key was pressed while this trigger was down.</summary>
    public IReadOnlyList<PressStep> OtherKey(PressHow how)
    {
        if (!this.down)
            return Nothing;
        this.otherKey = true;
        if (how.Style != DeckPressStyle.Hold || !this.holding)
            return Nothing;
        this.holding = false;
        return [PressStep.CallOff];
    }

    /// <summary>The press is called off from outside (Esc, the trigger lost): a hold begun is called off, and the press forgotten.</summary>
    public IReadOnlyList<PressStep> CallOff()
    {
        var was = this.holding;
        this.down = false;
        this.holding = false;
        this.ending = false;
        this.otherKey = false;
        return was ? [PressStep.CallOff] : Nothing;
    }
}

/// <summary>
/// One trigger pressing one action's key: its <see cref="PressRules"/>, and the hold it has going, so a down, an up and
/// the press between reach the action as <see cref="DeckAction.Run"/>, <see cref="DeckAction.Hold"/> and
/// <see cref="DeckAction.Pin"/>. Each event's steps are worked out as it comes and done in order: an up arriving while
/// an action's hold is still starting waits for it, so a hold is never left going. What finishes at once (Draw's tools)
/// is done before the call returns. On the thread the trigger's events come on.
/// </summary>
public sealed class DeckPress
{
    readonly PressRules rules = new();
    readonly TimeProvider time;
    readonly ILogger? logger;
    Task last = Task.CompletedTask;
    IAsyncDisposable? holding;
    CancellationTokenSource? callOff;

    public DeckPress(DeckAction action, DeckKey key, TimeProvider? time = null, ILogger? logger = null)
    {
        this.Action = action;
        this.Key = key;
        this.time = time ?? TimeProvider.System;
        this.logger = logger;
    }

    public DeckAction Action { get; }

    public DeckKey Key { get; }

    /// <summary>A hold this trigger began is going.</summary>
    public bool IsHolding => this.holding != null;

    public Task DownAsync()
    {
        var state = this.Action.State(this.Key);
        return this.Then(this.rules.Down(PressHow.Of(this.Action, this.Key), state.IsActive, state.IsPinned, this.time.GetUtcNow()));
    }

    public Task UpAsync()
    {
        var state = this.Action.State(this.Key);
        return this.Then(this.rules.Up(PressHow.Of(this.Action, this.Key), state.IsActive, state.IsPinned, this.time.GetUtcNow()));
    }

    /// <summary>Another key went down while this trigger was held.</summary>
    public Task OtherKeyAsync() => this.Then(this.rules.OtherKey(PressHow.Of(this.Action, this.Key)));

    /// <summary>
    /// Esc, or the trigger lost: a hold this trigger has going is called off. What Esc does to the action itself is its
    /// <see cref="DeckAction.Escape"/>, called once by whoever heard it.
    /// </summary>
    public Task CallOffAsync()
    {
        var steps = this.rules.CallOff();
        // A hold left going by a press on and off (a pointer tool toggled on, a lens pinned) is called off too.
        return this.Then(steps.Count == 0 && this.holding != null ? [PressStep.CallOff] : steps);
    }

    Task Then(IReadOnlyList<PressStep> steps)
    {
        if (steps.Count == 0)
            return this.last;
        this.last = this.last.IsCompleted ? this.DoAsync(steps) : this.AfterAsync(this.last, steps);
        return this.last;
    }

    async Task AfterAsync(Task before, IReadOnlyList<PressStep> steps)
    {
        try
        {
            await before.ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            this.logger?.LogDebug(ex, "A press of {Action} before this one failed", this.Action.Id);
        }
        await this.DoAsync(steps).ConfigureAwait(true);
    }

    async Task DoAsync(IReadOnlyList<PressStep> steps)
    {
        foreach (var step in steps)
        {
            try
            {
                await this.DoAsync(step).ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                this.logger?.LogWarning(ex, "Pressing {Action}", this.Action.Id);
            }
        }
    }

    async Task DoAsync(PressStep step)
    {
        switch (step)
        {
            case PressStep.Run:
                await this.Action.Run(this.Key, CancellationToken.None).ConfigureAwait(true);
                break;
            case PressStep.Begin:
                // One left going (stopped meanwhile by something else) is let go first.
                await this.LetGoAsync(cancel: false).ConfigureAwait(true);
                if (this.Action.Hold is not { } hold)
                {
                    await this.Action.Run(this.Key, CancellationToken.None).ConfigureAwait(true);
                    break;
                }
                var cts = new CancellationTokenSource();
                this.callOff = cts;
                this.holding = await hold(this.Key, cts.Token).ConfigureAwait(true);
                break;
            case PressStep.End:
                // Started by something else (the tab's button): the action's own toggle ends it.
                if (this.holding == null)
                    await this.Action.Run(this.Key, CancellationToken.None).ConfigureAwait(true);
                else
                    await this.LetGoAsync(cancel: false).ConfigureAwait(true);
                break;
            case PressStep.CallOff:
                await this.LetGoAsync(cancel: true).ConfigureAwait(true);
                break;
            case PressStep.Pin:
            case PressStep.Unpin:
                if (this.Action.Pin is { } pin)
                    await pin(this.Key, step == PressStep.Pin).ConfigureAwait(true);
                break;
        }
    }

    async Task LetGoAsync(bool cancel)
    {
        var held = this.holding;
        var cts = this.callOff;
        this.holding = null;
        this.callOff = null;
        if (cancel)
            cts?.Cancel();
        try
        {
            if (held != null)
                await held.DisposeAsync().ConfigureAwait(true);
        }
        finally
        {
            cts?.Dispose();
        }
    }
}

/// <summary>A hold's end as a plain action, for an action whose <see cref="DeckAction.Hold"/> has nothing to keep but what to do on the way up.</summary>
public sealed class DeckHold(Func<ValueTask> letGo) : IAsyncDisposable
{
    int done;

    /// <summary>What's done on the way up, or as it's called off (the hold's token says which), once.</summary>
    public ValueTask DisposeAsync() => Interlocked.Exchange(ref this.done, 1) == 0 ? letGo() : ValueTask.CompletedTask;

    /// <summary>A hold whose end is done at once.</summary>
    public static Task<IAsyncDisposable> Of(Action letGo) => Task.FromResult<IAsyncDisposable>(new DeckHold(() =>
    {
        letGo();
        return ValueTask.CompletedTask;
    }));
}
