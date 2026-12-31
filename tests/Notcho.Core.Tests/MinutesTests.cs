using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Notcho.Chips;
using Notcho.Platform;
using Notcho.Services;

namespace Notcho.Core.Tests;

/// <summary>
/// Meeting minutes: reading the model's answer however it's dressed, a meeting's way from Record to its minutes (with fakes
/// of the recorder, the transcriber, the AI service and the task list, as none of the real ones can run in a test), what
/// happens without a transcriber or an AI service, a Notcho that quit mid-meeting, and the recording on the closed notch
/// that nothing hides.
/// </summary>
public sealed class MinutesTests : IDisposable
{
    readonly string folder = Path.Combine(Path.GetTempPath(), "notcho-minutes-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        // A queue may still be writing its last file as the test ends: the folder goes once it's quiet.
        for (var attempt = 0; attempt < 20 && Directory.Exists(this.folder); attempt++)
        {
            try
            {
                Directory.Delete(this.folder, recursive: true);
            }
            catch (IOException)
            {
                Thread.Sleep(50);
            }
        }
    }

    // ---------------------------------------------------------------------------------------------
    // The model's answer
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void ReadsTheAnswerInTheFormItWasAskedFor()
    {
        var answer = """
            TITLE: Q3 budget review

            SUMMARY:
            The team went through the Q3 budget.

            Marketing's spend is cut by a tenth.

            ACTION ITEMS:
            - Sam: send the revised budget by Friday
            - Alex: book the follow-up meeting
            """;

        var writing = MinutesText.ReadAnswer(answer);

        Assert.NotNull(writing);
        Assert.Equal("Q3 budget review", writing.Title);
        Assert.Equal("The team went through the Q3 budget.\n\nMarketing's spend is cut by a tenth.", writing.Summary);
        Assert.Equal(["Sam: send the revised budget by Friday", "Alex: book the follow-up meeting"], writing.Actions);
    }

    [Fact]
    public void ReadsAnAnswerDressedInMarkdown()
    {
        var answer = """
            Here are the minutes.

            ```
            ## **Title**
            "Weekly sync"

            ### Summary:
            Summary of the week: shipping is on track.

            **Action Items:**
            1. Ship the beta
            2) [ ] Write the release notes
            * [x] Tell support
            • Fix the login bug
            ```
            """;

        var writing = MinutesText.ReadAnswer(answer);

        Assert.NotNull(writing);
        Assert.Equal("Weekly sync", writing.Title);
        // A line that only starts with the heading's word is the summary's own.
        Assert.Equal("Summary of the week: shipping is on track.", writing.Summary);
        Assert.Equal(["Ship the beta", "Write the release notes", "Tell support", "Fix the login bug"], writing.Actions);
    }

    [Fact]
    public void NoneIsNoActionItems()
    {
        var writing = MinutesText.ReadAnswer("TITLE: Catch-up\nSUMMARY: A chat about the weekend.\nACTION ITEMS:\n- None");

        Assert.NotNull(writing);
        Assert.Equal("A chat about the weekend.", writing.Summary);
        Assert.Empty(writing.Actions);
    }

    [Fact]
    public void ReadsAJsonAnswerToo()
    {
        var writing = MinutesText.ReadAnswer("""{ "title": "Planning", "summary": "We planned.", "actionItems": ["- Book a room", "none"] }""");

        Assert.NotNull(writing);
        Assert.Equal("Planning", writing.Title);
        Assert.Equal("We planned.", writing.Summary);
        Assert.Equal(["Book a room"], writing.Actions);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("I'm sorry, I can't help with that.")]
    [InlineData("TITLE: Only a title")]
    public void AnAnswerWithoutMinutesIsNotRead(string? answer) => Assert.Null(MinutesText.ReadAnswer(answer));

    [Fact]
    public void ThePromptAsksForTheHeadingsItReads()
    {
        var meeting = new MinutesMeeting { Duration = 125, Lines = [new MinutesLine(0, 4, "Hello all."), new MinutesLine(65, 70, "Next item.")] };

        var prompt = MinutesText.Prompt(meeting);

        Assert.Contains("TITLE:", prompt);
        Assert.Contains("SUMMARY:", prompt);
        Assert.Contains("ACTION ITEMS:", prompt);
        Assert.Contains("[00:00] Hello all.", prompt);
        Assert.Contains("[01:05] Next item.", prompt);
    }

