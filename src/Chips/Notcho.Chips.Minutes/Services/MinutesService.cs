using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Shiny;
using Notcho.Platform;

namespace Notcho.Services;

/// <summary>
/// Meeting minutes: one press records the microphone and what the computer plays together (so both sides of a call are
/// heard); stopped, the recording is transcribed by Episode's Whisper (<see cref="IRecordingTranscriber"/>) and the
/// Assistant's AI service (<see cref="IAiChat"/>) writes a summary and the action items, which go on the task list
/// (<see cref="ITaskSink"/>). A list of meetings done to copy from, save as Markdown or delete.
/// </summary>
/// <remarks>
/// <para>
/// Recording only ever starts from the person's own press (the tab's button, a deck key, the shortcut): nothing here
/// starts it, and while it records the closed notch says so whatever else is going on (see <c>MinutesItem</c>).
/// </para>
/// <para>
/// Each meeting is a JSON file of its own in Notcho's folder, written as it moves on, so one left when Notcho quits carries
/// on at the next start: what was recording is taken as stopped where it got to (the recording is written in fragments,
/// so what was recorded is kept), what was being transcribed or written starts that step again. Without a transcriber
/// (Episode not running, or Whisper without its model) a meeting waits; without an AI service it's done with its transcript
/// alone, and written as soon as one is ready.
/// </para>
/// </remarks>
[Singleton]
public sealed class MinutesService
{
    static readonly TimeSpan ProgressEvery = TimeSpan.FromMilliseconds(250);
    static readonly TimeSpan LiveEvery = TimeSpan.FromMilliseconds(100);
    static readonly TimeSpan CopiedFor = TimeSpan.FromSeconds(1.5);

    readonly IMeetingRecorder? recorder;
    readonly IEnumerable<IRecordingTranscriber> transcribers;
    readonly IEnumerable<IAiChat> chats;
    readonly IEnumerable<ITaskSink> sinks;
    readonly IEnumerable<IMeetingNow> calendars;
    readonly MinutesSettings settings;
    readonly IFileDialogs? dialogs;
    readonly IDispatcher dispatcher;
    readonly IClipboard clipboard;
    readonly TimeProvider time;
    readonly MinutesServiceLocalized l;
    readonly ILogger logger;
    readonly GuideMarks? guide;
    readonly Lock gate = new();
    readonly List<MinutesMeeting> meetings = [];
    readonly string folder;
    readonly string recordings;
    bool running;
    bool starting;
    IMeetingRecording? recording;
    MinutesMeeting? recordingMeeting;
    ITimer? live;
    CancellationTokenSource? working;
    string? workingId;
    DateTimeOffset lastProgress;
    int copiedToken;

