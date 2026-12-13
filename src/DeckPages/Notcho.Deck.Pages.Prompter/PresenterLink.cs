using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using Notcho.Deck.Web;
using Shiny.UniversalHubs;

namespace Notcho.Deck.Pages.Prompter;

/// <summary>
/// The Prompter page's line to the presenter module's hub, held by the page while it shows (whichever mode is on), so the
/// page can turn to Slides mode when a show starts: the show, the open deck, the recents and the screen as the computer
/// last said, the slides' pictures, and the phone's upload. The hub line is a <see cref="DeckHubLink{T}"/>; slides.js
/// fetches the pictures and sends the uploads (plain HTTP beside the hub) and keeps the screen on during a show.
/// </summary>
public sealed class PresenterLink : IAsyncDisposable
{
    /// <summary>The page's own script for Slides mode, an ES module.</summary>
    const string Script = "./_content/Notcho.Deck.Pages.Prompter/slides.js";

    readonly IJSRuntime js;
    readonly DeckHubLink<IPresenterHub>? link;
    readonly Dictionary<string, string?> pictures = [];
    readonly HashSet<string> asked = [];
    DotNetObjectReference<PresenterLink>? self;
    IJSObjectReference? module;
    bool disposed;

    public PresenterLink(IJSRuntime js, IUniversalHubClient<IPresenterHub> client, DeckSession session, Uri baseAddress)
    {
        this.js = js;
        this.link = new DeckHubLink<IPresenterHub>(client, session, baseAddress, hub => hub.Join());
    }

    /// <summary>With no line or script at all: for the tests, which hand it what the computer said.</summary>
    public PresenterLink(IJSRuntime js) => this.js = js;

    /// <summary>Where the line stands: connecting, live, offline, unpaired, or gone (the module isn't shown any more).</summary>
    public string Status => this.link?.Status ?? DeckLinkStatus.Live;

    /// <summary>The running show, or null.</summary>
    public PresenterShowView? Show { get; private set; }

    /// <summary>When <see cref="Show"/> came, for running its timer on.</summary>
    public DateTimeOffset ShowAt { get; private set; }

    /// <summary>The deck open on the computer, or null.</summary>
    public PresenterDeckView? Loaded { get; private set; }

    /// <summary>Why the last deck wasn't opened or started (<see cref="PresenterReasons"/>).</summary>
    public string? Problem { get; private set; }

    public bool NotesOff { get; private set; }

    public IReadOnlyList<PresenterRecent> Recents { get; private set; } = [];

    public bool UploadsOn { get; private set; }

    public long MaxUpload { get; private set; }

    public PresenterScreenView? Screen { get; private set; }

    /// <summary>The phone's upload: none, sending, checking, opened or refused.</summary>
    public string UploadState { get; private set; } = "";

    /// <summary>How far it's got, 0 to 1, while sending.</summary>
    public double UploadProgress { get; private set; }

    /// <summary>Why it failed or was refused.</summary>
    public string? UploadReason { get; private set; }

    /// <summary>The tus id of the upload whose news is awaited.</summary>
    string? uploadId;

    /// <summary>
    /// The computer's news of uploads, by id: its first word (checking) can come on the hub before the upload's last
    /// answer says which id is this phone's.
    /// </summary>
    readonly Dictionary<string, PresenterUploadView> news = [];

    /// <summary>Anything above changed, or a picture came: the page draws again.</summary>
    public event Action? Changed;

    /// <summary>A show started (or was already running when the line came up): the page turns to Slides mode.</summary>
    public event Action? ShowStarted;

    /// <summary>The show ended: the page goes back to Script, unless Slides was picked.</summary>
    public event Action? ShowEnded;

