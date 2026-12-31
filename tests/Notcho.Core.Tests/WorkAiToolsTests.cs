using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Notcho.Chips;
using Notcho.Platform;
using Notcho.Services;

namespace Notcho.Core.Tests;

/// <summary>
/// The Assistant's tools from Meeting minutes, Today, Uptime and Ports: which tools each offers with writing off and on,
/// that their names are their chip's and never clash, and what they answer, against fakes. Monday 21 December 2026, half
/// past five in the afternoon, on a clock in UTC.
/// </summary>
public sealed class WorkAiToolsTests : IDisposable
{
    static readonly DateTime Now = new(2026, 12, 21, 17, 30, 0);
    

    readonly string folder = Path.Combine(Path.GetTempPath(), "notcho-aitools-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(this.folder))
            Directory.Delete(this.folder, recursive: true);
    }

    static IReadOnlyList<string> Names(IAiToolSource source, bool write) => source.GetTools(write).Select(t => t.Name).ToList();

    static async Task<JsonNode> Call(IAiToolSource source, string name, Dictionary<string, object?>? args = null)
    {
        var text = await CallText(source, name, args);
        return JsonNode.Parse(text)!;
    }

    static async Task<string> CallText(IAiToolSource source, string name, Dictionary<string, object?>? args = null)
    {
        var tool = (AIFunction)source.GetTools(true).Single(t => t.Name == name);
        return (string)(await tool.InvokeAsync(new AIFunctionArguments(args ?? [])))!;
    }

    [Fact]
    public void EveryToolIsNamedForItsChipAndHasAnObjectSchema()
    {
        IAiToolSource[] sources = [this.MakeMinutes(), this.MakeToday().Tools, this.MakeUptime().Tools, MakePorts([]).Tools];
        var all = sources.SelectMany(s => s.GetTools(true).Cast<AIFunction>().Select(t => (Source: s, Tool: t))).ToList();
        Assert.Equal(all.Count, all.Select(x => x.Tool.Name).Distinct().Count());
        Assert.All(all, x =>
        {
            Assert.StartsWith(x.Source.Id + "_", x.Tool.Name);
            Assert.Equal("object", x.Tool.JsonSchema.GetProperty("type").GetString());
            Assert.False(String.IsNullOrWhiteSpace(x.Tool.Description));
        });
        Assert.All(sources, s => Assert.False(String.IsNullOrWhiteSpace(s.Name)));
    }

    // ---------------------------------------------------------------------------------------------
    // Meeting minutes
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void MinutesOnlyReadsWhateverWritingSays()
    {
        var tools = this.MakeMinutes();
        Assert.False(tools.HasWriteTools);
        Assert.Equal(["minutes_search", "minutes_get"], Names(tools, false));
        Assert.Equal(["minutes_search", "minutes_get"], Names(tools, true));
        Assert.True(tools.IsAvailable);
    }

    [Fact]
    public async Task MinutesSearchFindsByWordsAndDaysNewestFirst()
    {
        var tools = this.MakeMinutes(
            Meeting("a", "Budget review", Now.AddDays(-3), "We agreed the budget.", ["Sam sends the figures"], "Shall we start?"),
            Meeting("b", "Standup", Now.AddHours(-6), "Short one.", [], "The deploy went fine."),
            Meeting("c", "Retro", Now.AddHours(-2), null, [], "The budget slipped again."));

        var all = (await Call(tools, "minutes_search"))["meetings"]!.AsArray();
        Assert.Equal(["c", "b", "a"], all.Select(m => (string)m!["id"]!));
        var budget = all.Single(m => (string)m!["id"]! == "a")!;
        Assert.Equal("Budget review", (string)budget["title"]!);
        Assert.Equal("2026-12-18 17:30", (string)budget["date"]!);
        Assert.Equal(30, (int)budget["minutes"]!);
        Assert.Equal("We agreed the budget.", (string)budget["summary"]!);
        Assert.Equal("Sam sends the figures", (string)budget["action_items"]![0]!["text"]!);
        // The transcript is searched, but only minutes_get gives it.
        Assert.Null(budget["transcript"]);

        var found = (await Call(tools, "minutes_search", new() { ["query"] = "BUDGET" }))["meetings"]!.AsArray();
        Assert.Equal(["c", "a"], found.Select(m => (string)m!["id"]!));

        var today = (await Call(tools, "minutes_search", new() { ["from"] = "2026-12-21", ["to"] = "2026-12-21" }))["meetings"]!.AsArray();
        Assert.Equal(["c", "b"], today.Select(m => (string)m!["id"]!));
    }

