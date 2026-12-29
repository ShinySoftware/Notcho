using Microsoft.Extensions.Logging;
using Notcho.Pages;
using Notcho.Platform;
using Notcho.Services;
using Notcho.Services.Deck;
using Notcho.Views;
using static Notcho.Services.Deck.DeckKit;

namespace Notcho.Chips;

/// <summary>
/// Meeting minutes: one button records the microphone and what the computer plays together, so both sides of a call are
/// heard; stopped, Episode's Whisper transcribes it (<see cref="IRecordingTranscriber"/>), the Assistant's AI service
/// writes a summary and the action items (<see cref="IAiChat"/>), and the action items go on the task list
/// (<see cref="ITaskSink"/>). It knows none of those chips: each is an SDK interface it goes without when it's missing.
/// While it records the closed notch shows a red dot and the time, which nothing hides (see <see cref="MinutesItem"/>).
/// </summary>
public sealed class MinutesChip : NotchoChip
{
    public override string Id => "minutes";

    public override void Configure(ChipBuilder chip)
    {
        chip.Services.AddMinutesChipServices();
        chip.Services.AddStronglyTypedLocalizations();
        chip.Settings<MinutesSettings>();
        chip.Tab<MinutesTab>(t =>
        {
            t.Id = MinutesService.TabId;
            // A part of Episode's tab, under its switch, rather than a row of its own.
            t.PartOf = "Episode";
            t.Symbol = "person.2.wave.2.fill";
            t.Name = sp => sp.GetRequiredService<MinutesChipLocalized>().Minutes;
            t.Keywords = sp => sp.GetRequiredService<MinutesChipLocalized>().MinutesKeywords;
            t.About = sp => sp.GetRequiredService<MinutesChipLocalized>().MinutesAbout;
            t.Group = TabGroup.Tools;
            t.GroupOrder = 7;
            // Read in full, and recording is started on purpose from it: not a desktop widget.
            t.CanBeWidget = false;
            t.IsAvailable = sp => sp.GetRequiredService<MinutesService>().IsSupported;
            t.RebuildOn<MinutesService>((s, h) => s.Changed += h, (s, h) => s.Changed -= h);
        });
        chip.SettingsPage<MinutesPage>();
        chip.Permission<MinutesComputerPermission>();
        chip.Permission<MinutesMicrophonePermission>();
        chip.Notch<MinutesNotch>();
        chip.Item<MinutesItem>();
        chip.DayRecap<MinutesRecap>();
        // The Assistant finds and reads past meetings; nothing it can do starts a recording.
        chip.AiTools<MinutesAiTools>();
        chip.DeckActions<MinutesDeckActions>();
        chip.Services.AddSingleton<MinutesStart>();
        chip.Lifecycle<MinutesStart>();
        // Minutes waiting for an AI service are written once one is set up, and a Whisper model downloaded lets the queue go on.
        chip.Services.AddSingleton<MinutesRefresh>();
        chip.Refresh<MinutesRefresh>(TimeSpan.FromMinutes(1));
        chip.GuideStep(MinutesService.RecordedStep, GuideGoals.Assistant, s => s
            .New("8.0")
            .Order(20)
            .Title<MinutesChipLocalized>(l => l.GuideRecord)
            .Detail<MinutesChipLocalized>(l => l.GuideRecordDetail)
            .AvailableWhen(sp => sp.GetRequiredService<MinutesService>().IsSupported)
            .DoItOpens<MinutesChipLocalized>(l => l.GuideOpen, MinutesService.TabId));
    }
}