    public async Task StartAsync()
    {
        this.self = DotNetObjectReference.Create(this);
        var module = await this.js.InvokeAsync<IJSObjectReference>("import", Script);
        if (this.disposed)
        {
            await module.DisposeAsync();
            return;
        }
        this.module = module;
        await module.InvokeVoidAsync("start", this.self);
        if (this.link is not { } link)
            return;
        link.Hub.StageChanged += this.OnStage;
        link.Hub.RecentsChanged += this.OnRecents;
        link.Hub.ScreenChanged += this.OnScreen;
        link.Hub.UploadChanged += this.OnUpload;
        link.StatusChanged += this.OnStatus;
        link.Start();
    }

    void OnStatus()
    {
        // Not live, no show to keep the screen on for.
        if (this.Status != DeckLinkStatus.Live)
            _ = this.CallAsync("showing", false);
        this.Changed?.Invoke();
    }

    /// <summary>The show, or that none runs; public for the tests, with no browser.</summary>
    public void OnStage(PresenterStage stage)
    {
        var wasShowing = this.Show != null;
        this.Show = stage.Show;
        this.ShowAt = DateTimeOffset.UtcNow;
        this.Loaded = stage.Show == null ? stage.Loaded : this.Loaded;
        this.Problem = stage.Show == null ? stage.Problem : this.Problem;
        this.NotesOff = stage.NotesOff;
        if (this.NotesOff)
        {
            // The computer took the pictures back: none are drawn from what was fetched, and the phone forgets them.
            this.pictures.Clear();
            this.asked.Clear();
            _ = this.CallAsync("clearPictures");
        }
        _ = this.CallAsync("showing", this.Show != null);
        this.Changed?.Invoke();
        if (!wasShowing && this.Show != null)
            this.ShowStarted?.Invoke();
        else if (wasShowing && this.Show == null)
            this.ShowEnded?.Invoke();
    }

    public void OnRecents(PresenterRecents recents)
    {
        this.Recents = recents.Items;
        this.UploadsOn = recents.Uploads;
        this.MaxUpload = recents.MaxUpload;
        this.Changed?.Invoke();
    }

    public void OnScreen(PresenterScreenView screen)
    {
        this.Screen = screen;
        this.Changed?.Invoke();
    }

    /// <summary>What became of one of this phone's uploads; kept by id, since it can beat the upload's last answer here.</summary>
    public void OnUpload(PresenterUploadView upload)
    {
        this.news[upload.Id] = upload;
        if (upload.Id == this.uploadId)
        {
            this.UploadState = upload.State;
            this.UploadReason = upload.Reason;
        }
        this.Changed?.Invoke();
    }

    async Task CallAsync(string function, params object?[] args)
    {
        try
        {
            if (this.module != null)
                await this.module.InvokeVoidAsync(function, args);
        }
        catch (JSDisconnectedException)
        {
            // The page is going away anyway.
        }
    }

    /// <summary>The show's timer now: from when it came, run on unless it's paused.</summary>
    public TimeSpan Elapsed(DateTimeOffset now)
    {
        if (this.Show is not { } show)
            return TimeSpan.Zero;
        var at = TimeSpan.FromMilliseconds(show.ElapsedMs);
        return show.Paused ? at : at + (now - this.ShowAt);
    }

    /// <summary>How long the slide on screen has been up now: from when the show came, run on unless it's paused.</summary>
    public TimeSpan SlideElapsed(DateTimeOffset now)
    {
        if (this.Show is not { } show)
            return TimeSpan.Zero;
        var at = TimeSpan.FromMilliseconds(show.SlideMs);
        return show.Paused ? at : at + (now - this.ShowAt);
    }

    public async Task SendAsync(PresenterAction action, int slide = 0, string? recent = null, bool on = false, string? display = null)
    {
        // Nothing to send to until the line is up.
        if (this.link is not { Status: DeckLinkStatus.Live } link)
            return;
        try
        {
            await link.Hub.Do(new PresenterCommand(action, slide, recent, on, display));
        }
        catch (Exception)
        {
            // The line dropped under it: the status says so.
        }
    }

