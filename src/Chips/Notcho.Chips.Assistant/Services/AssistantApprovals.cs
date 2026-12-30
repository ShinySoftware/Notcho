using System.Text.Json;
using System.Text.Json.Nodes;
using AGUI.Abstractions;

namespace Notcho.Services;

/// <summary>What a call set to Ask first asks the person: which source and tool, what Settings calls it, and what it will do.</summary>
public sealed record AssistantAsk(string SourceId, string Tool, string Title, string Detail);

/// <summary>How the person answered a call set to Ask first, or why they couldn't.</summary>
public enum AssistantApproval
{
    Allowed,
    /// <summary>They pressed Don't.</summary>
    Declined,
    /// <summary>Nobody answered within <see cref="AssistantApprovals.Wait"/>.</summary>
    TimedOut,
    /// <summary>No conversation was on screen to ask in (a spoken turn), so there was nobody to ask.</summary>
    NoOneToAsk,
    /// <summary>The turn was stopped while it waited.</summary>
    Stopped
}

/// <summary>
/// Asking the person before a tool set to Ask first runs (Settings ▸ Assistant ▸ Tools). Shiny.AiConversation's AG-UI
/// bridge turns only <c>ask_user</c> into an interrupt, which ends the run and hands the answer to the model, so the model
/// would decide; here the tool's call itself waits instead. While a conversation's run is drawn by the AgentView
/// (<see cref="Show"/>, from <see cref="AssistantAgentSession.RunAsync"/>), an ask goes into that run's events as an
/// activity of its own (<see cref="ActivityType"/>), which the tab draws as a card with Allow and Don't
/// (<see cref="Views.AssistantApprovalCard"/>); only a press on it answers (<see cref="Answer"/>). Nobody answering within
/// <see cref="Wait"/>, the turn stopping, or no conversation on screen at all is a no.
/// </summary>
[Singleton]
public sealed class AssistantApprovals(TimeProvider time)
{
    /// <summary>The AG-UI activity type of an ask, which the AgentView draws with the card.</summary>
    public const string ActivityType = "notcho-approval";

    /// <summary>How many answered asks are remembered, so a card drawn again (the tab rebuilt) still says how it went.</summary>
    const int Remembered = 50;

    readonly Lock sync = new();
    readonly Dictionary<string, Action<BaseEvent>> runs = new(StringComparer.Ordinal);
    readonly Dictionary<string, Pending> pending = new(StringComparer.Ordinal);
    readonly Dictionary<string, AssistantApprovalState> answered = new(StringComparer.Ordinal);
    readonly Queue<string> answeredOrder = new();

    /// <summary>How long an ask waits for the person before it counts as a no.</summary>
    public TimeSpan Wait { get; init; } = TimeSpan.FromMinutes(2);

    /// <summary>An ask changed (answered, timed out, withdrawn), by its id: a card restyles itself in place.</summary>
    public event EventHandler<string>? Changed;

    sealed record Pending(string SessionId, AssistantAsk Ask, TaskCompletionSource<bool> Answer);

    /// <summary>
    /// A conversation's run is being drawn: asks in it are posted with <paramref name="post"/> until the returned scope is
    /// disposed, which withdraws any still waiting (the run ended or was stopped).
    /// </summary>
    public IDisposable Show(string sessionId, Action<BaseEvent> post)
    {
        lock (this.sync)
            this.runs[sessionId] = post;
        return new Run(this, sessionId, post);
    }

    sealed class Run(AssistantApprovals owner, string sessionId, Action<BaseEvent> post) : IDisposable
    {
        public void Dispose() => owner.Leave(sessionId, post);
    }

    void Leave(string sessionId, Action<BaseEvent> post)
    {
        List<Pending> left;
        lock (this.sync)
        {
            if (this.runs.TryGetValue(sessionId, out var current) && current == post)
                this.runs.Remove(sessionId);
            left = this.pending.Values.Where(p => p.SessionId == sessionId).ToList();
        }
        foreach (var waiting in left)
            waiting.Answer.TrySetCanceled();
    }

