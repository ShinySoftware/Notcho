using System.Text.Json.Serialization.Metadata;
using Microsoft.Extensions.Logging.Abstractions;
using Notcho.Chips;
using Notcho.Deck;
using Notcho.Deck.Modules;
using Notcho.Services;
using Shiny.Audio;

namespace Notcho.Core.Tests;

/// <summary>
/// A paired phone as the computer's microphone: the audio source the recognizers read (frames in, a stream out that ends
/// cleanly), which engine hears it, and the Microphone page's module starting, stopping and letting go of a voice input.
/// </summary>
public class MicrophoneTests
{
    const string Phone = "phone-1";
    const string Other = "phone-2";

    static byte[] Pcm(int bytes, byte value = 7) => Enumerable.Repeat(value, bytes).ToArray();

    static async Task<byte[]> ReadAllAsync(Stream stream)
    {
        using var into = new MemoryStream();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await stream.CopyToAsync(into, cts.Token);
        return into.ToArray();
    }

    [Fact]
    public async Task WhatThePhoneSaysBeforeCaptureStartsIsHeard()
    {
        var mic = new PhoneMicrophone();
        Assert.True(mic.TryBegin(Phone));
        Assert.True(mic.Write(Phone, Pcm(640, 1)));

        var stream = await mic.StartCaptureAsync(AudioCaptureOptions.None);
        Assert.True(mic.Write(Phone, Pcm(640, 2)));
        mic.EndTalk(Phone);

        var heard = await ReadAllAsync(stream);
        Assert.Equal(Pcm(640, 1).Concat(Pcm(640, 2)), heard);
        // Ended talking, still attached until let go of.
        Assert.True(mic.IsAttached);
        Assert.False(mic.IsTalking);
    }

    [Fact]
    public async Task LettingGoEndsEveryCapture()
    {
        var mic = new PhoneMicrophone();
        mic.TryBegin(Phone);
        var stream = await mic.StartCaptureAsync(AudioCaptureOptions.None);
        mic.Write(Phone, Pcm(320));

        mic.Detach(Phone);

        Assert.Equal(320, (await ReadAllAsync(stream)).Length);
        Assert.False(mic.IsAttached);
        Assert.Null(mic.Owner);
    }

    [Fact]
    public async Task ACaptureWhileQuietWaitsForTheNextTalk()
    {
        var mic = new PhoneMicrophone();
        mic.TryBegin(Phone);
        mic.EndTalk(Phone);

        // The Assistant listening again while it reads its reply: nothing comes until the phone talks.
        var stream = await mic.StartCaptureAsync(AudioCaptureOptions.None);
        var read = ReadAllAsync(stream);
        await Task.Delay(50);
        Assert.False(read.IsCompleted);

        mic.TryBegin(Phone);
        mic.Write(Phone, Pcm(100));
        mic.EndTalk(Phone);
        Assert.Equal(100, (await read).Length);
    }

    [Fact]
    public async Task ACaptureStartedWithNoPhoneEndsAtOnce()
    {
        var mic = new PhoneMicrophone();
        var stream = await mic.StartCaptureAsync(AudioCaptureOptions.None);
        Assert.Empty(await ReadAllAsync(stream));
    }

    [Fact]
    public async Task CapturesStopInTheOrderTheyStarted()
    {
        var mic = new PhoneMicrophone();
        mic.TryBegin(Phone);
        var first = await mic.StartCaptureAsync(AudioCaptureOptions.None);
        mic.EndTalk(Phone);
        // A recognizer starting again before the last one has said it stopped.
        mic.TryBegin(Phone);
        var second = await mic.StartCaptureAsync(AudioCaptureOptions.None);

        await mic.StopCaptureAsync();
        mic.Write(Phone, Pcm(64));
        mic.EndTalk(Phone);

        Assert.Empty(await ReadAllAsync(first));
        Assert.Equal(64, (await ReadAllAsync(second)).Length);
    }