    [Fact]
    public async Task MinutesGetGivesTheTranscriptCutWithANote()
    {
        var talk = String.Join(" ", Enumerable.Repeat("word", MinutesAiTools.MostTranscript / 4));
        var tools = this.MakeMinutes(
            Meeting("a", "Budget review", Now.AddDays(-1), "We agreed the budget.", ["Sam sends the figures"], "Shall we start?"),
            Meeting("long", "All hands", Now.AddDays(-1), null, [], talk));

        var one = await Call(tools, "minutes_get", new() { ["id"] = "a" });
        Assert.Equal("We agreed the budget.", (string)one["summary"]!);
        Assert.Equal("[00:00] Shall we start?", (string)one["transcript"]!);
        Assert.Null(one["transcript_cut"]);

        var cut = await Call(tools, "minutes_get", new() { ["id"] = "long" });
        Assert.True(((string)cut["transcript"]!).Length <= MinutesAiTools.MostTranscript + 1);
        Assert.Contains("cut", (string)cut["transcript_cut"]!);

        Assert.StartsWith("No recorded meeting", await CallText(tools, "minutes_get", new() { ["id"] = "nope" }));
    }

    MinutesAiTools MakeMinutes(params MinutesMeeting[] meetings)
    {
        Directory.CreateDirectory(this.folder);
        foreach (var meeting in meetings)
            File.WriteAllText(Path.Combine(this.folder, meeting.Id + ".json"), JsonSerializer.Serialize(meeting, MinutesJson.Default.MinutesMeeting));
        var settings = new MinutesSettings();
        settings.Bind(new DrawTests.MemorySettings());
        var minutes = new MinutesService(
            [new Recorder()], [], [], [], [], settings, [], new Inline(), new FakeClipboard(), new Clock(Now),
            new MinutesServiceLocalized(Strings.For<MinutesService>()), NullLogger<MinutesService>.Instance, null, this.folder);
        minutes.Start();
        return new MinutesAiTools(minutes, new Clock(Now), new MinutesAiToolsLocalized(Strings.For<MinutesAiTools>()));
    }

    static MinutesMeeting Meeting(string id, string name, DateTime started, string? summary, string[] actions, string said) => new()
    {
        Id = id,
        Name = name,
        Started = new DateTimeOffset(started, TimeSpan.Zero),
        Finished = new DateTimeOffset(started.AddMinutes(30), TimeSpan.Zero),
        Duration = 1800,
        State = MinutesState.Done,
        Summary = summary,
        Actions = [.. actions.Select(a => new MinutesAction(a))],
        Lines = [new MinutesLine(0, 3, said)]
    };

    sealed class Recorder : IMeetingRecorder
    {
        public bool IsSupported => true;
        public string? Unsupported => null;
        public string Extension => ".mov";
        public IReadOnlyList<MeetingMicrophone> Microphones => [];
        public bool CanHearComputer => true;
        public bool ComputerDenied => false;
        public Task RequestComputerAsync() => Task.CompletedTask;
        public bool CanHearMicrophone => true;
        public bool MicrophoneDenied => false;
        public Task RequestMicrophoneAsync() => Task.CompletedTask;
        public Task<IMeetingRecording> StartAsync(MeetingRecorderSettings settings, string path, CancellationToken cancellationToken)
            => throw new InvalidOperationException("The tools never record.");
    }

    // ---------------------------------------------------------------------------------------------
    // Today
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void TodayOnlyReads()
    {
        var (tools, _) = this.MakeToday();
        Assert.False(tools.HasWriteTools);
        Assert.Equal(["today_overview", "today_wrapup"], Names(tools, false));
        Assert.Equal(["today_overview", "today_wrapup"], Names(tools, true));
    }

