using System.IO.Pipelines;
using Microsoft.Extensions.Logging.Abstractions;
using Notcho.Services;
using Shiny;
using Shiny.Audio;
using Shiny.Speech;

namespace Notcho.Core.Tests;

/// <summary>
/// A recognizer as the shared listening sees one, without a microphone: it hears what the test says, can be slow or
/// fail to start, finishes a phrase as it stops, and stops by itself when told to. Given a feed, it reads it as Parakeet
/// and Whisper do, and finishes when its audio ends.
/// </summary>
sealed class FakeRecognizer : ISpeechToTextService
{
    int starts;
    int stops;
    Task? reading;

    public FakeRecognizer(SpeechFeed? feed = null) => this.Feed = feed;

    public SpeechFeed? Feed { get; }

    public bool IsSupported => true;

    public bool IsListening { get; private set; }

    public bool IsInputAnalysisSupported => true;

    public int Starts => Volatile.Read(ref this.starts);

    public int Stops => Volatile.Read(ref this.stops);

    /// <summary>Starting waits for this, when set: a start that takes a while, for several to arrive meanwhile.</summary>
    public TaskCompletionSource? Hold { get; set; }

    /// <summary>Starting throws this, when set.</summary>
    public Exception? FailStart { get; set; }

    /// <summary>Stopping never finishes, when set: as Windows' continuous recognition has been seen to do.</summary>
    public bool StopHangs { get; set; }

    /// <summary>Said as it stops, final: the phrase it was hearing, as Parakeet and Whisper finish it.</summary>
    public string? FinalOnStop { get; set; }

    /// <summary>How many bytes of audio it has read from its feed.</summary>
    public long Read { get; private set; }

    /// <summary>The options it was last started with.</summary>
    public SpeechRecognitionOptions? Options { get; private set; }

    public event EventHandler<SpeechRecognitionResult>? ResultReceived;
    public event EventHandler<SpeechRecognitionError>? Error;
    public event EventHandler<double>? InputLevelChanged;

    public event EventHandler<string>? KeywordHeard
    {
        add { }
        remove { }
    }

    public Task<AccessState> RequestAccess() => Task.FromResult(AccessState.Available);

    public async Task Start(SpeechRecognitionOptions? options = null)
    {
        Interlocked.Increment(ref this.starts);
        if (this.Hold is { } hold)
            await hold.Task;
        if (this.FailStart is { } fail)
            throw fail;
        if (this.IsListening)
            throw new InvalidOperationException("Already listening.");
        this.Options = options;
        this.IsListening = true;
        if (this.Feed != null)
        {
            var stream = await this.Feed.StartCaptureAsync(AudioCaptureOptions.None);
            this.reading = Task.Run(() => this.ReadAsync(stream));
        }
    }

    async Task ReadAsync(Stream stream)
    {
        var buffer = new byte[640];
        int read;
        while ((read = await stream.ReadAsync(buffer)) > 0)
            this.Read += read;
        // Its audio ended: the phrase it has, then it stops by itself.
        this.Finish();
        this.IsListening = false;
    }

    public async Task Stop()
    {
        if (!this.IsListening)
            return;
        Interlocked.Increment(ref this.stops);
        if (this.StopHangs)
            await Task.Delay(Timeout.Infinite);
        if (this.reading == null)
            this.Finish();
        this.IsListening = false;
        if (this.reading != null)
            await Task.WhenAny(this.reading, Task.Delay(1000));
    }

    void Finish()
    {
        if (this.FinalOnStop is { } last)
        {
            this.FinalOnStop = null;
            this.Say(last, true);
        }
    }

    public void Say(string text, bool isFinal) => this.ResultReceived?.Invoke(this, new SpeechRecognitionResult(text, isFinal));

    public void Level(double level) => this.InputLevelChanged?.Invoke(this, level);

    /// <summary>A passing problem: it goes on listening.</summary>
    public void Trouble(string message) => this.Error?.Invoke(this, new SpeechRecognitionError(message));

    /// <summary>It gives up and stops by itself, saying why.</summary>
    public void Die(string message)
    {
        this.Error?.Invoke(this, new SpeechRecognitionError(message));
        this.IsListening = false;
    }
}

/// <summary>A microphone made of a pipe the test writes into: each capture its own, ended by the test or by stopping it.</summary>
sealed class FakeMicrophone : IAudioSource
{
    readonly Lock gate = new();
    Pipe? pipe;
    int starts;
    int stops;