    public MinutesService(
        IEnumerable<IMeetingRecorder> recorders,
        IEnumerable<IRecordingTranscriber> transcribers,
        IEnumerable<IAiChat> chats,
        IEnumerable<ITaskSink> sinks,
        IEnumerable<IMeetingNow> calendars,
        MinutesSettings settings,
        IEnumerable<IFileDialogs> dialogs,
        IDispatcher dispatcher,
        IClipboard clipboard,
        TimeProvider time,
        Notcho.Services.MinutesServiceLocalized l,
        ILogger<MinutesService> logger,
        GuideMarks? guide = null)
        : this(recorders, transcribers, chats, sinks, calendars, settings, dialogs, dispatcher, clipboard, time, l, logger, guide,
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Notcho", "Minutes"))
    {
    }

    /// <summary>Kept in <paramref name="folder"/>: the tests' own.</summary>
    internal MinutesService(
        IEnumerable<IMeetingRecorder> recorders,
        IEnumerable<IRecordingTranscriber> transcribers,
        IEnumerable<IAiChat> chats,
        IEnumerable<ITaskSink> sinks,
        IEnumerable<IMeetingNow> calendars,
        MinutesSettings settings,
        IEnumerable<IFileDialogs> dialogs,
        IDispatcher dispatcher,
        IClipboard clipboard,
        TimeProvider time,
        MinutesServiceLocalized l,
        ILogger<MinutesService> logger,
        GuideMarks? guide,
        string folder)
    {
        this.recorder = recorders.FirstOrDefault();
        this.transcribers = transcribers;
        this.chats = chats;
        this.sinks = sinks;
        this.calendars = calendars;
        this.settings = settings;
        this.dialogs = dialogs.FirstOrDefault();
        this.dispatcher = dispatcher;
        this.clipboard = clipboard;
        this.time = time;
        this.l = l;
        this.logger = logger;
        this.guide = guide;
        this.folder = folder;
        this.recordings = Path.Combine(folder, "Recordings");
        // A Whisper model arriving (or another picked) lets a waiting meeting go on.
        foreach (var transcriber in transcribers)
        {
            transcriber.Changed += (_, _) =>
            {
                this.Kick();
                this.Raise();
            };
        }
    }

    /// <summary>The tab's chip id and its tab's: the Settings page goes by the same.</summary>
    public const string TabId = "Minutes";

    /// <summary>The step marked once a meeting has been recorded.</summary>
    public const string RecordedStep = "minutes.recorded";

    /// <summary>The shortcut's owner with <see cref="IGlobalKey"/>.</summary>
    /// <summary>Starting and stopping a recording: the action its keys press, only ever the person's. Never renamed.</summary>
    public const string RecordId = "minutes.record";

    /// <summary>Anything about the meetings changed but how far the one under way has got: the tab is built again.</summary>
    public event EventHandler? Changed;

    /// <summary>The one under way got further, or the recording's time and level moved on: the tab moves them in place.</summary>
    public event EventHandler? Moved;

    /// <summary>This computer can record a meeting.</summary>
    public bool IsSupported => this.recorder?.IsSupported == true;

    /// <summary>Why it can't, in a sentence; null when it can, or there's simply no recorder on this head.</summary>
    public string? Unsupported => this.recorder?.Unsupported;

    public IMeetingRecorder? Recorder => this.recorder;

    /// <summary>A meeting is being recorded now (or starting to be).</summary>
    public bool IsRecording => this.recording != null || this.starting;

    /// <summary>How long the meeting has been recording.</summary>
    public TimeSpan Elapsed => this.recording?.Elapsed ?? TimeSpan.Zero;

    /// <summary>"12:34", the recording's length so far.</summary>
    public string ElapsedText => MinutesText.Time(this.Elapsed.TotalSeconds);

    /// <summary>How loud the recording is now, 0 to 1.</summary>
    public double Level => this.recording?.Level ?? 0;

    /// <summary>The meeting being recorded; null when none is.</summary>
    public MinutesMeeting? Current => this.recordingMeeting;

    /// <summary>Why the last recording couldn't start, or stopped on its own, in a sentence; cleared by the next press.</summary>
    public string? Problem { get; private set; }

    /// <summary>Every meeting, in the order recorded.</summary>
    public IReadOnlyList<MinutesMeeting> Meetings
    {
        get
        {
            lock (this.gate)
                return this.meetings.ToList();
        }
    }

    /// <summary>The ones waiting, under way or stopped (not the one recording): the queue, in order.</summary>
    public IReadOnlyList<MinutesMeeting> Queue => this.Meetings.Where(m => m.State is not (MinutesState.Done or MinutesState.Recording)).ToList();

    /// <summary>The ones done: the list, the latest first.</summary>
    public IReadOnlyList<MinutesMeeting> Done => this.Meetings.Where(m => m.State == MinutesState.Done).OrderByDescending(m => m.Started).ToList();

    /// <summary>The meeting the tab shows in full; null for the list.</summary>
    public MinutesMeeting? Open => this.OpenId is { } id ? this.Find(id) : null;

    public string? OpenId { get; private set; }

    /// <summary>The meeting whose Delete was pressed, asking to be sure.</summary>
    public string? ConfirmingDelete { get; private set; }

    /// <summary>What was just copied ("&lt;id&gt;/summary"), shown ticked for a moment.</summary>
    public string? Copied { get; private set; }

    /// <summary>What transcribes; null when nothing running can (Episode not running).</summary>
    public IRecordingTranscriber? Transcriber => this.transcribers.FirstOrDefault();

    /// <summary>A transcriber is here and ready.</summary>
    public bool CanTranscribe => this.Transcriber?.CanTranscribe == true;

    /// <summary>The AI service that writes, when one is set up and ready.</summary>
    public IAiChat? Writer => this.chats.FirstOrDefault(c => c.IsReady);

    /// <summary>An AI service could be set up here at all (the Assistant is running).</summary>
    public bool HasAssistant => this.chats.Any();

    /// <summary>Where action items go; null when there's no task list running.</summary>
    public ITaskSink? Tasks => this.sinks.FirstOrDefault();

    /// <summary>Hearing what the computer plays is turned on, and the system hasn't been asked or has said no.</summary>
    public bool NeedsComputerPermission => this.settings.MinutesComputerSound && this.recorder is { IsSupported: true, CanHearComputer: false };

    /// <summary>The system hasn't let Notcho hear the microphone yet.</summary>
    public bool NeedsMicrophonePermission => this.recorder is { IsSupported: true, CanHearMicrophone: false };

    /// <summary>Reads the meetings kept here, takes what was recording when Notcho quit as stopped, and carries on.</summary>
    public void Start()
    {
        Directory.CreateDirectory(this.folder);
        Directory.CreateDirectory(this.recordings);
        var loaded = Directory.EnumerateFiles(this.folder, "*.json")
            .Select(this.Read)
            .OfType<MinutesMeeting>()
            .ToList();
        foreach (var meeting in loaded.Where(m => m.State == MinutesState.Recording))
            this.Recover(meeting);
        foreach (var meeting in loaded.Where(m => m.IsWorking))
            meeting.State = meeting.State == MinutesState.Writing ? MinutesState.Done : MinutesState.Waiting;
        // What was being written when Notcho quit is written again once it can be.
        foreach (var meeting in loaded.Where(m => m.State == MinutesState.Done && !m.HasWriting && m.Lines.Count > 0 && m.WriteProblem == null))
            meeting.WriteWhenReady = true;
        lock (this.gate)
        {
            this.meetings.Clear();
            this.meetings.AddRange(loaded.OrderBy(m => m.Started));
        }
        this.Raise();
        this.Kick();
    }

    /// <summary>A meeting that was recording when Notcho quit: what was recorded is kept and transcribed, else it's lost.</summary>
    void Recover(MinutesMeeting meeting)
    {
        meeting.Interrupted = true;
        var kept = meeting.Recording is { } path && File.Exists(path) && new FileInfo(path).Length > 0;
        if (kept)
        {
            meeting.State = MinutesState.Waiting;
        }
        else
        {
            meeting.State = MinutesState.Failed;
            meeting.Error = this.l.RecordingLost;
            meeting.Recording = null;
        }
        this.Save(meeting);
    }

    MinutesMeeting? Read(string file)
    {
        try
        {
            return JsonSerializer.Deserialize(File.ReadAllText(file), MinutesJson.Default.MinutesMeeting);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            this.logger.LogWarning(ex, "Couldn't read meeting {File}", file);
            return null;
        }
    }

    /// <summary>Starts recording, or stops the recording under way: the tab's button, the deck key and the shortcut.</summary>
    public Task ToggleAsync() => this.IsRecording ? this.StopAsync() : this.StartAsync();

    /// <summary>
    /// Starts recording a meeting, named for the calendar's meeting on now (else the time). Only ever from the person's own
    /// press. Says why in <see cref="Problem"/> when it can't.
    /// </summary>
    public async Task StartAsync()
    {
        if (this.recorder is not { IsSupported: true } recorder || this.IsRecording)
            return;
        this.starting = true;
        this.Problem = null;
        this.Raise();

        var now = this.time.GetLocalNow();
        var calendar = this.MeetingTitle(now.DateTime);
        var meeting = new MinutesMeeting
        {
            Name = calendar ?? this.l.MeetingAtFormat(now.DateTime.ToString("g", CultureInfo.CurrentCulture)),
            NamedByCalendar = calendar != null,
            Started = now,
            State = MinutesState.Recording
        };
        Directory.CreateDirectory(this.recordings);
        meeting.Recording = Path.Combine(this.recordings, meeting.Id + recorder.Extension);
        // Written before a sound is recorded, so a Notcho that quits mid-meeting knows there was one at the next start.
        lock (this.gate)
            this.meetings.Add(meeting);
        this.Save(meeting);

        try
        {
            var settings = new MeetingRecorderSettings(this.settings.MinutesComputerSound, this.settings.MicrophoneId);
            var started = await recorder.StartAsync(settings, meeting.Recording, CancellationToken.None).ConfigureAwait(false);
            started.Ended += (_, why) => this.dispatcher.Dispatch(() => _ = this.EndedAsync(started, why));
            this.recording = started;
            this.recordingMeeting = meeting;
            this.live = this.time.CreateTimer(_ => this.dispatcher.Dispatch(() => this.Moved?.Invoke(this, EventArgs.Empty)), null, LiveEvery, LiveEvery);
            Usage.Action("minutes.record", ("sound", this.settings.MinutesComputerSound ? "both" : "microphone"));
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "A meeting recording couldn't start");
            this.Problem = this.l.CouldNotStartFormat(ex.Message);
            lock (this.gate)
                this.meetings.Remove(meeting);
            TryDelete(this.PathOf(meeting));
            TryDelete(meeting.Recording);
        }
        finally
        {
            this.starting = false;
            this.Raise();
        }
    }

