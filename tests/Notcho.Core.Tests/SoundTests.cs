using Microsoft.Extensions.Logging.Abstractions;
using Notcho.Lighting;
using Notcho.Platform;
using Notcho.Services;

namespace Notcho.Core.Tests;

/// <summary>
/// Hearing the computer: the analyser's bands, levels and beats from made-up sound, the shared capture's joining and
/// leaving, the artwork's colours for the lights, and what the lights are sent as the music plays.
/// </summary>
public class SoundTests
{
    const int Rate = 48_000;

    static float[] Sine(double hz, double seconds, double amplitude)
        => Enumerable.Range(0, (int)(seconds * Rate)).Select(i => (float)(amplitude * Math.Sin(2 * Math.PI * hz * i / Rate))).ToArray();

    static int Loudest(SoundFrame frame) => Array.IndexOf(frame.Bands, frame.Bands.Max());

    [Fact]
    public void AFrameComesAtEveryHopOnceTheWindowHasFilled()
    {
        var analyser = new SoundAnalyser(Rate);
        Assert.Same(SoundFrame.Silence, analyser.Latest);
        var made = analyser.Feed(new float[Rate]);
        Assert.Equal((Rate - SoundAnalyser.WindowSize) / SoundAnalyser.Hop + 1, made);
        Assert.Equal(made, analyser.Latest.Number);
    }

    [Fact]
    public void ANoteLightsItsOwnBand()
    {
        var low = new SoundAnalyser(Rate);
        low.Feed(Sine(100, 1, 0.5));
        var high = new SoundAnalyser(Rate);
        high.Feed(Sine(5000, 1, 0.5));

        Assert.True(Loudest(low.Latest) < 6, $"100 Hz lit band {Loudest(low.Latest)}");
        Assert.True(Loudest(high.Latest) > 18, $"5 kHz lit band {Loudest(high.Latest)}");
        Assert.Equal(SoundAnalyser.WavePoints, high.Latest.Wave.Length);
        Assert.True(high.Latest.IsSounding);
    }

    [Fact]
    public void AQuietSongMovesAsMuchAsALoudOne()
    {
        var quiet = new SoundAnalyser(Rate);
        quiet.Feed(Sine(440, 1, 0.03));
        var loud = new SoundAnalyser(Rate);
        loud.Feed(Sine(440, 1, 0.9));

        Assert.InRange(quiet.Latest.Bands.Max(), 0.9f, 1f);
        Assert.InRange(loud.Latest.Bands.Max(), 0.9f, 1f);
        Assert.InRange(quiet.Latest.Level, 0.8f, 1f);
    }

    [Fact]
    public void SilenceIsQuietAndHasNoBeats()
    {
        var analyser = new SoundAnalyser(Rate);
        analyser.Feed(new float[Rate * 2]);
        Assert.False(analyser.Latest.IsSounding);
        Assert.Equal(0, analyser.Latest.Beats);
        Assert.All(analyser.Latest.Bands, b => Assert.Equal(0, b));
    }

    [Fact]
    public void AKickTwiceASecondIsABeatEachTime()
    {
        // Six seconds of a quiet hum with a 60 Hz thump every half second.
        var samples = new float[Rate * 6];
        var random = new Random(4);
        for (var i = 0; i < samples.Length; i++)
        {
            var intoBeat = i % (Rate / 2);
            var kick = intoBeat < Rate / 10 ? Math.Sin(2 * Math.PI * 60 * intoBeat / Rate) * Math.Exp(-intoBeat / (Rate * 0.03)) : 0;
            samples[i] = (float)(0.6 * kick + 0.02 * (random.NextDouble() - 0.5));
        }
        var analyser = new SoundAnalyser(Rate);
        analyser.Feed(samples);

        // The first half second is spent learning what's normal; a beat is never counted twice.
        Assert.InRange(analyser.Latest.Beats, 9, 12);
    }

    [Fact]
    public void ArtworkGivesItsColoursMostFirstAndGreyGivesNone()
    {
        static byte[] Pixels(params (byte R, byte G, byte B, int Count)[] runs)
            => runs.SelectMany(r => Enumerable.Repeat(new[] { r.R, r.G, r.B, (byte)255 }, r.Count).SelectMany(p => p)).ToArray();

        var palette = ArtworkAccent.Palette(Pixels((200, 30, 30, 60), (30, 40, 210, 30), (128, 128, 128, 200)));
        Assert.Equal(2, palette.Count);
        Assert.True(palette[0].Red > palette[0].Blue, "red, the most of it, comes first");
        Assert.True(palette[1].Blue > palette[1].Red);

        Assert.Empty(ArtworkAccent.Palette(Pixels((128, 128, 128, 100), (250, 250, 250, 50))));
    }

