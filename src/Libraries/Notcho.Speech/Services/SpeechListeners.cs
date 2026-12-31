using System.IO.Pipelines;
using System.Runtime.ExceptionServices;
using Microsoft.Extensions.Logging;
using Shiny;
using Shiny.Audio;
using Shiny.Speech;

namespace Notcho.Services;

/// <summary>
/// What the shared listening hears with, chosen afresh each time it starts: <see cref="SpeechToText"/>'s engines in
/// Notcho (the one Settings picks, or a model hearing a paired phone), fakes in the tests.
/// </summary>
public interface ISpeechEars
{
    /// <summary>Asks for the microphone, and speech recognition where it's the system's, for what <see cref="Pick"/> would give now.</summary>
    Task<AccessState> RequestAccessAsync();

    /// <summary>What to hear with now. Throws <see cref="SpeechUnavailableException"/>, with a sentence, when there's nothing.</summary>
    SpeechEar Pick();

    /// <summary>The microphones to listen to, in order (Settings'), read at every start.</summary>
    IReadOnlyList<AudioDevice> InputDevices { get; }

    /// <summary>The recognizer of <paramref name="ear"/> started listening: its model is in use until <see cref="Stopped"/>.</summary>
    void Started(SpeechEar ear);

    /// <summary>The recognizer of <paramref name="ear"/> stopped listening.</summary>
    void Stopped(SpeechEar ear);
}

/// <summary>
/// A recognizer to hear with. With a <see cref="Source"/>, the audio passes through Notcho: the listening reads the
/// source once and hands it both to the recognizer, through <see cref="Feed"/> (the recognizer's own audio source), and
/// to any listener that wants the audio itself. Without, the recognizer opens its microphone itself (the computer's own).
/// </summary>
public sealed record SpeechEar(ISpeechToTextService Recognizer, IAudioSource? Source = null, SpeechFeed? Feed = null)
{
    /// <summary>The audio passes through Notcho, so it can be given to listeners and the recognizer left off when nobody wants words.</summary>
    public bool Pumped => this.Source != null && this.Feed != null;
}

/// <summary>
/// The audio source a recognizer reads when the listening has already opened the microphone (<see cref="SpeechEar.Feed"/>):
/// each capture it's asked for is the stream the listening handed it last. Stopping it does nothing; the listening stops
/// the microphone itself.
/// </summary>
public sealed class SpeechFeed : IAudioSource
{
    Stream? next;

    /// <summary>The stream the recognizer gets at its next start.</summary>
    internal void Hand(Stream stream) => Interlocked.Exchange(ref this.next, stream);

    public Task<AccessState> RequestAccess() => Task.FromResult(AccessState.Available);

    public Task<Stream> StartCaptureAsync(AudioCaptureOptions options, CancellationToken cancellationToken = default)
        => Task.FromResult(Interlocked.Exchange(ref this.next, null) ?? Stream.Null);

    public Task StopCaptureAsync() => Task.CompletedTask;

