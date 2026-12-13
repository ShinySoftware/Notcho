using Microsoft.Extensions.Logging;
using Shiny;
using Notcho.Chips;
using Notcho.Platform;
using Notcho.Services.Deck;

namespace Notcho.Services;

/// <summary>
/// Cleaning the computer: the head's <see cref="IInputBlocker"/> started in one of the modes for the length Settings
/// says, and stopped again when the time runs out, Esc is held alone for three seconds, Finish is pressed (the
/// indicator's, the tab's, a deck key), or the head stops by itself. Anything failing to start ends it at once, and the
/// head keeps a hard limit of its own, so the keyboard can never be left blocked.
/// </summary>
/// <remarks>
/// While a clean runs a timer ticks ten times a second: it ends the clean when it's over, and shows the overlay the time
/// left and a hold of Esc filling, only when either has changed.
/// </remarks>
[Singleton]
public sealed class CleanService : IChipLifecycle
{
    /// <summary>The tab's id, and Settings' page.</summary>
    public const string TabId = "Clean";

    static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(100);

    readonly IInputBlocker? blocker;
    readonly CleanSettings settings;
    readonly IDispatcher dispatcher;
    readonly TimeProvider time;
    readonly ILogger logger;
    readonly CleanServiceLocalized l;
    ITimer? ticker;
    CleanFace? shown;

    public CleanService(IEnumerable<IInputBlocker> blockers, CleanSettings settings, IDispatcher dispatcher, TimeProvider time, ILogger<CleanService> logger, Notcho.Services.CleanServiceLocalized l)
    {
        this.blocker = blockers.FirstOrDefault();
        this.settings = settings;
        this.dispatcher = dispatcher;
        this.time = time;
        this.logger = logger;
        this.l = l;
        if (this.blocker == null)
            return;
        // The head's events come on its own thread; a clean is only ever changed on the main one.
        this.blocker.Key += (_, key) => this.dispatcher.Dispatch(() => this.OnKey(key));
        this.blocker.FinishPressed += (_, _) => this.dispatcher.Dispatch(this.Finish);
        this.blocker.Ended += (_, _) => this.dispatcher.Dispatch(() => this.End(CleanEnd.System));
    }

    /// <summary>The head can block input (macOS, Windows).</summary>
    public bool IsSupported => this.blocker != null;

    /// <summary>The system lets Notcho block input now (Accessibility, on a Mac).</summary>
    public bool IsTrusted => this.blocker?.IsTrusted ?? false;

    /// <summary>The clean running now, or null.</summary>
    public CleanSession? Session { get; private set; }

    public bool IsRunning => this.Session != null;

    /// <summary>Why the last clean ended; null before the first, and while one runs.</summary>
    public CleanEnd? LastEnd { get; private set; }

    /// <summary>The last clean asked for couldn't start (the system refused the tap or hook): the tab says so.</summary>
    public bool StartFailed { get; private set; }

    /// <summary>How long a clean lasts, as Settings has it, kept within the hard maximum.</summary>
    public TimeSpan Duration
    {
        get => CleanSession.Clamp(TimeSpan.FromSeconds(this.settings.CleanSeconds));
        set => this.settings.CleanSeconds = CleanSession.Clamp(value).TotalSeconds;
    }

    /// <summary>What's left of the clean running now; zero when none is.</summary>
    public TimeSpan Remaining => this.Session?.Shown(this.time.GetUtcNow()) ?? TimeSpan.Zero;

    /// <summary>A clean started or ended. On the main thread.</summary>
    public event EventHandler? Changed;

    public void RequestTrust() => this.blocker?.RequestTrust();

    /// <summary>Starts a clean in the mode, for the length Settings says. False when it can't, and nothing is left blocked.</summary>
    public bool Start(CleanMode mode)
    {
        if (this.blocker == null || this.Session != null)
            return false;
        if (!this.blocker.IsTrusted)
        {
            this.logger.LogInformation("Clean: blocking input needs Accessibility");
            return false;
        }

        var session = new CleanSession(mode, this.Duration, this.time.GetUtcNow());
        this.Session = session;
        this.shown = this.Face(session);
        var started = false;
        try
        {
            started = this.blocker.Start(mode, this.shown, session.Limit);
        }
        catch (Exception ex)
        {
            this.logger.LogError(ex, "Clean: the blocker didn't start");
        }
        this.StartFailed = !started;
        if (!started)
        {
            this.End(CleanEnd.System);
            return false;
        }

        this.ticker = this.time.CreateTimer(_ => this.dispatcher.Dispatch(this.OnTick), null, Tick, Tick);
        this.LastEnd = null;
        this.Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>Ends the clean running now, by hand: the indicator's button, the tab's, a deck key.</summary>
    public void Finish() => this.End(CleanEnd.Finish);

    /// <summary>A deck key or the tab's button for a mode: starts that clean, or finishes whichever is running.</summary>
    public void Toggle(CleanMode mode)
    {
        if (this.IsRunning)
            this.Finish();
        else
            this.Start(mode);
    }

    public Task StartAsync(CancellationToken ct) => Task.CompletedTask;

    /// <summary>Notcho quitting never leaves the keyboard blocked.</summary>
    public Task StopAsync(CancellationToken ct)
    {
        this.End(CleanEnd.System);
        return Task.CompletedTask;
    }

    void OnKey(CleanKey key)
    {
        if (this.Session is not { } session)
            return;
        session.Press(key, this.time.GetUtcNow());
        this.OnTick();
    }

    /// <summary>Ends the clean when it's over, and otherwise shows the overlay what's changed.</summary>
    void OnTick()
    {
        if (this.Session is not { } session)
            return;
        if (session.Over(this.time.GetUtcNow()) is { } end)
        {
            this.End(end);
            return;
        }

        var face = this.Face(session);
        if (face == this.shown)
            return;
        this.shown = face;
        try
        {
            this.blocker?.Show(face);
        }
        catch (Exception ex)
        {
            // An overlay that can't be drawn ends the clean rather than leaving the keyboard blocked behind it.
            this.logger.LogError(ex, "Clean: the overlay couldn't be shown");
            this.End(CleanEnd.System);
        }
    }

    /// <summary>Stops blocking and the ticking, whatever state they're in; nothing happens when no clean runs.</summary>
    void End(CleanEnd why)
    {
        this.ticker?.Dispose();
        this.ticker = null;
        var running = this.Session != null;
        this.Session = null;
        this.shown = null;
        try
        {
            this.blocker?.Stop();
        }
        catch (Exception ex)
        {
            this.logger.LogError(ex, "Clean: the blocker didn't stop cleanly");
        }
        if (!running)
            return;
        this.LastEnd = why;
        this.logger.LogInformation("Clean: ended ({Why})", why);
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>What the overlay shows now: the time left, the mode's title, how to finish, and the hold's fill.</summary>
    CleanFace Face(CleanSession session)
    {
        var now = this.time.GetUtcNow();
        var title = session.Mode switch
        {
            CleanMode.Keyboard => this.l.KeyboardOff,
            CleanMode.Screen => this.l.ScreenOff,
            _ => this.l.EverythingOff
        };
        // A twentieth at a time: the fill moves smoothly without the overlay being drawn again for nothing.
        var hold = Math.Round(session.Hold(now) * 20) / 20;
        return new CleanFace(Durations.Format(session.Shown(now)), title, this.l.HoldEscape, this.l.Finish, hold);
    }
}