    /// <summary>Stops the recording under way and sends it on to be transcribed and written.</summary>
    public Task StopAsync() => this.recording is { } running ? this.FinishAsync(running, null) : Task.CompletedTask;

    /// <summary>The recording stopped without being asked (the system's own control, the microphone going away).</summary>
    Task EndedAsync(IMeetingRecording ended, string? why) => this.FinishAsync(ended, why ?? this.l.StoppedOnItsOwn);

    async Task FinishAsync(IMeetingRecording finishing, string? why)
    {
        if (this.recording != finishing || this.recordingMeeting is not { } meeting)
            return;
        this.recording = null;
        this.recordingMeeting = null;
        this.live?.Dispose();
        this.live = null;
        var length = finishing.Elapsed;
        try
        {
            await finishing.StopAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // What was written before it went wrong is still worth transcribing; if nothing was, transcribing says so.
            this.logger.LogWarning(ex, "A meeting recording didn't finish cleanly");
            why ??= ex.Message;
        }
        meeting.Duration = length.TotalSeconds;
        meeting.State = MinutesState.Waiting;
        this.Problem = why;
        this.Save(meeting);
        Usage.Action("minutes.stop", ("minutes", ((int)length.TotalMinutes).ToString(CultureInfo.InvariantCulture)));
        this.guide?.Mark(RecordedStep);
        this.Raise();
        this.Kick();
    }