    static readonly Light Bulb = new("hue", "1", "Bulb", LightCapabilities.OnOff | LightCapabilities.Brightness | LightCapabilities.Color | LightCapabilities.Transitions);
    static readonly Light Strip = new("govee", "AA", "Strip", LightCapabilities.OnOff | LightCapabilities.Brightness | LightCapabilities.Color);
    static readonly Light KeyLight = new("elgato", "k", "Key Light", LightCapabilities.OnOff | LightCapabilities.Brightness | LightCapabilities.ColorTemperature);

    static SoundFrame Frame(float level, float bass, long beats) => new([], [], level, bass, beats, 1);

    [Fact]
    public void ColourLightsTakeTheBeatsColourAndNeighboursDiffer()
    {
        var palette = LightsMusicPlan.Fallback;
        var first = LightsMusicPlan.For(Bulb, 0, Frame(0.8f, 1, 0), palette, 0.7);
        var second = LightsMusicPlan.For(Strip, 1, Frame(0.8f, 1, 0), palette, 0.7);
        var nextBeat = LightsMusicPlan.For(Bulb, 0, Frame(0.8f, 1, 1), palette, 0.7);

        Assert.Equal(palette[0], first.Color);
        Assert.Equal(palette[1], second.Color);
        Assert.Equal(palette[1], nextBeat.Color);
        Assert.Equal(1, first.Brightness);
        // Hue fades itself to each step; Govee is sent each one as it comes.
        Assert.Equal(LightsMusicPlan.Fade, first.Transition);
        Assert.Equal(TimeSpan.Zero, second.Transition);
    }

    [Fact]
    public void AWhiteLightOnlyPulsesAndQuietRestsAtTheFloor()
    {
        var pulse = LightsMusicPlan.For(KeyLight, 0, Frame(0.9f, 1, 3), LightsMusicPlan.Fallback, 1);
        Assert.Null(pulse.Color);
        Assert.Null(pulse.ColorTemperatureKelvin);
        Assert.Equal(1, pulse.Brightness);

        var quiet = LightsMusicPlan.For(Bulb, 0, SoundFrame.Silence, LightsMusicPlan.Fallback, 1);
        Assert.Equal(LightsMusicPlan.Floor(1), quiet.Brightness!.Value, 0.03);
        Assert.True(LightsMusicPlan.Floor(LightsMusicPlan.MinimumIntensity) > LightsMusicPlan.Floor(1), "gentle stays brighter between beats");
    }

    [Fact]
    public void NoArtworkColoursFallBackToTheNotchsOwn()
    {
        Assert.Same(LightsMusicPlan.Fallback, LightsMusicPlan.Palette([]));
        Assert.Equal(new RgbColor(1, 2, 3), LightsMusicPlan.Palette([new ScreenColour(1, 2, 3)])[0]);
    }

    [Fact]
    public async Task ASpacedLightIsSentOnlyTheLatestAndNoSooner()
    {
        var sent = new List<(LightCommand Command, long At)>();
        var sender = new LightsSender((_, command) =>
        {
            lock (sent)
                sent.Add((command, Environment.TickCount64));
            return Task.CompletedTask;
        }, NullLogger.Instance, _ => TimeSpan.FromMilliseconds(150));

        sender.Post("hue:1", LightCommand.Dim(0.2));
        for (var i = 0; i < 50 && sent.Count == 0; i++)
            await Task.Delay(5);
        sender.Post("hue:1", LightCommand.Dim(0.5));
        sender.Post("hue:1", LightCommand.Dim(0.9));
        for (var i = 0; i < 100 && sender.IsBusy; i++)
            await Task.Delay(20);

        Assert.Equal(2, sent.Count);
        Assert.Equal(0.2, sent[0].Command.Brightness);
        Assert.Equal(0.9, sent[1].Command.Brightness);
        Assert.True(sent[1].At - sent[0].At >= 130, $"sent {sent[1].At - sent[0].At} ms apart");
    }

    [Fact]
    public async Task EveryoneSharesOneCaptureWhichStopsAfterTheLastLeaves()
    {
        var head = new FakeSound();
        var clock = new ManualClock();
        var sound = new ComputerSound([head], clock, NullLogger<ComputerSound>.Instance);

        var tab = await sound.ListenAsync();
        var lights = await sound.ListenAsync();
        Assert.Equal(1, head.Started);
        Assert.True(sound.IsHearing);

        head.Play(Sine(440, 0.5, 0.5));
        Assert.True(sound.Latest.IsSounding);

        await tab.DisposeAsync();
        await lights.DisposeAsync();
        // It lingers for one coming straight back.
        Assert.True(sound.IsHearing);
        var back = await sound.ListenAsync();
        clock.Fire();
        Assert.True(sound.IsHearing);
        Assert.Equal(1, head.Started);

        await back.DisposeAsync();
        clock.Fire();
        for (var i = 0; i < 50 && sound.IsHearing; i++)
            await Task.Delay(10);
        Assert.False(sound.IsHearing);
        Assert.Equal(1, head.Stopped);
        Assert.Same(SoundFrame.Silence, sound.Latest);
    }

