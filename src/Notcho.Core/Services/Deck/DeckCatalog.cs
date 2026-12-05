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
    readonly DeckCatalogLocalized l;
    readonly Dictionary<string, DeckAction> actions;
    readonly Dictionary<string, DeckDialAction> dials;
    /// <summary>The scripts running now, by key, so their keys show Active.</summary>
    readonly HashSet<string> runningScripts = [];

    /// <summary>What the timer and keep-awake dials set while nothing is running; a press starts it.</summary>
    double nextTimerMinutes = 5;
    double nextAwakeMinutes = 60;

    public DeckCatalog(IServiceProvider services, INowPlayingService media, SystemControlsService controls, KeepAwakeService awake, CountdownService countdown, TeleprompterService prompter, VoiceNotesService notes, AppSettings settings, IDeckLauncher launcher, PresentationService presentation, DeckInput input, Notcho.Services.Deck.DeckCatalogLocalized l)
    {
        this.l = l;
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
        this.AirPlay.Changed += (_, _) => this.OnChanged();
        this.Dictation.Changed += (_, _) => this.OnChanged();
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

    /// <summary>Mirrored devices: the AirPlay keys act on the latest to start mirroring.</summary>
    AirPlayService AirPlay => this.services.GetRequiredService<AirPlayService>();

    /// <summary>Dictation, from the container when first used: it depends on more than the deck needs up front.</summary>
    VoiceTypingService Dictation => this.services.GetRequiredService<VoiceTypingService>();

    /// <summary>The catalog's strings, for the default deck's folder names.</summary>
    internal DeckCatalogLocalized Localized => this.l;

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
            Id = "media.playpause", Name = c.l.PlayPause, Group = c.l.GroupMedia,
            Look = Look("play", "pause", Green, stateful: true),
            Run = (_, _) => Done(() => c.media.PlayPause()),
            State = _ => new DeckActionState(c.media.Current?.IsPlaying == true),
            Describe = _ => c.l.Play
        };
        yield return new DeckAction
        {
            Id = "media.next", Name = c.l.NextTrack, Group = c.l.GroupMedia, Look = Look("skip-forward"),
            Run = (_, _) => Done(() => c.media.Next()), Describe = _ => c.l.Next
        };
        yield return new DeckAction
        {
            Id = "media.previous", Name = c.l.PreviousTrack, Group = c.l.GroupMedia, Look = Look("skip-back"),
            Run = (_, _) => Done(() => c.media.Previous()), Describe = _ => c.l.Previous
        };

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

        // Keep awake
        yield return new DeckAction
        {
            Id = "awake.toggle", Name = c.l.AwakeToggle, Group = c.l.GroupAwake, Look = Look("coffee", "coffee", Yellow, stateful: true),
            Run = (_, _) => Done(c.awake.Toggle),
            State = _ => new DeckActionState(c.awake.IsActive, c.AwakeLabel()),
            Describe = _ => c.l.Awake
        };
        DeckParameter awakeFor = new("minutes", c.l.Minutes, DeckParameterKind.Number, "60", "min", 1, 24 * 60);
        yield return new DeckAction
        {
            Id = "awake.start", Name = c.l.AwakeFor, Group = c.l.GroupAwake, Look = Look("coffee", "coffee", Yellow, stateful: true), Parameters = [awakeFor],
            Run = (k, _) => Done(() => c.awake.Start(TimeSpan.FromMinutes(c.Action("awake.start")!.Number(k, "minutes")))),
            State = _ => new DeckActionState(c.awake.IsActive, c.AwakeLabel()),
            Describe = k => Minutes(c.Action("awake.start")!.Number(k, "minutes"))
        };

        // Timer
        DeckParameter timerFor = new("minutes", c.l.Minutes, DeckParameterKind.Number, "5", "min", 1, 24 * 60);
        yield return new DeckAction
        {
            Id = "timer.start", Name = c.l.StartTimer, Group = c.l.GroupTimer, Look = Look("hourglass", "hourglass", Orange, stateful: true), Parameters = [timerFor],
            Run = (k, _) => Done(() => c.countdown.Start(TimeSpan.FromMinutes(c.Action("timer.start")!.Number(k, "minutes")))),
            State = _ => new DeckActionState(c.countdown.IsActive, c.TimerLabel()),
            Describe = k => Minutes(c.Action("timer.start")!.Number(k, "minutes"))
        };
        DeckParameter timerAdd = new("minutes", c.l.Minutes, DeckParameterKind.Number, "1", "min", 1, 120);
        yield return new DeckAction
        {
            Id = "timer.add", Name = c.l.AddTime, Group = c.l.GroupTimer, Look = Look("plus"), Parameters = [timerAdd],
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
            Id = "timer.pause", Name = c.l.PauseTimer, Group = c.l.GroupTimer, Look = Look("pause", "play", Orange, stateful: true),
            Run = (_, _) => Done(() =>
            {
                if (c.countdown.IsActive)
                    c.countdown.TogglePause();
            }),
            State = _ => new DeckActionState(c.countdown.IsPaused, c.TimerLabel()),
            Describe = _ => c.l.Pause
        };
        yield return new DeckAction
        {
            Id = "timer.cancel", Name = c.l.CancelTimer, Group = c.l.GroupTimer, Look = Look("x-circle", null, Red),
            Run = (_, _) => Done(c.countdown.Cancel), Describe = _ => c.l.Cancel
        };

        // Teleprompter
        yield return new DeckAction
        {
            Id = "prompter.toggle", Name = c.l.PrompterToggle, Group = c.l.GroupPrompter, Look = Look("file-text", "pause", Orange, stateful: true),
            Run = (_, _) => Done(c.prompter.Toggle), State = _ => new DeckActionState(c.prompter.IsRunning), Describe = _ => c.l.Prompter
        };
        yield return new DeckAction
        {
            Id = "prompter.restart", Name = c.l.PrompterRestart, Group = c.l.GroupPrompter, Look = Look("refresh"),
            Run = (_, _) => Done(c.prompter.Restart), Describe = _ => c.l.FromTop
        };
        yield return new DeckAction
        {
            Id = "prompter.faster", Name = c.l.PrompterFaster, Group = c.l.GroupPrompter, Look = Look("chevron-up"),
            Run = (_, _) => Done(() => c.prompter.ChangeSpeed(5)), Describe = _ => c.l.Faster
        };
        yield return new DeckAction
        {
            Id = "prompter.slower", Name = c.l.PrompterSlower, Group = c.l.GroupPrompter, Look = Look("chevron-down"),
            Run = (_, _) => Done(() => c.prompter.ChangeSpeed(-5)), Describe = _ => c.l.Slower
        };
        yield return new DeckAction
        {
            Id = "prompter.listen", Name = c.l.PrompterListen, Group = c.l.GroupPrompter, Look = Look("microphone", "microphone", Green, stateful: true),
            Available = () => c.prompter.CanFollowVoice,
            Run = (_, _) => c.prompter.ToggleListening(), State = _ => new DeckActionState(c.prompter.IsListening), Describe = _ => c.l.FollowMe
        };

        // Voice notes
        yield return new DeckAction
        {
            Id = "notes.record", Name = c.l.RecordNote, Group = c.l.GroupNotes, Look = Look("microphone", "record", Red, stateful: true),
            Run = (_, _) => c.notes.ToggleRecordingAsync(), State = _ => new DeckActionState(c.notes.IsRecording), Describe = _ => c.l.Record
        };

        // Dictation: a deck key can't be held, so it starts hands-free listening, and a second press types what was said.
        yield return new DeckAction
        {
            Id = "dictation.toggle", Name = c.l.DictationToggle, Group = c.l.GroupDictation, Look = Look("microphone", "microphone", Red, stateful: true),
            Available = () => c.Dictation.IsSupported,
            Run = (_, _) => c.Dictation.ToggleHandsFreeAsync(),
            State = _ => new DeckActionState(c.Dictation.State == VoiceTypingState.Listening),
            Describe = _ => c.l.Dictate
        };
        yield return new DeckAction
        {
            Id = "dictation.pastelast", Name = c.l.DictationPasteLast, Group = c.l.GroupDictation, Look = Look("file-text"),
            Available = () => c.Dictation.IsSupported,
            Run = (_, _) => c.Dictation.PasteLastAsync(),
            Describe = _ => c.l.PasteLast
        };

        // AirPlay: the latest device to start mirroring.
        yield return new DeckAction
        {
            Id = "airplay.screenshot", Name = c.l.AirPlayScreenshot, Group = c.l.GroupAirPlay, Look = Look("camera"),
            Available = () => c.AirPlay.IsAvailable,
            Run = async (_, _) =>
            {
                if (c.AirPlay.Latest is { } device)
                    await c.AirPlay.ScreenshotAsync(device);
            },
            Describe = _ => c.l.Screenshot
        };
        yield return new DeckAction
        {
            Id = "airplay.record", Name = c.l.AirPlayRecord, Group = c.l.GroupAirPlay, Look = Look("video", "record", Red, stateful: true),
            Available = () => c.AirPlay.IsAvailable,
            Run = async (_, _) =>
            {
                if (c.AirPlay.Latest is { } device)
                    await c.AirPlay.ToggleRecordingAsync(device);
            },
            State = _ => new DeckActionState(c.AirPlay.Latest?.IsRecording == true),
            Describe = _ => c.l.Record
        };
        yield return new DeckAction
        {
            Id = "airplay.ontop", Name = c.l.AirPlayOnTop, Group = c.l.GroupAirPlay, Look = Look("pin", "pin", Blue, stateful: true),
            Available = () => c.AirPlay.IsAvailable,
            Run = (_, _) => Done(() =>
            {
                if (c.AirPlay.Latest is { } device)
                    c.AirPlay.ToggleKeepOnTop(device);
            }),
            State = _ => new DeckActionState(c.AirPlay.Latest?.KeepOnTop == true),
            Describe = _ => c.l.OnTop
        };

        // The notch
        yield return new DeckAction
        {
            Id = "notch.tab", Name = c.l.OpenTab, Group = c.l.GroupNotch, Look = Look("home"),
            Parameters = [new DeckParameter("tab", c.l.Tab, DeckParameterKind.Tab, nameof(NotchTab.Media))],
            Run = (k, _) => Done(() =>
            {
                if (Enum.TryParse<NotchTab>(k.Parameter("tab") ?? nameof(NotchTab.Media), out var tab))
                    c.services.GetRequiredService<Notches>().OpenPinned(tab);
            }),
            Describe = k => NotchTabInfo.All.FirstOrDefault(t => t.Tab.ToString() == (k.Parameter("tab") ?? nameof(NotchTab.Media)))?.Name ?? c.l.Tab
        };

        // Presentation
        yield return new DeckAction
        {
            Id = "present.mode", Name = c.l.PresentMode, Group = c.l.GroupPresent, Look = Look("window", "window", Orange, stateful: true),
            Run = (_, _) => Done(c.presentation.Toggle),
            State = _ => new DeckActionState(c.presentation.IsOn),
            Describe = _ => c.l.Present
        };
        yield return new DeckAction
        {
            Id = "present.icons", Name = c.l.HideIcons, Group = c.l.GroupPresent, Look = Look("folder", "eye", Orange, stateful: true),
            Available = () => c.presentation.CanHideIcons,
            Run = (_, _) => Done(c.presentation.ToggleIcons),
            State = _ => new DeckActionState(c.presentation.IconsHidden),
            Describe = _ => c.l.Icons
        };
        yield return new DeckAction
        {
            Id = "present.dock", Name = c.presentation.HideDockTitle, Group = c.l.GroupPresent, Look = Look("collapse", "expand", Orange, stateful: true),
            Available = () => c.presentation.CanHideDock,
            Run = (_, _) => Done(c.presentation.ToggleDock),
            State = _ => new DeckActionState(c.presentation.DockHidden),
            Describe = _ => c.presentation.DockLabel
        };
        yield return this.KeysAction("slides.next", c.l.NextSlide, c.l.GroupPresent, Look("arrow-right"), "Right", _ => c.l.Next);
        yield return this.KeysAction("slides.previous", c.l.PreviousSlide, c.l.GroupPresent, Look("arrow-left"), "Left", _ => c.l.Back);
        yield return this.KeysAction("slides.start", c.l.StartShow, c.l.GroupPresent, Look("play", null, Green), StartShowKeys, _ => c.l.Start);
        yield return this.KeysAction("slides.black", c.l.BlackScreen, c.l.GroupPresent, Look("square"), "B", _ => c.l.Black);
        yield return this.KeysAction("slides.end", c.l.EndShow, c.l.GroupPresent, Look("x-circle", null, Red), "Esc", _ => c.l.End);
        yield return this.KeysAction("keys.press", c.l.PressKeys, c.l.GroupRun, Look("keys", "edit"), "", k => KeyCombo.Parse(k.Parameter("keys"))?.Format(OperatingSystem.IsMacOS()) ?? c.l.Keys);

        // Several at once
        yield return new DeckAction
        {
            Id = DeckActionIds.Multi, Name = c.l.MultiAction, Group = c.l.GroupDeck, Look = Look("box", "loader", Blue, stateful: true),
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
            Id = "run.shortcut", Name = c.l.RunShortcut, Group = c.l.GroupRun, Look = Look("bolt", "bolt", Yellow, stateful: true), NeedsScripts = true,
            Available = () => c.launcher.HasShortcuts,
            Parameters = [new DeckParameter("name", c.l.ShortcutName, DeckParameterKind.Text)],
            Run = (k, ct) => c.Tracked(k, () => c.launcher.RunShortcutAsync(k.Parameter("name") ?? throw new InvalidOperationException(c.l.NoShortcut), ct)),
            State = k => new DeckActionState(c.runningScripts.Contains(k.Id)),
            Describe = k => k.Parameter("name") ?? c.l.Shortcut
        };
        yield return new DeckAction
        {
            Id = "run.script", Name = c.l.RunScript, Group = c.l.GroupRun, Look = Look("cog", "loader", Orange, stateful: true), NeedsScripts = true,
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
    DeckAction KeysAction(string id, string name, string group, ActionLook look, string keys, Func<DeckKey, string> describe) => new()
    {
        Id = id, Name = name, Group = group, Look = look,
        Parameters = [new DeckParameter("keys", this.l.KeysExample, DeckParameterKind.Text, keys)],
        Available = () => this.input.IsAvailable,
        Run = (k, _) =>
        {
            var text = k.Parameter("keys") ?? keys;
            var combo = KeyCombo.Parse(text) ?? throw new InvalidOperationException(text.Length == 0
                ? this.l.NoKeysToPress
                : this.l.UnknownComboFormat(text));
            return Done(() => this.input.Press(combo));
        },
        Describe = describe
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
        yield return new DeckDialAction
        {
            Id = "dial.seek", Name = c.l.TrackPosition, Look = Look("music", "music", Green, stateful: true),
            Available = () => c.media.Current is { Duration: > 0 },
            Minimum = () => 0, Maximum = () => Math.Max(1, c.media.Current?.Duration ?? 1), DefaultStep = 1,
            Value = () => c.media.Current is { Duration: > 0 } ? Math.Round(c.media.Position) : null,
            Format = v => c.media.Current is { Duration: > 0 } now ? $"{Clock(v)} / {Clock(now.Duration)}" : c.l.NothingPlaying,
            Set = v => Done(() => c.media.Seek(v)),
            IsActive = () => c.media.Current?.IsPlaying == true,
            DefaultPressActionId = "media.playpause"
        };
        yield return new DeckDialAction
        {
            Id = "dial.timer", Name = c.l.Timer, Look = Look("hourglass", "hourglass", Orange, stateful: true),
            Minimum = () => 1, Maximum = () => 120, DefaultStep = 1,
            Value = () => c.countdown.IsActive ? Math.Max(1, Math.Ceiling(c.countdown.Remaining.TotalMinutes)) : c.nextTimerMinutes,
            Format = v => !c.countdown.IsActive ? Minutes(v) : c.countdown.IsPaused ? c.l.PausedFormat(CountdownService.Format(c.countdown.Remaining)) : CountdownService.Format(c.countdown.Remaining),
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
            Id = "dial.awake", Name = c.l.AwakeForDial, Look = Look("coffee", "coffee", Yellow, stateful: true),
            Minimum = () => 15, Maximum = () => 8 * 60, DefaultStep = 15,
            Value = () => c.awake.IsActive && !c.awake.IsIndefinite ? Math.Clamp(Math.Ceiling(c.awake.Remaining.TotalMinutes), 15, 8 * 60) : c.nextAwakeMinutes,
            Format = v => c.awake.IsIndefinite ? c.l.UntilStopped : c.awake.IsActive ? CountdownService.Format(c.awake.Remaining) : Minutes(v),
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
            Id = "dial.prompterspeed", Name = c.l.PrompterSpeed, Look = Look("file-text", "pause", Orange, stateful: true),
            Minimum = () => 5, Maximum = () => 200, DefaultStep = 5,
            Value = () => c.prompter.Speed,
            Format = v => $"{v:0} pt/s",
            Set = v => Done(() => c.settings.TeleprompterSpeed = v),
            IsActive = () => c.prompter.IsRunning,
            DefaultPressActionId = "prompter.toggle"
        };
        yield return new DeckDialAction
        {
            Id = "dial.prompterfont", Name = c.l.PrompterTextSize, Look = Look("file-text"),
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
