using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Shiny;
using Shiny.Controls.MotionIcons;
using Notcho.Deck;
using Notcho.Platform;
using Notcho.Views;

namespace Notcho.Services.Deck;

/// <summary>
/// Every action a key can run and every value a dial can turn, over the services Notcho already has.
/// </summary>
[Singleton]
public sealed class DeckCatalog
{
    public const string MediaGroup = "Media";
    public const string SoundGroup = "Sound & display";
    public const string AwakeGroup = "Keep awake";
    public const string TimerGroup = "Timer";
    public const string PrompterGroup = "Teleprompter";
    public const string NotesGroup = "Voice notes";
    public const string NotchGroup = "Notch";
    public const string OpenGroup = "Open";
    public const string RunGroup = "Run";
    public const string DeckGroup = "Deck";
    public const string PresentGroup = "Presentation";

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
    readonly INowPlayingService media;
    readonly SystemControlsService controls;
    readonly KeepAwakeService awake;
    readonly CountdownService countdown;
    readonly TeleprompterService prompter;
    readonly VoiceNotesService notes;
    readonly AppSettings settings;
    readonly IDeckLauncher launcher;
    readonly PresentationService presentation;
    readonly DeckInput input;
    readonly Dictionary<string, DeckAction> actions;
    readonly Dictionary<string, DeckDialAction> dials;
    /// <summary>The scripts running now, by key, so their keys show Active.</summary>
    readonly HashSet<string> runningScripts = [];

    /// <summary>What the timer and keep-awake dials set while nothing is running; a press starts it.</summary>
    double nextTimerMinutes = 5;
    double nextAwakeMinutes = 60;

    public DeckCatalog(IServiceProvider services, INowPlayingService media, SystemControlsService controls, KeepAwakeService awake, CountdownService countdown, TeleprompterService prompter, VoiceNotesService notes, AppSettings settings, IDeckLauncher launcher, PresentationService presentation, DeckInput input)
    {
        this.presentation = presentation;
        this.input = input;
        this.services = services;
        this.media = media;
        this.controls = controls;
        this.awake = awake;
        this.countdown = countdown;
        this.prompter = prompter;
        this.notes = notes;
        this.settings = settings;
        this.launcher = launcher;
        this.actions = this.BuildActions().ToDictionary(a => a.Id);
        this.dials = this.BuildDials().ToDictionary(d => d.Id);

        media.Changed += (_, _) => this.OnChanged();
        countdown.StateChanged += (_, _) => this.OnChanged();
        awake.StateChanged += (_, _) => this.OnChanged();
        prompter.StateChanged += (_, _) => this.OnChanged();
        notes.Changed += (_, _) => this.OnChanged();
        presentation.Changed += (_, _) => this.OnChanged();
        controls.ChangedExternally += (_, _) => this.OnChanged();
        settings.Changed += (_, key) =>
        {
            if (key is nameof(AppSettings.TeleprompterSpeed) or nameof(AppSettings.TeleprompterFontSize) or nameof(AppSettings.DeckScriptsEnabled))
                this.OnChanged();
        };
    }

    /// <summary>Something an action's state or a dial's value depends on changed, on the main thread.</summary>
    public event EventHandler? Changed;

    void OnChanged() => this.Changed?.Invoke(this, EventArgs.Empty);

    public IReadOnlyCollection<DeckAction> Actions => this.actions.Values;

    public IReadOnlyCollection<DeckDialAction> Dials => this.dials.Values;

    public DeckAction? Action(string? id) => id != null && this.actions.TryGetValue(id, out var action) ? action : null;

    public DeckDialAction? Dial(string? id) => id != null && this.dials.TryGetValue(id, out var dial) ? dial : null;

    /// <summary>A Motion Icons name that exists, falling back to <paramref name="fallback"/>.</summary>
    public static string Icon(string name, string fallback = "circle")
        => MotionIconLibrary.TryGet(name, out _) ? name : MotionIconLibrary.TryGet(fallback, out _) ? fallback : MotionIconLibrary.Names.First();

