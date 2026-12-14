using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Notcho.Deck.Modules;
using Shiny.Net.HttpServer;
using Shiny.Net.HttpServer.WebSockets;
using Shiny.UniversalHubs;
using Shiny.UniversalHubs.Protocol;

namespace Notcho.Deck.Server;

// The hub modules (IDeckHubModule): each module's hub, Shiny.UniversalHubs over HTTP only, mounted on this server at the
// module's own route. The hubs never get a server, route or mDNS advertisement of their own (ExternalServer): this server
// checks the Origin and hands the upgrade over, and the hub handshake brings the token (a browser can't put it in a
// WebSocket's headers), checked here too, in ValidateClient, before the hub hears of the phone. The device it names is the
// connection's user, so revoking a phone and hiding a page close its connections the same way the sockets' are. Each hub is
// also served without WebSockets (Server-Sent Events down, POSTs up, at the module's route + /sse), for a phone whose
// browser won't open the WebSocket: iOS, with the Deck's certificate accepted for the page but not trusted, refuses a
// WebSocket to it outright. The phone's hub client falls back to it on its own.
public sealed partial class DeckServer
{
    /// <summary>The hub server, while it runs: built when this server starts with hub modules, gone when it stops.</summary>
    ServiceProvider? hubServices;
    HttpHostTransport? hubTransport;
    HttpSseHostTransport? hubEvents;
    IReadOnlyList<IDeckHubModule> hubModules = [];

    /// <summary>The phones on the hub modules now, every connection counted.</summary>
    public int HubConnections => this.hubServices is { } hubs ? this.hubModules.Sum(m => m.Hub.Clients(hubs).Count) : 0;

    /// <summary>
    /// A container of its own for the hubs, with what each module's hub needs: the modules come and go with the server
    /// (the running chips'), so the hubs are built with it. The hub host starts nothing of its own: the requests are ours.
    /// </summary>
    async Task StartHubsAsync()
    {
        var hubModules = this.modules.Values.OfType<IDeckHubModule>().ToList();
        if (hubModules.Count == 0)
            return;

        DeckHubs.RegisterContracts();
        var services = new ServiceCollection();
        services.AddSingleton<ILoggerFactory>(new OneLoggerFactory(this.logger));
        services.AddSingleton(typeof(ILogger<>), typeof(Logger<>));
        services.AddUniversalServer(server =>
        {
            server
                .Configure(o =>
                {
                    o.LocalName = this.options.ComputerName;
                    // The phone, by its token: ValidateClient has already turned away a token that isn't a paired phone's.
                    o.GetUserId = c => this.HubDevice(c.Client.Properties)?.Id;
                })
                .Http(o => o.ExternalServer = true);
            foreach (var module in hubModules)
                module.Hub.Add(services, server, module.Id, hub => hub.ValidateClient(info => this.ValidateHub(module.Id, info)).UseHttp(serverSentEvents: true));
        });

        var provider = services.BuildServiceProvider();
        try
        {
            await provider.GetRequiredService<IUniversalHubHost>().Start();
        }
        catch (Exception ex)
        {
            this.logger.LogError(ex, "The deck's hubs couldn't start");
            await provider.DisposeAsync();
            return;
        }
        foreach (var module in hubModules)
            module.Hub.Watch(provider, (_, client) => this.OnHubConnected(module, client), (_, _) => this.Changed?.Invoke(this, EventArgs.Empty));

        this.hubModules = hubModules;
        this.hubTransport = provider.GetRequiredService<HttpHostTransport>();
        this.hubEvents = provider.GetRequiredService<HttpSseHostTransport>();
        this.hubServices = provider;
    }

