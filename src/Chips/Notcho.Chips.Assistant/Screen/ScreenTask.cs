using Notcho.Platform;
using Notcho.Services;
using Notcho.Views;
using Shiny.AiConversation;

namespace Notcho.Screen;

/// <summary>
/// One turn's work on the screen: the last look (its picture's place on the desktop and the controls it listed, which
/// <c>screen_point</c>, <c>screen_mark</c> and <c>screen_act</c> go by), the highlight round what it's looking at or
/// working in from the first look until the turn ends, and the marks it drew. Kept here, not by a tab or a view, so a
/// rebuild never loses it. Stop on the highlight's pill, or Esc pressed twice while it acts, interrupts the turn; the
/// person using the keyboard or mouse while it acts holds it (<see cref="PersonBusy"/>); a step <see cref="ScreenRisk"/>
/// holds back waits for them (<see cref="ConfirmAsync"/>). One turn at a time: a look from another turn takes it over.
/// </summary>
/// <remarks>Registered by the chip as itself (Shiny's generator would register it as <see cref="IDisposable"/>).</remarks>
sealed class ScreenTask : IDisposable
{
    /// <summary>How long a ring stays on what's pointed at.</summary>
    public static readonly TimeSpan PointFor = TimeSpan.FromSeconds(2.5);

    /// <summary>
    /// How long the marks stay once the turn's done, so the person can read the answer with the mark still beside what
    /// it's about; a new turn's first look takes them away at once.
    /// </summary>
    public static readonly TimeSpan MarksLinger = TimeSpan.FromSeconds(10);

    /// <summary>The owner Esc is watched for while the Assistant acts (<see cref="IGlobalKey.WatchAll"/>).</summary>
    public const string KeyOwner = "Assistant.Screen";

    /// <summary>Esc pressed twice within this stops what the Assistant is doing on the screen.</summary>
    public static readonly TimeSpan EscTwice = TimeSpan.FromSeconds(1);

    readonly IAgentHighlight? highlight;
    readonly IScreenDrawing? drawing;
    readonly IGlobalKey? keys;
    readonly IIdleTime? idle;
    readonly IInputCapture? capture;
    readonly AssistantSettings? settings;
    readonly AssistantApprovals? approvals;
    readonly TimeProvider time;
    readonly ScreenToolsLocalized l;
    readonly Lock gate = new();
    int acting;
    DateTimeOffset lastEsc = DateTimeOffset.MinValue;
    DateTimeOffset typed = DateTimeOffset.MinValue;
    DateTimeOffset touched = DateTimeOffset.MinValue;
    int driving;
    /// <summary>Keys Notcho is about to post itself, by the name a key watch gives them, and when: passed over as they come.</summary>
    readonly List<(string Key, DateTimeOffset At)> posting = [];
    TaskCompletionSource<bool>? confirming;
    IAiSession? session;
    string? turnId;
    HighlightTarget? target;
    bool marked;
    ITimer? unpoint;
    ITimer? unmark;

    public ScreenTask(
        IEnumerable<IAgentHighlight> highlights,
        IEnumerable<IScreenDrawing> drawings,
        TimeProvider time,
        ScreenToolsLocalized l,
        IEnumerable<IGlobalKey>? keys = null,
        IEnumerable<IIdleTime>? idle = null,
        AssistantSettings? settings = null,
        AssistantApprovals? approvals = null,
        IEnumerable<IInputCapture>? captures = null)
    {
        this.highlight = highlights.FirstOrDefault();
        this.capture = captures?.FirstOrDefault();
        if (this.capture != null)
            this.capture.OwnInput += this.OnOwnInput;
        this.drawing = drawings.FirstOrDefault();
        this.keys = keys?.FirstOrDefault();
        this.idle = idle?.FirstOrDefault();
        this.settings = settings;
        this.approvals = approvals;
        this.time = time;
        this.l = l;
        if (this.highlight != null)
        {
            this.highlight.StopPressed += this.OnStopPressed;
            this.highlight.GoPressed += this.OnGoPressed;
        }
        if (this.keys != null)
            this.keys.Typed += this.OnTyped;
    }

    /// <summary>The clock the steps wait on.</summary>
    public TimeProvider Time => this.time;

    /// <summary>The colour the highlight and the marks are drawn in: the one picked in Settings, the Assistant's purple to start with.</summary>
    public Color Colour => ScreenColours.Of(this.settings?.AssistantScreenColour);

    /// <summary>The session of the turn working on the screen, for asking in its conversation where there's no pill.</summary>
    public string? SessionId => this.session?.SessionId;