    [Fact]
    public void OnePhoneTalksAtATime()
    {
        var mic = new PhoneMicrophone();
        Assert.True(mic.TryBegin(Phone));
        Assert.False(mic.TryBegin(Other));
        Assert.False(mic.Write(Other, Pcm(10)));

        // Quiet, another phone takes over.
        mic.EndTalk(Phone);
        Assert.True(mic.TryBegin(Other));
        Assert.Equal(Other, mic.Owner);
        Assert.False(mic.Write(Phone, Pcm(10)));
    }

    [Fact]
    public void NothingIsHeardWhileNotTalking()
    {
        var mic = new PhoneMicrophone();
        Assert.False(mic.Write(Phone, Pcm(10)));
        mic.TryBegin(Phone);
        mic.EndTalk(Phone);
        Assert.False(mic.Write(Phone, Pcm(10)));
    }

    [Fact]
    public void TheLevelFollowsWhatsSent()
    {
        var mic = new PhoneMicrophone();
        var levels = new List<double>();
        mic.InputLevelChanged += (_, level) => levels.Add(level);
        mic.TryBegin(Phone);
        var loud = new byte[640];
        for (var i = 0; i < loud.Length; i += 2)
        {
            loud[i] = 0xFF;
            loud[i + 1] = 0x3F;
        }
        mic.Write(Phone, loud);
        mic.EndTalk(Phone);

        Assert.True(levels[0] > 0.5);
        Assert.Equal(0, levels[^1]);
    }

    [Theory]
    [InlineData(SpeechEngine.Parakeet, true, true, SpeechEngine.Parakeet)]
    [InlineData(SpeechEngine.Whisper, true, true, SpeechEngine.Whisper)]
    [InlineData(SpeechEngine.Whisper, true, false, SpeechEngine.Parakeet)]
    [InlineData(SpeechEngine.Parakeet, false, true, SpeechEngine.Whisper)]
    [InlineData(SpeechEngine.Platform, true, true, SpeechEngine.Parakeet)]
    [InlineData(SpeechEngine.Platform, false, true, SpeechEngine.Whisper)]
    [InlineData(SpeechEngine.Platform, false, false, null)]
    public void APhoneIsHeardByAModelOnThisComputer(SpeechEngine picked, bool parakeet, bool whisper, SpeechEngine? expected)
        => Assert.Equal(expected, SpeechToText.ForPhone(picked, parakeet, whisper));

    // ---- The module ----------------------------------------------------------------------------

    sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 18, 9, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => this.Now;
    }

    sealed class FakePeer(string deviceId) : IDeckPeer
    {
        public List<MicrophoneFrame> Sent { get; } = [];

        public string DeviceId => deviceId;

        public string DeviceName => deviceId;

        public ValueTask SendAsync<T>(T frame, JsonTypeInfo<T> type)
        {
            if (frame is MicrophoneFrame mic)
                this.Sent.Add(mic);
            return ValueTask.CompletedTask;
        }

        public async IAsyncEnumerable<T> ReceiveAsync<T>(JsonTypeInfo<T> type)
        {
            await Task.CompletedTask;
            yield break;
        }

        public MicrophoneFrame? Last(string kind) => this.Sent.LastOrDefault(f => f.T == kind);
    }

    /// <summary>A voice input as Dictation is: listening from its start until it's stopped, reading what it hears.</summary>
    sealed class FakeInput(PhoneMicrophone mic) : IVoiceInput
    {
        Stream? stream;
        Task<byte[]>? reading;

        public string Id => "dictation";

        public string Name => "Dictation";

        public bool CanStartRemotely => true;

        public string? RemoteProblem { get; set; }

        public bool IsListening { get; set; }

        public int Starts { get; private set; }

        public int Stops { get; private set; }

        public byte[] Heard { get; private set; } = [];

        public Task LetGoAsync() => Task.CompletedTask;

        public async Task StartRemotelyAsync()
        {
            this.Starts++;
            this.IsListening = true;
            this.stream = await mic.StartCaptureAsync(AudioCaptureOptions.None);
            this.reading = ReadAllAsync(this.stream);
        }

        public async Task StopRemotelyAsync()
        {
            this.Stops++;
            this.IsListening = false;
            await mic.StopCaptureAsync();
            if (this.reading != null)
                this.Heard = await this.reading;
        }
    }

    static (MicrophoneModule Module, PhoneMicrophone Mic, FakeInput Input, Clock Clock) Module(Func<SpeechEngine?>? engine = null)
    {
        var mic = new PhoneMicrophone();
        var input = new FakeInput(mic);
        var clock = new Clock();
        var module = new MicrophoneModule(mic, [input], engine ?? (() => SpeechEngine.Parakeet), "Microphone", "Needs a model", clock, NullLogger.Instance);
        return (module, mic, input, clock);
    }

    static MicrophoneFrame Audio(byte[] pcm) => new(MicrophoneMessages.Audio, Audio: Convert.ToBase64String(pcm));

    [Fact]
    public async Task HoldingTheButtonTalksToTheInput()
    {
        var (module, mic, input, _) = Module();
        var peer = new FakePeer(Phone);
        var phone = new MicrophoneModule.Connection(peer);

        await module.OnFrameAsync(phone, new MicrophoneFrame(MicrophoneMessages.Start, Input: "dictation"));
        Assert.Equal(1, input.Starts);
        Assert.Equal(Phone, mic.Owner);
        Assert.Equal("dictation", peer.Last(MicrophoneMessages.Talking)?.Input);

        await module.OnFrameAsync(phone, Audio(Pcm(3200, 3)));
        await module.OnFrameAsync(phone, Audio(Pcm(3200, 4)));
        await module.OnFrameAsync(phone, new MicrophoneFrame(MicrophoneMessages.Stop));

        Assert.Equal(1, input.Stops);
        Assert.Equal(Pcm(3200, 3).Concat(Pcm(3200, 4)), input.Heard);
        Assert.False(mic.IsTalking);

        // The input's done with the phone: it isn't the microphone any more.
        await module.CheckAsync(phone);
        Assert.False(mic.IsAttached);
    }

    [Fact]
    public async Task APhoneGoneMidWordStopsTheInputAndLetsGo()
    {
        var (module, mic, input, _) = Module();
        var phone = new MicrophoneModule.Connection(new FakePeer(Phone));
        await module.OnFrameAsync(phone, new MicrophoneFrame(MicrophoneMessages.Start, Input: "dictation"));
        await module.OnFrameAsync(phone, Audio(Pcm(1600)));

        await module.LeaveAsync(phone);

        // What was said is used, as letting go does.
        Assert.Equal(1, input.Stops);
        Assert.Equal(1600, input.Heard.Length);
        Assert.False(mic.IsAttached);
    }

    [Fact]
    public async Task APhoneThatGoesQuietIsStopped()
    {
        var (module, mic, input, clock) = Module();
        var peer = new FakePeer(Phone);
        var phone = new MicrophoneModule.Connection(peer);
        await module.OnFrameAsync(phone, new MicrophoneFrame(MicrophoneMessages.Start, Input: "dictation"));

        clock.Now += MicrophoneModule.QuietFor;
        await module.CheckAsync(phone);

        Assert.Equal(1, input.Stops);
        Assert.Equal(MicrophoneStops.Quiet, peer.Last(MicrophoneMessages.Stopped)?.Why);
        Assert.False(mic.IsAttached);
    }

    [Fact]
    public async Task AnInputThatStopsOnTheComputerIsSaid()
    {
        var (module, _, input, clock) = Module();
        var peer = new FakePeer(Phone);
        var phone = new MicrophoneModule.Connection(peer);
        await module.OnFrameAsync(phone, new MicrophoneFrame(MicrophoneMessages.Start, Input: "dictation"));

        // Esc on the computer, say: it isn't listening, while the phone still talks.
        input.IsListening = false;
        clock.Now += MicrophoneModule.StartGrace;
        await module.OnFrameAsync(phone, Audio(Pcm(320)));
        await module.CheckAsync(phone);

        Assert.Equal(MicrophoneStops.Ended, peer.Last(MicrophoneMessages.Stopped)?.Why);
    }

    [Fact]
    public async Task AnInputThatIsntReadyIsntStarted()
    {
        var (module, mic, input, _) = Module();
        input.RemoteProblem = "Dictation is off";
        var peer = new FakePeer(Phone);
        var phone = new MicrophoneModule.Connection(peer);

        await module.OnFrameAsync(phone, new MicrophoneFrame(MicrophoneMessages.Start, Input: "dictation"));

        Assert.Equal(0, input.Starts);
        Assert.False(mic.IsAttached);
        Assert.Equal(MicrophoneStops.NotReady, peer.Last(MicrophoneMessages.Stopped)?.Why);
        var status = peer.Last(MicrophoneMessages.Status);
        Assert.False(status?.Inputs?.Single().Ready);
        Assert.Equal("Dictation is off", status?.Inputs?.Single().Message);
    }

    [Fact]
    public async Task WithoutAModelNothingCanBeTalkedTo()
    {
        var (module, _, input, _) = Module(() => null);
        var peer = new FakePeer(Phone);
        var phone = new MicrophoneModule.Connection(peer);

        await module.CheckAsync(phone);
        await module.OnFrameAsync(phone, new MicrophoneFrame(MicrophoneMessages.Start, Input: "dictation"));

        var status = peer.Sent.First(f => f.T == MicrophoneMessages.Status);
        Assert.Equal("Needs a model", status.Message);
        Assert.Equal("Needs a model", status.Inputs?.Single().Message);
        Assert.Equal(0, input.Starts);
    }

    [Fact]
    public async Task TheStatusIsSentOnlyWhenItChanges()
    {
        var (module, _, input, _) = Module();
        var peer = new FakePeer(Phone);
        var phone = new MicrophoneModule.Connection(peer);

        await module.CheckAsync(phone);
        await module.CheckAsync(phone);
        input.RemoteProblem = "Off";
        await module.CheckAsync(phone);

        Assert.Equal(2, peer.Sent.Count(f => f.T == MicrophoneMessages.Status));
        Assert.Equal("parakeet", peer.Sent[0].Engine);
    }

    [Fact]
    public async Task ASecondPhoneIsToldAnotherIsTalking()
    {
        var (module, _, input, _) = Module();
        var first = new MicrophoneModule.Connection(new FakePeer(Phone));
        var secondPeer = new FakePeer(Other);
        var second = new MicrophoneModule.Connection(secondPeer);

        await module.OnFrameAsync(first, new MicrophoneFrame(MicrophoneMessages.Start, Input: "dictation"));
        await module.OnFrameAsync(second, new MicrophoneFrame(MicrophoneMessages.Start, Input: "dictation"));

        Assert.Equal(1, input.Starts);
        Assert.Equal(MicrophoneStops.Busy, secondPeer.Last(MicrophoneMessages.Stopped)?.Why);
    }

    [Fact]
    public void OnlyInputsThatCanBeStartedRemotelyAreOffered()
    {
        var mic = new PhoneMicrophone();
        var module = new MicrophoneModule(mic, [new KeyOnly()], () => SpeechEngine.Parakeet, "Microphone", "", new Clock(), NullLogger.Instance);
        Assert.False(module.IsShown);
        Assert.Equal(MicrophoneGrant.GrantId, module.Grant);
    }

    /// <summary>An input that only listens on its key (the Teleprompter): every remote member left to the defaults.</summary>
    sealed class KeyOnly : IVoiceInput
    {
        public string Id => "prompter";

        public bool IsListening => false;

        public Task LetGoAsync() => Task.CompletedTask;
    }
}
