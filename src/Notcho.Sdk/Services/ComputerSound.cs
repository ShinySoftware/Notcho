using Microsoft.Extensions.Logging;
using Notcho.Platform;
using Shiny;

namespace Notcho.Services;

/// <summary>
/// What the computer is playing, heard once for every feature that wants it (the Now Playing tab's visualizer, the
/// lights following the music): the first to join starts the head's <see cref="IComputerSound"/>, the last to leave stops
/// it a few seconds later (so a tab built again for a new song doesn't stop and start it), and one
/// <see cref="SoundAnalyser"/> works out <see cref="Latest"/> for all of them on the capture's thread. Readers poll
/// <see cref="Latest"/> at their own pace; nothing is pushed at them. A head without one (or without permission) just
/// isn't <see cref="CanHear"/>, and features hide what needs it.
/// </summary>
[Singleton]
public sealed class ComputerSound
{
    /// <summary>How long the capture carries on after the last listener leaves, for one coming straight back.</summary>
    public static readonly TimeSpan Linger = TimeSpan.FromSeconds(3);

    readonly IComputerSound? head;
    readonly TimeProvider time;
    readonly ILogger logger;
    readonly SemaphoreSlim gate = new(1, 1);
    IComputerSoundCapture? capture;
    SoundAnalyser? analyser;
    int listeners;
    /// <summary>Counted up at every join and leave, so a linger that's been overtaken doesn't stop the capture.</summary>
    long generation;

    public ComputerSound(IEnumerable<IComputerSound> heads, TimeProvider time, ILogger<ComputerSound> logger)
    {
        this.head = heads.FirstOrDefault(h => h.IsSupported);
        this.time = time;
        this.logger = logger;
    }

    /// <summary>Whether this computer can hear what it plays at all.</summary>
    public bool IsSupported => this.head != null;

    /// <summary>Whether it may now (on a Mac, Screen Recording is allowed).</summary>
    public bool CanHear => this.head?.CanHear == true;

    /// <summary>It was asked and refused: the system's settings are the only way now.</summary>
    public bool Denied => this.head?.Denied == true;

    /// <summary>Asks for what <see cref="CanHear"/> needs.</summary>
    public Task RequestAsync() => this.head?.RequestAsync() ?? Task.CompletedTask;

    /// <summary>The capture is under way.</summary>
    public bool IsHearing => this.capture != null;

    /// <summary>Why the capture couldn't start, or stopped by itself; null while it's fine.</summary>
    public string? Problem { get; private set; }

    /// <summary>What the sound is doing now; <see cref="SoundFrame.Silence"/> while nothing is heard.</summary>
    public SoundFrame Latest => this.capture != null ? this.analyser?.Latest ?? SoundFrame.Silence : SoundFrame.Silence;

    /// <summary>The capture started or stopped, or a problem came or went. On any thread.</summary>
    public event EventHandler? HearingChanged;

    /// <summary>
    /// Joins the hearing, starting the capture if nobody else had; dispose the result to leave. Throws when the capture
    /// can't start (no permission, the device refused), having left again.
    /// </summary>
    public async Task<IAsyncDisposable> ListenAsync(CancellationToken ct = default)
    {
        await this.gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            this.listeners++;
            this.generation++;
            if (this.capture == null)
                await this.StartAsync(ct).ConfigureAwait(false);
            return new Listener(this);
        }
        catch
        {
            this.listeners--;
            throw;
        }
        finally
        {
            this.gate.Release();
        }
    }

    async Task StartAsync(CancellationToken ct)
    {
        if (this.head == null)
            throw new InvalidOperationException("This computer can't hear what it plays.");
        try
        {
            var started = await this.head.StartAsync(this.Heard, ct).ConfigureAwait(false);
            started.Ended += this.OnEnded;
            this.capture = started;
            this.Problem = null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            this.logger.LogInformation(ex, "Couldn't start hearing the computer's sound");
            this.Problem = ex.Message;
            this.HearingChanged?.Invoke(this, EventArgs.Empty);
            throw;
        }
        this.HearingChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>On the capture's thread: a new analyser whenever the rate changes (a device switched underneath).</summary>
    void Heard(ReadOnlySpan<float> samples, int sampleRate)
    {
        var analyser = this.analyser;
        if (analyser == null || analyser.SampleRate != sampleRate)
            this.analyser = analyser = new SoundAnalyser(sampleRate);
        analyser.Feed(samples);
    }

    void OnEnded(object? sender, string? why)
    {
        _ = Task.Run(async () =>
        {
            await this.gate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (!ReferenceEquals(sender, this.capture))
                    return;
                this.logger.LogInformation("The computer's sound stopped by itself: {Why}", why);
                this.Problem = why;
                await this.StopAsync().ConfigureAwait(false);
            }
            finally
            {
                this.gate.Release();
            }
            this.HearingChanged?.Invoke(this, EventArgs.Empty);
        });
    }

    /// <summary>One listener gone; the last one's leaving stops the capture after <see cref="Linger"/>, in the background.</summary>
    async Task LeaveAsync()
    {
        await this.gate.WaitAsync().ConfigureAwait(false);
        try
        {
            this.listeners = Math.Max(0, this.listeners - 1);
            var mine = ++this.generation;
            if (this.listeners == 0)
                _ = this.StopAfterLingerAsync(mine);
        }
        finally
        {
            this.gate.Release();
        }
    }

    async Task StopAfterLingerAsync(long generation)
    {
        await Task.Delay(Linger, this.time).ConfigureAwait(false);
        var stopped = false;
        await this.gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (this.listeners == 0 && this.generation == generation && this.capture != null)
            {
                await this.StopAsync().ConfigureAwait(false);
                stopped = true;
            }
        }
        finally
        {
            this.gate.Release();
        }
        if (stopped)
            this.HearingChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Under the gate: the capture let go of, and the analysis with it, so the next starts fresh.</summary>
    async Task StopAsync()
    {
        var capture = this.capture;
        this.capture = null;
        this.analyser = null;
        if (capture == null)
            return;
        capture.Ended -= this.OnEnded;
        try
        {
            await capture.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            this.logger.LogInformation(ex, "Couldn't stop hearing the computer's sound cleanly");
        }
    }

    sealed class Listener(ComputerSound sound) : IAsyncDisposable
    {
        int left;

        public ValueTask DisposeAsync()
            => Interlocked.Exchange(ref this.left, 1) == 0 ? new ValueTask(sound.LeaveAsync()) : ValueTask.CompletedTask;
    }
}
