using Microsoft.Extensions.Logging;
using Shiny;
using Notcho.Lighting;
using Notcho.Platform;
using Notcho.Views;

namespace Notcho.Services;

/// <summary>
/// The lights following the music: a target's lights pulse with what the computer plays and take the artwork's colours,
/// a new one at each beat (see <see cref="LightsMusicPlan"/>), until it's stopped, when each is put back as it was. What
/// they were doing is written down first (<see cref="LightsSettings.LightsMusicRestore"/>), so a quit or a crash midway is
/// put right at the next launch. It hears through <see cref="ComputerSound"/>, so it's started only from a press (a key,
/// a quick tool, Settings), never on its own, and whether it's on is never a setting: on means hearing the computer.
/// Presentation mode starting stops it, as does the computer no longer being heard.
/// </summary>
/// <remarks>Registered as itself too: the chip's lifecycle asks for it by its class.</remarks>
[Singleton(AsSelf = true)]
public sealed class LightsMusicSync : IChipLifecycle
{
    /// <summary>How often the lights are worked out; each light is sent no faster than it takes them.</summary>
    static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(50);

    /// <summary>The pixels the artwork is shrunk to, a side, before its colours are picked.</summary>
    const int ArtworkSample = 24;

    readonly LightsService lights;
    readonly LightsSettings settings;
    readonly ComputerSound sound;
    readonly INowPlayingService? media;
    readonly IPresentationMode? presentation;
    readonly IDispatcher dispatcher;
    readonly ILogger logger;
    readonly LightsMusicSyncLocalized l;
    readonly SemaphoreSlim gate = new(1, 1);
    readonly LightsSender sender;
    readonly Dictionary<string, LightCommand> sent = [];
    IReadOnlyList<Light> following = [];
    IReadOnlyList<RgbColor> palette = LightsMusicPlan.Fallback;
    IAsyncDisposable? listening;
    CancellationTokenSource? stopping;
    Task running = Task.CompletedTask;

    public LightsMusicSync(LightsService lights, LightsSettings settings, ComputerSound sound, IEnumerable<INowPlayingService> media,
        IEnumerable<IPresentationMode> presentation, IDispatcher dispatcher, ILogger<LightsMusicSync> logger, Notcho.Services.LightsMusicSyncLocalized l)
    {
        this.lights = lights;
        this.settings = settings;
        this.sound = sound;
        this.media = media.FirstOrDefault();
        this.presentation = presentation.FirstOrDefault();
        this.dispatcher = dispatcher;
        this.logger = logger;
        this.l = l;
        this.sender = new LightsSender(this.SendAsync, logger, key => this.following.FirstOrDefault(x => x.Key == key) is { } light ? LightsMusicPlan.Spacing(light) : TimeSpan.Zero);
        if (this.media != null)
            this.media.Changed += (_, _) => this.palette = this.PaletteNow();
        if (this.presentation != null)
            this.presentation.Changed += (_, _) =>
            {
                if (this.IsOn && this.presentation.IsOn)
                    _ = this.StopAsync();
            };
        sound.HearingChanged += (_, _) =>
        {
            if (this.IsOn && !sound.IsHearing)
                _ = this.StopAsync(sound.Problem ?? this.l.StoppedHearing);
        };
    }

    /// <summary>The lights are following the music.</summary>
    public bool IsOn { get; private set; }

    /// <summary>Why it couldn't start, or stopped by itself; null once it starts again.</summary>
    public string? Problem { get; private set; }

    /// <summary>Whether it could start here at all: the computer can hear itself and there are lights.</summary>
    public bool CanSync => this.sound.IsSupported && this.lights.Lights.Count > 0;

    /// <summary>Started, stopped or a problem said. On the main thread.</summary>
    public event EventHandler? Changed;

    /// <summary>Starts it when it's off (on <paramref name="target"/>, else Settings' lights), stops it when it's on.</summary>
    public Task ToggleAsync(string? target = null) => this.IsOn ? this.StopAsync() : this.StartAsync(target);

    /// <summary>
    /// The target's lights follow the music: asks to hear the computer first if it may not yet (and says so, rather than
    /// starting). Throws nothing: what went wrong is <see cref="Problem"/>.
    /// </summary>
    public async Task StartAsync(string? target = null)
    {
        await this.gate.WaitAsync().ConfigureAwait(true);
        try
        {
            if (this.IsOn)
                return;
            this.Problem = await this.BeginAsync(target ?? this.settings.LightsMusicTarget).ConfigureAwait(true);
        }
        finally
        {
            this.gate.Release();
        }
        this.Raise();
    }

