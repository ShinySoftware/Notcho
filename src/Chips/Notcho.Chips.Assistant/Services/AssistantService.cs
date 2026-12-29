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
    IAiAttachmentStore attachmentStore,
    AssistantAttachments attachments,
    AssistantSettings settings,
    IDispatcher dispatcher,
    ILogger<AssistantService> logger,
    GuideMarks? guide = null) : IDisposable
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

    /// <summary>A message is being typed in the open conversation: the notch stays open meanwhile (see AssistantNotch).</summary>
    public bool IsTyping { get; private set; }

    /// <summary>Whether the open conversation's box has the keyboard.</summary>
    public void SetTyping(bool typing) => this.IsTyping = typing;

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
                this.open = new AssistantAgentSession(session, attachmentStore);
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
        string? clipboard = null;
        if (AssistantPromptRules.NeedsClipboard(prompt.Text))
        {
            try
            {
                var read = Clipboard.Default.GetTextAsync();
                clipboard = read.IsCompletedSuccessfully ? read.Result : null;
            }
            catch (Exception ex)
            {
                logger.LogDebug(ex, "The clipboard couldn't be read for a saved prompt");
            }
        }
        user.Content = AssistantPromptRules.Expand(prompt.Text, new AssistantPromptValues(DateTimeOffset.Now, clipboard));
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

    void Raise() => dispatcher.Dispatch(() => this.Changed?.Invoke(this, EventArgs.Empty));

    public void Dispose()
    {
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
}
