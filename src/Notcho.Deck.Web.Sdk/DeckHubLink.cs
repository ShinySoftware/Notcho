using Shiny.UniversalHubs;

namespace Notcho.Deck.Web;

/// <summary>Where a page's line to its module stands, as the pages draw it.</summary>
public static class DeckLinkStatus
{
    public const string Connecting = "connecting";
    public const string Live = "live";
    /// <summary>Dropped, or the computer can't be reached: trying again.</summary>
    public const string Offline = "offline";
    /// <summary>The computer turned the phone's token away: not tried again (the session goes back to pairing).</summary>
    public const string Unpaired = "unpaired";
    /// <summary>The module is hidden from phones, or its chip went: tried again only when the phone wakes.</summary>
    public const string Gone = "gone";
    /// <summary>
    /// This phone isn't allowed the page (its grant is off in Settings ▸ Paired Devices on the computer): tried again
    /// after a while, as it may be allowed meanwhile.
    /// </summary>
    public const string Denied = "denied";
}

/// <summary>
/// A page's line to a hub module (Shiny.UniversalHubs over HTTP, at the module's route on the computer the page came
/// from): connects with the phone's token in the handshake (a browser can't put it in a WebSocket's headers), joins, and
/// says where it stands. A short drop resumes on its own (the hub replays what was missed, and the page joins again for the
/// newest state, which isn't kept while it's away); a longer one is tried again,
/// waiting longer each time and at once when the phone wakes. Being turned away stops it: unpaired for good, gone until
/// the phone next wakes. One line per client at a time.
/// </summary>
/// <param name="join">Called on each fresh connection, before it counts as live: the page's <c>Join</c>.</param>
public sealed class DeckHubLink<T>(IUniversalHubClient<T> client, DeckSession session, Uri baseAddress, Func<T, Task> join) : IAsyncDisposable where T : class
{
    static readonly TimeSpan FirstWait = TimeSpan.FromSeconds(1);
    static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(15);

    readonly CancellationTokenSource life = new();
    TaskCompletionSource<HubDisconnect>? ended;
    CancellationTokenSource? waiting;
    bool started;
    /// <summary>The connection now has joined: only then does a resume count as live again.</summary>
    bool joined;
    /// <summary>The joined connection dropped and is coming back: it joins again once it has.</summary>
    bool resuming;

    public string Status { get; private set; } = DeckLinkStatus.Connecting;

    /// <summary>The hub, to call and to hear (subscribe to its events before <see cref="Start"/>).</summary>
    public T Hub => client.Hub;

    /// <summary><see cref="Status"/> changed.</summary>
    public event Action? StatusChanged;

    public void Start()
    {
        if (this.started)
            return;
        this.started = true;
        client.StatusChanged += this.OnClientStatus;
        client.Disconnected += this.OnDisconnected;
        session.Woke += this.OnWoke;
        _ = this.RunAsync();
    }

    async Task RunAsync()
    {
        var wait = FirstWait;
        while (!this.life.IsCancellationRequested)
        {
            var reason = await this.ConnectOnceAsync();
            if (this.life.IsCancellationRequested)
                return;
            if (reason == DeckLinkStatus.Live)
            {
                // It was up: the next drop starts waiting from the first step again.
                wait = FirstWait;
                reason = await this.UntilEndedAsync();
            }
            if (this.life.IsCancellationRequested)
                return;
            this.SetStatus(reason);
            if (reason == DeckLinkStatus.Unpaired)
                return;
            // Gone waits for the phone to wake; anything else tries again after a while, or sooner if it wakes.
            await this.WaitAsync(reason == DeckLinkStatus.Gone ? Timeout.InfiniteTimeSpan : wait);
            wait = TimeSpan.FromTicks(Math.Min(wait.Ticks * 2, LongestWait.Ticks));
        }
    }