/// <summary>
/// The recording, on the closed notch: a red dot and how long it's been going, whenever a meeting is being recorded.
/// Never hidden, so nobody is recorded without it showing: it's always on the closed notch (<see cref="AlwaysInPeek"/>),
/// with no switch in Settings ▸ Notch to turn it off (no <see cref="NotchItem.PeekSettingsOrder"/>), never taking turns at
/// the right end with the countdown and the weather (no <see cref="NotchItem.RightEndPriority"/>), and a badge on the plate
/// whatever its tiles are. Nothing that hides the desktop's other things (presentation mode, full screen, hidden tabs)
/// touches the closed notch. A click opens the tab: stopping is the tab's button, never a stray click.
/// </summary>
sealed class MinutesItem : NotchItem
{
    readonly MinutesService minutes;
    readonly MinutesChipLocalized l;

    public MinutesItem(MinutesService minutes, MinutesChipLocalized l)
    {
        this.minutes = minutes;
        this.l = l;
        minutes.Changed += (_, _) => this.RaiseChanged();
    }

    public override string Id => "MeetingRecording";
    public override string Name => this.l.ItemRecording;
    public override string Symbol => "record.circle.fill";
    public override Color Color => Ui.Red;
    public override string Tab => MinutesService.TabId;
    public override bool AlwaysInPeek => true;
    public override int PeekOrder => 39;
    public override bool PlateBadge => true;
    public override int PlateBadgeOrder => 0;
    public override string Key => this.minutes.IsRecording ? "recording" : "";

    public override PeekPart? Peek(PeekKit kit)
        => this.minutes.IsRecording ? kit.TickingBadge("record.circle.fill", Ui.Red, () => this.minutes.ElapsedText, Ui.Red, widest: "88:88") : null;

    public override View? Plate(PlateKit kit)
    {
        if (!this.minutes.IsRecording)
            return null;
        var length = kit.Main(this.minutes.ElapsedText, Ui.Red, kit.Widest("88:88", kit.M.Title));
        kit.Tick(() => length.Text = this.minutes.ElapsedText);
        var body = kit.Row(kit.Symbol(this.Symbol, Ui.Red), kit.Lines(length, kit.Sub(this.l.ItemRecording)));
        var button = Ui.SymbolButton("stop.fill", () => _ = this.minutes.StopAsync(), kit.M.Symbol * 0.7, Ui.Red, this.l.Stop);
        return kit.Tile(this, body, null, button);
    }
}

/// <summary>The open tab's time, level and progress move in place; anything else builds it again.</summary>
sealed class MinutesNotch(MinutesService minutes) : NotchBehaviour
{
    public override void Attach(INotch notch)
    {
        this.On(h => minutes.Moved += h, h => minutes.Moved -= h, () =>
        {
            if (notch.IsShowing(MinutesService.TabId) && notch.Body is MinutesTab open)
                open.ShowLive();
        });
        // The closed notch's dot comes and goes with the recording at once, not at the next minute.
        this.On(h => minutes.Changed += h, h => minutes.Changed -= h, notch.RefreshPeek);
    }

    public override bool NeedsSeconds(INotch notch) => minutes.IsRecording;
}

/// <summary>Hearing what the computer plays (Screen Recording, on a Mac), at the top of Settings ▸ Meeting minutes.</summary>
sealed class MinutesComputerPermission(MinutesService minutes, MinutesChipLocalized l) : IChipPermission
{
    public bool OnChipPage => true;
    public int Order => 0;
    public string Name => l.ComputerPermission;
    public string Symbol => "speaker.wave.2.fill";
    public Color Tint => Ui.Blue;
    public bool IsSupported => minutes.IsSupported && OperatingSystem.IsMacOS();
    public bool IsAuthorized => minutes.Recorder?.CanHearComputer == true;
    public bool IsDenied => minutes.Recorder?.ComputerDenied == true;
    public string AskTitle => l.AllowComputer;
    public Task RequestAsync() => minutes.Recorder?.RequestComputerAsync() ?? Task.CompletedTask;
}