    /// <summary>Never raised: the listening takes the level from the microphone itself.</summary>
    public event EventHandler<double>? InputLevelChanged
    {
        add { }
        remove { }
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

/// <summary>
/// The one listening every feature shares: each that wants to hear joins (<see cref="ListenAsync"/>) and gets everything
/// heard from then on, at the same time as the others, until it leaves. The first in asks for access and starts the
/// microphone and recognizer; the last out stops them. The recognizer and the microphone underneath can change (another
/// engine, another microphone, a phone attached or let go, or what a newcomer needs) without anyone's listening ending.
/// </summary>
/// <remarks>
/// <para>
/// Every change of state (a start, a stop, a restart, a recognizer that stopped by itself) takes turns through one gate,
/// so features can come and go from any thread at once. A feature that arrives while a start is under way waits for it
/// and joins it, never starting a second; if that start fails, every feature waiting for it fails with it and nothing is
/// left on, and the next to arrive tries afresh.
/// </para>
/// <para>
/// What's heard goes to each listener's own inbox (<see cref="SpeechInbox"/>) on the recognizer's thread, so a slow one
/// never holds up the others. Where the audio passes through Notcho (<see cref="SpeechEar.Pumped"/>) it's read here once,
/// a fifth of a second at a time, and given to the recognizer and to listeners that asked for it.
/// </para>
/// <para>
/// A recognizer that stops by itself (a phone's talk ended, or it gave up after errors) is started again for whoever's
/// still listening, with whatever <see cref="ISpeechEars.Pick"/> gives then (the computer's microphone once a phone has
/// gone). One that keeps stopping as soon as it starts, or can't be started again, ends everyone's listening with a fatal
/// problem.
/// </para>
/// </remarks>
public sealed class SpeechListeners
{
    /// <summary>How long one leaving while others stay waits for the end of a phrase it saw begin.</summary>
    public TimeSpan LeaveGrace { get; init; } = TimeSpan.FromSeconds(1.5);

    /// <summary>How long the computer's own recognizer is given, once stopped, for its last words.</summary>
    public TimeSpan PlatformSettle { get; init; } = TimeSpan.FromMilliseconds(600);

    /// <summary>How long a recognizer fed by Notcho is given to work out the phrase it has once its audio has ended.</summary>
    public TimeSpan DrainFor { get; init; } = TimeSpan.FromSeconds(8);

    /// <summary>How often a running recognizer is looked at, to notice one that stopped by itself.</summary>
    public TimeSpan WatchEvery { get; init; } = TimeSpan.FromMilliseconds(250);

    /// <summary>A session that ends sooner than this after it started counts towards <see cref="MostQuickEnds"/>.</summary>
    public TimeSpan ShortLived { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>
    /// The longest a recognizer is waited on to stop: Windows' continuous recognition has been seen never to finish its
    /// stop, which would leave everyone leaving waiting with it. Past this it's taken as stopped.
    /// </summary>
    public TimeSpan StopLongest { get; init; } = TimeSpan.FromSeconds(3);

    /// <summary>This many short-lived sessions in a row and listening gives up, rather than starting again for ever.</summary>
    public const int MostQuickEnds = 3;

    /// <summary>A fifth of a second of 16 kHz 16-bit mono: how much is read from the microphone at a time.</summary>
    const int ReadSize = 16000 * 2 / 5;

    readonly ISpeechEars ears;
    readonly TimeProvider time;
    readonly ILogger logger;
    readonly SemaphoreSlim gate = new(1, 1);
    readonly Lock sync = new();
    /// <summary>Joined and hearing, in the order they joined.</summary>
    readonly List<SpeechListening> members = [];
    /// <summary>Waiting for the gate to join: they fail with a start that fails while they wait.</summary>
    readonly List<SpeechListening> entering = [];
    /// <summary>A copy of <see cref="members"/> for the recognizer's thread to give to without taking the lock.</summary>
    SpeechListening[] hearing = [];
    Session? session;
    int quickEnds;

    public SpeechListeners(ISpeechEars ears, TimeProvider time, ILogger logger)
    {
        this.ears = ears;
        this.time = time;
        this.logger = logger;
    }

    /// <summary>Anyone is listening: the microphone is on (or coming on) for them.</summary>
    public bool IsListening
    {
        get
        {
            lock (this.sync)
                return this.members.Count > 0;
        }
    }

    /// <summary>How many features are listening now.</summary>
    public int Count
    {
        get
        {
            lock (this.sync)
                return this.members.Count;
        }
    }

    /// <summary>The options the session underneath runs with now; null while none runs. For the tests.</summary>
    internal SpeechSessionOptions? Running => this.session?.Options;

    /// <summary><see cref="IsListening"/> changed: the first joined, or the last left. Raised on any thread.</summary>
    public event EventHandler? ListeningChanged;

    /// <summary>The microphone's level, 0 to 1, while listening, where the engine says it. Raised on any thread.</summary>
    public event EventHandler<double>? LevelChanged;

    /// <summary>
    /// Joins the listening: asks for access and starts the microphone if nobody's listening yet (or waits for a start
    /// under way), or starts it again underneath when this feature needs something it doesn't give. Throws
    /// <see cref="SpeechUnavailableException"/> when it can't (not allowed, nothing to listen with), or whatever the
    /// recognizer threw; then this feature isn't in.
    /// </summary>
    public async Task<SpeechListening> ListenAsync(SpeechListenOptions? options = null, CancellationToken cancellationToken = default)
    {
        var listening = new SpeechListening(this, options ?? new SpeechListenOptions());
        lock (this.sync)
            this.entering.Add(listening);
        try
        {
            await this.gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            lock (this.sync)
                this.entering.Remove(listening);
            listening.Inbox.Complete();
            throw;
        }
        try
        {
            lock (this.sync)
                this.entering.Remove(listening);
            if (listening.StartFailure is { } failed)
            {
                listening.Inbox.Complete();
                ExceptionDispatchInfo.Throw(failed);
            }

            var wanted = SpeechSessionOptions.Combine([.. this.Asks(), listening.Options]);
            try
            {
                if (this.session == null)
                {
                    this.quickEnds = 0;
                    this.session = await this.StartSessionAsync(wanted).ConfigureAwait(false);
                }
                else if (SpeechSessionOptions.NeedsRestart(this.session.Options, wanted, joining: true))
                {
                    await this.RestartCoreAsync(wanted).ConfigureAwait(false);
                }
            }
            catch (Exception ex)
            {
                // Everyone who was waiting for this start fails with it; whoever comes next tries afresh.
                lock (this.sync)
                {
                    foreach (var waiting in this.entering)
                        waiting.StartFailure = ex;
                }
                listening.Inbox.Complete();
                throw;
            }

            bool first;
            lock (this.sync)
            {
                first = this.members.Count == 0;
                this.members.Add(listening);
                this.hearing = [.. this.members];
                listening.Joined = true;
            }
            if (first)
                this.ListeningChanged?.Invoke(this, EventArgs.Empty);
            return listening;
        }
        finally
        {
            this.gate.Release();
        }
    }

    /// <summary>
    /// Starts the session underneath again for everyone listening (another engine picked, another microphone, a phone
    /// attached or let go): what the old one was hearing is finished and given to them first. Nothing when nobody's
    /// listening. A start that fails ends everyone's listening with a fatal problem.
    /// </summary>
    public async Task RestartAsync()
    {
        await this.gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (this.session == null)
                return;
            this.quickEnds = 0;
            await this.RestartCoreAsync(SpeechSessionOptions.Combine(this.Asks())).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            this.logger.LogDebug(ex, "Listening couldn't start again");
        }
        finally
        {
            this.gate.Release();
        }
    }

    /// <summary>One listener leaves (<see cref="SpeechListening.StopAsync"/> or its disposal).</summary>
    internal async Task LeaveAsync(SpeechListening listening, bool graceful)
    {
        bool last;
        lock (this.sync)
        {
            if (!this.members.Contains(listening))
            {
                listening.Inbox.Complete();
                return;
            }
            last = this.members.Count == 1;
        }
        // Others staying: the phrase it saw begin is waited for, a little, without holding anyone else up.
        if (graceful && !last)
        {
            try
            {
                await listening.Inbox.PhraseEndedAsync().WaitAsync(LeaveGrace, this.time).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                // Still talking: it leaves with what it has.
            }
        }

        await this.gate.WaitAsync().ConfigureAwait(false);
        var changed = false;
        try
        {
            lock (this.sync)
            {
                if (!this.members.Contains(listening))
                    return;
                last = this.members.Count == 1;
                // Leaving at once, or not the last: nothing more for it. The last, gracefully, hears the stop out.
                if (!graceful || !last)
                    this.Remove(listening);
            }
            if (last)
            {
                if (this.session is { } running)
                {
                    this.session = null;
                    await this.StopSessionAsync(running, graceful).ConfigureAwait(false);
                }
                lock (this.sync)
                    this.Remove(listening);
                changed = true;
            }
            else if (this.session is { } running && SpeechSessionOptions.NeedsRestart(running.Options, SpeechSessionOptions.Combine(this.Asks()), joining: false))
            {
                try
                {
                    await this.RestartCoreAsync(SpeechSessionOptions.Combine(this.Asks())).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    this.logger.LogDebug(ex, "Listening couldn't start again in its language");
                }
            }
        }
        finally
        {
            this.gate.Release();
            listening.Inbox.Complete();
        }
        if (changed)
            this.ListeningChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Under the lock.</summary>
    void Remove(SpeechListening listening)
    {
        this.members.Remove(listening);
        this.hearing = [.. this.members];
    }

    /// <summary>What everyone listening asked, in the order they joined.</summary>
    List<SpeechListenOptions> Asks()
    {
        lock (this.sync)
            return [.. this.members.Select(m => m.Options)];
    }

    /// <summary>Under the gate: the old session finished (its last words given), then a new one with <paramref name="options"/>.</summary>
    async Task RestartCoreAsync(SpeechSessionOptions options)
    {
        if (this.session is { } old)
        {
            this.session = null;
            await this.StopSessionAsync(old, graceful: true).ConfigureAwait(false);
        }
        try
        {
            this.session = await this.StartSessionAsync(options).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            this.FailEveryone(ex);
            throw;
        }
    }

    /// <summary>Under the gate: nothing could be started again, so everyone's listening ends with a fatal problem.</summary>
    void FailEveryone(Exception ex)
    {
        this.logger.LogWarning(ex, "Listening stopped for everyone");
        var problem = SpeechHeard.Problem(new SpeechRecognitionError(ex.Message, ex), fatal: true);
        SpeechListening[] gone;
        lock (this.sync)
        {
            gone = [.. this.members];
            this.members.Clear();
            this.hearing = [];
        }
        foreach (var listening in gone)
            listening.Inbox.Finish(problem);
        if (gone.Length > 0)
            this.ListeningChanged?.Invoke(this, EventArgs.Empty);
    }

    void Give(SpeechHeard heard)
    {
        foreach (var listening in Volatile.Read(ref this.hearing))
            listening.Inbox.Write(heard);
    }

    void GiveAudio(ReadOnlyMemory<byte> audio)
    {
        foreach (var listening in Volatile.Read(ref this.hearing))
        {
            if (listening.Options.Audio is { } take)
            {
                try
                {
                    take(audio);
                }
                catch (Exception ex)
                {
                    this.logger.LogDebug(ex, "A listener taking the audio");
                }
            }
        }
    }

    /// <summary>Under the gate: access asked, the ear picked, the microphone and the recognizer started. Nothing left on if it throws.</summary>
    async Task<Session> StartSessionAsync(SpeechSessionOptions options)
    {
        var access = await this.ears.RequestAccessAsync().ConfigureAwait(false);
        if (access != AccessState.Available)
            throw new SpeechUnavailableException(access);
        var ear = this.ears.Pick();
        var recognition = options.ToRecognition(this.ears.InputDevices);
        var session = new Session(this, ear, options, this.time.GetUtcNow());
        session.Attach();
        try
        {
            if (ear.Pumped)
            {
                var raw = await ear.Source!.StartCaptureAsync(new AudioCaptureOptions { Processing = recognition.AudioProcessing, InputDevices = recognition.InputDevices }).ConfigureAwait(false);
                session.SourceOpen = true;
                Pipe? pipe = null;
                if (options.Words)
                {
                    // Never paused: the recognizer reads as it goes, and the microphone mustn't wait for it.
                    pipe = new Pipe(new PipeOptions(pauseWriterThreshold: 0, resumeWriterThreshold: 0, useSynchronizationContext: false));
                    ear.Feed!.Hand(pipe.Reader.AsStream());
                }
                session.Pump = Task.Run(() => this.PumpAsync(session, raw, pipe?.Writer));
                if (options.Words)
                    await session.StartRecognizerAsync(recognition).ConfigureAwait(false);
            }
            else
            {
                await session.StartRecognizerAsync(recognition).ConfigureAwait(false);
            }
        }
        catch
        {
            await this.StopSessionAsync(session, graceful: false).ConfigureAwait(false);
            throw;
        }
        session.Watch = Task.Run(() => this.WatchAsync(session));
        this.logger.LogDebug("Listening with {Recognizer} ({Options})", ear.Recognizer.GetType().Name, options);
        return session;
    }

    /// <summary>
    /// Under the gate: the microphone stopped first, so what it had reaches the recognizer and anyone taking the audio;
    /// then the recognizer, which works out the phrase it has. Gracefully, it's given time to (<see cref="DrainFor"/>,
    /// <see cref="PlatformSettle"/>) while everyone still listening hears it.
    /// </summary>
    async Task StopSessionAsync(Session session, bool graceful)
    {
        session.Stopping = true;
        var ear = session.Ear;
        if (ear.Pumped)
        {
            if (session.SourceOpen)
            {
                try
                {
                    await ear.Source!.StopCaptureAsync().ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    this.logger.LogDebug(ex, "Stopping the microphone");
                }
            }
            if (session.Pump is { } pump)
            {
                try
                {
                    await pump.WaitAsync(TimeSpan.FromSeconds(1), this.time).ConfigureAwait(false);
                }
                catch (TimeoutException)
                {
                    session.Cancel.Cancel();
                }
            }
            if (session.RecognizerStarted && graceful)
                await this.UntilAsync(() => !ear.Recognizer.IsListening, DrainFor).ConfigureAwait(false);
        }
        if (session.RecognizerStarted)
        {
            try
            {
                await ear.Recognizer.Stop().WaitAsync(StopLongest, this.time).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                this.logger.LogWarning("The recognizer didn't stop within {Longest}: taken as stopped", StopLongest);
            }
            catch (Exception ex)
            {
                this.logger.LogDebug(ex, "Stopping the recognizer");
            }
            if (graceful && !ear.Pumped)
                await Task.Delay(PlatformSettle, this.time).ConfigureAwait(false);
            this.ears.Stopped(ear);
        }
        session.Cancel.Cancel();
        session.Detach();
        this.LevelChanged?.Invoke(this, 0);
    }

    async Task UntilAsync(Func<bool> done, TimeSpan longest)
    {
        var until = this.time.GetUtcNow() + longest;
        while (!done() && this.time.GetUtcNow() < until)
            await Task.Delay(TimeSpan.FromMilliseconds(25), this.time).ConfigureAwait(false);
    }

    /// <summary>The microphone read once, a fifth of a second at a time, for the recognizer and for anyone taking the audio.</summary>
    async Task PumpAsync(Session session, Stream raw, PipeWriter? into)
    {
        var buffer = new byte[ReadSize];
        try
        {
            int read;
            while ((read = await raw.ReadAsync(buffer, session.Cancel.Token).ConfigureAwait(false)) > 0)
            {
                var chunk = buffer.AsMemory(0, read);
                if (into != null)
                    await into.WriteAsync(chunk).ConfigureAwait(false);
                this.GiveAudio(chunk);
            }
        }
        catch (Exception ex)
        {
            // Stopped (the microphone's stream closed under the read), or called off.
            this.logger.LogDebug(ex, "Reading the microphone ended");
        }
        finally
        {
            if (into != null)
                await into.CompleteAsync().ConfigureAwait(false);
        }
        if (!session.Stopping)
            _ = this.EndedAsync(session);
    }

    /// <summary>Looks at the recognizer now and then, to notice one that stopped by itself.</summary>
    async Task WatchAsync(Session session)
    {
        try
        {
            while (!session.Stopping)
            {
                await Task.Delay(WatchEvery, this.time, session.Cancel.Token).ConfigureAwait(false);
                if (!session.Stopping && session.RecognizerStarted && !session.Ear.Recognizer.IsListening)
                {
                    await this.EndedAsync(session).ConfigureAwait(false);
                    return;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Stopped.
        }
    }

    /// <summary>
    /// The session stopped by itself (its audio ended, or the recognizer gave up): what it had is finished, and for whoever's
    /// still listening another is started, unless they keep ending as they start.
    /// </summary>
    async Task EndedAsync(Session ended)
    {
        await this.gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!ReferenceEquals(this.session, ended) || ended.Stopping)
                return;
            this.session = null;
            this.logger.LogDebug("Listening ended by itself");
            await this.StopSessionAsync(ended, graceful: true).ConfigureAwait(false);
            if (this.Count == 0)
                return;
            this.quickEnds = this.time.GetUtcNow() - ended.StartedAt < ShortLived ? this.quickEnds + 1 : 0;
            if (this.quickEnds >= MostQuickEnds)
            {
                this.FailEveryone(new SpeechUnavailableException(ended.LastError?.Message ?? SpeechText.Stopped));
                return;
            }
            try
            {
                this.session = await this.StartSessionAsync(SpeechSessionOptions.Combine(this.Asks())).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                this.FailEveryone(ex);
            }
        }
        catch (Exception ex)
        {
            this.logger.LogDebug(ex, "Starting listening again");
        }
        finally
        {
            this.gate.Release();
        }
    }

    /// <summary>One run of the microphone and recognizer underneath, from its start to its stop.</summary>
    sealed class Session(SpeechListeners owner, SpeechEar ear, SpeechSessionOptions options, DateTimeOffset startedAt)
    {
        readonly EventHandler<SpeechRecognitionResult> onResult = (_, result) => owner.Give(SpeechHeard.Words(result.Text, result.IsFinal));
        readonly EventHandler<double> onLevel = (_, level) => owner.LevelChanged?.Invoke(owner, level);
        EventHandler<SpeechRecognitionError>? onError;

        public SpeechEar Ear { get; } = ear;

        public SpeechSessionOptions Options { get; } = options;

        public DateTimeOffset StartedAt { get; } = startedAt;

        public CancellationTokenSource Cancel { get; } = new();

        public Task? Pump { get; set; }

        public Task? Watch { get; set; }

        public bool SourceOpen { get; set; }

        public bool RecognizerStarted { get; private set; }

        public volatile bool Stopping;

        /// <summary>The last problem the recognizer had: said if listening has to give up.</summary>
        public SpeechRecognitionError? LastError { get; private set; }

        public void Attach()
        {
            this.onError = (_, error) =>
            {
                this.LastError = error;
                owner.logger.LogDebug(error.Exception, "The recognizer: {Message}", error.Message);
                owner.Give(SpeechHeard.Problem(error, fatal: false));
            };
            this.Ear.Recognizer.ResultReceived += this.onResult;
            this.Ear.Recognizer.Error += this.onError;
            if (this.Ear.Pumped)
                this.Ear.Source!.InputLevelChanged += this.onLevel;
            else
                this.Ear.Recognizer.InputLevelChanged += this.onLevel;
        }

        public void Detach()
        {
            this.Ear.Recognizer.ResultReceived -= this.onResult;
            this.Ear.Recognizer.Error -= this.onError;
            if (this.Ear.Pumped)
                this.Ear.Source!.InputLevelChanged -= this.onLevel;
            else
                this.Ear.Recognizer.InputLevelChanged -= this.onLevel;
        }

        /// <summary>SPERR_SPEECH_PRIVACY_POLICY_NOT_ACCEPTED: Windows' Online speech recognition is off.</summary>
        const int SpeechPrivacyNotAccepted = unchecked((int)0x80045509);

        public async Task StartRecognizerAsync(SpeechRecognitionOptions recognition)
        {
            owner.ears.Started(this.Ear);
            try
            {
                await this.Ear.Recognizer.Start(recognition).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex.HResult == SpeechPrivacyNotAccepted)
            {
                // Windows' recognizer with Online speech recognition off: a setting the person can change, said as such,
                // rather than a microphone that couldn't be used.
                owner.ears.Stopped(this.Ear);
                throw new SpeechUnavailableException(SpeechText.WindowsSpeechOff);
            }
            catch
            {
                owner.ears.Stopped(this.Ear);
                throw;
            }
            this.RecognizerStarted = true;
        }
    }
}