    public int Starts => Volatile.Read(ref this.starts);

    public int Stops => Volatile.Read(ref this.stops);

    public bool IsCapturing
    {
        get
        {
            lock (this.gate)
                return this.pipe != null;
        }
    }

    public event EventHandler<double>? InputLevelChanged;

    public Task<Stream> StartCaptureAsync(AudioCaptureOptions options, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref this.starts);
        var made = new Pipe(new PipeOptions(pauseWriterThreshold: 0, resumeWriterThreshold: 0, useSynchronizationContext: false));
        lock (this.gate)
            this.pipe = made;
        return Task.FromResult(made.Reader.AsStream());
    }

    public Task StopCaptureAsync()
    {
        Interlocked.Increment(ref this.stops);
        this.End();
        return Task.CompletedTask;
    }

    public void Write(byte[] pcm)
    {
        Pipe? into;
        lock (this.gate)
            into = this.pipe;
        if (into == null)
            return;
        // Never paused (no threshold), so the write completes at once.
        _ = into.Writer.WriteAsync(pcm);
        this.InputLevelChanged?.Invoke(this, 0.5);
    }

    /// <summary>The capture's stream ends (a phone stopped talking, or was let go of).</summary>
    public void End()
    {
        Pipe? ended;
        lock (this.gate)
        {
            ended = this.pipe;
            this.pipe = null;
        }
        ended?.Writer.Complete();
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

/// <summary>What the listening hears with, as the test sets it: an ear that can be swapped (another engine, a phone), access to give or refuse.</summary>
sealed class FakeEars : ISpeechEars
{
    int asks;
    int started;
    int stopped;

    public FakeEars(SpeechEar ear) => this.Ear = ear;

    public SpeechEar Ear { get; set; }

    public AccessState Access { get; set; } = AccessState.Available;

    /// <summary>Picking throws this, when set (no model, say).</summary>
    public Exception? Unavailable { get; set; }

    public int AccessAsks => Volatile.Read(ref this.asks);

    public int StartedCount => Volatile.Read(ref this.started);

    public int StoppedCount => Volatile.Read(ref this.stopped);

    public IReadOnlyList<AudioDevice> InputDevices => [];

    public Task<AccessState> RequestAccessAsync()
    {
        Interlocked.Increment(ref this.asks);
        return Task.FromResult(this.Access);
    }

    public SpeechEar Pick() => this.Unavailable is { } unavailable ? throw unavailable : this.Ear;

    public void Started(SpeechEar ear) => Interlocked.Increment(ref this.started);

    public void Stopped(SpeechEar ear) => Interlocked.Increment(ref this.stopped);
}

/// <summary>Fakes put together: the listening over a recognizer that opens its own microphone, quick timings for the tests.</summary>
static class FakeSpeech
{
    public static SpeechListeners Listeners(ISpeechEars ears) => new(ears, TimeProvider.System, NullLogger.Instance)
    {
        PlatformSettle = TimeSpan.FromMilliseconds(5),
        LeaveGrace = TimeSpan.FromMilliseconds(300),
        DrainFor = TimeSpan.FromSeconds(2),
        WatchEvery = TimeSpan.FromMilliseconds(20),
        ShortLived = TimeSpan.FromMilliseconds(500),
        StopLongest = TimeSpan.FromMilliseconds(300)
    };

    /// <summary>Everything a listening hears, read as it comes, until it ends.</summary>
    public static (List<SpeechHeard> Heard, Task Reading) Read(SpeechListening listening, CancellationToken cancellationToken = default)
    {
        var heard = new List<SpeechHeard>();
        var reading = Task.Run(async () =>
        {
            try
            {
                await foreach (var h in listening.WithCancellation(cancellationToken))
                {
                    lock (heard)
                        heard.Add(h);
                }
            }
            catch (OperationCanceledException)
            {
                // Called off: it left.
            }
        });
        return (heard, reading);
    }

    public static string[] Words(List<SpeechHeard> heard)
    {
        lock (heard)
            return [.. heard.Where(h => h.IsWords).Select(h => h.Text)];
    }

    public static async Task Until(Func<bool> done, int milliseconds = 3000)
    {
        for (var waited = 0; waited < milliseconds && !done(); waited += 10)
            await Task.Delay(10);
        Assert.True(done());
    }
}
