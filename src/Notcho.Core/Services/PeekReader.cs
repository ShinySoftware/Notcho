using Notcho.Tray;
using Shiny;
using Notcho.Platform;
using Notcho.Services.Deck;
using Notcho.Views;

namespace Notcho.Services;

/// <summary>
/// What the closed notch and the plate show beyond the music, the readings and the weather: a recording, the
/// teleprompter, builds, unread, tasks, the tray, a stock, mute, the battery, the share, and the badges shown
/// whatever's turned on (the Deck's Remote, a Whisper model downloading, AirPlay). Read from the services for the
/// items asked for, so every notch and the plate read the same thing.
/// </summary>
[Singleton]
public sealed class PeekReader
{
    /// <summary>The battery is read at most this often.</summary>
    static readonly TimeSpan BatteryReadEvery = TimeSpan.FromSeconds(30);

    readonly DeckRemote remote;
    readonly SpeechModels speechModels;
    readonly AirPlayService receiver;
    readonly CodeService code;
    readonly ShareService share;
    readonly StocksService stocks;
    readonly VoiceNotesService notes;
    readonly CaptureService capture;
    readonly TeleprompterService prompter;
    readonly TasksService tasks;
    readonly FileTrayService tray;
    readonly SystemControlsService controls;
    readonly IBatteryReader? battery;
    readonly VoiceTypingService dictation;
    readonly TimeProvider time;
    /// <summary>The battery as last read, and when.</summary>
    (BatteryReading? Reading, DateTimeOffset At) lastBattery = (null, DateTimeOffset.MinValue);

    public PeekReader(
        DeckRemote remote,
        SpeechModels speechModels,
        AirPlayService receiver,
        CodeService code,
        ShareService share,
        StocksService stocks,
        VoiceNotesService notes,
        CaptureService capture,
        TeleprompterService prompter,
        TasksService tasks,
        FileTrayService tray,
        SystemControlsService controls,
        IEnumerable<IBatteryReader> batteries,
        VoiceTypingService dictation,
        TimeProvider time)
    {
        this.remote = remote;
        this.speechModels = speechModels;
        this.receiver = receiver;
        this.code = code;
        this.share = share;
        this.stocks = stocks;
        this.notes = notes;
        this.capture = capture;
        this.prompter = prompter;
        this.tasks = tasks;
        this.tray = tray;
        this.controls = controls;
        this.battery = batteries.FirstOrDefault();
        this.dictation = dictation;
        this.time = time;
    }

    /// <summary>The computer has a battery to read.</summary>
    public bool HasBattery => this.battery != null;

    /// <summary>The rest of what shows, for the items turned on.</summary>
    /// <param name="openingDownload">Called as the download's badge is clicked, before Settings opens: the notch takes it as a part's click.</param>
    public PeekStatus Read(IReadOnlySet<PeekItem> items, Action? openingDownload = null)
    {
        int? deckRemote = this.remote.IsOn ? this.remote.ConnectedCount : null;
        var (download, downloadState, openDownload) = this.Download(openingDownload);
        var (dictating, dictationShape) = this.Dictation();
        if (items.Count == 0)
            return deckRemote == null && download == null && !this.receiver.ShowsInPeek && dictating == null ? PeekStatus.None : new PeekStatus(DeckRemote: deckRemote, ModelDownload: download, ModelDownloadState: downloadState, OpenModelDownload: openDownload, AirPlay: this.AirPlay(), AirPlayShape: this.AirPlayShape, Dictation: dictating, DictationShape: dictationShape);

        var (build, going) = items.Contains(PeekItem.Builds) ? this.code.BuildSummary : (null, 0);
        var shareGlance = items.Contains(PeekItem.Share) ? this.share.Glance : null;
        var symbol = this.stocks.Symbols.FirstOrDefault();
        return new PeekStatus(
            Recording: items.Contains(PeekItem.VoiceRecording) && this.notes.IsRecording ? () => this.notes.Elapsed : null,
            ScreenRecording: items.Contains(PeekItem.ScreenRecording) && this.capture.ShowsInPeek ? () => this.capture.PeekText : null,
            AirPlay: this.AirPlay(),
            AirPlayShape: this.AirPlayShape,
            Prompting: items.Contains(PeekItem.Teleprompter) && (this.prompter.IsRunning || this.prompter.IsListening),
            Build: build,
            BuildsGoing: going,
            Unread: items.Contains(PeekItem.Inbox) ? this.code.UnreadCount : 0,
            Tasks: items.Contains(PeekItem.Tasks) ? this.tasks.Remaining : 0,
            TrayFiles: items.Contains(PeekItem.Tray) ? this.tray.Files.Count : 0,
            Stock: items.Contains(PeekItem.Stock) && symbol != null ? this.stocks.Get(symbol) : null,
            Muted: items.Contains(PeekItem.Mute) && this.controls.IsMuted,
            Battery: items.Contains(PeekItem.Battery) ? this.ReadBattery() : null,
            DeckRemote: deckRemote,
            Share: shareGlance != null ? () => this.share.Glance : null,
            ShareShape: shareGlance is { } glance ? $"{glance.People}|{PeekView.ShareLook(glance).Symbol}" : null,
            ModelDownload: download,
            ModelDownloadState: downloadState,
            OpenModelDownload: openDownload,
            Dictation: dictating,
            DictationShape: dictationShape
        );
    }

    /// <summary>Dictation, while it's doing anything (whatever's turned on), and what its badge looks like.</summary>
    (VoiceTypingService? Dictation, string? Shape) Dictation()
        => this.dictation.State == VoiceTypingState.Idle ? (null, null) : (this.dictation, $"{this.dictation.State}|{this.dictation.IsHandsFree}|{this.dictation.Message}");

    /// <summary>
    /// The receiver, like a Live Activity (whatever's turned on): the code a device is asking for, or a device's
    /// recording and its length. Null when there's neither.
    /// </summary>
    Func<string>? AirPlay()
    {
        if (this.receiver.Code is { } code)
            return () => this.receiver.Code ?? code;
        if (this.receiver.Devices.FirstOrDefault(d => d.IsRecording) is { } recording)
            return () => $"{recording.Name} · {(recording.RecordingElapsed.TotalHours >= 1 ? recording.RecordingElapsed.ToString(@"h\:mm\:ss") : recording.RecordingElapsed.ToString(@"m\:ss"))}";
        return null;
    }

    /// <summary>Which receiver badge shows ("code", "recording" or none): a change rebuilds what shows it.</summary>
    string? AirPlayShape => this.receiver.Code != null ? "code" : this.receiver.Devices.Any(d => d.IsRecording) ? "recording" : null;

    /// <summary>The battery, read at most every <see cref="BatteryReadEvery"/>.</summary>
    public BatteryReading? ReadBattery()
    {
        if (this.battery == null)
            return null;
        var now = this.time.GetUtcNow();
        if (now - this.lastBattery.At >= BatteryReadEvery)
            this.lastBattery = (this.battery.Read(), now);
        return this.lastBattery.Reading;
    }

    /// <summary>The Whisper download, while one is under way, and clicking it: Settings at Speech to Text.</summary>
    (Func<ModelDownload?>? Download, ModelDownloadState? State, Action? Open) Download(Action? opening)
    {
        if (this.speechModels.Current is not { IsInFlight: true } download)
            return (null, null, null);
        return (() => this.speechModels.Current is { IsInFlight: true } now ? now : null, download.State, () =>
        {
            opening?.Invoke();
            SpeechNote.OpenSettings?.Invoke();
        });
    }
}
