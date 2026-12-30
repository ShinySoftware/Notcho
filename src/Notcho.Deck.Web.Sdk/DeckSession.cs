using System.Text.Json;
using Microsoft.JSInterop;
using Notcho.Deck.Web.Services;

namespace Notcho.Deck.Web;

/// <summary>
/// The phone's connection to the computer, for every page: pairing, who the computer is and its stream of changes
/// followed for as long as the app is open (starting over after a drop, and at once when the phone wakes), which pages
/// the computer shows, and back to pairing when the phone is removed. The app draws the screens; pages read it through
/// <see cref="DeckPageContext"/>, and each talks to its own module (<see cref="DeckHubLink{T}"/>).
/// </summary>
public sealed class DeckSession(DeckClient client, IJSRuntime js) : IAsyncDisposable
{
    readonly CancellationTokenSource life = new();
    CancellationTokenSource? listening;
    CancellationTokenSource? waiting;
    DotNetObjectReference<DeckSession>? self;
    bool running;

    public DeckClient Client => client;

    /// <summary>What the computer calls itself; null until it's first reached, and again once the phone is removed.</summary>
    public string? ComputerName { get; private set; }

    public bool IsConnected { get; private set; }

    /// <summary>The computer couldn't be reached and hasn't been yet: the waiting screen says so.</summary>
    public bool IsUnreachable { get; private set; }

    /// <summary>The modules whose pages the computer shows; null when it hasn't said (no /api/pages), which means all.</summary>
    public IReadOnlyCollection<string>? ShownModules { get; private set; }

    /// <summary>Anything above changed: redraw.</summary>
    public event Action? Changed;

    /// <summary>The computer turned this phone away: it's unpaired now, and the app goes back to pairing.</summary>
    public event Action? Revoked;

    /// <summary>The phone woke or the tab came back: a page's own line (<see cref="DeckHubLink{T}"/>) tries again now.</summary>
    public event Action? Woke;

    /// <summary>Reads the saved pairing and starts watching for the phone waking. Once, before anything else.</summary>
    public async Task InitializeAsync()
    {
        this.self = DotNetObjectReference.Create(this);
        await js.InvokeVoidAsync("notchoDeck.watchVisibility", this.self);
        await client.LoadAsync();
    }

    /// <returns>Null when paired; otherwise why not, to show.</returns>
    public async Task<string?> PairAsync(string code)
    {
        var name = await js.InvokeAsync<string>("notchoDeck.deviceName");
        return await client.PairAsync(code, name);
    }

    /// <summary>Starts reaching the computer and following its changes, until the phone is removed or the app closes.</summary>
    public void Start()
    {
        this.running = true;
        _ = this.RunAsync();
    }

    /// <summary>
    /// Reaches the computer and listens for changes, for as long as the page is open: after a drop (the phone
    /// slept, Remote was turned off, the network changed) it waits a moment and does both again.
    /// </summary>
    async Task RunAsync()
    {
        var backoff = TimeSpan.FromSeconds(1);
        while (!this.life.IsCancellationRequested)
        {
            this.listening = CancellationTokenSource.CreateLinkedTokenSource(this.life.Token);
            try
            {
                var hello = await client.GetHelloAsync(this.listening.Token);
                this.ShownModules = await client.GetShownModulesAsync(this.listening.Token);
                this.ComputerName = hello.ComputerName;
                this.IsConnected = true;
                this.IsUnreachable = false;
                backoff = TimeSpan.FromSeconds(1);
                this.Changed?.Invoke();
                await client.ListenAsync(this.OnEventAsync, this.listening.Token);
            }
            catch (NotPairedException)
            {
                await this.BackToPairingAsync();
                return;
            }
            catch (Exception) when (!this.life.IsCancellationRequested)
            {
                this.IsUnreachable = this.ComputerName == null;
            }
            catch (Exception)
            {
                return;
            }

            this.IsConnected = false;
            this.Changed?.Invoke();
            if (!this.running)
                return;

            this.waiting = CancellationTokenSource.CreateLinkedTokenSource(this.life.Token);
            try
            {
                await Task.Delay(backoff, this.waiting.Token);
            }
            catch (OperationCanceledException)
            {
                // Woken early: the page came back into view.
            }
            backoff = TimeSpan.FromTicks(Math.Min(backoff.Ticks * 2, TimeSpan.FromSeconds(10).Ticks));
        }
    }

    /// <summary>The phone woke or the tab came back: whatever connection there was may be dead, so start over now.</summary>
    [JSInvokable]
    public void OnVisible()
    {
        this.listening?.Cancel();
        this.waiting?.Cancel();
        this.Woke?.Invoke();
    }

    /// <summary>
    /// A page's hub refused this app for speaking an older protocol than the computer's (the computer was updated while the
    /// page was open): loaded again, which brings the computer's own app. Once in a few minutes at most, so an app the
    /// reload can't fix doesn't go round forever; it shows offline instead.
    /// </summary>
    public async Task ReloadForNewerComputerAsync()
    {
        const string Key = "notcho.deck.reloadedForProtocol";
        try
        {
            var last = await js.InvokeAsync<string?>("sessionStorage.getItem", Key);
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var recently = long.TryParse(last, out var then) && now - then < 300;
            if (recently)
                return;
            await js.InvokeVoidAsync("sessionStorage.setItem", Key, now.ToString(System.Globalization.CultureInfo.InvariantCulture));
            await js.InvokeVoidAsync("location.reload");
        }
        catch (JSException)
        {
            // No storage (a private window that refuses it): not reloaded, so it can never loop.
        }
    }

    async Task OnEventAsync(string name, string data)
    {
        switch (name)
        {
            case DeckEvents.Revoked:
                await this.BackToPairingAsync();
                return;
            case DeckEvents.Pages when JsonSerializer.Deserialize(data, DeckJson.Default.PageStateArray) is { } pages:
                this.ShownModules = DeckClient.Shown(pages);
                break;
            default:
                // Hello, a heartbeat, or something a newer computer says that this app doesn't know.
                return;
        }
        this.Changed?.Invoke();
    }

    async Task BackToPairingAsync()
    {
        this.running = false;
        this.listening?.Cancel();
        await client.ForgetAsync();
        this.ComputerName = null;
        this.IsConnected = false;
        this.Revoked?.Invoke();
    }

    public async ValueTask DisposeAsync()
    {
        this.life.Cancel();
        this.self?.Dispose();
        await Task.CompletedTask;
    }
}