    /// <summary>Connects and joins: <see cref="DeckLinkStatus.Live"/>, or why not.</summary>
    async Task<string> ConnectOnceAsync()
    {
        if (session.Client.Token is not { } token)
            return DeckLinkStatus.Unpaired;
        this.SetStatus(DeckLinkStatus.Connecting);
        this.joined = false;
        try
        {
            // A line left over from the page shown before (its disconnect not finished yet) would refuse the connect.
            if (client.Status != HubClientStatus.Disconnected)
                await client.Disconnect();
            this.resuming = false;
            this.ended = new TaskCompletionSource<HubDisconnect>(TaskCreationOptions.RunContinuationsAsynchronously);
            var options = new HubConnectOptions("Notcho Deck", Properties: new() { [DeckHubs.Token] = token });
            await client.Connect(HttpHubHost.FromUrl(baseAddress, DeckHubs.BasePath), options, this.life.Token);
            await join(client.Hub);
            this.joined = true;
            this.SetStatus(DeckLinkStatus.Live);
            return DeckLinkStatus.Live;
        }
        catch (Exception ex) when (!this.life.IsCancellationRequested)
        {
            await DisconnectQuietly();
            return Why(ex.Message);
        }
        catch (Exception)
        {
            return DeckLinkStatus.Offline;
        }

        async Task DisconnectQuietly()
        {
            try
            {
                await client.Disconnect();
            }
            catch (Exception)
            {
                // Not connected after all.
            }
        }
    }

    /// <summary>Until the connection ends for good (a resume that worked isn't an end): why it did.</summary>
    async Task<string> UntilEndedAsync()
    {
        if (this.ended is not { } ended)
            return DeckLinkStatus.Offline;
        try
        {
            var disconnect = await ended.Task.WaitAsync(this.life.Token);
            return Why(disconnect.Message);
        }
        catch (OperationCanceledException)
        {
            return DeckLinkStatus.Offline;
        }
    }

    /// <summary>
    /// The computer's reason, refusing or disconnecting: unpaired, gone, denied, or (anything else) just offline. A refusal
    /// for an older protocol than the computer's has the page loaded again (<see cref="DeckSession.ReloadForNewerComputerAsync"/>).
    /// </summary>
    string Why(string? message)
    {
        if (message == null)
            return DeckLinkStatus.Offline;
        if (message.Contains("protocol version", StringComparison.OrdinalIgnoreCase))
        {
            _ = session.ReloadForNewerComputerAsync();
            return DeckLinkStatus.Offline;
        }
        if (message.EndsWith(DeckHubs.Unpaired, StringComparison.Ordinal))
            return DeckLinkStatus.Unpaired;
        if (message.EndsWith(DeckHubs.Denied, StringComparison.Ordinal))
            return DeckLinkStatus.Denied;
        return message.EndsWith(DeckHubs.Gone, StringComparison.Ordinal) ? DeckLinkStatus.Gone : DeckLinkStatus.Offline;
    }

    async Task WaitAsync(TimeSpan wait)
    {
        this.waiting = CancellationTokenSource.CreateLinkedTokenSource(this.life.Token);
        try
        {
            await Task.Delay(wait, this.waiting.Token);
        }
        catch (OperationCanceledException)
        {
            // Woken early, or the page went.
        }
    }

    /// <summary>Resuming after a short drop: connecting again, as far as the page is concerned.</summary>
    void OnClientStatus(object? sender, HubStatusChangedEventArgs e)
    {
        if (!this.joined)
            return;
        if (client.Status == HubClientStatus.Reconnecting)
        {
            this.resuming = true;
            this.SetStatus(DeckLinkStatus.Connecting);
        }
        else if (client.Status == HubClientStatus.Connected && this.resuming)
        {
            this.resuming = false;
            _ = this.RejoinAsync();
        }
    }

    /// <summary>
    /// Back on the same connection after a drop: the pushes it missed are replayed, but not the ones that carry only the
    /// newest state (<c>HubDelivery.Latest</c>), which aren't kept for a phone that's away. Joining again has the module
    /// send where everything stands now, so nothing shown is left from before the drop. Live once it has.
    /// </summary>
    async Task RejoinAsync()
    {
        try
        {
            await join(client.Hub);
            this.SetStatus(DeckLinkStatus.Live);
        }
        catch (Exception) when (!this.life.IsCancellationRequested)
        {
            // Dropped again under it: the status follows the client, and the next resume (or connection) joins again.
        }
        catch (Exception)
        {
            // The page is going.
        }
    }

    void OnDisconnected(object? sender, HubDisconnect disconnect) => this.ended?.TrySetResult(disconnect);

    void OnWoke() => this.waiting?.Cancel();

    void SetStatus(string status)
    {
        if (status == this.Status)
            return;
        this.Status = status;
        this.StatusChanged?.Invoke();
    }

    public async ValueTask DisposeAsync()
    {
        this.life.Cancel();
        if (!this.started)
            return;
        client.StatusChanged -= this.OnClientStatus;
        client.Disconnected -= this.OnDisconnected;
        session.Woke -= this.OnWoke;
        try
        {
            await client.Disconnect();
        }
        catch (Exception)
        {
            // Already gone.
        }
    }
}