/// <summary>The microphone, at the top of Settings ▸ Meeting minutes.</summary>
sealed class MinutesMicrophonePermission(MinutesService minutes, MinutesChipLocalized l) : IChipPermission
{
    public bool OnChipPage => true;
    public int Order => 1;
    public string Name => l.MicrophonePermission;
    public string Symbol => "mic.fill";
    public Color Tint => Ui.Red;
    public bool IsSupported => minutes.IsSupported && OperatingSystem.IsMacOS();
    public bool IsAuthorized => minutes.Recorder?.CanHearMicrophone == true;
    public bool IsDenied => minutes.Recorder?.MicrophoneDenied == true;
    public string AskTitle => l.AllowMicrophone;
    public Task RequestAsync() => minutes.Recorder?.RequestMicrophoneAsync() ?? Task.CompletedTask;
}

/// <summary>Recording a meeting from the deck, a toggle that shows whether it's recording. The id is saved in deck layouts: never renamed.</summary>
sealed class MinutesDeckActions : IDeckActionSource
{
    public MinutesDeckActions(MinutesService minutes, MinutesChipLocalized l)
    {
        minutes.Changed += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
        this.Actions =
        [
            new DeckAction
            {
                Id = "minutes.record", Name = l.RecordMeeting, Group = l.Minutes, Look = Look("microphone", "record", Red, stateful: true),
                Available = () => minutes.IsSupported,
                Run = (_, _) => minutes.ToggleAsync(),
                State = _ => minutes.IsRecording ? new DeckActionState(true, minutes.ElapsedText) : DeckActionState.Off,
                Describe = _ => l.RecordMeeting
            }
        ];
    }

    public int Order => 52;

    public IEnumerable<DeckAction> Actions { get; }

    public event EventHandler? Changed;
}

/// <summary>
/// Reads the meetings kept here at start (taking one that was recording when Notcho quit as stopped), watches the
/// shortcut that starts and stops a recording, and finishes a recording under way as Notcho quits.
/// </summary>
sealed class MinutesStart : IChipLifecycle
{
    readonly MinutesService minutes;
    readonly MinutesSettings settings;
    readonly IGlobalKey? key;
    readonly ILogger logger;

    public MinutesStart(MinutesService minutes, MinutesSettings settings, IEnumerable<IGlobalKey> keys, ILogger<MinutesStart> logger)
    {
        this.minutes = minutes;
        this.settings = settings;
        this.key = keys.FirstOrDefault();
        this.logger = logger;
    }

    /// <summary>The head can watch a shortcut in other apps.</summary>
    public bool CanWatch => this.key is { CanWatchShortcuts: true };

    public Task StartAsync(CancellationToken ct)
    {
        this.minutes.Start();
        if (this.key != null)
            this.key.Changed += this.OnKey;
        this.settings.Changed += (_, name) =>
        {
            if (name == nameof(MinutesSettings.MinutesKey))
                this.Watch();
        };
        this.Watch();
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken ct)
    {
        this.key?.Stop(MinutesService.KeyOwner);
        try
        {
            await this.minutes.QuitAsync();
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "The meeting recording didn't finish as Notcho quit");
        }
    }

    void Watch()
    {
        if (this.key is not { CanWatchShortcuts: true } global || !this.minutes.IsSupported)
            return;
        if (KeyShortcuts.Normalise(this.settings.MinutesKey) is { } shortcut)
            global.Watch(MinutesService.KeyOwner, shortcut);
        else
            global.Stop(MinutesService.KeyOwner);
    }

    void OnKey(object? sender, GlobalKeyEventArgs e)
    {
        if (e.Owner != MinutesService.KeyOwner || e.Event != GlobalKeyEvent.Down)
            return;
        _ = this.minutes.ToggleAsync();
    }
}

/// <summary>The minute's look at the queue: minutes waiting for an AI service are written once one is ready.</summary>
sealed class MinutesRefresh(MinutesService minutes) : IRefreshable
{
    public Task RefreshAsync(CancellationToken ct)
    {
        minutes.Kick();
        return Task.CompletedTask;
    }
}