    [Fact]
    public async Task TodayOverviewIsThePlanBySection()
    {
        var (tools, source) = this.MakeToday();

        var day = await Call(tools, "today_overview");
        Assert.Equal(1, source.Refreshed);
        Assert.Equal("2026-12-21", (string)day["date"]!);
        Assert.Equal("17:30", (string)day["now"]!);
        Assert.Equal("Sunny", (string)day["glances"]![0]!["title"]!);
        Assert.Equal("21°", (string)day["glances"]![0]!["value"]!);
        Assert.Equal("Site down", (string)day["alerts"]![0]!["title"]!);
        Assert.True((bool)day["alerts"]![0]!["urgent"]!);
        var timeline = day["timeline"]!.AsArray();
        Assert.Equal(["Standup", "Dinner"], timeline.Select(e => (string)e!["title"]!));
        Assert.Equal("09:00", (string)timeline[0]!["start"]!);
        Assert.Equal("event", (string)timeline[0]!["kind"]!);
        Assert.Equal(1, (int)day["now_after"]!);
        Assert.Equal("Write the post", (string)day["to_do"]![0]!["title"]!);
        Assert.Equal("Dentist", (string)day["tomorrow"]![0]!["title"]!);
        Assert.Null(day["running"]);

        var tomorrow = await Call(tools, "today_overview", new() { ["day"] = "tomorrow" });
        Assert.Equal("2026-12-22", (string)tomorrow["date"]!);
        Assert.Equal(["Dentist"], tomorrow["tomorrow"]!.AsArray().Select(e => (string)e!["title"]!));
        Assert.Null(tomorrow["timeline"]);

        Assert.Equal("Today only knows today and tomorrow.", await CallText(tools, "today_overview", new() { ["day"] = "2027-01-05" }));
    }

    [Fact]
    public async Task TodayWrapUpGivesTheGatheredItemsWithoutWritingThem()
    {
        var (tools, _) = this.MakeToday();
        var recap = await Call(tools, "today_wrapup");
        Assert.Equal("2026-12-21", (string)recap["date"]!);
        Assert.Equal("Pay the bill", (string)recap["done"]![0]!["title"]!);
        Assert.Equal("Planning", (string)recap["meetings"]![0]!["title"]!);
        Assert.Equal("14:00", (string)recap["meetings"]![0]!["at"]!);
        Assert.Equal("We planned.", (string)recap["meetings"]![0]!["detail"]!);
        Assert.Equal("Old task", (string)recap["open"]![0]!["title"]!);
        Assert.True((bool)recap["open"]![0]!["overdue"]!);
        Assert.Null(recap["summary"]);
    }

    (TodayAiTools Tools, DaySource Source) MakeToday()
    {
        var source = new DaySource();
        var clock = new Clock(Now);
        var settings = new TodaySettings();
        settings.Bind(new DrawTests.MemorySettings());
        var wrapUp = new TodayWrapUp([source], [], settings, new Inline(), new FakeClipboard(), clock, NullLogger<TodayWrapUp>.Instance, new TodayWrapUpLocalized(Strings.For<TodayWrapUp>()));
        var today = new TodayService([source], new Inline(), clock, NullLogger<TodayService>.Instance, wrapUp);
        return (new TodayAiTools(today, wrapUp, new Inline(), clock, new TodayAiToolsLocalized(Strings.For<TodayAiTools>())), source);
    }

    sealed class DaySource : ITodaySource, IDayRecapSource
    {
        public int Refreshed { get; private set; }

        public string Id => "fake";

        public event EventHandler? Changed
        {
            add { }
            remove { }
        }

        static TodayEntry Entry(string title, TodayKind kind, DateOnly day, int? hour = null)
            => new(title, kind, title, day, "circle", Colors.Blue) { Start = hour == null ? null : day.ToDateTime(new TimeOnly(hour.Value, 0)) };

        public IEnumerable<TodayEntry> Entries(DateOnly today, DateTime now) =>
        [
            Entry("Standup", TodayKind.Event, today, 9),
            Entry("Dinner", TodayKind.Event, today, 19),
            Entry("Write the post", TodayKind.Task, today),
            Entry("Dentist", TodayKind.Event, today.AddDays(1), 10),
            Entry("Site down", TodayKind.Alert, today) with { Urgent = true }
        ];

        public IEnumerable<TodayGlance> Glances(DateTime now) => [new TodayGlance("weather", "sun.max.fill", Colors.Yellow, "21°", "Sunny")];