    [Fact]
    public void TheMarkdownHasTheMinutesThenTheTranscript()
    {
        var meeting = new MinutesMeeting
        {
            Name = "Sync",
            Started = new DateTimeOffset(2026, 12, 18, 10, 0, 0, TimeSpan.Zero),
            Duration = 61,
            Summary = "We met.",
            Actions = [new MinutesAction("Do the thing")],
            Lines = [new MinutesLine(0, 2, "Hi.")]
        };

        var markdown = MinutesText.Markdown(meeting, new MinutesHeadings("Date", "Length", "Summary", "Action items", "Transcript"));

        Assert.StartsWith("# Sync\n", markdown);
        Assert.Contains("- Length: 01:01", markdown);
        Assert.Contains("## Summary\n\nWe met.", markdown);
        Assert.Contains("- [ ] Do the thing", markdown);
        Assert.Contains("## Transcript\n\n[00:00] Hi.", markdown);
    }

    // ---------------------------------------------------------------------------------------------
    // Record, transcribe, write
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public async Task ARecordingIsTranscribedWrittenAndItsActionItemsGoToTasks()
    {
        var (minutes, recorder, transcriber, _, sink) = this.Make(chatAnswer: "TITLE: Launch plan\nSUMMARY:\nWe agreed the launch.\nACTION ITEMS:\n- Sam: write the post");

        await minutes.StartAsync();
        Assert.True(minutes.IsRecording);
        var meeting = Assert.Single(minutes.Meetings);
        Assert.Equal(MinutesState.Recording, meeting.State);
        Assert.Equal("Standup", meeting.Name);
        Assert.True(File.Exists(recorder.Path));

        await minutes.StopAsync();
        Assert.False(minutes.IsRecording);
        await WaitFor(() => meeting.State == MinutesState.Done);

        Assert.Equal(recorder.Path, transcriber.Transcribed);
        Assert.Equal("We agreed the launch.", meeting.Summary);
        Assert.Equal([new MinutesAction("Sam: write the post", true)], meeting.Actions);
        Assert.Equal(["Sam: write the post"], sink.Added);
        // Named by the calendar, so the AI's title doesn't replace it.
        Assert.Equal("Standup", meeting.Name);
        // Only the text is kept: the recording goes once it's transcribed.
        Assert.Null(meeting.Recording);
        Assert.False(File.Exists(recorder.Path));
        Assert.Null(meeting.WriteProblem);
    }

    [Fact]
    public async Task AMeetingWaitsForATranscriberAndGoesOnWhenOneIsReady()
    {
        var (minutes, _, transcriber, _, _) = this.Make(chatAnswer: "SUMMARY: Fine.\nACTION ITEMS:\n- None");
        transcriber.Ready = false;

        await minutes.StartAsync();
        await minutes.StopAsync();
        var meeting = Assert.Single(minutes.Meetings);
        await Task.Delay(100);
        Assert.Equal(MinutesState.Waiting, meeting.State);
        Assert.Null(transcriber.Transcribed);

        transcriber.Ready = true;
        transcriber.RaiseChanged();
        await WaitFor(() => meeting.State == MinutesState.Done);
        Assert.Equal("Fine.", meeting.Summary);
        Assert.Empty(meeting.Actions);
    }

    [Fact]
    public async Task WithoutAnAiServiceTheTranscriptIsKeptAndWrittenOnceThereIsOne()
    {
        var (minutes, _, _, chat, sink) = this.Make(chatAnswer: "TITLE: Retro\nSUMMARY: It went well.\nACTION ITEMS:\n- Fix the build", calendar: null);
        chat.Ready = false;

        await minutes.StartAsync();
        await minutes.StopAsync();
        var meeting = Assert.Single(minutes.Meetings);
        await WaitFor(() => meeting.State == MinutesState.Done);
        Assert.NotEmpty(meeting.Lines);
        Assert.Null(meeting.Summary);
        Assert.True(meeting.WriteWhenReady);
        Assert.NotNull(meeting.WriteProblem);

        chat.Ready = true;
        minutes.Kick();
        await WaitFor(() => meeting.State == MinutesState.Done && meeting.Summary != null);
        Assert.Equal("It went well.", meeting.Summary);
        Assert.False(meeting.WriteWhenReady);
        Assert.Null(meeting.WriteProblem);
        Assert.Equal(["Fix the build"], sink.Added);
        // Named by the time it was recorded, so the AI's title does.
        Assert.Equal("Retro", meeting.Name);
    }

