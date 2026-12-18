using System.Runtime.CompilerServices;

namespace Notcho.Services;

/// <summary>
/// One feature's share of the listening (<see cref="SpeechToText.ListenAsync"/>): everything heard from when it joined,
/// as an async enumerable, until it leaves. Leaving is the enumeration ending (a <c>break</c>, its cancellation token, or
/// <see cref="DisposeAsync"/>), which is at once, or <see cref="StopAsync"/>, which waits for the phrase being said. The
/// last to leave stops the microphone.
/// </summary>
/// <remarks>
/// Enumerated once, by one reader. A slow reader never holds up the recognizer or the others: what it hasn't read waits in
/// its own inbox, where a phrase still being said replaces the one before it, and past <see cref="SpeechInbox.Capacity"/>
/// the oldest partial goes first.
/// </remarks>
public sealed class SpeechListening : IAsyncEnumerable<SpeechHeard>, IAsyncDisposable
{
    readonly SpeechListeners listeners;
    readonly Lock gate = new();
    Task? leaving;
    int enumerated;

    internal SpeechListening(SpeechListeners listeners, SpeechListenOptions options)
    {
        this.listeners = listeners;
        this.Options = options;
    }

    /// <summary>What this feature asked for.</summary>
    public SpeechListenOptions Options { get; }

    /// <summary>In, and hearing: false once it has left, or the listening ended under it.</summary>
    public bool IsListening => this.Joined && !this.Inbox.IsCompleted;

    /// <summary>Joined the listening (set by <see cref="SpeechListeners"/> once its start is done).</summary>
    internal bool Joined { get; set; }

    /// <summary>The start this feature was waiting for failed: it fails too, rather than trying again itself.</summary>
    internal Exception? StartFailure { get; set; }

    internal SpeechInbox Inbox { get; } = new();

    /// <summary>
    /// Leaves once the phrase being said is heard to its end. The last one in stops the recognizer and is given everything
    /// it works out as it stops (Parakeet and Whisper finish the phrase they have); one leaving while others stay waits for
    /// the next final (at most <see cref="SpeechListeners.LeaveGrace"/>) only when it has seen a phrase begin and not end,
    /// else leaves at once. What it's given is in the enumeration before it ends; returns once it has left.
    /// </summary>
    public Task StopAsync() => this.Leave(graceful: true);

    /// <summary>Leaves at once: nothing more is given. The last one in stops the recognizer. Returns once it has left.</summary>
    public ValueTask DisposeAsync() => new(this.Leave(graceful: false));

    Task Leave(bool graceful)
    {
        lock (this.gate)
            return this.leaving ??= this.listeners.LeaveAsync(this, graceful);
    }

    /// <summary>Everything heard, until this feature leaves (or the listening ends with a fatal problem). Once only.</summary>
    public IAsyncEnumerator<SpeechHeard> GetAsyncEnumerator(CancellationToken cancellationToken = default)
    {
        if (Interlocked.Exchange(ref this.enumerated, 1) != 0)
            throw new InvalidOperationException("A listening is read once, by one reader.");
        return this.ReadAsync(cancellationToken).GetAsyncEnumerator(cancellationToken);
    }

    async IAsyncEnumerable<SpeechHeard> ReadAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        try
        {
            while (await this.Inbox.WaitToReadAsync(cancellationToken).ConfigureAwait(false))
            {
                while (this.Inbox.TryRead(out var heard))
                    yield return heard;
            }
        }
        finally
        {
            // Ended however it did: a break, the token, or the listening done with it. Leaving twice is once.
            await this.DisposeAsync().ConfigureAwait(false);
        }
    }
}

/// <summary>
/// One listener's waiting words: filled from the recognizer's thread, read by the listener's. Never blocks the writer:
/// a partial replaces a partial that hasn't been read yet (it's the same phrase, further on), and once
/// <see cref="Capacity"/> are waiting the oldest partial is dropped before any final is.
/// </summary>
sealed class SpeechInbox
{
    /// <summary>The most that wait for a reader before the oldest go.</summary>
    public const int Capacity = 64;

    readonly Lock gate = new();
    readonly List<SpeechHeard> items = [];
    TaskCompletionSource? waiting;
    TaskCompletionSource? phraseEnded;
    bool completed;
    /// <summary>A partial has been taken in since the last final: a phrase is being said.</summary>
    bool inPhrase;

    public bool IsCompleted
    {
        get
        {
            lock (this.gate)
                return this.completed;
        }
    }

    /// <summary>How many were dropped for a reader too slow to keep up: for the tests.</summary>
    public int Dropped { get; private set; }

    public void Write(SpeechHeard heard)
    {
        TaskCompletionSource? wake;
        TaskCompletionSource? ended = null;
        lock (this.gate)
        {
            if (this.completed)
                return;
            if (heard.IsPartial && this.items.Count > 0 && this.items[^1].IsPartial)
            {
                this.items[^1] = heard;
            }
            else
            {
                if (this.items.Count >= Capacity)
                {
                    var oldestPartial = this.items.FindIndex(i => i.IsPartial);
                    this.items.RemoveAt(oldestPartial >= 0 ? oldestPartial : 0);
                    this.Dropped++;
                }
                this.items.Add(heard);
            }
            if (heard.IsPartial)
            {
                this.inPhrase = true;
            }
            else if (heard.IsFinal)
            {
                this.inPhrase = false;
                ended = this.phraseEnded;
                this.phraseEnded = null;
            }
            wake = this.waiting;
            this.waiting = null;
        }
        wake?.TrySetResult();
        ended?.TrySetResult();
    }

    /// <summary>The last thing given: written whatever the capacity, then nothing more.</summary>
    public void Finish(SpeechHeard heard)
    {
        lock (this.gate)
        {
            if (!this.completed)
                this.items.Add(heard);
        }
        this.Complete();
    }

    /// <summary>Nothing more comes: the reader reads what's waiting, then its enumeration ends.</summary>
    public void Complete()
    {
        TaskCompletionSource? wake;
        TaskCompletionSource? ended;
        lock (this.gate)
        {
            this.completed = true;
            wake = this.waiting;
            ended = this.phraseEnded;
            this.waiting = null;
            this.phraseEnded = null;
        }
        wake?.TrySetResult();
        ended?.TrySetResult();
    }

    public bool TryRead(out SpeechHeard heard)
    {
        lock (this.gate)
        {
            if (this.items.Count == 0)
            {
                heard = null!;
                return false;
            }
            heard = this.items[0];
            this.items.RemoveAt(0);
            return true;
        }
    }

    public async ValueTask<bool> WaitToReadAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            Task wait;
            lock (this.gate)
            {
                if (this.items.Count > 0)
                    return true;
                if (this.completed)
                    return false;
                this.waiting ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                wait = this.waiting.Task;
            }
            await wait.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Done at once when no phrase is being said; else when the next final comes (or nothing more will).</summary>
    public Task PhraseEndedAsync()
    {
        lock (this.gate)
        {
            if (!this.inPhrase || this.completed)
                return Task.CompletedTask;
            this.phraseEnded ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            return this.phraseEnded.Task;
        }
    }
}