    /// <summary>The last look of this turn; null before the first, and once the turn's done.</summary>
    public ScreenFrame? Frame { get; private set; }

    /// <summary>The controls the last look listed, by their ids.</summary>
    public IReadOnlyList<ScreenElement> Elements { get; private set; } = [];

    /// <summary>The head shows the highlight's border and pill: Drive is never offered without it.</summary>
    public bool HasHighlight => this.highlight != null;

    /// <summary>There's somewhere to point and mark: Draw's overlay, on macOS and Windows.</summary>
    public bool CanDraw => this.drawing != null;

    /// <summary>
    /// A look was taken in the turn: it's what points and marks go by now, the marks of the look before go, and the
    /// highlight goes round the window looked at (the display, when there's no other app's window), saying so.
    /// </summary>
    public void Looked(string? turnId, IAiSession? session, ScreenFrame frame, IReadOnlyList<ScreenElement> elements)
    {
        lock (this.gate)
        {
            this.turnId = turnId;
            this.session = session;
            this.Frame = frame;
            this.Elements = elements;
            this.ClearMarks();
            this.target = frame.Window is { } window
                ? new HighlightTarget(window.Frame, IsWindow: true)
                : new HighlightTarget(frame.Display.Frame, IsWindow: false);
        }
        this.Show(frame.Window is { } app ? this.l.LookingAtFormat(app.App) : this.l.LookingAtScreen, this.acting > 0 ? HighlightState.Acting : HighlightState.Looking);
        this.WorkingChanged?.Invoke(this, EventArgs.Empty);
    }

    // ── acting ──────────────────────────────────────────────────────────────────

    /// <summary>
    /// A batch of steps starts: Esc is watched for (pressed twice, it stops everything) and so is the person's own
    /// typing, until the returned scope is disposed. With <paramref name="driving"/> (the real mouse and keyboard), the
    /// person's own keys, clicks and moves are watched as well (<see cref="IInputCapture.WatchOwnInput(string, bool)"/>),
    /// which pass over what Notcho posts, as the system's idle time would count Notcho's own clicks.
    /// </summary>
    public IDisposable StartActing(bool driving = false)
    {
        if (Interlocked.Increment(ref this.acting) == 1)
            this.keys?.WatchAll(KeyOwner);
        if (driving && Interlocked.Increment(ref this.driving) == 1)
            this.capture?.WatchOwnInput(KeyOwner, true);
        return new ActingScope(this, driving);
    }

