using System.Text.Json;
using AGUI.Abstractions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Notcho.Chips;
using Notcho.Deck;
using Notcho.Services;
using Notcho.Services.Deck;

namespace Notcho.Core.Tests;

/// <summary>
/// The person's choice for each of the Assistant's tools (Settings ▸ Assistant ▸ Tools): what's Never is never given,
/// what's Ask first waits for the person's press on a card and runs only on Allow, the Deck's actions one by one, how the
/// choices are stored beside the source switches, and that every source describes exactly the tools it gives.
/// </summary>
public sealed class AssistantToolChoiceTests
{
    static AssistantSettings Settings()
    {
        var settings = new AssistantSettings();
        settings.Bind(new DrawTests.MemorySettings());
        return settings;
    }

    /// <summary>A tool that counts its runs and answers "ran".</summary>
    sealed class Counted(string name) : AIFunction
    {
        public int Runs { get; private set; }
        public override string Name => name;
        public override string Description => $"Does {name}.";
        public override JsonElement JsonSchema => JsonDocument.Parse("""{"type":"object","properties":{}}""").RootElement.Clone();

        protected override ValueTask<object?> InvokeCoreAsync(AIFunctionArguments arguments, CancellationToken cancellationToken)
        {
            this.Runs++;
            return ValueTask.FromResult<object?>("ran");
        }
    }

    sealed class Source(string id, IReadOnlyList<AiToolInfo> infos, params Counted[] tools) : IAiToolSource
    {
        public string Id => id;
        public string Name => id;
        public string Description => id;
        public string Symbol => "star";
        public Color Tint => Colors.Blue;
        public bool IsAvailable => true;
        public bool HasWriteTools => infos.Any(i => i.Writes);
        public IEnumerable<AITool> GetTools(bool write) => tools.Where(t => write || infos.All(i => i.Name != t.Name || !i.Writes));
        public IReadOnlyList<AiToolInfo> Describe() => infos;
    }

    static readonly Func<AssistantAsk, CancellationToken, Task<AssistantApproval>> NeverAsked =
        (_, _) => throw new InvalidOperationException("Nobody should have been asked.");

    // ---- Never and Allowed ----

    [Fact]
    public void ANeverToolIsNeverGiven()
    {
        var settings = Settings();
        var read = new Counted("things_list");
        var change = new Counted("things_change");
        var source = new Source("things", [new("things_list", "List", "Lists.", false), new("things_change", "Change", "Changes.", true)], read, change);

        Assert.Equal(["things_list", "things_change"], AssistantInterceptor.Chosen(source, source.GetTools(true), settings, NeverAsked).Select(t => t.Name));

        settings.SetToolChoice("things_change", null, AiToolChoice.Never, AiToolChoice.Allowed);
        var given = AssistantInterceptor.Chosen(source, source.GetTools(true), settings, NeverAsked);
        Assert.Equal(["things_list"], given.Select(t => t.Name));
        // Allowed is given as it is, unwrapped.
        Assert.Same(read, given[0]);
    }

    [Fact]
    public void AToolNobodyDescribedIsListedByItsOwnNameAndDescription()
    {
        var source = new Source("bare", [], new Counted("bare_thing"));

        var info = Assert.Single(AssistantToolRules.Infos(source));
        Assert.Equal("bare_thing", info.Title);
        Assert.Equal("Does bare_thing.", info.Description);
        Assert.False(info.Writes);
        Assert.Same(source.GetTools(true).Single().Name, AssistantInterceptor.Chosen(source, source.GetTools(true), Settings(), NeverAsked).Single().Name);
    }

    // ---- Ask first ----

    /// <summary>The approvals as a conversation on screen has them: every card posted is kept, so a test can press on it.</summary>
    sealed class OnScreen : IDisposable
    {
        public AssistantApprovals Approvals { get; }
        public List<ActivitySnapshotEvent> Cards { get; } = [];
        readonly IDisposable shown;

