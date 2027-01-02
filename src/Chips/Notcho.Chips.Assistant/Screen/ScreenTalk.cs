using Notcho.Services;

namespace Notcho.Screen;

/// <summary>
/// The person still talking after the Assistant started on what they said (<see cref="EarlyPhrase"/>): the turn began at
/// their first pause, and whatever they say after it is kept here for the screen's steps. A step that does more than
/// move waits while they talk (<see cref="WaitQuietAsync"/>), and words said after the start are a change of course
/// (<see cref="TakeMore"/>): the batch stops and the model plans again with everything said.
/// </summary>
public sealed class ScreenTalk(AssistantSettings? settings = null, TimeProvider? time = null)
{
    /// <summary>The longest a step waits for the person to stop talking before it goes ahead.</summary>
    public static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(10);

    /// <summary>The pause a spoken screen request starts at, to start with: 600 ms.</summary>
    public const double DefaultPause = 600;

    /// <summary>The longest pause that can be set.</summary>
    public const double LongestPause = 2000;

    readonly TimeProvider time = time ?? TimeProvider.System;

    /// <summary>
    /// The pause a spoken request starts at, while Screen is on: null when it's off or set to 0, so the recognizer's own
    /// end of the phrase is waited for. Asked as each phrase starts, so Settings applies at once.
    /// </summary>
    public TimeSpan? EarlyPause(IEnumerable<Notcho.Chips.IAiToolSource> sources)
    {
        if (settings == null || settings.AssistantScreenEarlyPause <= 0)
            return null;
        var screen = sources.FirstOrDefault(s => s.Id == ScreenTools.SourceId);
        return screen is { IsAvailable: true } && settings.ToolsOn(screen) ? TimeSpan.FromMilliseconds(settings.AssistantScreenEarlyPause) : null;
    }
    readonly Lock gate = new();
    string? more;
    TaskCompletionSource? quiet;

    /// <summary>They're still talking: the turn started at a pause and the phrase hasn't ended.</summary>
    public bool IsTalking
    {
        get
        {
            lock (this.gate)
                return this.quiet != null;
        }
    }

    /// <summary>The turn started at a pause in what they're saying; they may go on.</summary>
    public void Began()
    {
        lock (this.gate)
        {
            this.more = null;
            this.quiet ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }
    }

    /// <summary>What they've said since the turn started, so far (a growing phrase, or its end).</summary>
    public void Heard(string since)
    {
        lock (this.gate)
        {
            if (this.quiet != null && since.Trim().Length > 0)
                this.more = since.Trim();
        }
    }

    /// <summary>The phrase ended: they've stopped talking.</summary>
    public void Ended()
    {
        TaskCompletionSource? quiet;
        lock (this.gate)
        {
            quiet = this.quiet;
            this.quiet = null;
        }
        quiet?.TrySetResult();
    }

    /// <summary>Waits until they've stopped talking, at most <see cref="LongestWait"/>; at once when they aren't.</summary>
    public async Task WaitQuietAsync(CancellationToken ct)
    {
        Task? waiting;
        lock (this.gate)
            waiting = this.quiet?.Task;
        if (waiting == null)
            return;
        await Task.WhenAny(waiting, Task.Delay(LongestWait, this.time, ct)).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
    }

    /// <summary>The words said after the turn started, once they've stopped talking, and forgotten; null for none.</summary>
    public string? TakeMore()
    {
        lock (this.gate)
        {
            if (this.quiet != null)
                return null;
            var said = this.more;
            this.more = null;
            return said;
        }
    }
}

/// <summary>
/// A phrase ended at the person's first pause rather than when the recognizer decides it's over, so a screen turn can
/// start planning while they finish: once a growing phrase has stood still for the pause (the Screen's
/// <c>AssistantScreenEarlyPause</c>), it's handed on as said, and what's heard after it goes to <see cref="ScreenTalk"/>
/// instead of the conversation, as the words after the start. Without a pause every word is passed on as it comes.
/// </summary>
sealed class EarlyPhrase : IDisposable
{
    readonly Action<string, bool> forward;
    readonly ScreenTalk? talk;
    readonly TimeProvider time;
    readonly TimeSpan? pause;
    readonly Lock gate = new();
    ITimer? timer;
    string latest = "";
    string? early;

    /// <param name="forward">Passes words on to the conversation: the text, and whether the phrase is over.</param>
    public EarlyPhrase(Action<string, bool> forward, TimeSpan? pause, ScreenTalk? talk, TimeProvider? time = null)
    {
        this.forward = forward;
        this.pause = pause is { Ticks: > 0 } ? pause : null;
        this.talk = talk;
        this.time = time ?? TimeProvider.System;
    }

    /// <summary>The phrase was ended early and the conversation has it: what comes now is the words after.</summary>
    public bool EndedEarly
    {
        get
        {
            lock (this.gate)
                return this.early != null;
        }
    }

    /// <summary>Words heard: the phrase growing, or its end.</summary>
    public void Heard(string text, bool isFinal)
    {
        string? after = null;
        var pass = false;
        lock (this.gate)
        {
            if (this.early != null)
                after = After(this.early, text);
            else
            {
                pass = true;
                this.latest = text;
                this.timer?.Dispose();
                this.timer = !isFinal && this.pause is { } still && text.Trim().Length > 0
                    ? this.time.CreateTimer(_ => this.Paused(), null, still, Timeout.InfiniteTimeSpan)
                    : null;
            }
        }
        if (pass)
            this.forward(text, isFinal);
        else
        {
            this.talk?.Heard(after!);
            if (isFinal)
                this.talk?.Ended();
        }
    }

    /// <summary>The listening ended: whatever was still being said is over.</summary>
    public void Ended()
    {
        bool early;
        lock (this.gate)
        {
            this.timer?.Dispose();
            this.timer = null;
            early = this.early != null;
        }
        if (early)
            this.talk?.Ended();
    }

    void Paused()
    {
        string said;
        lock (this.gate)
        {
            if (this.early != null || this.latest.Trim().Length == 0)
                return;
            said = this.early = this.latest;
            this.timer?.Dispose();
            this.timer = null;
        }
        this.talk?.Began();
        this.forward(said, true);
    }

    /// <summary>
    /// The words of <paramref name="text"/> after those the turn started with, by word: the recognizer may write the start
    /// again a little differently (a capital, a comma), so it's the count of words that's passed over, not the letters.
    /// </summary>
    internal static string After(string early, string text)
    {
        var started = Words(early).Length;
        return String.Join(' ', Words(text).Skip(started));
    }

    static string[] Words(string text) => text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    public void Dispose()
    {
        lock (this.gate)
        {
            this.timer?.Dispose();
            this.timer = null;
        }
    }
}
