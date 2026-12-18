using System.IO.Pipelines;
using Shiny;
using Shiny.Audio;

namespace Notcho.Services;

/// <summary>
/// A paired phone's microphone as the computer's (the Deck's Microphone page): Shiny.Audio's <see cref="IAudioSource"/>
/// over the 16 kHz, 16-bit mono audio the phone sends, so Parakeet and Whisper hear it exactly as they hear the
/// computer's own. The listening every feature shares (<see cref="SpeechToText.ListenAsync"/>) hears it instead of the
/// computer's microphone while a phone <see cref="IsAttached">is attached</see>, starting again on it as it's attached
/// (<see cref="Changed"/>) and on the computer's microphone once it's let go.
/// </summary>
/// <remarks>
/// <para>
/// A phone is attached from the moment it starts talking (<see cref="TryBegin"/>) until the feature it started is done
/// with it or the phone goes (<see cref="Detach"/>). It talks from <see cref="TryBegin"/> to <see cref="EndTalk"/>: what
/// it sends then (<see cref="Write"/>) goes to the newest capture still open, or waits for the next one to start, so the
/// first word isn't lost while the feature gets going. Ending the talk ends that capture's stream, so the recognizer
/// works out the phrase it has and finishes. A capture started while the phone is attached but quiet (the Assistant
/// listening again while it reads its reply) gets nothing until the phone talks again, never the computer's microphone.
/// </para>
/// <para>
/// Captures stop in the order they started (<see cref="StopCaptureAsync"/> has no handle); the listening only ever has one
/// open at a time. One phone at a time, by its device id.
/// </para>
/// <para>
/// Registered by its class alone (<see cref="Notcho.Chips.SpeechChip"/>), never as an <see cref="IAudioSource"/>: that
/// is the head's microphone, which everything else asks for.
/// </para>
/// </remarks>
public sealed class PhoneMicrophone : IAudioSource
{
    /// <summary>The longest a phone may talk at once: five minutes of audio, as Dictation listens for at most.</summary>
    public const int MostBytes = 16000 * 2 * 60 * 5;

    readonly Lock gate = new();
    /// <summary>Captures handed out and not stopped yet, oldest first.</summary>
    readonly List<Capture> captures = [];
    /// <summary>A capture the phone started talking into before anything asked for one: the next start takes it.</summary>
    Capture? pending;
    string? owner;
    bool talking;

    /// <summary>A phone is the microphone now: listening is to it, not to the computer's.</summary>
    public bool IsAttached
    {
        get
        {
            lock (this.gate)
                return this.owner != null;
        }
    }

    /// <summary>The attached phone is talking now (its button held, or toggled on).</summary>
    public bool IsTalking
    {
        get
        {
            lock (this.gate)
                return this.talking;
        }
    }

    /// <summary>The device id of the attached phone, or null.</summary>
    public string? Owner
    {
        get
        {
            lock (this.gate)
                return this.owner;
        }
    }

    /// <summary>The level of what the phone last sent, 0 to 1, for a meter on the computer (Dictation's).</summary>
    public event EventHandler<double>? InputLevelChanged;

    /// <summary>The phone attached or let go.</summary>
    public event EventHandler? Changed;

    /// <summary>
    /// The phone <paramref name="deviceId"/> starts talking: it's attached (taking over from another phone that's
    /// attached but quiet) and what it sends from now on is heard. False while another phone is talking.
    /// </summary>
    public bool TryBegin(string deviceId)
    {
        bool changed;
        lock (this.gate)
        {
            if (this.talking && this.owner != deviceId)
                return false;
            changed = this.owner != deviceId;
            this.owner = deviceId;
            this.talking = true;
            if (this.OpenCapture() == null)
                this.pending ??= new Capture();
        }
        if (changed)
            this.Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>
    /// Audio from the phone, 16 kHz 16-bit little-endian mono: heard only while <paramref name="deviceId"/> is talking.
    /// Returns false when it wasn't taken (not talking, or past <see cref="MostBytes"/>).
    /// </summary>
    public bool Write(string deviceId, ReadOnlySpan<byte> pcm)
    {
        if (pcm.Length == 0)
            return false;
        lock (this.gate)
        {
            if (!this.talking || this.owner != deviceId)
                return false;
            var into = this.OpenCapture() ?? this.pending;
            if (into == null || !into.Write(pcm))
                return false;
        }
        this.InputLevelChanged?.Invoke(this, AudioLevel.FromPcm16(pcm));
        return true;
    }

    /// <summary>
    /// The phone stopped talking: the capture it was talking into ends (its stream reads to the end of what was sent, then
    /// stops), and it stays attached until <see cref="Detach"/>.
    /// </summary>
    public void EndTalk(string deviceId)
    {
        lock (this.gate)
        {
            if (this.owner != deviceId || !this.talking)
                return;
            this.talking = false;
            this.OpenCapture()?.Complete();
            // Talked into, but nothing ever listened: nothing will now.
            this.pending?.Complete();
            this.pending = null;
        }
        this.InputLevelChanged?.Invoke(this, 0);
    }

    /// <summary>The phone let go of being the microphone (its page left, or what it started is done): every capture ends.</summary>
    public void Detach(string deviceId)
    {
        lock (this.gate)
        {
            if (this.owner != deviceId)
                return;
            this.owner = null;
            this.talking = false;
            foreach (var capture in this.captures)
                capture.Complete();
            this.pending?.Complete();
            this.pending = null;
        }
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The newest capture handed out and still open, under the lock.</summary>
    Capture? OpenCapture() => this.captures.LastOrDefault(c => !c.IsComplete);

    public Task<AccessState> RequestAccess() => Task.FromResult(AccessState.Available);

    public Task<Stream> StartCaptureAsync(AudioCaptureOptions options, CancellationToken cancellationToken = default)
    {
        Capture capture;
        lock (this.gate)
        {
            // What the phone has said since it started talking, if it is; else a stream that waits for it to.
            capture = this.pending ?? new Capture();
            this.pending = null;
            if (this.owner == null)
                capture.Complete();
            this.captures.Add(capture);
        }
        return Task.FromResult(capture.Stream);
    }

    public Task StopCaptureAsync()
    {
        lock (this.gate)
        {
            if (this.captures.Count > 0)
            {
                this.captures[0].Complete();
                this.captures.RemoveAt(0);
            }
        }
        return Task.CompletedTask;
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    /// <summary>
    /// One capture: a pipe the phone's audio is written into and the recognizer reads from. It never holds the writer up
    /// (the reader may not have started yet), and it takes at most <see cref="MostBytes"/>.
    /// </summary>
    sealed class Capture
    {
        readonly Pipe pipe = new(new PipeOptions(pauseWriterThreshold: 0, resumeWriterThreshold: 0, useSynchronizationContext: false));
        long written;

        public Capture() => this.Stream = this.pipe.Reader.AsStream();

        public Stream Stream { get; }

        public bool IsComplete { get; private set; }

        /// <summary>Under the microphone's lock, as every member is.</summary>
        public bool Write(ReadOnlySpan<byte> pcm)
        {
            if (this.IsComplete || this.written + pcm.Length > MostBytes)
                return false;
            this.written += pcm.Length;
            var memory = this.pipe.Writer.GetSpan(pcm.Length);
            pcm.CopyTo(memory);
            this.pipe.Writer.Advance(pcm.Length);
            // Never paused (no threshold), so the flush completes at once.
            _ = this.pipe.Writer.FlushAsync();
            return true;
        }

        public void Complete()
        {
            if (this.IsComplete)
                return;
            this.IsComplete = true;
            this.pipe.Writer.Complete();
        }
    }
}