        public OnScreen(TimeSpan? wait = null)
        {
            this.Approvals = new AssistantApprovals(TimeProvider.System) { Wait = wait ?? TimeSpan.FromSeconds(30) };
            this.shown = this.Approvals.Show("session", e => this.Cards.Add((ActivitySnapshotEvent)e));
        }

        public async Task<string> AskedAsync()
        {
            for (var i = 0; i < 200 && this.Cards.Count == 0; i++)
                await Task.Delay(10, TestContext.Current.CancellationToken);
            var card = Assert.Single(this.Cards);
            Assert.Equal(AssistantApprovals.ActivityType, card.ActivityType);
            return card.Content.GetProperty("id").GetString()!;
        }

        public string LastState => this.Cards[^1].Content.GetProperty("state").GetString()!;

        public void Dispose() => this.shown.Dispose();
    }

    static (AIFunction Tool, Counted Inner) AskingTool(AssistantSettings settings, AssistantApprovals approvals, AiToolChoice? choice = null)
    {
        var inner = new Counted("ports_stop");
        var source = new Source("ports", [new("ports_stop", "Stop a process", "Stops it.", true) { Default = AiToolChoice.AskFirst }], inner);
        if (choice is { } picked)
            settings.SetToolChoice("ports_stop", null, picked, AiToolChoice.AskFirst);
        var tool = AssistantInterceptor.Chosen(source, source.GetTools(true), settings, (ask, ct) => approvals.AskAsync("session", ask, ct)).Single();
        return ((AIFunction)tool, inner);
    }

    static AIFunctionArguments Args(params (string Key, object? Value)[] pairs)
    {
        var args = new AIFunctionArguments();
        foreach (var (key, value) in pairs)
            args[key] = value;
        return args;
    }

    [Fact]
    public async Task AnAskFirstToolWaitsAndRunsOnAllow()
    {
        using var screen = new OnScreen();
        var (tool, inner) = AskingTool(Settings(), screen.Approvals);
        Assert.Contains("card in the conversation", tool.Description);

        var call = tool.InvokeAsync(Args(("pid", 4242)), TestContext.Current.CancellationToken).AsTask();
        var id = await screen.AskedAsync();
        Assert.False(call.IsCompleted);
        Assert.Equal(0, inner.Runs);
        var card = screen.Cards[0].Content;
        Assert.Equal("Stop a process", card.GetProperty("title").GetString());
        Assert.Equal("pid: 4242", card.GetProperty("detail").GetString());
        Assert.Equal(AssistantApprovalState.Asking, screen.Approvals.StateOf(id));

        screen.Approvals.Answer(id, allowed: true);
        Assert.Equal("ran", (await call)?.ToString());
        Assert.Equal(1, inner.Runs);
        Assert.Equal("Allowed", screen.LastState);
        Assert.Equal(AssistantApprovalState.Allowed, screen.Approvals.StateOf(id));
    }

    [Fact]
    public async Task AnAskFirstToolIsRefusedOnDont_AndTheModelIsToldSo()
    {
        using var screen = new OnScreen();
        var (tool, inner) = AskingTool(Settings(), screen.Approvals);

        var call = tool.InvokeAsync(Args(("port", 3000)), TestContext.Current.CancellationToken).AsTask();
        screen.Approvals.Answer(await screen.AskedAsync(), allowed: false);
        var answer = (await call)?.ToString();

        Assert.Equal(0, inner.Runs);
        Assert.Contains("The user declined", answer);
        Assert.Contains("\"Stop a process\"", answer);
        Assert.Equal("Declined", screen.LastState);
    }

    [Fact]
    public async Task AnAskFirstToolIsRefusedWhenNobodyAnswersInTime()
    {
        using var screen = new OnScreen(TimeSpan.FromMilliseconds(80));
        var (tool, inner) = AskingTool(Settings(), screen.Approvals);

        var answer = (await tool.InvokeAsync(Args(), TestContext.Current.CancellationToken))?.ToString();

        Assert.Equal(0, inner.Runs);
        Assert.Contains("didn't answer in time", answer);
        Assert.Equal("TimedOut", screen.LastState);
        // A press after it's over does nothing.
        screen.Approvals.Answer(screen.Cards[0].Content.GetProperty("id").GetString()!, allowed: true);
        Assert.Equal(0, inner.Runs);
    }

