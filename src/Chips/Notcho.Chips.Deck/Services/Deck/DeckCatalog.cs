using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Shiny;
using Shiny.Audio;
using Shiny.Controls.MotionIcons;
using Notcho.Chips;
using Notcho.Deck;
using Notcho.Platform;
using Notcho.Views;

namespace Notcho.Services.Deck;

/// <summary>
/// Every action a key can run and every value a dial can turn: the deck's own (sound, brightness, the slide keys, opening
/// a tab, several at once, your own) and every chip's (see <see cref="IDeckActionSource"/>), in the order the picker
/// always had them.
/// </summary>
[Singleton(AsSelf = true)]
public sealed class DeckCatalog : IActionCatalog, IDisposable
{
    /// <summary>The keys the slide show is started with, unless the key says otherwise: PowerPoint's on a Mac, everyone's F5 elsewhere.</summary>
    public static readonly string StartShowKeys = OperatingSystem.IsMacOS() ? "Cmd+Shift+Enter" : "F5";

    /// <summary>The longest pause a multi action step may have.</summary>
    public const int MaxStepDelayMs = 60_000;

    // Colours for the "on" state, from the notch's palette.
    const string Red = "#FF453A";
    const string Green = "#30D158";
    const string Yellow = "#FFD60A";
    const string Orange = "#FF9F0A";
    const string Blue = "#0A84FF";

    readonly IServiceProvider services;
    readonly SystemControlsService controls;
    readonly IChipHost chips;
    readonly DeckSettings settings;
    readonly IDeckLauncher launcher;
    readonly DeckInput input;
    readonly DeckCatalogLocalized l;
    /// <summary>Notcho's own slide show (the Presentation chip's), which the slide keys drive while it runs; null without that chip.</summary>
    readonly ISlideShows? shows;
    /// <summary>The deck's own keys in three blocks, each placed among the chips' (see <see cref="IDeckActionSource.Order"/>).</summary>
    readonly IReadOnlyList<(int Order, IReadOnlyList<DeckAction> Actions)> own;
    readonly IReadOnlyList<DeckDialAction> ownDials;
    /// <summary>Where the shuttle dial has the editor playing, so each notch presses only what changes.</summary>
    readonly ShuttleState shuttle = new();
    /// <summary>The scripts running now, by key, so their keys show Active.</summary>
    readonly HashSet<string> runningScripts = [];
    /// <summary>The sounds playing now, by key, so their keys show Active and a second press stops them. Locked: a layout
    /// saved from a phone stops sounds from the server's thread.</summary>
    readonly Dictionary<string, IAudioPlayback> sounds = [];

    public DeckCatalog(IServiceProvider services, SystemControlsService controls, IChipHost chips, DeckSettings settings, IDeckLauncher launcher, DeckInput input, Notcho.Services.Deck.DeckCatalogLocalized l)
    {
        this.l = l;
        this.input = input;
        this.services = services;
        this.controls = controls;
        this.chips = chips;
        this.settings = settings;
        this.launcher = launcher;
        this.shows = SlideShows(services);
        this.own =[(20, this.SoundActions().ToList()), (80, this.NotchActions().ToList()), (90, this.LaterActions().ToList())];
        this.ownDials = this.BuildDials().ToList();

        chips.DeckChanged += (_, _) => this.OnChanged();
        controls.ChangedExternally += (_, _) => this.OnChanged();
        // A show started, ended or moved: the slide keys' state and "4 / 12" label.
        if (this.shows != null)
            this.shows.Changed += (_, _) => this.OnChanged();
        settings.Changed += (_, key) =>
        {
            if (key is nameof(DeckSettings.DeckScriptsEnabled))
                this.OnChanged();
        };
    }

