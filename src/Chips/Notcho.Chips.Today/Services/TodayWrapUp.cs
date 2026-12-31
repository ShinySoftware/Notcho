using System.Globalization;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Notcho.Chips;
using Shiny;

namespace Notcho.Services;

/// <summary>Where the wrap-up is: not asked for, gathering the day from the chips, the AI service writing, or there to read.</summary>
public enum WrapUpStage { Closed, Gathering, Writing, Ready }

/// <summary>
/// The end of the day's wrap-up on Today: offered from the hour Settings says, and on a press it gathers the day from
/// every chip that has something to say about it (<see cref="IDayRecapSource"/>: tasks done and still open, the meetings),
/// then has the Assistant's AI service write a few sentences about it (<see cref="IAiChat"/>), going without them when
/// there's none ready. What's still open can be moved on to tomorrow, by its own chip; the whole can be copied as text.
/// </summary>
/// <remarks>
/// What's gathered and written is kept here, in memory, for the day only, and let go of as the day ends: never in
/// settings, never synced, never in usage data or breadcrumbs, which only count what there was.
/// </remarks>
[Singleton]
public sealed class TodayWrapUp
{
    static readonly TimeSpan SourceTimeout = TimeSpan.FromSeconds(10);
    static readonly TimeSpan CopiedFor = TimeSpan.FromSeconds(1.5);

    readonly IReadOnlyList<IDayRecapSource> sources;
    readonly IEnumerable<IAiChat> chats;
    readonly TodaySettings settings;
    readonly IDispatcher dispatcher;
    readonly IClipboard clipboard;
    readonly TimeProvider time;
    readonly ILogger<TodayWrapUp> logger;
    readonly TodayWrapUpLocalized l;
    List<(IDayRecapSource Source, DayRecapItem Item)> gathered = [];
    CancellationTokenSource? working;
    WrapUpStage stage;
    DateOnly day;
    DayRecap recap = DayRecap.Empty;
    string? summary;
    bool unwritten;
    bool moved;
    bool copied;
    int copiedToken;

    public TodayWrapUp(
        IEnumerable<IDayRecapSource> sources,
        IEnumerable<IAiChat> chats,
        TodaySettings settings,
        IDispatcher dispatcher,
        IClipboard clipboard,
        TimeProvider time,
        ILogger<TodayWrapUp> logger,
        Notcho.Services.TodayWrapUpLocalized l)
    {
        this.sources = sources.OrderBy(s => s.Order).ToList();
        this.chats = chats;
        this.settings = settings;
        this.dispatcher = dispatcher;
        this.clipboard = clipboard;
        this.time = time;
        this.logger = logger;
        this.l = l;
    }

    /// <summary>What shows changed: the stage, what's gathered or written, a move or a copy.</summary>
    public event EventHandler? Changed;

    DateTime Now => this.time.GetLocalNow().DateTime;

    DateOnly Today => DateOnly.FromDateTime(this.Now);

    /// <summary>Whether a source can say anything at all here: with none, there's nothing to wrap up and nothing offered.</summary>
    public bool HasSources => this.sources.Count > 0;

    /// <summary>Today offers it now: late enough in the day by Settings, with something to gather from.</summary>
    public bool IsOffered => this.HasSources && DayWrapUp.IsOffered(this.Now, this.settings.TodayWrapUpHour);

    public WrapUpStage Stage => this.Expire().stage;

    /// <summary>What's gathered: empty until it is.</summary>
    public DayRecap Recap => this.Expire().recap;

    /// <summary>The AI service's few sentences; null before they're written, without a service, or when it couldn't.</summary>
    public string? Summary => this.Expire().summary;

    /// <summary>A service was asked but nothing could be read from its answer, or it failed: the list is all there is.</summary>
    public bool Unwritten => this.Expire().unwritten;

    /// <summary>Whether a service is set up and ready to write: without one the wrap-up is the gathered list alone.</summary>
    public bool CanWrite => this.chats.Any(c => c.IsReady);

    /// <summary>What was still open has been moved on to tomorrow.</summary>
    public bool Moved => this.Expire().moved;

    /// <summary>Copied a moment ago: the button shows a tick.</summary>
    public bool Copied => this.copied;

    /// <summary>What's still open that its chip can move.</summary>
    public int Movable => this.Expire().gathered.Count(g => g.Item.Kind == DayRecapKind.Open && g.Item.CanMove);

    /// <summary>Gathers the day, then has it written; asked again, it starts over with what the chips have now.</summary>
    public async Task StartAsync()
    {
        this.working?.Cancel();
        var cts = new CancellationTokenSource();
        this.working = cts;
        var ct = cts.Token;
        var today = this.Today;
        var now = this.Now;
        this.Clear(today);
        this.stage = WrapUpStage.Gathering;
        this.Raise();

        var gathered = await this.GatherAllAsync(today, now, ct).ConfigureAwait(true);
        if (ct.IsCancellationRequested)
            return;
        this.gathered = gathered;
        this.recap = DayWrapUp.Arrange(this.gathered.Select(g => (g.Source.Order, g.Item)));
        var writer = this.recap.IsEmpty ? null : this.chats.FirstOrDefault(c => c.IsReady);
        Usage.Action("today.wrapup",
            ("done", Count(this.recap.Done)),
            ("meetings", Count(this.recap.Meetings)),
            ("open", Count(this.recap.Open)),
            ("writer", writer == null ? "none" : "ai"));
        if (writer == null)
        {
            this.stage = WrapUpStage.Ready;
            this.Raise();
            return;
        }

        this.stage = WrapUpStage.Writing;
        this.Raise();
        var prompt = DayWrapUp.Prompt(this.recap, today, CultureInfo.CurrentUICulture.EnglishName);
        string? written = null;
        try
        {
            var client = await writer.GetChatClientAsync(ct).ConfigureAwait(true);
            var response = await client.GetResponseAsync([new ChatMessage(ChatRole.User, prompt)], new ChatOptions { MaxOutputTokens = 600 }, ct).ConfigureAwait(true);
            written = DayWrapUp.ReadAnswer(response.Text);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Today: the wrap-up's summary couldn't be written");
        }
        if (ct.IsCancellationRequested)
            return;
        this.summary = written;
        this.unwritten = written == null;
        this.stage = WrapUpStage.Ready;
        this.Raise();
    }