    [Fact]
    public async Task AnAskFirstToolIsRefusedWhenTheRunEnds_OrThereIsNoConversationToAskIn()
    {
        var screen = new OnScreen();
        var (tool, inner) = AskingTool(Settings(), screen.Approvals);
        var call = tool.InvokeAsync(Args(), TestContext.Current.CancellationToken).AsTask();
        await screen.AskedAsync();
        screen.Dispose();
        Assert.Contains("stopped before the user answered", (await call)?.ToString());

        // Spoken, with no conversation drawn: nobody to ask, so it isn't run.
        var answer = (await tool.InvokeAsync(Args(), TestContext.Current.CancellationToken))?.ToString();
        Assert.Contains("can't be shown", answer);
        Assert.Equal(0, inner.Runs);
    }

    [Fact]
    public async Task AnAskFirstDefaultCanBeAllowed_AndAllowedRunsWithoutAsking()
    {
        var settings = Settings();
        var approvals = new AssistantApprovals(TimeProvider.System);
        var (tool, inner) = AskingTool(settings, approvals, AiToolChoice.Allowed);

        Assert.Equal("ran", (await tool.InvokeAsync(Args(), TestContext.Current.CancellationToken))?.ToString());
        Assert.Equal(1, inner.Runs);
        // Allowed differs from the tool's default, so it's stored; the default itself never is.
        Assert.Equal(["ports_stop|Allowed"], settings.AssistantToolChoices);
        settings.SetToolChoice("ports_stop", null, AiToolChoice.AskFirst, AiToolChoice.AskFirst);
        Assert.Empty(settings.AssistantToolChoices);
    }

    /// <summary>A model that answers each request with the next reply given.</summary>
    sealed class ScriptedChat : IChatClient
    {
        readonly Queue<AIContent[]> replies = new();

        public List<List<ChatMessage>> Requests { get; } = [];

        public ScriptedChat Reply(params AIContent[] contents)
        {
            this.replies.Enqueue(contents);
            return this;
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            this.Requests.Add(messages.ToList());
            return Stream(this.replies.Dequeue(), $"m{this.Requests.Count}");
        }

        static async IAsyncEnumerable<ChatResponseUpdate> Stream(AIContent[] contents, string id)
        {
            await Task.Yield();
            foreach (var content in contents)
                yield return new ChatResponseUpdate(ChatRole.Assistant, [content]) { MessageId = id };
        }

        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
            => this.GetStreamingResponseAsync(messages, options, cancellationToken).ToChatResponseAsync(cancellationToken);

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose() { }
    }

    sealed class Chats(IChatClient client) : Shiny.AiConversation.IChatClientProvider
    {
        public Task<IChatClient> GetChatClient(CancellationToken cancelToken = default) => Task.FromResult(client);
        public int? ContextWindow => null;
        public bool SupportsImagesInToolResults => false;
    }

    sealed class NoCompactor : Shiny.AiConversation.IContextCompactor
    {
        public Task<string> Summarize(string? previousSummary, IReadOnlyList<Shiny.AiConversation.AiMessageDocument> messages, CancellationToken ct) => Task.FromResult("");
    }