    static ActionLook Look(string icon, string? activeIcon = null, string accent = Blue, bool stateful = false)
        => new(Icon(icon), activeIcon == null ? null : Icon(activeIcon, icon), accent, stateful);

    static string Minutes(double minutes) => minutes >= 60 && minutes % 60 == 0 ? $"{minutes / 60:0} h" : $"{minutes:0} min";

    static string Clock(double seconds)
    {
        var t = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{(int)t.TotalMinutes}:{t.Seconds:00}";
    }

    // ---------------------------------------------------------------------------------------------
    // Keys
    // ---------------------------------------------------------------------------------------------

    IEnumerable<DeckAction> BuildActions()
    {
        var c = this;

        // Media
        yield return new DeckAction
        {
            Id = "media.playpause", Name = "Play / Pause", Group = MediaGroup,
            Look = Look("play", "pause", Green, stateful: true),
            Run = (_, _) => Done(() => c.media.PlayPause()),
            State = _ => new DeckActionState(c.media.Current?.IsPlaying == true),
            Describe = _ => "Play"
        };
        yield return new DeckAction
        {
            Id = "media.next", Name = "Next track", Group = MediaGroup, Look = Look("skip-forward"),
            Run = (_, _) => Done(() => c.media.Next()), Describe = _ => "Next"
        };
        yield return new DeckAction
        {
            Id = "media.previous", Name = "Previous track", Group = MediaGroup, Look = Look("skip-back"),
            Run = (_, _) => Done(() => c.media.Previous()), Describe = _ => "Previous"
        };

        // Sound and display
        DeckParameter step = new("step", "Step", DeckParameterKind.Number, "10", "%", 1, 50);
        yield return new DeckAction
        {
            Id = "sound.up", Name = "Volume up", Group = SoundGroup, Look = Look("volume"), Parameters = [step],
            Available = () => c.controls.Volume != null,
            Run = (k, _) => Done(() => c.controls.SetVolume((float)Math.Clamp((c.controls.Volume ?? 0) + c.Action("sound.up")!.Number(k, "step") / 100, 0, 1))),
            Describe = _ => "Louder"
        };
        yield return new DeckAction
        {
            Id = "sound.down", Name = "Volume down", Group = SoundGroup, Look = Look("volume"), Parameters = [step],
            Available = () => c.controls.Volume != null,
            Run = (k, _) => Done(() => c.controls.SetVolume((float)Math.Clamp((c.controls.Volume ?? 0) - c.Action("sound.down")!.Number(k, "step") / 100, 0, 1))),
            Describe = _ => "Quieter"
        };
        yield return new DeckAction
        {
            Id = "sound.mute", Name = "Mute", Group = SoundGroup, Look = Look("volume", "mute", Red, stateful: true),
            Run = (_, _) => Done(c.controls.ToggleMute),
            State = _ => new DeckActionState(c.controls.IsMuted),
            Describe = _ => "Mute"
        };
        yield return new DeckAction
        {
            Id = "display.up", Name = "Brightness up", Group = SoundGroup, Look = Look("sun"), Parameters = [step],
            Available = () => c.controls.DisplayBrightness != null,
            Run = (k, _) => Done(() => c.controls.SetBrightness((float)Math.Clamp((c.controls.DisplayBrightness ?? 0) + c.Action("display.up")!.Number(k, "step") / 100, 0, 1))),
            Describe = _ => "Brighter"
        };
        yield return new DeckAction
        {
            Id = "display.down", Name = "Brightness down", Group = SoundGroup, Look = Look("moon"), Parameters = [step],
            Available = () => c.controls.DisplayBrightness != null,
            Run = (k, _) => Done(() => c.controls.SetBrightness((float)Math.Clamp((c.controls.DisplayBrightness ?? 0) - c.Action("display.down")!.Number(k, "step") / 100, 0, 1))),
            Describe = _ => "Dimmer"
        };

        // Keep awake
        yield return new DeckAction
        {
            Id = "awake.toggle", Name = "Keep awake on / off", Group = AwakeGroup, Look = Look("coffee", "coffee", Yellow, stateful: true),
            Run = (_, _) => Done(c.awake.Toggle),
            State = _ => new DeckActionState(c.awake.IsActive, c.AwakeLabel()),
            Describe = _ => "Awake"
        };
        DeckParameter awakeFor = new("minutes", "Minutes", DeckParameterKind.Number, "60", "min", 1, 24 * 60);
        yield return new DeckAction
        {
            Id = "awake.start", Name = "Keep awake for…", Group = AwakeGroup, Look = Look("coffee", "coffee", Yellow, stateful: true), Parameters = [awakeFor],
            Run = (k, _) => Done(() => c.awake.Start(TimeSpan.FromMinutes(c.Action("awake.start")!.Number(k, "minutes")))),
            State = _ => new DeckActionState(c.awake.IsActive, c.AwakeLabel()),
            Describe = k => Minutes(c.Action("awake.start")!.Number(k, "minutes"))
        };

        // Timer
        DeckParameter timerFor = new("minutes", "Minutes", DeckParameterKind.Number, "5", "min", 1, 24 * 60);
        yield return new DeckAction
        {
            Id = "timer.start", Name = "Start a timer", Group = TimerGroup, Look = Look("hourglass", "hourglass", Orange, stateful: true), Parameters = [timerFor],
            Run = (k, _) => Done(() => c.countdown.Start(TimeSpan.FromMinutes(c.Action("timer.start")!.Number(k, "minutes")))),
            State = _ => new DeckActionState(c.countdown.IsActive, c.TimerLabel()),
            Describe = k => Minutes(c.Action("timer.start")!.Number(k, "minutes"))
        };
        DeckParameter timerAdd = new("minutes", "Minutes", DeckParameterKind.Number, "1", "min", 1, 120);
        yield return new DeckAction
        {
            Id = "timer.add", Name = "Add time to the timer", Group = TimerGroup, Look = Look("plus"), Parameters = [timerAdd],
            Available = () => true,
            Run = (k, _) => Done(() =>
            {
                if (c.countdown.IsActive)
                    c.countdown.Add(TimeSpan.FromMinutes(c.Action("timer.add")!.Number(k, "minutes")));
            }),
            Describe = k => "+" + Minutes(c.Action("timer.add")!.Number(k, "minutes"))
        };
        yield return new DeckAction
        {
            Id = "timer.pause", Name = "Pause / resume the timer", Group = TimerGroup, Look = Look("pause", "play", Orange, stateful: true),
            Run = (_, _) => Done(() =>
            {
                if (c.countdown.IsActive)
                    c.countdown.TogglePause();
            }),
            State = _ => new DeckActionState(c.countdown.IsPaused, c.TimerLabel()),
            Describe = _ => "Pause"
        };
        yield return new DeckAction
        {
            Id = "timer.cancel", Name = "Cancel the timer", Group = TimerGroup, Look = Look("x-circle", null, Red),
            Run = (_, _) => Done(c.countdown.Cancel), Describe = _ => "Cancel"
        };

        // Teleprompter
        yield return new DeckAction
        {
            Id = "prompter.toggle", Name = "Play / pause the teleprompter", Group = PrompterGroup, Look = Look("file-text", "pause", Orange, stateful: true),
            Run = (_, _) => Done(c.prompter.Toggle), State = _ => new DeckActionState(c.prompter.IsRunning), Describe = _ => "Prompter"
        };
        yield return new DeckAction
        {
            Id = "prompter.restart", Name = "Teleprompter from the top", Group = PrompterGroup, Look = Look("refresh"),
            Run = (_, _) => Done(c.prompter.Restart), Describe = _ => "From top"
        };
        yield return new DeckAction
        {
            Id = "prompter.faster", Name = "Teleprompter faster", Group = PrompterGroup, Look = Look("chevron-up"),
            Run = (_, _) => Done(() => c.prompter.ChangeSpeed(5)), Describe = _ => "Faster"
        };
        yield return new DeckAction
        {
            Id = "prompter.slower", Name = "Teleprompter slower", Group = PrompterGroup, Look = Look("chevron-down"),
            Run = (_, _) => Done(() => c.prompter.ChangeSpeed(-5)), Describe = _ => "Slower"
        };
        yield return new DeckAction
        {
            Id = "prompter.listen", Name = "Teleprompter follows my voice", Group = PrompterGroup, Look = Look("microphone", "microphone", Green, stateful: true),
            Available = () => c.prompter.CanFollowVoice,
            Run = (_, _) => c.prompter.ToggleListening(), State = _ => new DeckActionState(c.prompter.IsListening), Describe = _ => "Follow me"
        };

        // Voice notes
        yield return new DeckAction
        {
            Id = "notes.record", Name = "Record a voice note", Group = NotesGroup, Look = Look("microphone", "record", Red, stateful: true),
            Run = (_, _) => c.notes.ToggleRecordingAsync(), State = _ => new DeckActionState(c.notes.IsRecording), Describe = _ => "Record"
        };

        // The notch
        yield return new DeckAction
        {
            Id = "notch.tab", Name = "Open a tab on the notch", Group = NotchGroup, Look = Look("home"),
            Parameters = [new DeckParameter("tab", "Tab", DeckParameterKind.Tab, nameof(NotchTab.Media))],
            Run = (k, _) => Done(() =>
            {
                if (Enum.TryParse<NotchTab>(k.Parameter("tab") ?? nameof(NotchTab.Media), out var tab))
                    c.services.GetRequiredService<Notches>().OpenPinned(tab);
            }),
            Describe = k => NotchTabInfo.All.FirstOrDefault(t => t.Tab.ToString() == (k.Parameter("tab") ?? nameof(NotchTab.Media)))?.Name ?? "Tab"
        };

        // Presentation
        yield return new DeckAction
        {
            Id = "present.mode", Name = "Presentation mode", Group = PresentGroup, Look = Look("window", "window", Orange, stateful: true),
            Run = (_, _) => Done(c.presentation.Toggle),
            State = _ => new DeckActionState(c.presentation.IsOn),
            Describe = _ => "Present"
        };
        yield return new DeckAction
        {
            Id = "present.icons", Name = "Hide desktop icons", Group = PresentGroup, Look = Look("folder", "eye", Orange, stateful: true),
            Available = () => c.presentation.CanHideIcons,
            Run = (_, _) => Done(c.presentation.ToggleIcons),
            State = _ => new DeckActionState(c.presentation.IconsHidden),
            Describe = _ => "Icons"
        };
        yield return new DeckAction
        {
            Id = "present.dock", Name = $"Hide the {c.presentation.DockName}", Group = PresentGroup, Look = Look("collapse", "expand", Orange, stateful: true),
            Available = () => c.presentation.CanHideDock,
            Run = (_, _) => Done(c.presentation.ToggleDock),
            State = _ => new DeckActionState(c.presentation.DockHidden),
            Describe = _ => Char.ToUpperInvariant(c.presentation.DockName[0]) + c.presentation.DockName[1..]
        };
        yield return this.KeysAction("slides.next", "Next slide", PresentGroup, Look("arrow-right"), "Right", _ => "Next");
        yield return this.KeysAction("slides.previous", "Previous slide", PresentGroup, Look("arrow-left"), "Left", _ => "Back");
        yield return this.KeysAction("slides.start", "Start the slide show", PresentGroup, Look("play", null, Green), StartShowKeys, _ => "Start");
        yield return this.KeysAction("slides.black", "Black screen", PresentGroup, Look("square"), "B", _ => "Black");
        yield return this.KeysAction("slides.end", "End the slide show", PresentGroup, Look("x-circle", null, Red), "Esc", _ => "End");
        yield return this.KeysAction("keys.press", "Press keys", RunGroup, Look("keys", "edit"), "", k => KeyCombo.Parse(k.Parameter("keys"))?.Format(OperatingSystem.IsMacOS()) ?? "Keys");

        // Several at once
        yield return new DeckAction
        {
            Id = DeckActionIds.Multi, Name = "Multi action", Group = DeckGroup, Look = Look("box", "loader", Blue, stateful: true),
            Run = (k, ct) => c.Tracked(k, () => c.RunStepsAsync(k, ct)),
            State = k => new DeckActionState(c.runningScripts.Contains(k.Id)),
            Describe = k => k.Steps.Count == 0 ? "Multi" : $"{k.Steps.Count} steps"
        };

        // Your own
        yield return new DeckAction
        {
            Id = "open.url", Name = "Open a website", Group = OpenGroup, Look = Look("external-link", null, Blue),
            Parameters = [new DeckParameter("url", "Address", DeckParameterKind.Url)],
            Run = (k, _) =>
            {
                var text = k.Parameter("url") ?? throw new InvalidOperationException("This key has no address. Add one in Settings ▸ Deck.");
                var address = text.Contains("://", StringComparison.Ordinal) || text.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase) ? text : "https://" + text;
                if (!Uri.TryCreate(address, UriKind.Absolute, out var url))
                    throw new InvalidOperationException("That address isn't one that can be opened.");
                return Done(() => c.launcher.OpenUrl(url));
            },
            Describe = k => Uri.TryCreate(k.Parameter("url") ?? "", UriKind.Absolute, out var u) ? u.Host.Replace("www.", "") : "Website"
        };
        yield return new DeckAction
        {
            Id = "open.app", Name = "Open an app or file", Group = OpenGroup, Look = Look("rocket"),
            Parameters = [new DeckParameter("path", "App or file", DeckParameterKind.File)],
            Run = (k, _) =>
            {
                var path = k.Parameter("path") ?? throw new InvalidOperationException("This key has no app or file. Pick one in Settings ▸ Deck.");
                return Done(() => c.launcher.Open(path));
            },
            Image = k => k.Parameter("path"),
            Describe = k => k.Parameter("path") is { } p ? Path.GetFileNameWithoutExtension(p) : "App"
        };
        yield return new DeckAction
        {
            Id = "run.shortcut", Name = "Run a Shortcut", Group = RunGroup, Look = Look("bolt", "bolt", Yellow, stateful: true), NeedsScripts = true,
            Available = () => c.launcher.HasShortcuts,
            Parameters = [new DeckParameter("name", "Shortcut's name", DeckParameterKind.Text)],
            Run = (k, ct) => c.Tracked(k, () => c.launcher.RunShortcutAsync(k.Parameter("name") ?? throw new InvalidOperationException("This key has no Shortcut. Name one in Settings ▸ Deck."), ct)),
            State = k => new DeckActionState(c.runningScripts.Contains(k.Id)),
            Describe = k => k.Parameter("name") ?? "Shortcut"
        };
        yield return new DeckAction
        {
            Id = "run.script", Name = "Run a script", Group = RunGroup, Look = Look("cog", "loader", Orange, stateful: true), NeedsScripts = true,
            Parameters =
            [
                new DeckParameter("path", "Script", DeckParameterKind.Script),
                new DeckParameter("arguments", "Arguments", DeckParameterKind.Arguments),
                new DeckParameter("timeout", "Stop after", DeckParameterKind.Number, "60", "s", 1, 3600)
            ],
            Run = (k, ct) => c.Tracked(k, () => c.launcher.RunScriptAsync(
                k.Parameter("path") ?? throw new InvalidOperationException("This key has no script. Pick one in Settings ▸ Deck."),
                SplitArguments(k.Parameter("arguments") ?? ""),
                TimeSpan.FromSeconds(c.Action("run.script")!.Number(k, "timeout")),
                ct)),
            State = k => new DeckActionState(c.runningScripts.Contains(k.Id)),
            Describe = k => k.Parameter("path") is { } p ? Path.GetFileNameWithoutExtension(p) : "Script"
        };
    }

    /// <summary>
    /// A key that presses a combination in the app in front, like the slide keys: the combination is the key's
    /// own setting, so a deck for an app with other shortcuts just changes it.
    /// </summary>
    DeckAction KeysAction(string id, string name, string group, ActionLook look, string keys, Func<DeckKey, string> describe) => new()
    {
        Id = id, Name = name, Group = group, Look = look,
        Parameters = [new DeckParameter("keys", "Keys (e.g. Cmd+Shift+4)", DeckParameterKind.Text, keys)],
        Available = () => this.input.IsAvailable,
        Run = (k, _) =>
        {
            var text = k.Parameter("keys") ?? keys;
            var combo = KeyCombo.Parse(text) ?? throw new InvalidOperationException(text.Length == 0
                ? "This key has no keys to press. Type some in Settings ▸ Deck, like Cmd+Shift+4."
                : $"\"{text}\" isn't a key combination Notcho knows. Try something like Cmd+Shift+4 or F5.");
            return Done(() => this.input.Press(combo));
        },
        Describe = describe
    };

    /// <summary>Runs a multi action's steps in order, each with its own action and settings, pausing where asked.</summary>
    async Task RunStepsAsync(DeckKey key, CancellationToken cancellationToken)
    {
        if (key.Steps.Count == 0)
            throw new InvalidOperationException("This key has no steps yet. Add some in Settings ▸ Deck.");

        // Checked before anything runs, so a step that can't run doesn't leave the others half done.
        foreach (var (step, number) in key.Steps.Select((s, i) => (s, i + 1)))
        {
            var action = this.Action(step.ActionId);
            if (action == null || action.Id == DeckActionIds.Multi)
                throw new InvalidOperationException($"Step {number} isn't something a key can do.");
            if (action.NeedsScripts && !this.settings.DeckScriptsEnabled)
                throw new InvalidOperationException($"Step {number} runs a script or Shortcut, and those are turned off in Settings ▸ Deck.");
            if (!action.IsAvailable)
                throw new InvalidOperationException($"Step {number} ({action.Name}) can't be done on this computer.");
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

    string? TimerLabel() => this.countdown.IsActive ? CountdownService.Format(this.countdown.Remaining) : null;

    string? AwakeLabel() => this.awake.IsActive && !this.awake.IsIndefinite ? CountdownService.Format(this.awake.Remaining) : null;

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
            Id = "dial.volume", Name = "Volume", Look = Look("volume", "mute", Red, stateful: true),
            Available = () => c.controls.Volume != null,
            Minimum = () => 0, Maximum = () => 100, DefaultStep = 5,
            Value = () => c.controls.Volume is { } v ? Math.Round(v * 100) : null,
            Format = v => c.controls.IsMuted ? "Muted" : $"{v:0}%",
            Set = v => Done(() => c.controls.SetVolume((float)(v / 100))),
            IsActive = () => c.controls.IsMuted,
            DefaultPressActionId = "sound.mute"
        };
        yield return new DeckDialAction
        {
            Id = "dial.brightness", Name = "Brightness", Look = Look("sun"),
            Available = () => c.controls.DisplayBrightness != null,
            Minimum = () => 0, Maximum = () => 100, DefaultStep = 5,
            Value = () => c.controls.DisplayBrightness is { } b ? Math.Round(b * 100) : null,
            Format = v => $"{v:0}%",
            Set = v => Done(() => c.controls.SetBrightness((float)(v / 100))),
            DefaultPressActionId = DeckActionIds.None
        };
        yield return new DeckDialAction
        {
            Id = "dial.seek", Name = "Track position", Look = Look("music", "music", Green, stateful: true),
            Available = () => c.media.Current is { Duration: > 0 },
            Minimum = () => 0, Maximum = () => Math.Max(1, c.media.Current?.Duration ?? 1), DefaultStep = 1,
            Value = () => c.media.Current is { Duration: > 0 } ? Math.Round(c.media.Position) : null,
            Format = v => c.media.Current is { Duration: > 0 } now ? $"{Clock(v)} / {Clock(now.Duration)}" : "Nothing playing",
            Set = v => Done(() => c.media.Seek(v)),
            IsActive = () => c.media.Current?.IsPlaying == true,
            DefaultPressActionId = "media.playpause"
        };
        yield return new DeckDialAction
        {
            Id = "dial.timer", Name = "Timer", Look = Look("hourglass", "hourglass", Orange, stateful: true),
            Minimum = () => 1, Maximum = () => 120, DefaultStep = 1,
            Value = () => c.countdown.IsActive ? Math.Max(1, Math.Ceiling(c.countdown.Remaining.TotalMinutes)) : c.nextTimerMinutes,
            Format = v => c.countdown.IsActive ? CountdownService.Format(c.countdown.Remaining) + (c.countdown.IsPaused ? " paused" : "") : Minutes(v),
            Set = v => Done(() =>
            {
                if (c.countdown.IsActive)
                    c.countdown.Add(TimeSpan.FromMinutes(v) - c.countdown.Remaining);
                else
                    c.nextTimerMinutes = v;
            }),
            IsActive = () => c.countdown.IsActive,
            Press = () => Done(() =>
            {
                if (c.countdown.IsActive)
                    c.countdown.TogglePause();
                else
                    c.countdown.Start(TimeSpan.FromMinutes(c.nextTimerMinutes));
            })
        };
        yield return new DeckDialAction
        {
            Id = "dial.awake", Name = "Keep awake for", Look = Look("coffee", "coffee", Yellow, stateful: true),
            Minimum = () => 15, Maximum = () => 8 * 60, DefaultStep = 15,
            Value = () => c.awake.IsActive && !c.awake.IsIndefinite ? Math.Clamp(Math.Ceiling(c.awake.Remaining.TotalMinutes), 15, 8 * 60) : c.nextAwakeMinutes,
            Format = v => c.awake.IsIndefinite ? "Until stopped" : c.awake.IsActive ? CountdownService.Format(c.awake.Remaining) : Minutes(v),
            Set = v => Done(() =>
            {
                c.nextAwakeMinutes = v;
                if (c.awake.IsActive)
                    c.awake.Start(TimeSpan.FromMinutes(v));
            }),
            IsActive = () => c.awake.IsActive,
            Press = () => Done(() =>
            {
                if (c.awake.IsActive)
                    c.awake.Stop();
                else
                    c.awake.Start(TimeSpan.FromMinutes(c.nextAwakeMinutes));
            })
        };
        yield return new DeckDialAction
        {
            Id = "dial.prompterspeed", Name = "Teleprompter speed", Look = Look("file-text", "pause", Orange, stateful: true),
            Minimum = () => 5, Maximum = () => 200, DefaultStep = 5,
            Value = () => c.prompter.Speed,
            Format = v => $"{v:0} pt/s",
            Set = v => Done(() => c.settings.TeleprompterSpeed = v),
            IsActive = () => c.prompter.IsRunning,
            DefaultPressActionId = "prompter.toggle"
        };
        yield return new DeckDialAction
        {
            Id = "dial.prompterfont", Name = "Teleprompter text size", Look = Look("file-text"),
            Minimum = () => 12, Maximum = () => 48, DefaultStep = 2,
            Value = () => c.prompter.FontSize,
            Format = v => $"{v:0} pt",
            Set = v => Done(() => c.settings.TeleprompterFontSize = v),
            DefaultPressActionId = DeckActionIds.None
        };
    }

    /// <summary>A number parameter's text, as stored.</summary>
    public static string Text(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
}