    [Fact]
    public async Task ARecordingThatCantStartLeavesNothingBehind()
    {
        var (minutes, recorder, _, _, _) = this.Make();
        recorder.Fails = true;

        await minutes.StartAsync();

        Assert.False(minutes.IsRecording);
        Assert.Empty(minutes.Meetings);
        Assert.NotNull(minutes.Problem);
        Assert.Empty(Directory.EnumerateFiles(this.folder, "*.json"));
    }

    [Fact]
    public async Task AMeetingRecordingWhenNotchoQuitIsTranscribedFromWhatWasRecorded()
    {
        var (first, recorder, _, _, _) = this.Make();
        await first.StartAsync();
        var id = Assert.Single(first.Meetings).Id;

        // A second run over the same folder, as after a forced quit: the first never stopped.
        var (second, _, transcriber, _, _) = this.Make(chatAnswer: "SUMMARY: Kept.\nACTION ITEMS:\n- None");
        second.Start();

        var meeting = Assert.Single(second.Meetings);
        Assert.Equal(id, meeting.Id);
        Assert.True(meeting.Interrupted);
        await WaitFor(() => meeting.State == MinutesState.Done);
        Assert.Equal(recorder.Path, transcriber.Transcribed);
        Assert.Equal("Kept.", meeting.Summary);
    }

    [Fact]
    public async Task AMeetingWhoseRecordingIsGoneAtTheNextStartSaysSo()
    {
        var (first, recorder, _, _, _) = this.Make();
        await first.StartAsync();
        File.Delete(recorder.Path!);

        var (second, _, _, _, _) = this.Make();
        second.Start();

        var meeting = Assert.Single(second.Meetings);
        Assert.Equal(MinutesState.Failed, meeting.State);
        Assert.NotNull(meeting.Error);
    }

    [Fact]
    public void TheCalendarNamesItForTheTimedMeetingOnNow()
    {
        var now = new DateTime(2026, 12, 18, 10, 15, 0);
        CalendarItem At(string title, int startHour, int startMinute, int minutes, bool allDay = false)
        {
            var start = new DateTime(2026, 12, 18, startHour, startMinute, 0);
            return new CalendarItem(title, start, start.AddMinutes(minutes), allDay, Colors.Blue, null);
        }

        var events = new[] { At("Holiday", 0, 0, 24 * 60, allDay: true), At("Planning", 9, 30, 90), At("Standup", 10, 0, 30), At("Lunch", 12, 0, 60) };

        Assert.Equal("Standup", CalendarMeetingNow.Pick(events, now)?.Title);
        Assert.Null(CalendarMeetingNow.Pick(events, new DateTime(2026, 12, 18, 11, 30, 0)));
    }

    // ---------------------------------------------------------------------------------------------
    // Never hidden
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public async Task TheRecordingIsOnTheClosedNotchWhateverIsTurnedOn()
    {
        var (minutes, _, _, _, _) = this.Make();
        var item = new MinutesItem(minutes, new MinutesChipLocalized(Strings.For<MinutesChip>()));

        // Shown whatever Settings ▸ Notch has on, with no switch there to turn it off, never taking turns at the right end.
        Assert.True(item.AlwaysInPeek);
        Assert.Null(item.PeekSettingsOrder);
        Assert.Null(item.RightEndPriority);
        Assert.True(item.PlateBadge);
        Assert.Contains(item, NotchController.PeekItemsOf([item], []));

        var changed = 0;
        item.Changed += (_, _) => changed++;
        var idle = item.Key;
        await minutes.StartAsync();
        Assert.NotEqual(idle, item.Key);
        Assert.True(changed > 0);
        await minutes.StopAsync();
        Assert.Equal(idle, item.Key);
    }

    // ---------------------------------------------------------------------------------------------
    // Fakes
    // ---------------------------------------------------------------------------------------------