    [Fact]
    public async Task ACaptureThatCantStartSaysWhyAndLeavesNobodyJoined()
    {
        var head = new FakeSound { Refuse = true };
        var sound = new ComputerSound([head], new ManualClock(), NullLogger<ComputerSound>.Instance);

        await Assert.ThrowsAsync<InvalidOperationException>(() => sound.ListenAsync());
        Assert.Equal("refused", sound.Problem);
        Assert.False(sound.IsHearing);

        head.Refuse = false;
        await using var joined = await sound.ListenAsync();
        Assert.True(sound.IsHearing);
        Assert.Null(sound.Problem);
    }

    [Fact]
    public async Task TheLightsFollowTheMusicAndArePutBackAfter()
    {
        var (lights, settings) = LightsTests.NewService(new LightsTests.FakeHid());
        await lights.ShowSamplesAsync();
        var lamp = lights.Lights.First(l => l.Supports(LightCapabilities.Color));
        await lights.SetAsync(lamp.Key, LightCommand.White(3000, 0.5));
        var head = new FakeSound();
        var sound = new ComputerSound([head], new ManualClock(), NullLogger<ComputerSound>.Instance);
        var music = LightsTests.NewMusic(lights, settings, sound);

        await music.StartAsync(lamp.Key);
        Assert.True(music.IsOn, music.Problem);
        Assert.NotEmpty(settings.LightsMusicRestore);
        head.Play(Sine(80, 1, 0.8));
        for (var i = 0; i < 100 && lights.StateOf(lamp)?.Color == null; i++)
            await Task.Delay(20);
        Assert.NotNull(lights.StateOf(lamp)?.Color);

        await music.StopAsync();
        Assert.False(music.IsOn);
        Assert.Empty(settings.LightsMusicRestore);
        Assert.Equal(3000, lights.StateOf(lamp)?.ColorTemperatureKelvin);
        Assert.Null(lights.StateOf(lamp)?.Color);
        Assert.Equal(0.5, lights.StateOf(lamp)!.Brightness, 0.01);
        Assert.Equal(1, head.Stopped + (sound.IsHearing ? 1 : 0));
    }

    [Fact]
    public async Task TheMusicWontStartWithoutLightsOrHearing()
    {
        var (lights, settings) = LightsTests.NewService(new LightsTests.FakeHid());
        var music = LightsTests.NewMusic(lights, settings, new ComputerSound([new FakeSound()], new ManualClock(), NullLogger<ComputerSound>.Instance));
        await music.StartAsync();
        Assert.False(music.IsOn);
        Assert.NotNull(music.Problem);
        Assert.Empty(settings.LightsMusicRestore);

        await lights.ShowSamplesAsync();
        var deaf = LightsTests.NewMusic(lights, settings, new ComputerSound([], new ManualClock(), NullLogger<ComputerSound>.Instance));
        Assert.False(deaf.CanSync);
        await deaf.StartAsync();
        Assert.False(deaf.IsOn);
    }

    sealed class FakeSound : IComputerSound
    {
        SoundSamples? samples;

        public int Started { get; private set; }
        public int Stopped { get; private set; }
        public bool Refuse { get; set; }
        public bool IsSupported => true;
        public bool CanHear => true;
        public bool Denied => false;
        public Task RequestAsync() => Task.CompletedTask;

        public void Play(float[] sound) => this.samples?.Invoke(sound, Rate);

        public Task<IComputerSoundCapture> StartAsync(SoundSamples samples, CancellationToken ct)
        {
            if (this.Refuse)
                throw new InvalidOperationException("refused");
            this.Started++;
            this.samples = samples;
            return Task.FromResult<IComputerSoundCapture>(new Capture(this));
        }

        sealed class Capture(FakeSound sound) : IComputerSoundCapture
        {
            public event EventHandler<string?>? Ended
            {
                add { }
                remove { }
            }

            public ValueTask DisposeAsync()
            {
                sound.Stopped++;
                sound.samples = null;
                return ValueTask.CompletedTask;
            }
        }
    }

    /// <summary>A clock whose timers fire only when told to: every one waiting, at once.</summary>
    sealed class ManualClock : TimeProvider
    {
        readonly List<Timer> timers = [];

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new Timer(callback, state, this);
            lock (this.timers)
                this.timers.Add(timer);
            return timer;
        }

        public void Fire()
        {
            Timer[] due;
            lock (this.timers)
            {
                due = [.. this.timers];
                this.timers.Clear();
            }
            foreach (var timer in due)
                timer.Callback(timer.State);
        }

        sealed class Timer(TimerCallback callback, object? state, ManualClock clock) : ITimer
        {
            public TimerCallback Callback => callback;
            public object? State => state;

            public bool Change(TimeSpan dueTime, TimeSpan period) => true;

            public void Dispose()
            {
                lock (clock.timers)
                    clock.timers.Remove(this);
            }

            public ValueTask DisposeAsync()
            {
                this.Dispose();
                return ValueTask.CompletedTask;
            }
        }
    }
}