    /// <summary>
    /// A conversation on screen, end to end: the model calls a tool set to Ask first, the card comes into the run's events
    /// while the call waits, and the tool runs only once Allow is pressed on it, its answer going back to the model.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task InAConversation_TheCardComesInTheRun_AndOnlyThePersonsPressDecides(bool allow)
    {
        var settings = Settings();
        var stop = new Counted("things_stop");
        var source = new Source("things", [new("things_stop", "Stop a thing", "Stops it.", true) { Default = AiToolChoice.AskFirst }], stop);
        settings.AssistantToolsWrite = ["things"];
        var approvals = new AssistantApprovals(TimeProvider.System);
        var chat = new ScriptedChat()
            .Reply(new FunctionCallContent("call1", "things_stop", new Dictionary<string, object?> { ["which"] = "server" }))
            .Reply(new TextContent("Done."));
        var interceptor = new AssistantInterceptor([source], settings, TimeProvider.System, Microsoft.Extensions.Logging.Abstractions.NullLogger<AssistantInterceptor>.Instance, approvals);
        var store = new Shiny.AiConversation.InMemoryAiSessionStore();
        var attachments = new Shiny.AiConversation.InMemoryAiAttachmentStore();
        var manager = new Shiny.AiConversation.Infrastructure.AiSessionManager(store, new Chats(chat), [interceptor], TimeProvider.System,
            memoryOptions: new Shiny.AiConversation.AiMemoryOptions { Enabled = false }, compactor: new NoCompactor(), attachmentStore: attachments);
        await using var session = await manager.Start(ct: TestContext.Current.CancellationToken);
        var agent = new AssistantAgentSession(session, attachments, approvals);
        var input = new RunAgentInput
        {
            ThreadId = session.SessionId,
            RunId = "run1",
            Messages = [new AGUIUserMessage { Id = "u1", Content = new AGUIContent("stop the server") }]
        };

        var kinds = new List<string>();
        await foreach (var e in agent.RunAsync(input, TestContext.Current.CancellationToken))
        {
            kinds.Add(e.Type);
            if (e is ActivitySnapshotEvent { ActivityType: AssistantApprovals.ActivityType } card && card.Content.GetProperty("state").GetString() == "Asking")
            {
                Assert.Equal(0, stop.Runs);
                Assert.Equal("which: server", card.Content.GetProperty("detail").GetString());
                approvals.Answer(card.Content.GetProperty("id").GetString()!, allow);
            }
        }

        // Asked, then answered in place, among the run's own events.
        Assert.Equal(2, kinds.Count(k => k == "ACTIVITY_SNAPSHOT"));
        Assert.Equal(allow ? 1 : 0, stop.Runs);
        var result = chat.Requests[1].SelectMany(m => m.Contents).OfType<FunctionResultContent>().Single();
        if (allow)
            Assert.Equal("ran", result.Result?.ToString());
        else
            Assert.Contains("The user declined", result.Result?.ToString());
    }

    // ---- Parts: the Deck's actions ----

    [Fact]
    public async Task APartSetToAskFirstAsks_TheRestRunAsTheyAre()
    {
        var settings = Settings();
        using var screen = new OnScreen();
        var inner = new Counted("run_action");
        AiToolPart[] parts =
        [
            new("timer.start", "Start a timer", "Timer"),
            new("sound.mute", "Mute", "Sound"),
            new("minutes.record", "Record a meeting", "Minutes") { Rule = AiToolPartRule.PersonOnly }
        ];
        var info = new AiToolInfo("run_action", "Run a Deck action", "Runs one.", true)
        {
            Parts = () => parts,
            PartOf = args => parts.FirstOrDefault(p => p.Id == args["id"]?.ToString())
        };
        var source = new Source("deck", [info], inner);
        settings.SetToolChoice("run_action", "timer.start", AiToolChoice.AskFirst, AiToolChoice.Allowed);
        // A locked part has no choice: one stored anyway is passed over, and the tool's own refusal holds.
        settings.SetToolChoice("run_action", "minutes.record", AiToolChoice.AskFirst, AiToolChoice.Allowed);
        var tool = (AIFunction)AssistantInterceptor.Chosen(source, source.GetTools(true), settings, (ask, ct) => screen.Approvals.AskAsync("session", ask, ct)).Single();
        Assert.Contains("asks_first", tool.Description);

        Assert.Equal("ran", (await tool.InvokeAsync(Args(("id", "sound.mute")), TestContext.Current.CancellationToken))?.ToString());
        Assert.Equal("ran", (await tool.InvokeAsync(Args(("id", "minutes.record")), TestContext.Current.CancellationToken))?.ToString());
        Assert.Empty(screen.Cards);

        var call = tool.InvokeAsync(Args(("id", "timer.start"), ("value", "5")), TestContext.Current.CancellationToken).AsTask();
        var id = await screen.AskedAsync();
        Assert.Equal("Start a timer", screen.Cards[0].Content.GetProperty("title").GetString());
        Assert.Equal(2, inner.Runs);
        screen.Approvals.Answer(id, allowed: true);
        await call;
        Assert.Equal(3, inner.Runs);
    }