    /// <summary>
    /// Asks the person about one call and waits for their press: Allowed only from Allow. The card is posted into the run
    /// that's on screen for <paramref name="sessionId"/>, and changed in place once it's answered.
    /// </summary>
    public async Task<AssistantApproval> AskAsync(string? sessionId, AssistantAsk ask, CancellationToken cancellationToken)
    {
        Action<BaseEvent>? post = null;
        var id = Guid.NewGuid().ToString("N")[..12];
        var waiting = new Pending(sessionId ?? "", ask, new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously));
        lock (this.sync)
        {
            if (sessionId != null && this.runs.TryGetValue(sessionId, out var run))
            {
                post = run;
                this.pending[id] = waiting;
            }
        }
        if (post == null)
            return AssistantApproval.NoOneToAsk;

        Usage.Action("assistant.tool.asked", ("source", ask.SourceId));
        post(Snapshot(id, ask, AssistantApprovalState.Asking));
        AssistantApproval answer;
        try
        {
            answer = await waiting.Answer.Task.WaitAsync(this.Wait, time, cancellationToken).ConfigureAwait(false)
                ? AssistantApproval.Allowed
                : AssistantApproval.Declined;
        }
        catch (TimeoutException)
        {
            answer = AssistantApproval.TimedOut;
        }
        catch (OperationCanceledException)
        {
            answer = AssistantApproval.Stopped;
        }
        lock (this.sync)
            this.pending.Remove(id);
        if (answer != AssistantApproval.Allowed)
            Usage.Action("assistant.tool.declined", ("source", ask.SourceId));
        var state = StateOf(answer);
        this.Remember(id, state);
        post(Snapshot(id, ask, state));
        this.Changed?.Invoke(this, id);
        return answer;
    }

    /// <summary>The person pressed Allow or Don't on an ask's card; nothing once it's answered or gone.</summary>
    public void Answer(string id, bool allowed)
    {
        Pending? waiting;
        lock (this.sync)
            this.pending.TryGetValue(id, out waiting);
        waiting?.Answer.TrySetResult(allowed);
    }

    /// <summary>How an ask stands, for a card drawn again: waiting, or how it went; null for one this run of Notcho never made.</summary>
    public AssistantApprovalState? StateOf(string id)
    {
        lock (this.sync)
        {
            if (this.pending.ContainsKey(id))
                return AssistantApprovalState.Asking;
            return this.answered.TryGetValue(id, out var state) ? state : null;
        }
    }

    void Remember(string id, AssistantApprovalState state)
    {
        lock (this.sync)
        {
            this.answered[id] = state;
            this.answeredOrder.Enqueue(id);
            while (this.answeredOrder.Count > Remembered)
                this.answered.Remove(this.answeredOrder.Dequeue());
        }
    }

    static AssistantApprovalState StateOf(AssistantApproval answer) => answer switch
    {
        AssistantApproval.Allowed => AssistantApprovalState.Allowed,
        AssistantApproval.TimedOut => AssistantApprovalState.TimedOut,
        AssistantApproval.Stopped => AssistantApprovalState.Stopped,
        _ => AssistantApprovalState.Declined
    };

    /// <summary>The card's content: the ask's id, what it's for and how it stands, replacing what the card showed before.</summary>
    internal static ActivitySnapshotEvent Snapshot(string id, AssistantAsk ask, AssistantApprovalState state)
    {
        var content = new JsonObject
        {
            ["id"] = id,
            ["source"] = ask.SourceId,
            ["title"] = ask.Title,
            ["detail"] = ask.Detail,
            ["state"] = state.ToString()
        };
        return new ActivitySnapshotEvent
        {
            MessageId = "approval-" + id,
            ActivityType = ActivityType,
            Content = JsonElement.Parse(content.ToJsonString()),
            Replace = true
        };
    }
}

/// <summary>Where an ask's card stands.</summary>
public enum AssistantApprovalState
{
    Asking,
    Allowed,
    Declined,
    TimedOut,
    Stopped
}