    sealed class ActingScope(ScreenTask task, bool driving) : IDisposable
    {
        int disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref this.disposed, 1) != 0)
                return;
            if (driving && Interlocked.Decrement(ref task.driving) == 0)
                task.capture?.WatchOwnInput(KeyOwner, false);
            if (Interlocked.Decrement(ref task.acting) == 0)
                task.keys?.StopAll(KeyOwner);
        }
    }

    /// <summary>
    /// The head can tell the person's own keys, clicks and moves from Notcho's while it drives: without that, a pause for
    /// their hands couldn't be told from Notcho's own moves, so Drive isn't offered.
    /// </summary>
    public bool CanWatchHands => this.capture is { IsSupported: true, CanWatchOwnInput: true };

    /// <summary>
    /// Notcho is about to post a key itself (<paramref name="key"/> by the name a key watch gives it; empty for text being
    /// typed): where the head's key watch can't tell Notcho's keys by their mark, that key (or, while typing, every key but
    /// Esc) is passed over for a moment rather than taken for the person's.
    /// </summary>
    public void Posting(string key)
    {
        lock (this.gate)
        {
            var now = this.time.GetUtcNow();
            this.posting.RemoveAll(p => now - p.At > PostedWithin);
            this.posting.Add((key, now));
        }
    }

    /// <summary>How long a key Notcho posted may take to come back through the key watch.</summary>
    static readonly TimeSpan PostedWithin = TimeSpan.FromSeconds(1);

    /// <summary>Shows keys being pressed, as Draw's Show keys does, for a dry run's key steps.</summary>
    public void ShowKeys(string label) => this.drawing?.ShowKeys(label);

    /// <summary>The pill says what's being done now, in the acting state's full glow.</summary>
    public void Acting(string caption) => this.Show(caption, HighlightState.Acting);

    /// <summary>The pill says the Assistant has stopped for the person, in grey.</summary>
    public void Paused() => this.Show(this.l.Paused, HighlightState.Paused);

    /// <summary>
    /// Whether the person has used the keyboard or the mouse since <paramref name="since"/>: then the Assistant stops
    /// before its next step rather than act under their hands. The system's idle time where the head has it, and any key
    /// typed while it acts.
    /// </summary>
    public bool PersonBusy(DateTimeOffset since)
    {
        var now = this.time.GetUtcNow();
        if (this.typed > since)
            return true;
        // Driving, the system's idle time counts Notcho's own clicks and keys: the person's own hands are watched instead.
        if (this.driving > 0)
            return this.touched > since;
        return this.idle?.SinceInput() is { } quiet && now - quiet >= since;
    }

    /// <summary>The person's own keyboard or mouse, while it drives (on the head's thread).</summary>
    void OnOwnInput()
    {
        if (this.driving > 0)
            this.touched = this.time.GetUtcNow();
    }

    /// <summary>
    /// Waits for the person to let a step go ahead: on the pill, which counts down <paramref name="seconds"/> (0 waits for
    /// Now, up to <see cref="ScreenGate.LongestWait"/>) with Cancel and Now; where there's no highlight, in the
    /// conversation's approval card. True to go ahead; false for Cancel, Stop, no answer, or nobody to ask.
    /// </summary>
    public async Task<bool> ConfirmAsync(string question, string detail, int seconds, CancellationToken cancellationToken)
    {
        if (this.highlight == null || this.target == null)
        {
            if (this.approvals == null)
                return false;
            var answer = await this.approvals.AskAsync(this.SessionId, new AssistantAsk(ScreenTools.SourceId, ScreenTools.ActTool, question, detail), cancellationToken).ConfigureAwait(false);
            return answer == AssistantApproval.Allowed;
        }

        var waiting = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (this.gate)
            this.confirming = waiting;
        Usage.Action("assistant.screen.gate", ("seconds", seconds.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        try
        {
            using var stopped = cancellationToken.Register(() => waiting.TrySetResult(false));
            if (seconds <= 0)
            {
                this.Ask(ScreenGate.Caption(question, 0));
                return await waiting.Task.WaitAsync(ScreenGate.LongestWait, this.time, CancellationToken.None).ConfigureAwait(false);
            }
            for (var left = seconds; left > 0 && !waiting.Task.IsCompleted; left--)
            {
                this.Ask(ScreenGate.Caption(question, left));
                await Task.WhenAny(waiting.Task, Task.Delay(TimeSpan.FromSeconds(1), this.time, CancellationToken.None)).ConfigureAwait(false);
            }
            // The countdown ran out with nobody saying no: it goes ahead.
            waiting.TrySetResult(true);
            return await waiting.Task.ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            return false;
        }
        finally
        {
            lock (this.gate)
                this.confirming = null;
        }
    }

    void Ask(string caption)
    {
        HighlightTarget? target;
        lock (this.gate)
            target = this.target;
        if (target != null)
            this.highlight?.Show(target, HighlightState.Waiting, ScreenColours.Waiting, caption, this.l.Cancel, this.l.Now);
    }

    /// <summary>The control a look listed by that id; null when the last look had none of it.</summary>
    public ScreenElement? Element(string id)
        => this.Elements.FirstOrDefault(e => String.Equals(e.Id, id.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>A ring on a point of the desktop for a moment, closing in on it so the eye finds it.</summary>
    public void Point(DrawPoint at)
    {
        if (this.drawing is not { } drawing)
            return;
        this.Show(this.l.Pointing, this.acting > 0 ? HighlightState.Acting : HighlightState.Looking);
        var laser = new DrawStyle(this.Colour, PointerTools.Size(DrawTool.Laser).Default);
        drawing.PointAt(DrawTool.Laser, laser, at);
        drawing.Locate(new DrawStyle(this.Colour, 120));
        lock (this.gate)
        {
            this.unpoint?.Dispose();
            this.unpoint = this.time.CreateTimer(_ => this.Unpoint(), null, PointFor, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>A mark on the screen, staying until the next look or a moment after the turn ends.</summary>
    public void Mark(DrawShape shape)
    {
        if (this.drawing is not { } drawing)
            return;
        this.Show(this.l.Marking, HighlightState.Looking);
        lock (this.gate)
        {
            this.unmark?.Dispose();
            this.unmark = null;
            this.marked = true;
        }
        drawing.Sketch(shape);
        drawing.EndSketch(untilCleared: false);
    }

    /// <summary>
    /// The turn ended (done, stopped or failed): the highlight goes, the marks a moment later, and nothing of the look
    /// is kept. A turn that isn't the one looking ends nothing.
    /// </summary>
    public void Ended(string turnId)
    {
        lock (this.gate)
        {
            if (this.turnId != turnId)
                return;
            this.turnId = null;
            this.session = null;
            this.Frame = null;
            this.Elements = [];
            this.target = null;
            if (this.marked)
            {
                this.unmark?.Dispose();
                this.unmark = this.time.CreateTimer(_ => this.LetGoMarks(), null, MarksLinger, Timeout.InfiniteTimeSpan);
            }
        }
        this.highlight?.Hide();
        this.WorkingChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>It's looking or working on the screen now: from a turn's first look until it ends.</summary>
    public bool IsWorking => this.target != null;

    /// <summary><see cref="IsWorking"/> changed (any thread).</summary>
    public event EventHandler? WorkingChanged;

    /// <summary>The person stopped it (Stop, Esc twice, the deck key) or presentation mode did: a batch under way stops.</summary>
    public event EventHandler? Stopped;

    /// <summary>Everything put away at once: presentation mode starting, or the Screen tools switched off.</summary>
    public void Stop()
    {
        this.Stopped?.Invoke(this, EventArgs.Empty);
        var turn = this.turnId;
        this.session?.ActiveTurn?.Interrupt();
        if (turn != null)
            this.Ended(turn);
        this.LetGoMarks();
    }

    void Show(string caption, HighlightState state)
    {
        HighlightTarget? target;
        lock (this.gate)
            target = this.target;
        if (target != null)
            this.highlight?.Show(target, state, state == HighlightState.Paused ? ScreenColours.Paused : this.Colour, caption, this.l.Stop);
    }

    void OnStopPressed(object? sender, EventArgs e)
    {
        // While a step waits, the button is Cancel: that step doesn't happen, and the model hears so.
        TaskCompletionSource<bool>? waiting;
        lock (this.gate)
            waiting = this.confirming;
        if (waiting != null)
        {
            waiting.TrySetResult(false);
            return;
        }
        Usage.Action("assistant.screen.stop", ("from", "pill"));
        this.Stop();
    }

    void OnGoPressed(object? sender, EventArgs e)
    {
        TaskCompletionSource<bool>? waiting;
        lock (this.gate)
            waiting = this.confirming;
        waiting?.TrySetResult(true);
    }

    /// <summary>A key typed anywhere while the Assistant acts: Esc twice stops it; anything else is the person, who comes first.</summary>
    void OnTyped(object? sender, KeyStroke stroke)
    {
        if (this.acting == 0 || stroke.Posted || this.WasPosted(stroke))
            return;
        var now = this.time.GetUtcNow();
        this.typed = now;
        if (stroke.Key != "Escape")
            return;
        if (now - this.lastEsc <= EscTwice)
        {
            this.lastEsc = DateTimeOffset.MinValue;
            Usage.Action("assistant.screen.stop", ("from", "esc"));
            this.Stop();
            return;
        }
        this.lastEsc = now;
    }

    /// <summary>A key Notcho said it was posting (<see cref="Posting"/>): passed over once, and Esc never while typing text.</summary>
    bool WasPosted(KeyStroke stroke)
    {
        lock (this.gate)
        {
            var now = this.time.GetUtcNow();
            this.posting.RemoveAll(p => now - p.At > PostedWithin);
            var at = this.posting.FindIndex(p => String.Equals(p.Key, stroke.Key, StringComparison.OrdinalIgnoreCase));
            if (at >= 0)
            {
                this.posting.RemoveAt(at);
                return true;
            }
            return stroke.Key != "Escape" && this.posting.Any(p => p.Key.Length == 0);
        }
    }

    void Unpoint() => this.drawing?.PointAt(null, DrawStyle.Default, default);

    void LetGoMarks()
    {
        lock (this.gate)
            this.ClearMarks();
    }

    /// <summary>The marks taken away now, if there are any. Under the gate.</summary>
    void ClearMarks()
    {
        this.unmark?.Dispose();
        this.unmark = null;
        if (!this.marked)
            return;
        this.marked = false;
        this.drawing?.LetGoSketches();
    }

    public void Dispose()
    {
        if (this.highlight != null)
        {
            this.highlight.StopPressed -= this.OnStopPressed;
            this.highlight.GoPressed -= this.OnGoPressed;
        }
        if (this.keys != null)
            this.keys.Typed -= this.OnTyped;
        if (this.capture != null)
            this.capture.OwnInput -= this.OnOwnInput;
        this.unpoint?.Dispose();
        this.unmark?.Dispose();
    }
}