    /// <summary>The calendar's meeting on now, if any; a calendar that can't be read names nothing.</summary>
    string? MeetingTitle(DateTime now)
    {
        try
        {
            return this.calendars.Select(c => c.Title(now)).FirstOrDefault(t => !String.IsNullOrWhiteSpace(t))?.Trim();
        }
        catch (Exception ex)
        {
            this.logger.LogDebug(ex, "The calendar couldn't say what meeting is on");
            return null;
        }
    }

    /// <summary>Stops a recording under way as Notcho quits, so its file is finished; it's transcribed at the next start.</summary>
    public Task QuitAsync() => this.StopAsync();

    // ---------------------------------------------------------------------------------------------
    // The list
    // ---------------------------------------------------------------------------------------------

    /// <summary>Asks to be sure before a meeting is deleted (see <see cref="Delete"/>); null calls it off.</summary>
    public void AskToDelete(string? id)
    {
        this.ConfirmingDelete = id;
        this.Raise();
    }

    /// <summary>Deletes a meeting, its transcript, minutes and recording, once <see cref="AskToDelete"/> was answered.</summary>
    public void Delete(string id)
    {
        if (this.ConfirmingDelete != id || this.Find(id) is not { } meeting || meeting.State == MinutesState.Recording)
            return;
        this.ConfirmingDelete = null;
        if (this.OpenId == id)
            this.OpenId = null;
        if (this.workingId == id)
            this.working?.Cancel();
        lock (this.gate)
            this.meetings.Remove(meeting);
        TryDelete(this.PathOf(meeting));
        TryDelete(meeting.Recording);
        Usage.Action("minutes.delete");
        this.Raise();
    }

