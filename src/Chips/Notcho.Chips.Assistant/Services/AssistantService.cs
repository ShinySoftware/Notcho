using Microsoft.Extensions.DependencyInjection;
using AGUI.Abstractions;
using Microsoft.Extensions.Logging;
using Shiny.AiConversation;
using Shiny.Controls.AgentUI;

namespace Notcho.Services;

/// <summary>
/// The Assistant tab's state, which outlives the tab (it's built again for each notch, a widget, or a rebuild): the
/// conversations to list, and the one open, as the <see cref="AgentRunner"/> every AgentView showing it shares, so a
/// reply carries on streaming whichever view is on screen. One conversation is open at a time; opening another, or
/// going back to the list, lets the last one go (it's kept in the store and listed). The files waiting in
/// <see cref="AssistantAttachments"/> go with the next message: they're added to it as it's sent (the runner's
/// <see cref="AgentRunner.RunPreparing"/>), as its image and document parts.
/// </summary>
[Singleton]
public sealed class AssistantService(
    IAiSessionManager manager,
    IAiSessionStore store,
    IAiAttachmentStore attachmentStore,
    AssistantAttachments attachments,
    AssistantSettings settings,
    IDispatcher dispatcher,
    ILogger<AssistantService> logger,
    TimeProvider time,
    AssistantApprovals approvals,
    IClipboard clipboard,
    GuideMarks? guide = null,
    IServiceProvider? services = null) : IDisposable
{
    /// <summary>How many conversations the list shows, newest first.</summary>
    const int Listed = 50;

    readonly SemaphoreSlim gate = new(1, 1);
    AssistantAgentSession? open;
    bool restored;

    /// <summary>The tab has something else to show: a conversation opened or closed, or the list read again.</summary>
    public event EventHandler? Changed;

    /// <summary>The conversations, newest first, as last read.</summary>
    public IReadOnlyList<AiSessionDocument> Sessions { get; private set; } = [];

    /// <summary>The open conversation's runner, for the AgentView; null while the list shows.</summary>
    public AgentRunner? Runner { get; private set; }

    public IAiSession? OpenSession => this.open?.Session;

    bool typing;

    /// <summary>
    /// A message is being typed in the open conversation, or a search over the list: the notch stays open meanwhile (see
    /// AssistantNotch). The search box is asked each time, never remembered, as Tasks' boxes are: it can lose the keyboard
    /// without saying so (thrown away as the tab's built again).
    /// </summary>
    public bool IsTyping => this.typing || this.searchKeyboard?.Invoke() == true;

    /// <summary>Whether the open conversation's box has the keyboard.</summary>
    public void SetTyping(bool typing) => this.typing = typing;

    /// <summary>The list is being read for the first time.</summary>
    public bool Loading { get; private set; } = true;

    /// <summary>Why the conversations couldn't be read or opened; null when they could.</summary>
    public string? Error { get; private set; }

    /// <summary>
    /// The tab was opened: the conversation left open on this computer is opened again the first time, and the list read
    /// again whenever the list shows.
    /// </summary>
    public async Task ShowAsync()
    {
        if (await this.RestoreAsync())
            return;
        if (this.Runner == null)
            await this.RefreshAsync();
    }

    public async Task RefreshAsync()
    {
        try
        {
            this.Sessions = await manager.Query(new SessionQuery(Take: Listed));
            this.Error = null;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "The Assistant's conversations couldn't be read");
            this.Error = ex.Message;
        }
        this.Loading = false;
        this.Raise();
    }

    /// <summary>
    /// Called before the open conversation is let go (another opened, the list shown, the conversation deleted), so
    /// whatever else holds it (the voice conversation) lets go first. Set by <see cref="AssistantVoice"/>.
    /// </summary>
    internal Func<Task>? BeforeRelease { get; set; }

    /// <summary>
    /// The open conversation, or, when none is, the one left open last time, else a new one: what talking to the
    /// Assistant and files dropped for it go into.
    /// </summary>
    public async Task<IAiSession?> EnsureOpenAsync()
    {
        if (this.open == null && !await this.RestoreAsync())
            await this.StartAsync();
        return this.open?.Session;
    }

    /// <summary>
    /// The first time it's needed, the conversation left open on this computer is opened again, unless another is open
    /// already (a drop opened one first: reopening would let it and its files go). True when it opened one.
    /// </summary>
    async Task<bool> RestoreAsync()
    {
        if (this.restored)
            return false;
        this.restored = true;
        if (this.open != null || settings.AssistantOpenSession is not { } id)
            return false;
        await this.OpenAsync(id);
        return this.open != null;
    }

    /// <summary>
    /// The open conversation was added to some other way (a spoken turn): the view is given it all again, as one snapshot,
    /// unless a typed reply is coming.
    /// </summary>
    public async Task ReloadAsync()
    {
        if (this.Runner is not { IsBusy: false } runner)
            return;
        try
        {
            await runner.LoadAsync();
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "The Assistant's conversation couldn't be read again");
        }
        await this.RefreshListQuietlyAsync();
    }

    /// <summary>Starts a conversation and opens it.</summary>
    public Task StartAsync() => this.SwitchAsync(() => manager.Start());

    /// <summary>Opens a stored conversation, showing what was said before.</summary>
    public Task OpenAsync(string sessionId) => this.SwitchAsync(() => manager.Get(sessionId));

    /// <summary>Back to the list: the open conversation is let go, a reply still coming stopped.</summary>
    public async Task CloseAsync()
    {
        await this.SwitchAsync(() => Task.FromResult<IAiSession?>(null));
        await this.RefreshAsync();
    }

    public async Task DeleteAsync(string sessionId)
    {
        if (this.open?.ThreadId == sessionId)
            await this.SwitchAsync(() => Task.FromResult<IAiSession?>(null));
        try
        {
            await manager.Delete(sessionId);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "The Assistant's conversation couldn't be deleted");
        }
        await this.RefreshAsync();
    }

    /// <summary>Lets the open conversation go and opens what <paramref name="next"/> gives (nothing: the list).</summary>
    async Task SwitchAsync(Func<Task<IAiSession?>> next)
    {
        await this.gate.WaitAsync();
        try
        {
            await this.ReleaseAsync();
            var session = await next();
            if (session != null)
            {
                this.open = new AssistantAgentSession(session, attachmentStore, approvals, this.InstantAsync);
                var runner = new AgentRunner(this.open);
                runner.BusyChanged += this.OnBusyChanged;
                runner.RunPreparing += this.OnRunPreparing;
                await runner.LoadAsync();
                this.Runner = runner;
            }
            settings.AssistantOpenSession = session?.SessionId;
            this.Error = null;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "The Assistant's conversation couldn't be opened");
            this.Error = ex.Message;
            settings.AssistantOpenSession = null;
        }
        finally
        {
            this.gate.Release();
        }
        this.Raise();
    }

    async Task ReleaseAsync()
    {
        if (this.open != null && this.BeforeRelease is { } before)
        {
            try
            {
                await before();
            }
            catch (Exception ex)
            {
                logger.LogDebug(ex, "Letting go of the Assistant's conversation");
            }
        }
        if (this.Runner is { } runner)
        {
            runner.BusyChanged -= this.OnBusyChanged;
            runner.RunPreparing -= this.OnRunPreparing;
            runner.Cancel();
            runner.Dispose();
            this.Runner = null;
        }
        if (this.open is { } open)
        {
            this.open = null;
            attachments.Clear();
            await open.Session.DisposeAsync();
        }
    }

    /// <summary>
    /// A message that's one of the Screen's instant phrases, done at once; null when it's for the model. The Screen's tools
    /// are found as it's sent: taking them in the constructor would go round through the Deck's.
    /// </summary>
    Task<string?> InstantAsync(string said, CancellationToken ct)
        => services?.GetServices<IAiToolSource>().OfType<Notcho.Screen.ScreenTools>().FirstOrDefault() is { } screen
            ? screen.InstantAsync(said, ct)
            : Task.FromResult<string?>(null);

    /// <summary>
    /// A message is about to go: the files waiting go with it, as parts after its text. A retry sends the same message
    /// again, so the files it went with are put back on it if the runner sends it as text again.
    /// </summary>
    void OnRunPreparing(object? sender, AgentRunPreparingEventArgs e)
    {
        if (e.Input.Messages?.LastOrDefault() is not AGUIUserMessage { Content.IsText: true } user)
            return;
        guide?.Mark(AssistantGuide.Asked);
        this.ExpandCommand(user);
        var parts = attachments.Take(user.Id);
        if (parts.Count == 0 && attachments.SentWith(user.Id) is { } before)
            parts = before.Select(a => a.ToPart()).ToList();
        if (parts.Count == 0)
            return;
        guide?.Mark(AssistantGuide.GaveAFile);
        var text = user.Content.ToString();
        List<AGUIInputContent> content = text.Length > 0 ? [new AGUITextInputContent { Text = text }, .. parts] : [.. parts];
        user.Content = new AGUIContent(content);
    }

    /// <summary>
    /// A message sent as a slash and a saved prompt's name alone (Return pressed before one was picked) goes as the prompt:
    /// the model never sees the bare name. The clipboard is read only where reading it doesn't wait (the heads' clipboards
    /// answer at once); else its placeholder is left empty rather than holding the message up.
    /// </summary>
    void ExpandCommand(AGUIUserMessage user)
    {
        var prompt = AssistantPromptRules.Command(user.Content.ToString(), settings.AssistantPrompts);
        if (prompt == null)
            return;
        string? pasted = null;
        if (AssistantPromptRules.NeedsClipboard(prompt.Text))
        {
            try
            {
                var read = clipboard.GetTextAsync();
                pasted = read.IsCompletedSuccessfully ? read.Result : null;
            }
            catch (Exception ex)
            {
                logger.LogDebug(ex, "The clipboard couldn't be read for a saved prompt");
            }
        }
        user.Content = AssistantPromptRules.Expand(prompt.Text, new AssistantPromptValues(time.GetLocalNow(), pasted));
        Usage.Action("assistant.prompt", ("how", "sent"));
    }

    // A turn ended: the conversation may have its title now, for the list.
    void OnBusyChanged(object? sender, EventArgs e)
    {
        if (sender is AgentRunner { IsBusy: false })
            _ = this.RefreshListQuietlyAsync();
    }

    /// <summary>Reads the list again without rebuilding the tab while a conversation shows (the view would lose what's typed).</summary>
    async Task RefreshListQuietlyAsync()
    {
        try
        {
            this.Sessions = await manager.Query(new SessionQuery(Take: Listed));
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "The Assistant's conversations couldn't be read again");
        }
    }

    // ── searching the conversations ─────────────────────────────────────────────

    /// <summary>How long typing pauses before a search runs, so it isn't run for every letter.</summary>
    static readonly TimeSpan SearchAfter = TimeSpan.FromMilliseconds(300);

    /// <summary>How long the search box the tab builds next has to take the keyboard back after a search is shown.</summary>
    static readonly TimeSpan HandOverFor = TimeSpan.FromSeconds(2);

    CancellationTokenSource? searching;
    object? searchBox;
    Func<bool>? searchKeyboard;
    DateTimeOffset? handOverAt;

    /// <summary>What's typed in the search over the list, kept here as the tab (and its box) is built again with every result.</summary>
    public string SearchText { get; private set; } = "";

    /// <summary>The conversations the search found; null while there's nothing to search for, and the list shows.</summary>
    public IReadOnlyList<AssistantSearchHit>? Found { get; private set; }

    /// <summary>
    /// The search typed: run once typing pauses (<paramref name="now"/> at once, for Return or the popup), the tab built
    /// again to show what it found. Text without a word worth searching for puts the list back.
    /// </summary>
    public void Search(string text, bool now = false)
    {
        this.SearchText = text;
        // Cancelled, not disposed: the search it was for may still be finishing with its token.
        this.searching?.Cancel();
        this.searching = null;
        if (!AssistantSearch.IsQuery(text))
        {
            if (this.Found == null)
                return;
            this.Found = null;
            this.Show();
            return;
        }
        var cts = new CancellationTokenSource();
        this.searching = cts;
        _ = this.SearchAsync(text, now ? TimeSpan.Zero : SearchAfter, cts.Token);
    }

    /// <summary>The search put away: the list again.</summary>
    public void ClearSearch() => this.Search("");

    async Task SearchAsync(string text, TimeSpan after, CancellationToken ct)
    {
        try
        {
            if (after > TimeSpan.Zero)
                await Task.Delay(after, time, ct);
            var found = await AssistantSearch.FindAsync(store, text, ct: ct);
            ct.ThrowIfCancellationRequested();
            this.Found = found;
            this.Show();
        }
        catch (OperationCanceledException)
        {
            // Typed on: the next search has it.
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "The Assistant's conversations couldn't be searched");
        }
    }

    /// <summary>A search shown: the tab is built again, and its search box takes the keyboard back if this one had it.</summary>
    void Show()
    {
        if (this.searchKeyboard?.Invoke() == true)
            this.handOverAt = time.GetUtcNow();
        this.Raise();
    }

    /// <summary>A conversation the search found, opened; the search stays for the way back to the list.</summary>
    public Task OpenFoundAsync(string sessionId)
    {
        Usage.Action("assistant.search.open");
        return this.OpenAsync(sessionId);
    }

    /// <summary>The search box was clicked in, or took the keyboard handed it.</summary>
    public void StartSearchTyping(object box, Func<bool> hasKeyboard)
    {
        this.searchBox = box;
        this.searchKeyboard = hasKeyboard;
    }

    /// <summary>The search box lost the keyboard; only it stops the typing, not one the tab's rebuilding threw away.</summary>
    public void StopSearchTyping(object box)
    {
        if (this.searchBox != box)
            return;
        this.searchBox = null;
        this.searchKeyboard = null;
    }

    /// <summary>Whether the search box just made is to take the keyboard, as the one before it had it: once only.</summary>
    public bool SearchTakesOver()
    {
        if (this.handOverAt is not { } at || time.GetUtcNow() - at > HandOverFor)
            return false;
        this.handOverAt = null;
        return true;
    }

    void Raise() => dispatcher.Dispatch(() => this.Changed?.Invoke(this, EventArgs.Empty));

    public void Dispose()
    {
        this.searching?.Cancel();
        this.searching?.Dispose();
        this.Runner?.Dispose();
        this.gate.Dispose();
    }
}

/// <summary>The Assistant's Get started steps, by id (stored once done: never renamed).</summary>
public static class AssistantGuide
{
    /// <summary>A service is set up and answering (checked).</summary>
    public const string Service = "assistant.service";

    /// <summary>A message was sent.</summary>
    public const string Asked = "assistant.ask";

    /// <summary>A message went with files.</summary>
    public const string GaveAFile = "assistant.file";

    /// <summary>The Assistant heard a spoken question.</summary>
    public const string Talked = "assistant.voice";

    /// <summary>Screen is on, with the screen visible to it and apps' controls readable (checked).</summary>
    public const string Screen = "assistant.screen";

    /// <summary>Screen may use the mouse and keyboard on this computer, and the system lets it (checked).</summary>
    public const string ScreenDrive = "assistant.screen-drive";

    /// <summary>The Assistant marked something on the screen.</summary>
    public const string ScreenGuided = "assistant.screen-guide";

    /// <summary>A batch of steps on the screen finished.</summary>
    public const string ScreenActed = "assistant.screen-act";
}