    /// <summary>Folds the wrap-up away, letting go of what it had.</summary>
    public void Close()
    {
        this.working?.Cancel();
        this.working = null;
        this.Clear(this.Today);
        this.Raise();
    }

    /// <summary>Moves what's still open on to tomorrow, each by its own chip, and says so.</summary>
    public void MoveOpenToTomorrow()
    {
        var tomorrow = this.Today.AddDays(1);
        var bySource = this.gathered
            .Where(g => g.Item.Kind == DayRecapKind.Open && g.Item.CanMove)
            .GroupBy(g => g.Source)
            .ToList();
        foreach (var group in bySource)
        {
            try
            {
                group.Key.Move(group.Select(g => g.Item.Key).ToList(), tomorrow);
            }
            catch (Exception ex)
            {
                this.logger.LogWarning(ex, "Today: {Source} couldn't move what's open", group.Key.Id);
            }
        }
        this.moved = bySource.Count > 0;
        this.Raise();
    }

    /// <summary>The wrap-up as plain text on the clipboard, the button ticked for a moment.</summary>
    public void Copy()
    {
        if (this.Stage is WrapUpStage.Closed or WrapUpStage.Gathering)
            return;
        var words = new DayWrapUpWords(this.l.Title, this.l.Done, this.l.Meetings, this.l.Open, this.l.Overdue);
        _ = this.clipboard.SetTextAsync(DayWrapUp.PlainText(this.recap, this.summary, this.day, words, CultureInfo.CurrentCulture));
        Usage.Action("today.wrapup.copy");
        this.copied = true;
        var token = ++this.copiedToken;
        this.Raise();
        this.dispatcher.DispatchDelayed(CopiedFor, () =>
        {
            if (token != this.copiedToken)
                return;
            this.copied = false;
            this.Raise();
        });
    }

    /// <summary>
    /// The day as the chips have it now, put together, without starting the wrap-up, writing it or keeping anything: what
    /// the Assistant's <c>today_wrapup</c> answers with. Called on the main thread, as the sources are.
    /// </summary>
    public async Task<DayRecap> GatherAsync(CancellationToken ct = default)
    {
        var gathered = await this.GatherAllAsync(this.Today, this.Now, ct).ConfigureAwait(true);
        return DayWrapUp.Arrange(gathered.Select(g => (g.Source.Order, g.Item)));
    }

    /// <summary>Every available source's items for the day, asked together; one failing or slow gives nothing, not the lot.</summary>
    async Task<List<(IDayRecapSource Source, DayRecapItem Item)>> GatherAllAsync(DateOnly today, DateTime now, CancellationToken ct)
    {
        var asks = this.sources.Where(Available).Select(s => this.GatherFromAsync(s, today, now, ct)).ToList();
        var answers = await Task.WhenAll(asks).ConfigureAwait(true);
        return answers.SelectMany(a => a).ToList();
    }

    async Task<List<(IDayRecapSource, DayRecapItem)>> GatherFromAsync(IDayRecapSource source, DateOnly today, DateTime now, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(SourceTimeout);
        try
        {
            var items = await source.RecapAsync(today, now, timeout.Token).WaitAsync(timeout.Token).ConfigureAwait(true);
            return items.Select(i => (source, i)).ToList();
        }
        catch (Exception ex)
        {
            if (!ct.IsCancellationRequested)
                this.logger.LogWarning(ex, "Today: {Source} had nothing for the wrap-up", source.Id);
            return [];
        }
    }

    bool Available(IDayRecapSource source)
    {
        try
        {
            return source.IsAvailable;
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Today: {Source} failed", source.Id);
            return false;
        }
    }

    /// <summary>The day ended since it was gathered: what was kept goes, and it's closed.</summary>
    TodayWrapUp Expire()
    {
        if (this.stage != WrapUpStage.Closed && this.day != this.Today)
        {
            this.working?.Cancel();
            this.working = null;
            this.Clear(this.Today);
        }
        return this;
    }

    void Clear(DateOnly today)
    {
        this.day = today;
        this.stage = WrapUpStage.Closed;
        this.gathered = [];
        this.recap = DayRecap.Empty;
        this.summary = null;
        this.unwritten = false;
        this.moved = false;
        this.copied = false;
    }

    static string Count(IReadOnlyList<DayRecapItem> items) => items.Count.ToString(CultureInfo.InvariantCulture);

    void Raise() => this.dispatcher.Dispatch(() => this.Changed?.Invoke(this, EventArgs.Empty));
}