    /// <summary>A stopped one goes back in the queue; a done one without minutes is written again.</summary>
    public void Retry(string id)
    {
        if (this.Find(id) is not { } meeting || meeting.IsWorking || meeting.State == MinutesState.Recording)
            return;
        if (meeting.State == MinutesState.Done)
        {
            meeting.WriteWhenReady = true;
            meeting.WriteProblem = null;
        }
        else
        {
            meeting.State = MinutesState.Waiting;
            meeting.Error = null;
        }
        this.Save(meeting);
        this.Raise();
        this.Kick();
    }

    /// <summary>Shows a meeting in full on the tab; null goes back to the list.</summary>
    public void Show(string? id)
    {
        this.OpenId = id;
        this.ConfirmingDelete = null;
        if (id != null)
            Usage.Action("minutes.open");
        this.Raise();
    }

    /// <summary>Puts one action item on the task list.</summary>
    public void AddToTasks(string id, int index)
    {
        if (this.Tasks is not { } tasks || this.Find(id) is not { } meeting || index < 0 || index >= meeting.Actions.Count || meeting.Actions[index].AddedToTasks)
            return;
        tasks.Add([meeting.Actions[index].Text]);
        meeting.Actions[index] = meeting.Actions[index] with { AddedToTasks = true };
        this.SaveIfKept(meeting);
        Usage.Action("minutes.tasks", ("count", "1"));
        this.Raise();
    }

    /// <summary>Puts every action item not already there on the task list.</summary>
    public void AddAllToTasks(string id)
    {
        if (this.Find(id) is not { } meeting)
            return;
        this.AddAll(meeting);
        this.SaveIfKept(meeting);
        this.Raise();
    }

    /// <summary>Every action item not on the task list yet, put there. How many.</summary>
    int AddAll(MinutesMeeting meeting)
    {
        if (this.Tasks is not { } tasks)
            return 0;
        var waiting = meeting.Actions.Where(a => !a.AddedToTasks).ToList();
        if (waiting.Count == 0)
            return 0;
        // The task list is the main thread's.
        this.dispatcher.Dispatch(() => tasks.Add(waiting.Select(a => a.Text).ToList()));
        meeting.Actions = meeting.Actions.Select(a => a with { AddedToTasks = true }).ToList();
        Usage.Action("minutes.tasks", ("count", waiting.Count.ToString(CultureInfo.InvariantCulture)));
        return waiting.Count;
    }

    /// <summary>Puts text on the clipboard, and shows <paramref name="key"/>'s button ticked for a moment.</summary>
    public void Copy(string key, string text)
    {
        _ = this.clipboard.SetTextAsync(text);
        this.Copied = key;
        var token = ++this.copiedToken;
        this.Raise();
        this.dispatcher.DispatchDelayed(CopiedFor, () =>
        {
            if (token != this.copiedToken)
                return;
            this.Copied = null;
            this.Raise();
        });
    }

    /// <summary>The meeting as one Markdown document.</summary>
    public string Markdown(MinutesMeeting meeting) => MinutesText.Markdown(meeting, new MinutesHeadings(this.l.Date, this.l.Length, this.l.Summary, this.l.ActionItems, this.l.Transcript));

    /// <summary>Saves the meeting's Markdown document where the person chooses.</summary>
    public async Task SaveMarkdownAsync(string id)
    {
        if (this.Find(id) is not { } meeting || this.dialogs == null)
            return;
        var path = await this.dialogs.SaveAsync(this.l.SaveMarkdown, MinutesText.FileName(meeting.Name) + ".md");
        if (path == null)
            return;
        await File.WriteAllTextAsync(path, this.Markdown(meeting));
        Usage.Action("minutes.save", ("kind", "markdown"));
    }