    /// <summary>
    /// The Presentation chip's slide show, if it's running here. A chip that failed to start mustn't take the deck with
    /// it: the slide keys just press their keystrokes.
    /// </summary>
    static ISlideShows? SlideShows(IServiceProvider services)
    {
        try
        {
            return services.GetService<ISlideShows>();
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Something an action's state or a dial's value depends on changed, on the main thread.</summary>
    public event EventHandler? Changed;

    void OnChanged() => this.Changed?.Invoke(this, EventArgs.Empty);

    /// <summary>The catalog's strings, for the default deck's folder names.</summary>
    internal DeckCatalogLocalized Localized => this.l;

    /// <summary>Every key, the deck's own blocks and each chip's in order: the picker groups them as they come.</summary>
    public IReadOnlyCollection<DeckAction> Actions => this.own
        .Select(b => (b.Order, b.Actions))
        .Concat(this.chips.DeckSources.Select(s => (s.Order, Actions: (IReadOnlyList<DeckAction>)s.Actions.ToList())))
        .OrderBy(b => b.Order)
        .SelectMany(b => b.Actions)
        .ToList();

    /// <summary>The deck's own dials, then each chip's.</summary>
    public IReadOnlyCollection<DeckDialAction> Dials => [.. this.ownDials, .. this.chips.DeckSources.OrderBy(s => s.Order).SelectMany(s => s.Dials)];

    public DeckAction? Action(string? id) => id == null ? null : this.Actions.FirstOrDefault(a => a.Id == id);

    public DeckDialAction? Dial(string? id) => id == null ? null : this.Dials.FirstOrDefault(d => d.Id == id);

    /// <summary>A Motion Icons name that exists, falling back to <paramref name="fallback"/>.</summary>
    public static string Icon(string name, string fallback = "circle")
        => MotionIconLibrary.TryGet(name, out _) ? name : MotionIconLibrary.TryGet(fallback, out _) ? fallback : MotionIconLibrary.Names.First();

    static ActionLook Look(string icon, string? activeIcon = null, string accent = Blue, bool stateful = false)
        => new(Icon(icon), activeIcon == null ? null : Icon(activeIcon, icon), accent, stateful);

    // ---------------------------------------------------------------------------------------------
    // Keys
    // ---------------------------------------------------------------------------------------------

    /// <summary>Sound and brightness: after Media, before Keep Awake.</summary>
    IEnumerable<DeckAction> SoundActions()
    {
        var c = this;
        // Sound and display
        DeckParameter step = new("step", c.l.Step, DeckParameterKind.Number, "10", "%", 1, 50);
        yield return new DeckAction
        {
            Id = "sound.up", Name = c.l.VolumeUp, Group = c.l.GroupSound, Look = Look("volume"), Parameters = [step],
            Available = () => c.controls.Volume != null,
            Run = (k, _) => Done(() => c.controls.SetVolume((float)Math.Clamp((c.controls.Volume ?? 0) + c.Action("sound.up")!.Number(k, "step") / 100, 0, 1))),
            Describe = _ => c.l.Louder
        };
        yield return new DeckAction
        {
            Id = "sound.down", Name = c.l.VolumeDown, Group = c.l.GroupSound, Look = Look("volume"), Parameters = [step],
            Available = () => c.controls.Volume != null,
            Run = (k, _) => Done(() => c.controls.SetVolume((float)Math.Clamp((c.controls.Volume ?? 0) - c.Action("sound.down")!.Number(k, "step") / 100, 0, 1))),
            Describe = _ => c.l.Quieter
        };
        yield return new DeckAction
        {
            Id = "sound.mute", Name = c.l.Mute, Group = c.l.GroupSound, Look = Look("volume", "mute", Red, stateful: true),
            Run = (_, _) => Done(c.controls.ToggleMute),
            State = _ => new DeckActionState(c.controls.IsMuted),
            Describe = _ => c.l.Mute
        };
        yield return new DeckAction
        {
            Id = "display.up", Name = c.l.BrightnessUp, Group = c.l.GroupSound, Look = Look("sun"), Parameters = [step],
            Available = () => c.controls.DisplayBrightness != null,
            Run = (k, _) => Done(() => c.controls.SetBrightness((float)Math.Clamp((c.controls.DisplayBrightness ?? 0) + c.Action("display.up")!.Number(k, "step") / 100, 0, 1))),
            Describe = _ => c.l.Brighter
        };
        yield return new DeckAction
        {
            Id = "display.down", Name = c.l.BrightnessDown, Group = c.l.GroupSound, Look = Look("moon"), Parameters = [step],
            Available = () => c.controls.DisplayBrightness != null,
            Run = (k, _) => Done(() => c.controls.SetBrightness((float)Math.Clamp((c.controls.DisplayBrightness ?? 0) - c.Action("display.down")!.Number(k, "step") / 100, 0, 1))),
            Describe = _ => c.l.Dimmer
        };
        yield return new DeckAction
        {
            Id = "sound.play", Name = c.l.PlaySound, Group = c.l.GroupSound, Look = Look("music", "stop", Green, stateful: true),
            Parameters = [new DeckParameter("path", c.l.Sound, DeckParameterKind.Sound)],
            Available = () => c.Player != null,
            Run = (k, _) => c.ToggleSoundAsync(k),
            State = k => new DeckActionState(c.IsPlaying(k.Id)),
            Describe = k => k.Parameter("path") is { } p ? Path.GetFileNameWithoutExtension(p) : c.l.Sound
        };
    }

    /// <summary>Shiny.Audio's player, from the head; null on one that registers none.</summary>
    IAudioPlayer? Player => this.services.GetService<IAudioPlayer>();

    /// <summary>
    /// Starts a key's sound, or stops it if it's playing. The press returns as soon as it plays, so the key can be
    /// pressed again to stop it; it stays Active until the sound ends.
    /// </summary>
    async Task ToggleSoundAsync(DeckKey key)
    {
        IAudioPlayback? playing;
        lock (this.sounds)
            this.sounds.Remove(key.Id, out playing);
        if (playing != null)
        {
            await StopSoundAsync(playing).ConfigureAwait(true);
            this.OnChanged();
            return;
        }

        var path = key.Parameter("path") ?? throw new InvalidOperationException(this.l.NoSound);
        if (!File.Exists(path))
            throw new FileNotFoundException(this.l.SoundGone, path);

        var playback = await this.Player!.StartAsync(path).ConfigureAwait(true);
        lock (this.sounds)
            this.sounds[key.Id] = playback;
        this.OnChanged();
        _ = this.ClearWhenDoneAsync(key.Id, playback);
    }

    bool IsPlaying(string keyId)
    {
        lock (this.sounds)
            return this.sounds.ContainsKey(keyId);
    }

    /// <summary>
    /// The layout changed: sounds for keys it no longer has (deleted, or a whole layout replaced) stop, as nothing could stop
    /// them any more.
    /// </summary>
    internal void StopSoundsExcept(IReadOnlySet<string> keyIds)
    {
        List<IAudioPlayback> gone;
        lock (this.sounds)
        {
            var ids = this.sounds.Keys.Where(id => !keyIds.Contains(id)).ToList();
            gone = ids.Select(id => this.sounds[id]).ToList();
            foreach (var id in ids)
                this.sounds.Remove(id);
        }
        foreach (var playback in gone)
            _ = StopSoundAsync(playback);
        if (gone.Count > 0)
            this.OnChanged();
    }

    /// <summary>Every sound stops when the deck goes (quit, or the chip switched off).</summary>
    public void Dispose()
    {
        List<IAudioPlayback> all;
        lock (this.sounds)
        {
            all = this.sounds.Values.ToList();
            this.sounds.Clear();
        }
        foreach (var playback in all)
            _ = StopSoundAsync(playback);
    }

    /// <summary>Stops a playback and lets its native player go.</summary>
    static async Task StopSoundAsync(IAudioPlayback playback)
    {
        try
        {
            await playback.StopAsync().ConfigureAwait(false);
        }
        finally
        {
            await playback.DisposeAsync().ConfigureAwait(false);
        }
    }

    async Task ClearWhenDoneAsync(string id, IAudioPlayback playback)
    {
        try
        {
            await playback.Completion.ConfigureAwait(true);
        }
        catch
        {
            // A file the platform can't play just stops: the key goes back to Inactive.
        }

        // Only this playback: a stop and a new press may have replaced it already.
        bool ours;
        lock (this.sounds)
            ours = this.sounds.TryGetValue(id, out var current) && current == playback && this.sounds.Remove(id);
        if (ours)
        {
            // Finished on its own: its native player isn't needed any more.
            await playback.DisposeAsync().ConfigureAwait(true);
            this.OnChanged();
        }
    }

    /// <summary>Opening a tab: after AirPlay, before Presentation's switch.</summary>
    IEnumerable<DeckAction> NotchActions()
    {
        var c = this;
        // The notch
        yield return new DeckAction
        {
            Id = "notch.tab", Name = c.l.OpenTab, Group = c.l.GroupNotch, Look = Look("home"),
            Parameters = [new DeckParameter("tab", c.l.Tab, DeckParameterKind.Tab, "Media")],
            Run = (k, _) => Done(() => c.services.GetRequiredService<INotches>().OpenPinned(k.Parameter("tab") ?? "Media")),
            Describe = k => c.services.GetRequiredService<INotches>().AvailableTabs.FirstOrDefault(t => t.Id == (k.Parameter("tab") ?? "Media"))?.Name ?? c.l.Tab
        };

    }

    /// <summary>The slide keys, then several at once and your own: after Presentation's switch.</summary>
    IEnumerable<DeckAction> LaterActions()
    {
        var c = this;
        yield return this.KeysAction("slides.next", c.l.NextSlide, c.l.GroupPresent, Look("arrow-right"), "Right", _ => c.l.Next);
        yield return this.KeysAction("slides.previous", c.l.PreviousSlide, c.l.GroupPresent, Look("arrow-left"), "Left", _ => c.l.Back);
        yield return this.KeysAction("slides.start", c.l.StartShow, c.l.GroupPresent, Look("play", null, Green), StartShowKeys, _ => c.l.Start);
        yield return this.KeysAction("slides.black", c.l.BlackScreen, c.l.GroupPresent, Look("moon"), "B", _ => c.l.Black);
        yield return this.KeysAction("slides.white", c.l.WhiteScreen, c.l.GroupPresent, Look("sun"), "W", _ => c.l.White);
        yield return this.GoToSlideAction();
        yield return this.KeysAction("slides.end", c.l.EndShow, c.l.GroupPresent, Look("x-circle", null, Red), "Esc", _ => c.l.End);
        yield return this.KeysAction("keys.press", c.l.PressKeys, c.l.GroupRun, Look("edit", "edit"), "", k => KeyCombo.Parse(k.Parameter("keys"))?.Format(OperatingSystem.IsMacOS()) ?? c.l.Keys);


        // Several at once
        yield return new DeckAction
        {
            Id = DeckActionIds.Multi, Name = c.l.MultiAction, Group = c.l.GroupDeck, Look = Look("copy", "loader", Blue, stateful: true),
            Run = (k, ct) => c.Tracked(k, () => c.RunStepsAsync(k, ct)),
            State = k => new DeckActionState(c.runningScripts.Contains(k.Id)),
            Describe = k => k.Steps.Count switch { 0 => c.l.Multi, 1 => c.l.OneStep, var n => c.l.StepsFormat(n) }
        };

        // Your own
        yield return new DeckAction
        {
            Id = "open.url", Name = c.l.OpenWebsite, Group = c.l.GroupOpen, Look = Look("external-link", null, Blue),
            Parameters = [new DeckParameter("url", c.l.Address, DeckParameterKind.Url)],
            Run = (k, _) =>
            {
                var text = k.Parameter("url") ?? throw new InvalidOperationException(c.l.NoAddress);
                var address = text.Contains("://", StringComparison.Ordinal) || text.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase) ? text : "https://" + text;
                if (!Uri.TryCreate(address, UriKind.Absolute, out var url))
                    throw new InvalidOperationException(c.l.BadAddress);
                return Done(() => c.launcher.OpenUrl(url));
            },
            Describe = k => Uri.TryCreate(k.Parameter("url") ?? "", UriKind.Absolute, out var u) ? u.Host.Replace("www.", "") : c.l.Website
        };
        yield return new DeckAction
        {
            Id = "open.app", Name = c.l.OpenApp, Group = c.l.GroupOpen, Look = Look("rocket"),
            Parameters = [new DeckParameter("path", c.l.AppOrFile, DeckParameterKind.File)],
            Run = (k, _) =>
            {
                var path = k.Parameter("path") ?? throw new InvalidOperationException(c.l.NoAppOrFile);
                return Done(() => c.launcher.Open(path));
            },
            Image = k => k.Parameter("path"),
            Describe = k => k.Parameter("path") is { } p ? Path.GetFileNameWithoutExtension(p) : c.l.App
        };
        yield return new DeckAction
        {
            Id = "run.shortcut", Name = c.l.RunShortcut, Group = c.l.GroupRun, Look = Look("lightning", "lightning", Yellow, stateful: true), NeedsScripts = true,
            Available = () => c.launcher.HasShortcuts,
            Parameters = [new DeckParameter("name", c.l.ShortcutName, DeckParameterKind.Text)],
            Run = (k, ct) => c.Tracked(k, () => c.launcher.RunShortcutAsync(k.Parameter("name") ?? throw new InvalidOperationException(c.l.NoShortcut), ct)),
            State = k => new DeckActionState(c.runningScripts.Contains(k.Id)),
            Describe = k => k.Parameter("name") ?? c.l.Shortcut
        };
        yield return new DeckAction
        {
            Id = "run.script", Name = c.l.RunScript, Group = c.l.GroupRun, Look = Look("settings", "loader", Orange, stateful: true), NeedsScripts = true,
            Parameters =
            [
                new DeckParameter("path", c.l.Script, DeckParameterKind.Script),
                new DeckParameter("arguments", c.l.Arguments, DeckParameterKind.Arguments),
                new DeckParameter("timeout", c.l.StopAfter, DeckParameterKind.Number, "60", "s", 1, 3600)
            ],
            Run = (k, ct) => c.Tracked(k, () => c.launcher.RunScriptAsync(
                k.Parameter("path") ?? throw new InvalidOperationException(c.l.NoScript),
                SplitArguments(k.Parameter("arguments") ?? ""),
                TimeSpan.FromSeconds(c.Action("run.script")!.Number(k, "timeout")),
                ct)),
            State = k => new DeckActionState(c.runningScripts.Contains(k.Id)),
            Describe = k => k.Parameter("path") is { } p ? Path.GetFileNameWithoutExtension(p) : c.l.Script
        };
    }

    /// <summary>
    /// A key that presses a combination in the app in front, like the slide keys: the combination is the key's
    /// own setting, so a deck for an app with other shortcuts just changes it.
    /// </summary>
    /// <remarks>
    /// The slide keys drive Notcho's own slide show instead while one runs (see <see cref="SlideKeys"/>), so they work
    /// then without Accessibility, and <c>slides.next</c> shows where the show is.
    /// </remarks>
    DeckAction KeysAction(string id, string name, string group, ActionLook look, string keys, Func<DeckKey, string> describe) => new()
    {
        Id = id, Name = name, Group = group, Look = look,
        Parameters = [new DeckParameter("keys", this.l.KeysExample, DeckParameterKind.Text, keys)],
        Available = () => this.input.IsAvailable || (id.StartsWith("slides.", StringComparison.Ordinal) && SlideKeys.CanDrive(this.shows)),
        State = _ => SlideKeys.Label(this.shows, id) is { } label ? new DeckActionState(false, label) : DeckActionState.Off,
        Run = (k, _) =>
        {
            if (SlideKeys.Drive(this.shows, id))
                return Task.CompletedTask;
            var text = k.Parameter("keys") ?? keys;
            var combo = KeyCombo.Parse(text) ?? throw new InvalidOperationException(text.Length == 0
                ? this.l.NoKeysToPress
                : this.l.UnknownComboFormat(text));
            return Done(() => this.input.Press(combo));
        },
        Describe = describe
    };

    /// <summary>
    /// Goes to a slide by its number: Notcho's show jumps there (or starts there, with a deck open in Notcho), and
    /// otherwise the number's digits and Return are pressed in the app in front, which is how PowerPoint and Keynote go
    /// to a slide.
    /// </summary>
    DeckAction GoToSlideAction() => new()
    {
        Id = SlideKeys.GoTo, Name = this.l.GoToSlide, Group = this.l.GroupPresent, Look = Look("hash"),
        Parameters = [new DeckParameter("slide", this.l.SlideNumber, DeckParameterKind.Number, "1", null, 1, 999)],
        Available = () => this.input.IsAvailable || SlideKeys.CanDrive(this.shows),
        Run = (k, _) =>
        {
            var slide = SlideKeys.SlideNumber(k.Parameter("slide"));
            if (slide == null)
                throw new InvalidOperationException(this.l.NoSlideNumber);
            if (SlideKeys.Drive(this.shows, SlideKeys.GoTo, slide))
                return Task.CompletedTask;
            return Done(() =>
            {
                foreach (var combo in SlideKeys.GoToKeys(slide).Select(KeyCombo.Parse).OfType<KeyCombo>())
                    this.input.Press(combo);
            });
        },
        Describe = k => SlideKeys.SlideNumber(k.Parameter("slide")) is { } n ? this.l.SlideFormat(n) : this.l.GoTo
    };

    /// <summary>Runs a multi action's steps in order, each with its own action and settings, pausing where asked.</summary>
    async Task RunStepsAsync(DeckKey key, CancellationToken cancellationToken)
    {
        if (key.Steps.Count == 0)
            throw new InvalidOperationException(this.l.NoSteps);

        // Checked before anything runs, so a step that can't run doesn't leave the others half done.
        foreach (var (step, number) in key.Steps.Select((s, i) => (s, i + 1)))
        {
            var action = this.Action(step.ActionId);
            if (action == null || action.Id == DeckActionIds.Multi)
                throw new InvalidOperationException(this.l.StepInvalidFormat(number));
            if (action.NeedsScripts && !this.settings.DeckScriptsEnabled)
                throw new InvalidOperationException(this.l.StepNeedsScriptsFormat(number));
            if (!action.IsAvailable)
                throw new InvalidOperationException(this.l.StepUnavailableFormat(number, action.Name));
        }

        for (var i = 0; i < key.Steps.Count; i++)
        {
            var step = key.Steps[i];
            await this.Action(step.ActionId)!.Run(step.AsKey($"{key.Id}.{i}"), cancellationToken);
            if (step.DelayMs > 0)
                await Task.Delay(Math.Min(step.DelayMs, MaxStepDelayMs), cancellationToken);
        }
    }

    static Task Done(Action action)
    {
        action();
        return Task.CompletedTask;
    }

    /// <summary>Runs a script, its key Active until it finishes.</summary>
    async Task Tracked(DeckKey key, Func<Task> run)
    {
        this.runningScripts.Add(key.Id);
        this.OnChanged();
        try
        {
            await run();
        }
        finally
        {
            this.runningScripts.Remove(key.Id);
            this.OnChanged();
        }
    }



    /// <summary>Arguments as typed: split on spaces, with "double quotes" keeping spaces inside one.</summary>
    public static IReadOnlyList<string> SplitArguments(string text)
    {
        var arguments = new List<string>();
        var current = new System.Text.StringBuilder();
        var quoted = false;
        var any = false;
        foreach (var ch in text)
        {
            if (ch == '"')
            {
                quoted = !quoted;
                any = true;
            }
            else if (Char.IsWhiteSpace(ch) && !quoted)
            {
                if (any)
                    arguments.Add(current.ToString());
                current.Clear();
                any = false;
            }
            else
            {
                current.Append(ch);
                any = true;
            }
        }
        if (any)
            arguments.Add(current.ToString());
        return arguments;
    }

    // ---------------------------------------------------------------------------------------------
    // Dials
    // ---------------------------------------------------------------------------------------------

    IEnumerable<DeckDialAction> BuildDials()
    {
        var c = this;
        yield return new DeckDialAction
        {
            Id = "dial.volume", Name = c.l.Volume, Look = Look("volume", "mute", Red, stateful: true),
            Available = () => c.controls.Volume != null,
            Minimum = () => 0, Maximum = () => 100, DefaultStep = 5,
            Value = () => c.controls.Volume is { } v ? Math.Round(v * 100) : null,
            Format = v => c.controls.IsMuted ? c.l.Muted : $"{v:0}%",
            Set = v => Done(() => c.controls.SetVolume((float)(v / 100))),
            IsActive = () => c.controls.IsMuted,
            DefaultPressActionId = "sound.mute"
        };
        yield return new DeckDialAction
        {
            Id = "dial.brightness", Name = c.l.Brightness, Look = Look("sun"),
            Available = () => c.controls.DisplayBrightness != null,
            Minimum = () => 0, Maximum = () => 100, DefaultStep = 5,
            Value = () => c.controls.DisplayBrightness is { } b ? Math.Round(b * 100) : null,
            Format = v => $"{v:0}%",
            Set = v => Done(() => c.controls.SetBrightness((float)(v / 100))),
            DefaultPressActionId = DeckActionIds.None
        };

        // The jog dials: endless wheels that press keys in the app in front, a notch at a time.
        yield return new DeckDialAction
        {
            Id = JogDials.Frames, Name = c.l.JogFrames, Look = Look("video", null, Orange),
            Available = () => c.input.IsAvailable,
            Turn = steps => Done(() => c.input.Press(JogDials.FrameKeys(steps))),
            Press = () => Done(() => c.input.Press(JogDials.PlayPause))
        };
        yield return new DeckDialAction
        {
            Id = JogDials.Scroll, Name = c.l.JogScroll, Look = Look("sort", null, Blue), DefaultStep = 3,
            Available = () => c.input.IsAvailable,
            Turn = lines => Done(() => c.input.Scroll(0, JogDials.ScrollPixels(lines))),
            DefaultPressActionId = DeckActionIds.None
        };
        yield return new DeckDialAction
        {
            Id = JogDials.Shuttle, Name = c.l.JogShuttle, Look = Look("skip-forward", null, Orange),
            Available = () => c.input.IsAvailable,
            Turn = steps => Done(() => c.input.Press(c.shuttle.Turn(steps))),
            Reading = () => c.shuttle.Speed switch
            {
                0 => c.l.ShuttleStopped,
                > 0 => c.l.ShuttleForwardFormat(ShuttleState.Times(c.shuttle.Speed)),
                _ => c.l.ShuttleBackwardFormat(ShuttleState.Times(c.shuttle.Speed))
            },
            IsActive = () => c.shuttle.Speed != 0,
            Press = () => Done(() => c.input.Press(c.shuttle.Halt()))
        };
        yield return new DeckDialAction
        {
            Id = JogDials.Slides, Name = c.l.JogSlides, Look = Look("image", null, Green),
            Available = () => c.input.IsAvailable || SlideKeys.CanDrive(c.shows),
            Turn = steps => c.TurnSlidesAsync(steps),
            Reading = () => SlideKeys.Label(c.shows, "slides.next") ?? "",
            Press = () => c.PressSlidesAsync()
        };
    }

    /// <summary>
    /// The slides dial turned: the next or previous slide a step, through Notcho's own show while one runs, else the slide
    /// keys' keystrokes, as the slide keys do.
    /// </summary>
    async Task TurnSlidesAsync(int steps)
    {
        var id = steps > 0 ? "slides.next" : "slides.previous";
        var action = this.Action(id)!;
        var key = new DeckKey { Id = $"{JogDials.Slides}.{id}", ActionId = id };
        foreach (var _ in Enumerable.Range(0, Math.Min(Math.Abs(steps), JogDials.MaxPresses)))
            await action.Run(key, CancellationToken.None);
    }

    /// <summary>The slides dial pressed: the screen black (or back) while Notcho's show runs, else the show started.</summary>
    Task PressSlidesAsync()
    {
        var id = this.shows?.Current != null ? "slides.black" : "slides.start";
        return this.Action(id)!.Run(new DeckKey { Id = $"{JogDials.Slides}.{id}", ActionId = id }, CancellationToken.None);
    }

    /// <summary>A number parameter's text, as stored.</summary>
    public static string Text(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
}