    /// <summary>Every phone told the server is going (they try again, as after a drop), then the hubs let go of.</summary>
    async Task StopHubsAsync()
    {
        var provider = this.hubServices;
        this.hubServices = null;
        this.hubTransport = null;
        this.hubEvents = null;
        this.hubModules = [];
        if (provider == null)
            return;
        try
        {
            await provider.GetRequiredService<IUniversalHubHost>().Stop();
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "The deck's hubs didn't stop cleanly");
        }
        await provider.DisposeAsync();
    }

    /// <summary>
    /// A phone's upgrade for a hub module: a WebSocket from a page this computer served, handed to the hub. The token comes
    /// in the hub's handshake, checked in <see cref="ValidateHub"/>; the request lasts as long as the socket.
    /// </summary>
    async Task HubSocketAsync(HttpContext ctx, IDeckHubModule module)
    {
        if (!ctx.Request.IsWebSocketRequest())
        {
            await SendError(ctx, 400, "This is a WebSocket.");
            return;
        }
        if (!InputOrigin.IsSameOrigin(ctx.Request.Headers.GetFirst("Origin"), ctx.Request.Host))
        {
            await SendError(ctx, 403, L.OnlyDeckPage);
            return;
        }
        if (this.hubTransport is not { } hubs)
        {
            await SendError(ctx, 404, L.NothingHere);
            return;
        }
        await hubs.AcceptAsync(ctx, module.Id, null, ctx.RequestAborted);
    }

    /// <summary>
    /// A hub module without WebSockets: <c>GET …/sse</c> opens the phone's line (its event stream, which carries the hub's
    /// handshake, and so the token, checked in <see cref="ValidateHub"/> as on the socket), and <c>POST</c> or <c>DELETE
    /// …/sse/{line}</c> is the phone sending on it or hanging up. A browser sends the page's Origin on a POST and a DELETE,
    /// and a cross-site page could only ever reach a line by guessing its id; a GET from the page may come without one, but
    /// one that names another site is refused.
    /// </summary>
    async Task HubEventsAsync(HttpContext ctx, string moduleId, string tail)
    {
        if (!this.modules.TryGetValue(moduleId, out var found) || found is not IDeckHubModule || this.hubEvents is not { } events)
        {
            await SendError(ctx, 404, L.NothingHere);
            return;
        }
        var get = String.Equals(ctx.Request.Method, "GET", StringComparison.OrdinalIgnoreCase);
        var origin = ctx.Request.Headers.GetFirst("Origin");
        if ((origin != null || !get) && !InputOrigin.IsSameOrigin(origin, ctx.Request.Host))
        {
            await SendError(ctx, 403, L.OnlyDeckPage);
            return;
        }

        if (tail == DeckRoutes.SseSegment)
        {
            if (get)
                await events.OpenAsync(ctx, moduleId, null, ctx.RequestAborted);
            else
                await SendError(ctx, 405, "Open with GET.");
            return;
        }

        var line = tail[(DeckRoutes.SseSegment.Length + 1)..];
        if (String.Equals(ctx.Request.Method, "POST", StringComparison.OrdinalIgnoreCase))
            await events.PostAsync(ctx, moduleId, line);
        else if (String.Equals(ctx.Request.Method, "DELETE", StringComparison.OrdinalIgnoreCase))
            await events.HangUpAsync(ctx, moduleId, line);
        else
            await SendError(ctx, 405, "Send with POST.");
    }

    /// <summary>
    /// Whether a phone may join a hub module (and keep its name, on a rename): a paired phone's token, on a page that's
    /// shown. The reasons say which, so the phone knows whether trying again can help.
    /// </summary>
    string? ValidateHub(string moduleId, HandshakeInfo info)
    {
        if (this.HubDevice(info.Properties) is not { } device)
            return DeckHubs.Unpaired;
        if (!this.IsShown(moduleId))
            return DeckHubs.Gone;
        return this.modules.TryGetValue(moduleId, out var module) && !this.Allowed(module, device.Id) ? DeckHubs.Denied : null;
    }

    DeckDevice? HubDevice(IReadOnlyDictionary<string, string>? properties)
        => properties != null && properties.TryGetValue(DeckHubs.Token, out var token) ? this.AuthenticateToken(token) : null;

    /// <summary>
    /// A phone is in. Revoked, or its page hidden, between its handshake being checked and it being counted: closed as if it
    /// had been there already (after the handshake's own answer, so off this thread).
    /// </summary>
    void OnHubConnected(IDeckHubModule module, HubConnectedClient client)
    {
        var reason = client.UserId is not { } deviceId || !this.IsPaired(deviceId) ? DeckHubs.Unpaired
            : !this.IsShown(module.Id) ? DeckHubs.Gone
            : !this.Allowed(module, deviceId) ? DeckHubs.Denied
            : null;
        if (reason != null)
            this.DisconnectHubs(module, c => c.Id == client.Id, reason);
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Closes a hub module's connections that <paramref name="which"/> picks, in the background.</summary>
    void DisconnectHubs(IDeckHubModule module, Func<HubConnectedClient, bool> which, string reason)
    {
        if (this.hubServices is not { } hubs)
            return;
        _ = Task.Run(async () =>
        {
            try
            {
                await module.Hub.DisconnectAsync(hubs, which, reason);
            }
            catch (Exception ex)
            {
                this.logger.LogWarning(ex, "Couldn't close phones' {Module} hub connections", module.Id);
            }
        });
    }

    /// <summary>Every hub connection of a phone that's no longer paired, closed with <see cref="DeckHubs.Unpaired"/>.</summary>
    void RevokeHubs(string deviceId)
    {
        foreach (var module in this.hubModules)
            this.DisconnectHubs(module, c => c.UserId == deviceId, DeckHubs.Unpaired);
    }

    /// <summary>Every connection to the hub modules now hidden, closed with <see cref="DeckHubs.Gone"/>.</summary>
    void HideHubs(IReadOnlyCollection<string> hidden)
    {
        foreach (var module in this.hubModules.Where(m => hidden.Contains(m.Id)))
            this.DisconnectHubs(module, _ => true, DeckHubs.Gone);
    }

    /// <summary>The hubs' logging, into the deck's own logger.</summary>
    sealed class OneLoggerFactory(ILogger logger) : ILoggerFactory
    {
        public ILogger CreateLogger(string categoryName) => logger;

        public void AddProvider(ILoggerProvider provider)
        {
        }

        public void Dispose()
        {
        }
    }
}