    /// <summary>Saves a copy of the meeting's recording, while it's kept, where the person chooses.</summary>
    public async Task SaveRecordingAsync(string id)
    {
        if (this.Find(id) is not { Recording: { } source } meeting || !File.Exists(source) || this.dialogs == null)
            return;
        var path = await this.dialogs.SaveAsync(this.l.SaveRecording, MinutesText.FileName(meeting.Name) + Path.GetExtension(source));
        if (path == null)
            return;
        File.Copy(source, path, overwrite: true);
        Usage.Action("minutes.save", ("kind", "recording"));
    }

    /// <summary>A meeting by its id, recording, on its way or done; null when there's none.</summary>
    public MinutesMeeting? Find(string id)
    {
        lock (this.gate)
            return this.meetings.FirstOrDefault(m => m.Id == id);
    }

    // ---------------------------------------------------------------------------------------------
    // Transcribing and writing, one meeting at a time
    // ---------------------------------------------------------------------------------------------

    /// <summary>Starts the queue going, unless it already is. Also asked now and then, so minutes wait for an AI service to be set up.</summary>
    public void Kick()
    {
        lock (this.gate)
        {
            if (this.running || this.Next() == null)
                return;
            this.running = true;
        }
        _ = Task.Run(this.WorkAsync);
    }

    /// <summary>
    /// The next that can go on now: one recorded, once there's a transcriber ready; one transcribed but not written
    /// (it was under way when Notcho quit); or one done without minutes for want of an AI service, once there is one.
    /// </summary>
    MinutesMeeting? Next()
    {
        var canTranscribe = this.CanTranscribe;
        var canWrite = this.Writer != null;
        return this.meetings.FirstOrDefault(m =>
            (m.State == MinutesState.Waiting && (m.Lines.Count > 0 || canTranscribe))
            || (m.State == MinutesState.Done && m.WriteWhenReady && canWrite));
    }