        public Task RefreshAsync(CancellationToken ct)
        {
            this.Refreshed++;
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<DayRecapItem>> RecapAsync(DateOnly day, DateTime now, CancellationToken ct) => Task.FromResult<IReadOnlyList<DayRecapItem>>(
        [
            new DayRecapItem("done", DayRecapKind.Done, "Pay the bill") { At = day.ToDateTime(new TimeOnly(11, 0)) },
            new DayRecapItem("meeting", DayRecapKind.Meeting, "Planning") { At = day.ToDateTime(new TimeOnly(14, 0)), Detail = "We planned." },
            new DayRecapItem("open", DayRecapKind.Open, "Old task") { Overdue = true, CanMove = true }
        ]);
    }

    // ---------------------------------------------------------------------------------------------
    // Uptime
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void UptimeChecksAndAddsOnlyWithWriting()
    {
        var (tools, _, _) = this.MakeUptime();
        Assert.True(tools.HasWriteTools);
        Assert.Equal(["uptime_status"], Names(tools, false));
        Assert.Equal(["uptime_status", "uptime_check_now", "uptime_add_watch"], Names(tools, true));
    }

    [Fact]
    public async Task UptimeAddsThroughTheServiceAndListsEachWatch()
    {
        var (tools, uptime, _) = this.MakeUptime();

        Assert.StartsWith("Added, with id", await CallText(tools, "uptime_add_watch", new() { ["kind"] = "page", ["target"] = "example.com", ["name"] = "Shop" }));
        Assert.StartsWith("Added", await CallText(tools, "uptime_add_watch", new() { ["kind"] = "port", ["target"] = "localhost:3000" }));
        // The same rules as Settings: a port needs host:port, and a kind has to be one of them.
        Assert.Equal("That isn't host:port.", await CallText(tools, "uptime_add_watch", new() { ["kind"] = "port", ["target"] = "localhost" }));
        Assert.StartsWith("The kind is", await CallText(tools, "uptime_add_watch", new() { ["kind"] = "ftp", ["target"] = "example.com" }));
        Assert.Equal(2, uptime.Watches.Count);

        var watches = (await Call(tools, "uptime_status"))["watches"]!.AsArray();
        Assert.Equal(2, watches.Count);
        Assert.Equal("Shop", (string)watches[0]!["name"]!);
        Assert.Equal("page", (string)watches[0]!["kind"]!);
        Assert.Equal("https://example.com", (string)watches[0]!["target"]!);
        Assert.Equal("unknown", (string)watches[0]!["state"]!);
        Assert.Equal(5, (int)watches[0]!["every_minutes"]!);
        Assert.Equal("port", (string)watches[1]!["kind"]!);
        Assert.Null(watches[0]!["last_check"]);
    }

    [Fact]
    public async Task UptimeCheckNowWaitsForTheCheck()
    {
        var (tools, uptime, probe) = this.MakeUptime();
        uptime.Add("https://example.com", "Shop", 5);
        var id = uptime.Watches.Single().Id;

        Assert.StartsWith("No watch has that id", await CallText(tools, "uptime_check_now", new() { ["id"] = "nope" }));

        var answer = await CallText(tools, "uptime_check_now", new() { ["id"] = id });
        // Without a network nothing is checked, and the answer says so; with one the probe answered and it's up.
        var json = JsonNode.Parse(answer.StartsWith('{') ? answer : answer[answer.IndexOf('{')..])!;
        var watch = json["watches"]!.AsArray().Single()!;
        Assert.Equal(id, (string)watch["id"]!);
        if (probe.Checks > 0)
        {
            Assert.True((bool)watch["up"]!);
            Assert.Equal(42, (int)watch["ms"]!);
            Assert.Equal(200, (int)watch["status"]!);
            Assert.Equal(30, (int)watch["certificate_days"]!);
            Assert.Equal("2026-12-21 17:30:00", (string)watch["last_check"]!);
        }
        else
        {
            Assert.StartsWith("Nothing could be checked", answer);
        }
    }

    (UptimeAiTools Tools, UptimeService Uptime, Probe Probe) MakeUptime()
    {
        var settings = new UptimeSettings();
        settings.Bind(new DrawTests.MemorySettings());
        var probe = new Probe();
        var clock = new Clock(Now);
        var uptime = new UptimeService(settings, probe, clock, [], new Inline(), NullLogger<UptimeService>.Instance);
        return (new UptimeAiTools(uptime, new Inline(), clock, new UptimeAiToolsLocalized(Strings.For<UptimeAiTools>())), uptime, probe);
    }