    (MinutesService Minutes, FakeRecorder Recorder, FakeTranscriber Transcriber, FakeChat Chat, FakeSink Sink) Make(string chatAnswer = "SUMMARY: x", string? calendar = "Standup")
    {
        var settings = new MinutesSettings();
        settings.Bind(new DrawTests.MemorySettings());
        var recorder = new FakeRecorder();
        var transcriber = new FakeTranscriber();
        var chat = new FakeChat(chatAnswer);
        var sink = new FakeSink();
        var minutes = new MinutesService(
            [recorder], [transcriber], [chat], [sink], [new FakeCalendar(calendar)], settings, [], new Inline(), new FakeClipboard(), TimeProvider.System,
            new MinutesServiceLocalized(Strings.For<MinutesService>()), NullLogger<MinutesService>.Instance, null, this.folder);
        return (minutes, recorder, transcriber, chat, sink);
    }

    static async Task WaitFor(Func<bool> condition)
    {
        var until = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < until, "Timed out");
            await Task.Delay(10);
        }
    }

    sealed class FakeRecorder : IMeetingRecorder
    {
        public string? Path { get; private set; }
        public bool Fails { get; set; }
        public bool IsSupported => true;
        public string? Unsupported => null;
        public string Extension => ".mov";
        public IReadOnlyList<MeetingMicrophone> Microphones => [new("built-in", "Built-in Microphone")];
        public bool CanHearComputer => true;
        public bool ComputerDenied => false;
        public Task RequestComputerAsync() => Task.CompletedTask;
        public bool CanHearMicrophone => true;
        public bool MicrophoneDenied => false;
        public Task RequestMicrophoneAsync() => Task.CompletedTask;

        public Task<IMeetingRecording> StartAsync(MeetingRecorderSettings settings, string path, CancellationToken cancellationToken)
        {
            if (this.Fails)
                throw new InvalidOperationException("No microphone.");
            this.Path = path;
            File.WriteAllBytes(path, [1, 2, 3]);
            return Task.FromResult<IMeetingRecording>(new FakeRecording());
        }
    }

    sealed class FakeRecording : IMeetingRecording
    {
        public TimeSpan Elapsed => TimeSpan.FromSeconds(90);
        public double Level => 0.5;
        public Task StopAsync() => Task.CompletedTask;
        public event EventHandler<string?>? Ended
        {
            add { }
            remove { }
        }
    }

    sealed class FakeTranscriber : IRecordingTranscriber
    {
        public bool Ready { get; set; } = true;
        public string? Transcribed { get; private set; }
        public bool CanTranscribe => this.Ready;
        public string? WhyNot => this.Ready ? null : "No model.";
        public string? SettingsPage => null;
        public event EventHandler? Changed;

        public void RaiseChanged() => this.Changed?.Invoke(this, EventArgs.Empty);

        public Task<RecordingTranscript> TranscribeAsync(string path, IProgress<double>? progress, CancellationToken cancellationToken)
        {
            this.Transcribed = path;
            progress?.Report(1);
            return Task.FromResult(new RecordingTranscript([new TranscriptLine(0, 3, "Shall we start?"), new TranscriptLine(3, 8, "Sam will write the post.")], 90, "en"));
        }
    }

    sealed class FakeChat(string answer) : IAiChat
    {
        public bool Ready { get; set; } = true;
        public bool IsReady => this.Ready;
        public string? ServiceName => "Fake";
        public Task<IChatClient> GetChatClientAsync(CancellationToken cancellationToken = default) => Task.FromResult<IChatClient>(new Client(answer));

        sealed class Client(string answer) : IChatClient
        {
            public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
                => Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, answer)));

            public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
                => throw new NotSupportedException();

            public object? GetService(Type serviceType, object? serviceKey = null) => null;

            public void Dispose()
            {
            }
        }
    }

    sealed class FakeSink : ITaskSink
    {
        public List<string> Added { get; } = [];
        public string Name => "Tasks";
        public void Add(IReadOnlyList<string> tasks) => this.Added.AddRange(tasks);
    }

    sealed class FakeCalendar(string? title) : IMeetingNow
    {
        public string? Title(DateTime now) => title;
    }

    sealed class Inline : IDispatcher
    {
        public bool IsDispatchRequired => false;

        public bool Dispatch(Action action)
        {
            action();
            return true;
        }

        public bool DispatchDelayed(TimeSpan delay, Action action) => true;

        public IDispatcherTimer CreateTimer() => throw new NotSupportedException();
    }
}