    async Task WorkAsync()
    {
        while (true)
        {
            MinutesMeeting? meeting;
            CancellationTokenSource cancel;
            lock (this.gate)
            {
                meeting = this.Next();
                if (meeting == null)
                {
                    this.running = false;
                    return;
                }
                cancel = new CancellationTokenSource();
                this.working = cancel;
                this.workingId = meeting.Id;
            }
            try
            {
                await this.ProcessAsync(meeting, cancel.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested)
            {
                // Deleted while it was under way: Delete has it.
            }
            catch (Exception ex)
            {
                this.logger.LogWarning(ex, "A meeting's minutes failed");
                meeting.State = MinutesState.Failed;
                meeting.Error = ex.Message;
                meeting.Progress = null;
                this.SaveIfKept(meeting);
                this.Raise();
            }
            finally
            {
                lock (this.gate)
                {
                    this.working = null;
                    this.workingId = null;
                }
                cancel.Dispose();
            }
        }
    }

    async Task ProcessAsync(MinutesMeeting meeting, CancellationToken ct)
    {
        if (meeting.Lines.Count == 0)
            await this.TranscribeAsync(meeting, ct).ConfigureAwait(false);
        await this.WriteAsync(meeting, ct).ConfigureAwait(false);
    }

    async Task TranscribeAsync(MinutesMeeting meeting, CancellationToken ct)
    {
        var transcriber = this.Transcriber ?? throw new InvalidOperationException(this.l.NoTranscriber);
        if (meeting.Recording is not { } path || !File.Exists(path))
            throw new InvalidOperationException(this.l.RecordingLost);

        this.Step(meeting, MinutesState.Transcribing);
        using var timing = Usage.Time("minutes.transcribe");
        var transcript = await transcriber.TranscribeAsync(path, this.ProgressOf(meeting), ct).ConfigureAwait(false);
        meeting.Lines = transcript.Lines.Select(t => new MinutesLine(t.Start, t.End, t.Text)).ToList();
        if (transcript.Duration > 0)
            meeting.Duration = transcript.Duration;
        meeting.Language = transcript.Language;
        if (!this.settings.MinutesKeepRecording)
        {
            TryDelete(path);
            meeting.Recording = null;
        }
        this.SaveIfKept(meeting);
    }

    /// <summary>Has the AI service write the minutes; without one, it's done with the transcript alone until there is one.</summary>
    async Task WriteAsync(MinutesMeeting meeting, CancellationToken ct)
    {
        var writer = this.Writer;
        if (writer == null)
        {
            meeting.WriteWhenReady = true;
            this.Finish(meeting, this.HasAssistant ? this.l.NoService : this.l.NoAssistant);
            return;
        }

        this.Step(meeting, MinutesState.Writing);
        meeting.WriteWhenReady = false;
        meeting.WriteProblem = null;
        try
        {
            using var timing = Usage.Time("minutes.write");
            var client = await writer.GetChatClientAsync(ct).ConfigureAwait(false);
            var response = await client.GetResponseAsync([new ChatMessage(ChatRole.User, MinutesText.Prompt(meeting))], new ChatOptions { MaxOutputTokens = 2048 }, ct).ConfigureAwait(false);
            if (MinutesText.ReadAnswer(response.Text) is not { } writing)
            {
                this.Finish(meeting, this.l.UnreadableAnswer);
                return;
            }
            meeting.Summary = writing.Summary;
            meeting.Actions = writing.Actions.Select(a => new MinutesAction(a)).ToList();
            if (!meeting.NamedByCalendar && writing.Title is { Length: > 0 } title)
                meeting.Name = title;
            meeting.WrittenBy = writer.ServiceName;
            if (this.settings.MinutesAddTasks)
                this.AddAll(meeting);
            this.Finish(meeting, null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            this.logger.LogWarning(ex, "Writing a meeting's minutes failed");
            this.Finish(meeting, ex.Message);
        }
    }

    void Finish(MinutesMeeting meeting, string? writeProblem)
    {
        meeting.State = MinutesState.Done;
        meeting.WriteProblem = writeProblem;
        meeting.Finished ??= this.time.GetLocalNow();
        meeting.Progress = null;
        this.SaveIfKept(meeting);
        this.Raise();
    }

    void Step(MinutesMeeting meeting, MinutesState state)
    {
        meeting.State = state;
        meeting.Progress = null;
        meeting.Error = null;
        this.Raise();
    }

    IProgress<double> ProgressOf(MinutesMeeting meeting) => new Progress(fraction =>
    {
        meeting.Progress = Math.Clamp(fraction, 0, 1);
        var now = this.time.GetUtcNow();
        if (now - this.lastProgress < ProgressEvery)
            return;
        this.lastProgress = now;
        this.dispatcher.Dispatch(() => this.Moved?.Invoke(this, EventArgs.Empty));
    });

    /// <summary>Reports straight away, on the thread that reports, rather than posting as <see cref="Progress{T}"/> does.</summary>
    sealed class Progress(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }

    // ---------------------------------------------------------------------------------------------
    // Storage
    // ---------------------------------------------------------------------------------------------

    string PathOf(MinutesMeeting meeting) => Path.Combine(this.folder, meeting.Id + ".json");

    /// <summary>Writes it, unless it was deleted meanwhile (a write then would bring it back at the next start).</summary>
    void SaveIfKept(MinutesMeeting meeting)
    {
        if (this.Find(meeting.Id) != null)
            this.Save(meeting);
    }

    void Save(MinutesMeeting meeting)
    {
        try
        {
            Directory.CreateDirectory(this.folder);
            var path = this.PathOf(meeting);
            var temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(meeting, MinutesJson.Default.MinutesMeeting));
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            this.logger.LogWarning(ex, "Couldn't save a meeting");
        }
    }

    static void TryDelete(string? path)
    {
        if (path == null)
            return;
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    void Raise() => this.dispatcher.Dispatch(() => this.Changed?.Invoke(this, EventArgs.Empty));
}