    sealed class Probe : IUptimeProbe
    {
        public int Checks { get; private set; }

        public Task<UptimeResult> CheckAsync(UptimeWatch watch, CancellationToken cancellationToken)
        {
            this.Checks++;
            var at = new DateTimeOffset(Now, TimeSpan.Zero);
            return Task.FromResult(new UptimeResult(at, true, Status: 200, Took: TimeSpan.FromMilliseconds(42), CertificateExpires: at.AddDays(30.5), CertificateTrusted: true));
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Ports
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void PortsStopsOnlyWithWritingAndOnlyWhereThePortsCanBeRead()
    {
        var (tools, _) = MakePorts([]);
        Assert.True(tools.HasWriteTools);
        Assert.Equal(["ports_list"], Names(tools, false));
        Assert.Equal(["ports_list", "ports_stop"], Names(tools, true));
        Assert.True(tools.IsAvailable);

        var none = new PortsAiTools(new PortsService([], [], [], new Inline(), new FakeUriLauncher()), new Inline(), new PortsAiToolsLocalized(Strings.For<PortsAiTools>()));
        Assert.False(none.IsAvailable);
    }

    [Fact]
    public async Task PortsListIsTheTabsRowsReadOnce()
    {
        var (tools, ports) = MakePorts(Listeners);

        var list = await Call(tools, "ports_list");
        var rows = list["ports"]!.AsArray();
        Assert.Equal([5173], rows.Select(r => (int)r!["port"]!));
        Assert.Equal(4242, (int)rows[0]!["pid"]!);
        Assert.Equal("node", (string)rows[0]!["process"]!);
        Assert.True((bool)rows[0]!["dev_server"]!);
        Assert.Equal(2, (int)list["others"]!);
        Assert.Equal(1, ports.Reads);

        var all = (await Call(tools, "ports_list", new() { ["include_others"] = true }))["ports"]!.AsArray();
        Assert.Equal(3, all.Count);
        Assert.True((bool)all.Single(r => (int)r!["port"]! == 22)!["system"]!);
        Assert.True((bool)all.Single(r => (int)r!["port"]! == 47952)!["notcho"]!);
        Assert.True((bool)all.Single(r => (int)r!["port"]! == 22)!["on_network"]!);
    }

    [Fact]
    public async Task PortsStopGoesThroughTheTabsStopAndNeverStopsNotcho()
    {
        var (tools, ports) = MakePorts(Listeners);

        Assert.Equal("Stopped node (pid 4242, port 5173).", await CallText(tools, "ports_stop", new() { ["port"] = 5173 }));
        Assert.Equal([4242], ports.Asked);

        Assert.StartsWith("That's Notcho itself", await CallText(tools, "ports_stop", new() { ["pid"] = Environment.ProcessId }));
        Assert.StartsWith("Nothing is listening", await CallText(tools, "ports_stop", new() { ["port"] = 9999 }));
        Assert.StartsWith("Say the pid", await CallText(tools, "ports_stop"));
        Assert.Equal([4242], ports.Asked);
    }

    static readonly PortListener[] Listeners =
    [
        new(IPAddress.Loopback, 5173, 4242, "node", null, true),
        new(IPAddress.Any, 22, 1, "sshd", null, false),
        new(IPAddress.Loopback, 47952, Environment.ProcessId, "Notcho", null, true)
    ];

    static (PortsAiTools Tools, Listening Ports) MakePorts(PortListener[] listeners)
    {
        var listening = new Listening(listeners);
        var service = new PortsService([listening], [], [], new Inline(), new FakeUriLauncher());
        return (new PortsAiTools(service, new Inline(), new PortsAiToolsLocalized(Strings.For<PortsAiTools>())), listening);
    }

    sealed class Listening(PortListener[] listeners) : IListeningPorts
    {
        public int Reads { get; private set; }
        public List<int> Asked { get; } = [];

        public IReadOnlyList<PortListener> Read()
        {
            this.Reads++;
            return listeners;
        }

        public StopRequest AskToStop(int pid)
        {
            this.Asked.Add(pid);
            return StopRequest.Gone;
        }
    }

    // ---------------------------------------------------------------------------------------------

    sealed class Clock(DateTime now) : TimeProvider
    {
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;

        public override DateTimeOffset GetUtcNow() => new(now, TimeSpan.Zero);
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