    /// <summary>A picture's object URL if it's here; else null, and it's fetched (the page draws again when it comes).</summary>
    public string? Picture(string name)
    {
        if (this.NotesOff)
            return null;
        if (this.pictures.TryGetValue(name, out var url))
            return url;
        if (this.asked.Add(name))
            _ = this.FetchAsync(name);
        return null;
    }

    async Task FetchAsync(string name)
    {
        if (this.module == null)
        {
            this.asked.Remove(name);
            return;
        }
        string? url;
        try
        {
            url = await this.module.InvokeAsync<string?>("picture", name);
        }
        catch (JSException)
        {
            url = null;
        }
        catch (JSDisconnectedException)
        {
            return;
        }
        // Not there yet (a deck just opened): asked again on a later draw.
        if (url == null)
        {
            this.asked.Remove(name);
            return;
        }
        this.pictures[name] = url;
        this.Changed?.Invoke();
    }

    public async Task<double> TextSizeAsync() => this.module == null ? 34 : await this.module.InvokeAsync<double>("textSize");

    public async Task SetTextSizeAsync(double size)
    {
        if (this.module != null)
            await this.module.InvokeVoidAsync("setTextSize", size);
    }

    public async Task ScrollTopAsync(ElementReference element)
    {
        if (this.module != null)
            await this.module.InvokeVoidAsync("scrollTop", element);
    }

    /// <summary>Uploads the file the input holds; false when there's none.</summary>
    public async Task<bool> UploadAsync(ElementReference input)
    {
        if (this.module == null)
            return false;
        this.UploadState = "sending";
        this.UploadProgress = 0;
        this.UploadReason = null;
        this.uploadId = null;
        var started = await this.module.InvokeAsync<bool>("upload", input, this.MaxUpload);
        if (!started)
            this.UploadState = "";
        this.Changed?.Invoke();
        return started;
    }

    public async Task CancelUploadAsync()
    {
        this.UploadState = "";
        this.Changed?.Invoke();
        if (this.module != null)
            await this.module.InvokeVoidAsync("cancelUpload");
    }

    /// <summary>A refusal the phone made itself, before sending anything (not a deck, too big).</summary>
    public void RefuseUpload(string reason)
    {
        this.UploadState = PresenterUploadStates.Refused;
        this.UploadReason = reason;
        this.Changed?.Invoke();
    }

    [JSInvokable]
    public void OnUploadProgress(double sent, double total)
    {
        this.UploadProgress = total > 0 ? sent / total : 0;
        this.Changed?.Invoke();
    }

    /// <summary>Every byte is in: the computer's news of it (checking, opened, refused) comes on the hub by this id.</summary>
    [JSInvokable]
    public void OnUploadSent(string id)
    {
        this.uploadId = id;
        this.UploadState = PresenterUploadStates.Checking;
        // The news may have beaten the last answer here.
        if (this.news.TryGetValue(id, out var known))
        {
            this.UploadState = known.State;
            this.UploadReason = known.Reason;
        }
        this.UploadProgress = 1;
        this.Changed?.Invoke();
    }

    [JSInvokable]
    public void OnUploadFailed(string reason)
    {
        this.UploadState = "failed";
        this.UploadReason = reason;
        this.Changed?.Invoke();
    }

    public async ValueTask DisposeAsync()
    {
        this.disposed = true;
        if (this.link is { } link)
        {
            link.Hub.StageChanged -= this.OnStage;
            link.Hub.RecentsChanged -= this.OnRecents;
            link.Hub.ScreenChanged -= this.OnScreen;
            link.Hub.UploadChanged -= this.OnUpload;
            link.StatusChanged -= this.OnStatus;
            await link.DisposeAsync();
        }
        try
        {
            if (this.module != null)
            {
                await this.module.InvokeVoidAsync("stop");
                await this.module.DisposeAsync();
            }
        }
        catch (JSDisconnectedException)
        {
            // The page is going away anyway.
        }
        this.self?.Dispose();
    }
}
