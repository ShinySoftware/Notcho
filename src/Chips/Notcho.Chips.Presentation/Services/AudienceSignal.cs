namespace Notcho.Services;

/// <summary>
/// A version the audience page waits on, and the pages waiting for the one after it. The audience server keeps one for
/// each thing a page follows (the state, the question list, the captions), so a change to one never answers the pages
/// waiting on another.
/// </summary>
/// <remarks>
/// <para>
/// Changes coming faster than <see cref="Every"/> are gathered up: the first is said at once, the rest together once
/// <see cref="Every"/> has passed since, so a room upvoting at once, or captions growing word by word, answers each
/// waiting page a few times a second at most, with what's newest. Zero says every change at once.
/// </para>
/// <para>Safe on any thread.</para>
/// </remarks>
sealed class AudienceSignal(TimeSpan every)
{
    readonly Lock gate = new();
    long version = 1;
    TaskCompletionSource next = NewSignal();
    long lastAt = Int64.MinValue / 2;
    bool scheduled;
    int waiting;

    /// <summary>The least time between two answers to the pages waiting.</summary>
    public TimeSpan Every { get; set; } = every;

    /// <summary>The version a page is told; grows with every change said.</summary>
    public long Version
    {
        get
        {
            lock (this.gate)
                return this.version;
        }
    }

    /// <summary>
    /// Waits for the version after <paramref name="since"/>: at once when it's already newer, else until it changes or
    /// <paramref name="wait"/> passes. At most <paramref name="most"/> wait at once; past that, they're answered straight
    /// away. False when the page went before it was answered.
    /// </summary>
    public async Task<bool> WaitAsync(long since, TimeSpan wait, int most, CancellationToken cancel)
    {
        Task signal;
        lock (this.gate)
        {
            if (since < this.version)
                return true;
            signal = this.next.Task;
        }
        var mayWait = Interlocked.Increment(ref this.waiting) <= most;
        try
        {
            if (mayWait)
                await signal.WaitAsync(wait, cancel);
        }
        catch (TimeoutException)
        {
            // Nothing changed: the same again, and the page asks again.
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        finally
        {
            Interlocked.Decrement(ref this.waiting);
        }
        return true;
    }

    /// <summary>Something changed: a new version and every page waiting answered, now or once <see cref="Every"/> has passed.</summary>
    public void Bump()
    {
        TaskCompletionSource done;
        lock (this.gate)
        {
            if (this.scheduled)
                return;
            var wait = (long)this.Every.TotalMilliseconds - (Environment.TickCount64 - this.lastAt);
            if (wait > 0)
            {
                this.scheduled = true;
                _ = this.LaterAsync(TimeSpan.FromMilliseconds(wait));
                return;
            }
            done = this.Advance();
        }
        done.TrySetResult();
    }

    async Task LaterAsync(TimeSpan wait)
    {
        await Task.Delay(wait).ConfigureAwait(false);
        TaskCompletionSource done;
        lock (this.gate)
        {
            this.scheduled = false;
            done = this.Advance();
        }
        done.TrySetResult();
    }

    /// <summary>Under the lock: the next version, and the signal the pages waiting for it hold.</summary>
    TaskCompletionSource Advance()
    {
        this.version++;
        this.lastAt = Environment.TickCount64;
        var done = this.next;
        this.next = NewSignal();
        return done;
    }

    static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);
}