    static DeckAction Action(string id, string group = "Group", bool stateful = false, bool scripts = false, params DeckParameter[] parameters) => new()
    {
        Id = id, Name = id, Group = group, Look = new ActionLook("circle", null, "#FFFFFF", stateful), Parameters = parameters,
        NeedsScripts = scripts, Run = (_, _) => Task.CompletedTask
    };

    [Fact]
    public void ANeverDeckActionIsLeftOutOfTheList_AndRefusedByName()
    {
        DeckAction[] actions = [Action("sound.up", "Sound"), Action("sound.mute", "Sound", stateful: true), Action("timer.start", "Timer")];
        AiToolChoice ChoiceOf(DeckAction a) => a.Id == "sound.mute" ? AiToolChoice.Never : AiToolChoice.Allowed;

        Assert.Equal(["sound.up", "timer.start"], DeckAiRules.Find(actions, null, ChoiceOf).Select(a => a.Id));
        Assert.Empty(DeckAiRules.Find(actions, "mute", ChoiceOf));
        Assert.Equal(DeckAiRefusal.Never, DeckAiRules.Refusal(actions[1], isOn: false, AiToolChoice.Never));
        Assert.Equal(DeckAiRefusal.Never, DeckAiRules.Refusal(actions[1], isOn: true, AiToolChoice.Never));
        Assert.Equal(DeckAiRefusal.None, DeckAiRules.Refusal(actions[1], isOn: true, AiToolChoice.AskFirst));
        Assert.False(DeckAiRules.IsListed(actions[1], AiToolChoice.Never));
        // Still offered in Settings, so the person can allow it again.
        Assert.True(DeckAiRules.IsOffered(actions[1]));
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

    sealed class Catalog(params DeckAction[] actions) : IActionCatalog
    {
        public IReadOnlyCollection<DeckAction> Actions => actions;
    }

    sealed class Choices(AssistantSettings settings) : IAiToolChoices
    {
        public AiToolChoice ChoiceOf(string tool, string? part, AiToolChoice fallback) => settings.ToolChoice(tool, part, fallback);
    }

    [Fact]
    public async Task TheDecksToolsLeaveOutANeverAction_RefuseItByName_AndMarkWhatAsksFirst()
    {
        var settings = Settings();
        var ran = 0;
        var mute = new DeckAction
        {
            Id = "sound.mute", Name = "Mute", Group = "Sound", Look = new ActionLook("circle", null, "#FFFFFF", true),
            Run = (_, _) =>
            {
                ran++;
                return Task.CompletedTask;
            }
        };
        var tools = new DeckAiTools([new Catalog(Action("sound.up", "Sound"), mute, Action("timer.start", "Timer"), Action("minutes.record", "Minutes", stateful: true))],
            null!, null!, new Inline(), new DeckAiToolsLocalized(Strings.For<DeckAiTools>()), [new Choices(settings)]);
        settings.SetToolChoice(DeckAiTools.RunTool, "sound.mute", AiToolChoice.Never, AiToolChoice.Allowed);
        settings.SetToolChoice(DeckAiTools.RunTool, "timer.start", AiToolChoice.AskFirst, AiToolChoice.Allowed);
        var list = (AIFunction)tools.GetTools(false).Single();
        var run = (AIFunction)tools.GetTools(true).Single(t => t.Name == DeckAiTools.RunTool);

        var listed = JsonDocument.Parse((await list.InvokeAsync(Args(), TestContext.Current.CancellationToken))!.ToString()!).RootElement.GetProperty("actions").EnumerateArray().ToList();
        Assert.Equal(["sound.up", "timer.start", "minutes.record"], listed.Select(a => a.GetProperty("id").GetString()));
        Assert.True(listed[1].GetProperty("asks_first").GetBoolean());
        Assert.False(listed[0].TryGetProperty("asks_first", out _));

        var refused = JsonDocument.Parse((await run.InvokeAsync(Args(("id", "sound.mute")), TestContext.Current.CancellationToken))!.ToString()!).RootElement;
        Assert.False(refused.GetProperty("done").GetBoolean());
        Assert.Contains("never", refused.GetProperty("message").GetString());
        Assert.Contains("Mute", refused.GetProperty("message").GetString());
        Assert.Equal(0, ran);

        // Settings lists every action under run_action, each with its default and what limits its choice.
        var parts = tools.Describe().Single(d => d.Name == DeckAiTools.RunTool).Parts!();
        Assert.Equal(["sound.up", "sound.mute", "timer.start", "minutes.record"], parts.Select(p => p.Id));
        Assert.True(parts.Single(p => p.Id == "minutes.record").IsLocked);
        Assert.Equal("timer.start", tools.Describe().Single(d => d.Name == DeckAiTools.RunTool).PartOf!(Args(("id", "TIMER.START")))?.Id);
    }

    [Fact]
    public void TheLockedRulesStillHold_WhateverTheChoice()
    {
        var minutes = Action("minutes.record", "Minutes", stateful: true);
        var bubble = Action("mirror.bubble", "Mirror", stateful: true);
        var capture = Action("capture.area", "Capture");
        var script = Action("run.script", "Run", scripts: true);
        var url = Action("open.url", "Open", parameters: new DeckParameter("url", "Address", DeckParameterKind.Url));

        foreach (var choice in Enum.GetValues<AiToolChoice>())
        {
            Assert.Equal(DeckAiRefusal.PersonOnly, DeckAiRules.Refusal(minutes, isOn: true, choice));
            Assert.Equal(DeckAiRefusal.OwnTool, DeckAiRules.Refusal(capture, isOn: false, choice));
        }
        Assert.Equal(DeckAiRefusal.StartsOnlyByPerson, DeckAiRules.Refusal(bubble, isOn: false, AiToolChoice.Allowed));
        Assert.Equal(DeckAiRefusal.None, DeckAiRules.Refusal(bubble, isOn: true, AiToolChoice.AskFirst));
        Assert.Equal(DeckAiRefusal.NeedsPicking, DeckAiRules.Refusal(script, isOn: false, AiToolChoice.Allowed));

        Assert.Equal(AiToolPartRule.PersonOnly, DeckAiRules.RuleOf(minutes));
        Assert.Equal(AiToolPartRule.OnlyToStop, DeckAiRules.RuleOf(bubble));
        Assert.Equal(AiToolPartRule.OwnTool, DeckAiRules.RuleOf(capture));
        Assert.Equal(AiToolPartRule.OnAKey, DeckAiRules.RuleOf(script));
        Assert.Equal(AiToolPartRule.OnAKey, DeckAiRules.RuleOf(url));
        Assert.Equal(AiToolPartRule.None, DeckAiRules.RuleOf(Action("sound.up")));

        // What runs scripts or Shortcuts asks first to start with; everything else is Allowed.
        Assert.Equal(AiToolChoice.AskFirst, DeckAiRules.DefaultChoice(script));
        Assert.Equal(AiToolChoice.Allowed, DeckAiRules.DefaultChoice(bubble));
    }

    // ---- Storage ----

    [Fact]
    public void ChoicesRoundTripThroughSettings_AndOnlyWhatDiffersIsStored()
    {
        var settings = Settings();
        settings.SetToolChoice("add_task", null, AiToolChoice.AskFirst, AiToolChoice.Allowed);
        settings.SetToolChoice("run_action", "timer.start", AiToolChoice.Never, AiToolChoice.Allowed);
        settings.SetToolChoice("list_tasks", null, AiToolChoice.Allowed, AiToolChoice.Allowed);

        Assert.Equal(["add_task|AskFirst", "run_action/timer.start|Never"], settings.AssistantToolChoices);
        var again = new AssistantSettings();
        var store = new DrawTests.MemorySettings();
        again.Bind(store);
        again.AssistantToolChoices = settings.AssistantToolChoices;
        Assert.Equal(AiToolChoice.AskFirst, again.ToolChoice("add_task", null, AiToolChoice.Allowed));
        Assert.Equal(AiToolChoice.Never, again.ToolChoice("run_action", "timer.start", AiToolChoice.Allowed));
        // A part's choice is its own, not its tool's.
        Assert.Equal(AiToolChoice.Allowed, again.ToolChoice("run_action", null, AiToolChoice.Allowed));
        Assert.Equal(AiToolChoice.AskFirst, again.ToolChoice("list_tasks", null, AiToolChoice.AskFirst));

        // A line a newer Notcho wrote, or a broken one, is passed over: its default holds.
        again.AssistantToolChoices = ["add_task|Sometimes", "|Never", "nobar", "add_task|AskFirst"];
        Assert.Equal(AiToolChoice.AskFirst, again.ToolChoice("add_task", null, AiToolChoice.Allowed));
        Assert.Equal(AiToolChoice.Allowed, again.ToolChoice("nobar", null, AiToolChoice.Allowed));

        settings.SetToolChoice("add_task", null, AiToolChoice.Allowed, AiToolChoice.Allowed);
        Assert.Equal(["run_action/timer.start|Never"], settings.AssistantToolChoices);
    }

    [Fact]
    public void TheSwitchesStayTheMasters_AChoiceCountsOnlyWhileItsSourceIsGiven()
    {
        var settings = Settings();
        var read = new Counted("things_list");
        var change = new Counted("things_change");
        var source = new Source("things", [new("things_list", "List", "Lists.", false), new("things_change", "Change", "Changes.", true)], read, change);
        settings.SetToolChoice("things_change", null, AiToolChoice.Allowed, AiToolChoice.AskFirst);

        // Allow changes off: the writing tool isn't given, whatever its choice.
        var (given, write) = Assert.Single(AssistantInterceptor.Given([source], settings));
        Assert.False(write);
        Assert.Equal(["things_list"], AssistantInterceptor.Chosen(given, given.GetTools(write), settings, NeverAsked).Select(t => t.Name));

        settings.AssistantToolsWrite = ["things"];
        var (_, writing) = Assert.Single(AssistantInterceptor.Given([source], settings));
        Assert.Equal(["things_list", "things_change"], AssistantInterceptor.Chosen(source, source.GetTools(writing), settings, NeverAsked).Select(t => t.Name));

        // The source switched off: nothing of it is given, Allowed or not.
        settings.SetToolsOn(source, false);
        Assert.Empty(AssistantInterceptor.Given([source], settings));
        Assert.Equal(["things_change|Allowed"], settings.AssistantToolChoices);
    }

    // ---- Every source ----

    /// <summary>
    /// Every source registered by the default chips describes every tool it gives, with a title and a line in the person's
    /// words, and says which change things as its tools do (those given only with writing on).
    /// </summary>
    [Fact]
    public void EverySourceDescribesTheToolsItGives()
    {
        var builder = MauiApp.CreateBuilder(useDefaults: false);
        builder.AddNotchoDefaultChips();
        var types = builder.Services
            .Where(d => d.ServiceType == typeof(IAiToolSource))
            .Select(d => d.ImplementationType!)
            .ToList();
        // The calendar's and the contacts' tools are Shiny's own, made over a store this computer would have.
        builder.Services.AddSingleton(Nothing<Shiny.Calendar.ICalendarStore>.Make());
        builder.Services.AddSingleton(Nothing<Shiny.Contacts.IContactStore>.Make());
        using var provider = builder.Services.BuildServiceProvider();
        var sources = types.Select(t => Make(t, provider)).ToList();
        Assert.True(sources.Count >= 15, String.Join(", ", sources.Select(s => s.Id)));
        foreach (var source in sources)
        {
            var described = source.Describe();
            var all = source.GetTools(true).Select(t => t.Name).ToList();
            var read = source.GetTools(false).Select(t => t.Name).ToHashSet();
            Assert.True(described.Count > 0, $"{source.Id} describes none of its tools");
            // Every tool it gives is described; one described that this head doesn't give (the screen's drawing, where
            // nothing can draw) is left out of Settings, which lists only what's given.
            Assert.Subset(described.Select(d => d.Name).ToHashSet(), all.ToHashSet());
            Assert.Equal(described.Count, described.Select(d => d.Name).Distinct().Count());
            Assert.All(described.Where(d => all.Contains(d.Name)), d =>
            {
                Assert.False(String.IsNullOrWhiteSpace(d.Title), $"{d.Name} has no title");
                Assert.False(String.IsNullOrWhiteSpace(d.Description), $"{d.Name} has no description");
                Assert.Equal(!read.Contains(d.Name), d.Writes);
            });
        }
        // Stopping a process asks first to start with.
        Assert.Equal(AiToolChoice.AskFirst, sources.Single(s => s.Id == "ports").Describe().Single(d => d.Name == "ports_stop").Default);
    }

    /// <summary>
    /// A source made with what its chip registers where that can be made here, its strings, nothing for a list of what
    /// the head has, and null for the rest: describing and listing its tools touches none of what they act through.
    /// </summary>
    static IAiToolSource Make(Type type, IServiceProvider provider)
    {
        var constructor = type.GetConstructors(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
            .OrderByDescending(c => c.GetParameters().Length)
            .First();
        var arguments = constructor.GetParameters().Select(p => Argument(p.ParameterType, provider)).ToArray();
        return (IAiToolSource)constructor.Invoke(arguments);
    }

    static object? Argument(Type type, IServiceProvider provider, int depth = 0)
    {
        if (type == typeof(IServiceProvider))
            return provider;
        if (type.Name.EndsWith("Localized", StringComparison.Ordinal))
        {
            var owner = type.Assembly.GetTypes().Single(t => t.Namespace == type.Namespace && t.Name + "Localized" == type.Name);
            var strings = typeof(Strings).GetMethod(nameof(Strings.For))!.MakeGenericMethod(owner).Invoke(null, null);
            return Activator.CreateInstance(type, strings);
        }
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IEnumerable<>))
            return Array.CreateInstance(type.GetGenericArguments()[0], 0);
        try
        {
            return provider.GetService(type);
        }
        catch (Exception)
        {
            // What this bare container can't make (it needs the app's settings host), made from its constructor with
            // what can be had, so a source that keeps state of its own (the screen's task) still lists its tools.
            return depth < 2 && type is { IsClass: true, IsAbstract: false } && type.Namespace?.StartsWith("Notcho", StringComparison.Ordinal) == true
                ? Build(type, provider, depth + 1)
                : null;
        }
    }

    static object? Build(Type type, IServiceProvider provider, int depth)
    {
        try
        {
            var constructor = type.GetConstructors().OrderByDescending(c => c.GetParameters().Length).FirstOrDefault();
            return constructor?.Invoke(constructor.GetParameters().Select(p => Argument(p.ParameterType, provider, depth) ?? TimeIfAsked(p.ParameterType)).ToArray());
        }
        catch (Exception)
        {
            return null;
        }
    }

    static object? TimeIfAsked(Type type) => type == typeof(TimeProvider) ? TimeProvider.System : null;

    /// <summary>A store that does nothing, for making tools that are only listed, never called.</summary>
    public class Nothing<T> : System.Reflection.DispatchProxy where T : class
    {
        public static T Make() => Create<T, Nothing<T>>();

        protected override object? Invoke(System.Reflection.MethodInfo? targetMethod, object?[]? args)
            => targetMethod?.ReturnType is { IsValueType: true } type && type != typeof(void) ? Activator.CreateInstance(type) : null;
    }
}