    /// <summary>Under the gate: everything starting takes; the problem, or null once it's on.</summary>
    async Task<string?> BeginAsync(string target)
    {
        if (!this.sound.IsSupported)
            return this.l.CantHear;
        if (!this.sound.CanHear)
        {
            await this.sound.RequestAsync().ConfigureAwait(true);
            return this.sound.Denied ? this.l.AllowInSettings : this.l.AllowFirst;
        }
        await this.lights.ReadNowAsync().ConfigureAwait(true);
        var those = this.lights.Resolve(target);
        if (those.Count == 0)
            return this.l.NoLights;

        // Written first: a quit between the change and the record would leave nothing to put them back by.
        var captured = those.Select(light => new LightPutBack(light.Key, this.lights.StateOf(light) is { Reachable: true } state ? state : null)).ToList();
        this.settings.LightsMusicRestore = LightsPresentPlan.Merge(this.settings.LightsMusicRestore, captured);
        try
        {
            this.listening = await this.sound.ListenAsync().ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            this.settings.LightsMusicRestore = [];
            return ex.Message;
        }

        this.following = those;
        this.palette = this.PaletteNow();
        lock (this.sent)
            this.sent.Clear();
        this.stopping = new CancellationTokenSource();
        this.running = Task.Run(() => this.FollowAsync(this.stopping.Token));
        this.IsOn = true;
        Usage.Action("lights.music.on", ("lights", those.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        return null;
    }

    /// <summary>Stops, and puts every light back as it was; <paramref name="problem"/> says why when it stopped by itself.</summary>
    public async Task StopAsync(string? problem = null)
    {
        await this.gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!this.IsOn)
                return;
            this.IsOn = false;
            this.stopping?.Cancel();
            try
            {
                await this.running.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
            this.stopping?.Dispose();
            this.stopping = null;
            if (this.listening is { } listening)
                await listening.DisposeAsync().ConfigureAwait(false);
            this.listening = null;
            // What's on its way lands before the lights are put back, or it would land after and win.
            for (var waited = 0; this.sender.IsBusy && waited < 20; waited++)
                await Task.Delay(50).ConfigureAwait(false);
            this.following = [];
            await this.PutBackAsync(keepFailed: true).ConfigureAwait(false);
            this.Problem = problem;
            Usage.Action("lights.music.off");
        }
        finally
        {
            this.gate.Release();
        }
        this.Raise();
    }

    async Task FollowAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(Tick);
        var intensity = this.settings.LightsMusicIntensity;
        while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
        {
            var frame = this.sound.Latest;
            var palette = this.palette;
            var those = this.following;
            for (var i = 0; i < those.Count; i++)
            {
                var light = those[i];
                var command = LightsMusicPlan.For(light, i, frame, palette, intensity);
                bool same;
                lock (this.sent)
                {
                    same = this.sent.TryGetValue(light.Key, out var before) && before == command;
                    this.sent[light.Key] = command;
                }
                if (!same)
                    this.sender.Post(light.Key, command);
            }
            // A change made in Settings while it runs is taken at once.
            intensity = this.settings.LightsMusicIntensity;
        }
    }

    Task SendAsync(string key, LightCommand command)
        => this.following.FirstOrDefault(x => x.Key == key) is { } light ? this.lights.SetQuietlyAsync(light, command) : Task.CompletedTask;

    /// <summary>The artwork's colours, or the fallback's without artwork (or where the head can't read its pixels).</summary>
    IReadOnlyList<RgbColor> PaletteNow()
    {
        try
        {
            var pixels = this.media?.Artwork is { } artwork ? Ui.Platform.Pixels(artwork, ArtworkSample) : null;
            return LightsMusicPlan.Palette(pixels != null ? ArtworkAccent.Palette(pixels) : []);
        }
        catch (Exception ex)
        {
            this.logger.LogInformation(ex, "Couldn't read the artwork's colours for the lights");
            return LightsMusicPlan.Fallback;
        }
    }

    /// <summary>
    /// Every light in the record back as it was, all at once. A light that couldn't be reached stays in the record, when
    /// <paramref name="keepFailed"/>, for the next launch to try again.
    /// </summary>
    async Task PutBackAsync(bool keepFailed)
    {
        var records = this.settings.LightsMusicRestore.Select(LightsPresentPlan.Parse).OfType<LightPutBack>().ToList();
        if (records.Count == 0)
            return;
        var results = await Task.WhenAll(records.Select(this.PutBackAsync)).ConfigureAwait(false);
        this.settings.LightsMusicRestore = keepFailed ? records.Where((_, i) => !results[i]).Select(LightsPresentPlan.Record).ToArray() : [];
    }

    async Task<bool> PutBackAsync(LightPutBack record)
    {
        try
        {
            await this.lights.SetAsync(record.Key, LightsPresentPlan.PutBack(record.Was)).ConfigureAwait(false);
            return true;
        }
        catch (InvalidOperationException ex)
        {
            this.logger.LogWarning(ex, "Couldn't put the light {Light} back after the music", record.Key);
            return false;
        }
    }

    /// <summary>At launch: lights left following the music by a quit or a crash are put back, a last try each.</summary>
    public Task StartAsync(CancellationToken ct)
    {
        if (this.settings.LightsMusicRestore.Length > 0)
            _ = Task.Run(() => this.PutBackAsync(keepFailed: false), CancellationToken.None);
        return Task.CompletedTask;
    }

    /// <summary>At quit: the lights back as they were, if it's on.</summary>
    public Task StopAsync(CancellationToken ct) => this.StopAsync();

    void Raise()
    {
        if (this.dispatcher.IsDispatchRequired)
            this.dispatcher.Dispatch(() => this.Changed?.Invoke(this, EventArgs.Empty));
        else
            this.Changed?.Invoke(this, EventArgs.Empty);
    }
}
