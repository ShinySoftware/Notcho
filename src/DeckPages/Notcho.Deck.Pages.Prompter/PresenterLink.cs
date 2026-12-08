using System.Text.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace Notcho.Deck.Pages.Prompter;

/// <summary>
/// The Prompter page's line to the presenter module, held by the page while it shows (whichever mode is on), so the page
/// can turn to Slides mode when a show starts: the show, the open deck, the recents and the screen as the computer last
/// said, the slides' pictures, and the phone's upload. slides.js owns the socket; this parses its frames.
/// </summary>
public sealed class PresenterLink : IAsyncDisposable
{
    /// <summary>The page's own script for Slides mode, an ES module.</summary>
    const string Script = "./_content/Notcho.Deck.Pages.Prompter/slides.js";

    readonly IJSRuntime js;
    readonly Dictionary<string, string?> pictures = [];
    readonly HashSet<string> asked = [];
    DotNetObjectReference<PresenterLink>? self;
    IJSObjectReference? module;
    bool disposed;

    public PresenterLink(IJSRuntime js) => this.js = js;

    /// <summary>Where the socket stands: connecting, live, offline, unpaired, or gone (the module isn't shown any more).</summary>
    public string Status { get; private set; } = "connecting";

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
    /// The computer's news of uploads, by id: its first word (checking) can come on the socket before the upload's last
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
    }

    [JSInvokable]
    public void OnStatus(string status)
    {
        if (status == this.Status)
            return;
        this.Status = status;
        this.Changed?.Invoke();
    }

    [JSInvokable]
    public void OnFrame(string json)
    {
        PresenterFrame? frame;
        try
        {
            frame = JsonSerializer.Deserialize(json, PresenterJson.Default.PresenterFrame);
        }
        catch (JsonException)
        {
            return;
        }
        if (frame != null)
            this.Apply(frame);
    }

    /// <summary>A frame from the computer, into the state the page draws; public for the tests, with no browser.</summary>
    public void Apply(PresenterFrame frame)
    {
        var wasShowing = this.Show != null;
        switch (frame.T)
        {
            case PresenterMessages.Show when frame.Show != null:
                this.Show = frame.Show;
                this.ShowAt = DateTimeOffset.UtcNow;
                this.NotesOff = frame.NotesOff;
                break;
            case PresenterMessages.Idle:
                this.Show = null;
                this.Loaded = frame.Loaded;
                this.Problem = frame.Problem;
                this.NotesOff = frame.NotesOff;
                break;
            case PresenterMessages.Recents:
                this.Recents = frame.Items ?? [];
                this.UploadsOn = frame.Uploads;
                this.MaxUpload = frame.MaxUpload;
                break;
            case PresenterMessages.Screen when frame.Screen != null:
                this.Screen = frame.Screen;
                break;
            case PresenterMessages.Upload when frame.Upload is { } upload:
                this.news[upload.Id] = upload;
                if (upload.Id == this.uploadId)
                {
                    this.UploadState = upload.State;
                    this.UploadReason = upload.Reason;
                }
                break;
        }
        if (this.NotesOff)
        {
            // The computer took the pictures back: none are drawn from what was fetched.
            this.pictures.Clear();
            this.asked.Clear();
        }
        this.Changed?.Invoke();
        if (!wasShowing && this.Show != null)
            this.ShowStarted?.Invoke();
        else if (wasShowing && this.Show == null)
            this.ShowEnded?.Invoke();
    }

    /// <summary>The show's timer now: from when it came, run on unless it's paused.</summary>
    public TimeSpan Elapsed(DateTimeOffset now)
    {
        if (this.Show is not { } show)
            return TimeSpan.Zero;
        var at = TimeSpan.FromMilliseconds(show.ElapsedMs);
        return show.Paused ? at : at + (now - this.ShowAt);
    }

    public Task SendAsync(string command, int? slide = null, string? recent = null, bool? on = null, string? display = null)
        => this.SendAsync(new PresenterDo(PresenterMessages.Do, command, slide, recent, on, display));

    async Task SendAsync(PresenterDo frame)
    {
        if (this.module != null)
            await this.module.InvokeAsync<bool>("send", JsonSerializer.Serialize(frame, PresenterJson.Default.PresenterDo));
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

    /// <summary>Every byte is in: the computer's news of it (checking, opened, refused) comes on the socket by this id.</summary>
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
