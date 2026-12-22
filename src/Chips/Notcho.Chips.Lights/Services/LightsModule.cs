using System.Collections.Concurrent;
using System.Threading.Channels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Notcho.Deck;
using Notcho.Deck.Modules;
using Notcho.Lighting;
using Notcho.Lighting.Elgato;
using Notcho.Lighting.Govee;
using Notcho.Lighting.Hue;
using Notcho.Lighting.Litra;
using Shiny.UniversalHubs;

namespace Notcho.Services;

/// <summary>
/// The lights as the Lights page on a phone needs them: <see cref="LightsService"/>, or the tests' fake. Its members may be
/// read on any thread.
/// </summary>
interface ILightsSource
{
    IReadOnlyList<Light> Lights { get; }

    IReadOnlyList<LightScene> Scenes { get; }

    /// <summary>There are lights, or something to find them by: only then is the page offered.</summary>
    bool HasSetup { get; }

    LightState? StateOf(Light light);

    Task SetAsync(string? target, LightCommand command);

    Task RecallSceneAsync(string scene);

    /// <summary>Reads the lights now (and the scenes, when asked), raising <see cref="Changed"/> if anything moved.</summary>
    Task ReadAsync(bool scenes);

    /// <summary>Lights were found or gone, or one changed.</summary>
    event EventHandler? Changed;
}

/// <summary>
/// The Lights page on the server: a hub (<see cref="ILightsHub"/>, at <c>/api/p/lights</c>) for a paired phone showing every
/// light, by room, and setting each one, a room or all of them. Each phone gets the whole view on joining and whenever it
/// changes; a burst of changes (a dragged slider's) is read once, <see cref="Settle"/> after it starts, and sent only when
/// what a phone shows moved. While a phone is on the page the lights are read every <see cref="PollEvery"/>, so a change
/// made in the light's own app shows. A phone's commands go through <see cref="LightsSender"/>: one at a time per target,
/// the latest waiting. Offered once there are lights to show; behind the <c>lights</c> grant (<see cref="LightsGrant"/>).
/// </summary>
public sealed class LightsModule : IDeckHubModule
{
    /// <summary>How long a burst of changes is let run before the view is built again.</summary>
    public static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(150);

    /// <summary>How often the lights are read while a phone is on the page: the Hue app or a switch may change them.</summary>
    public static readonly TimeSpan PollEvery = TimeSpan.FromSeconds(10);

    readonly ILightsSource source;
    readonly string pageName;
    readonly TimeProvider time;
    readonly ILogger logger;
    readonly LightsSender sender;
    readonly ConcurrentDictionary<string, Connection> connections = new();
    readonly Lock gate = new();
    LightsView? lastSent;
    ITimer? refresh;
    ITimer? poll;
    bool shown;

    public LightsModule(LightsService lights, LightsModuleLocalized l, TimeProvider time, ILogger<LightsModule> logger) : this(lights, l.Lights, time, logger)
    {
    }

    /// <summary>Over any <see cref="ILightsSource"/>: the tests' fake, with their clock.</summary>
    internal LightsModule(ILightsSource source, string pageName, TimeProvider time, ILogger logger)
    {
        this.source = source;
        this.pageName = pageName;
        this.time = time;
        this.logger = logger;
        this.sender = new LightsSender(source.SetAsync, logger);
        this.shown = source.HasSetup;
        source.Changed += this.OnLightsChanged;
        // The hub reaches this module through the hub server's DI.
        this.Hub = DeckHub.For<LightsHub>(services => services.AddSingleton(this));
    }

    public string Id => LightsRoutes.Module;

    public DeckPageInfo Info => new(this.pageName, "lightbulb.fill");

    /// <summary>Once there are lights, or something to find them by (a paired bridge, addresses typed in).</summary>
    public bool IsShown => this.source.HasSetup;

    /// <summary>Whether a phone may use the page: the grant Settings ▸ Paired Devices gives phone by phone.</summary>
    public string? Grant => LightsGrant.GrantId;

    /// <summary><see cref="IsShown"/> changed: the first lights were set up, or the last ones forgotten.</summary>
    public event EventHandler? Changed;

    public DeckHub Hub { get; }

    /// <summary>The phones joined now.</summary>
    public int Listeners => this.connections.Count;

    /// <summary>A phone joined: it gets the whole view now, then every change. Joining again starts it over.</summary>
    internal void Join(ILightsListener listener)
    {
        var connection = new Connection(listener);
        if (this.connections.TryRemove(listener.Id, out var before))
            before.Close();
        this.connections[listener.Id] = connection;
        var view = this.Read();
        lock (this.gate)
        {
            this.lastSent = view;
            // The first phone: the lights are read every so often from now until the last one leaves.
            this.poll ??= this.time.CreateTimer(_ => _ = this.ReadAsync(false), null, PollEvery, PollEvery);
        }
        connection.Post(view);
        connection.Start();
        // What they're doing now, and the scenes, rather than as of the last 30 seconds' read.
        _ = this.ReadAsync(true);
    }

    /// <summary>A phone's connection ended (it went, was revoked, its page was hidden, or the server stopped).</summary>
    internal void Leave(string id)
    {
        if (this.connections.TryRemove(id, out var connection))
            connection.Close();
        lock (this.gate)
        {
            if (!this.connections.IsEmpty)
                return;
            this.poll?.Dispose();
            this.poll = null;
            this.refresh?.Dispose();
            this.refresh = null;
            this.lastSent = null;
        }
    }

    /// <summary>
    /// A phone's command, as it came: checked here, and run only on a target that names lights there are (or a scene
    /// there is), so a phone can't make one up. What it did comes back as the next view.
    /// </summary>
    internal void Do(LightsCommand command)
    {
        if (command.Checked() is not { } checkedCommand)
            return;
        if (checkedCommand.Action == LightsAction.Scene)
        {
            if (this.source.Scenes.Any(s => s.Key == checkedCommand.Target))
                _ = this.RecallAsync(checkedCommand.Target);
            return;
        }
        var lights = LightsService.Resolve(this.source.Lights, checkedCommand.Target);
        if (lights.Count == 0 || CommandFor(checkedCommand, lights) is not { } lightCommand)
            return;
        this.sender.Post(checkedCommand.Target, lightCommand);
    }

    /// <summary>
    /// A phone's command as a light command: on or off, a brightness (turning on), a colour (turning on), or a white kept
    /// to what the target's lights take (each light then kept to its own). Null for a colour that isn't one.
    /// </summary>
    internal static LightCommand? CommandFor(LightsCommand command, IReadOnlyList<Light> lights)
    {
        switch (command.Action)
        {
            case LightsAction.Power:
                return new LightCommand { On = command.On };
            case LightsAction.Brightness:
                return LightCommand.Dim(Math.Clamp(command.Brightness, LightsCommand.MinimumBrightness, 1));
            case LightsAction.Colour when RgbColor.TryFromHex(command.Colour, out var colour):
                return new LightCommand { On = true, Color = colour };
            case LightsAction.White:
                var (minimum, maximum) = LightRange.Kelvin(lights);
                return new LightCommand { On = true, ColorTemperatureKelvin = Math.Clamp(command.Kelvin, minimum, maximum) };
            default:
                return null;
        }
    }

    async Task RecallAsync(string scene)
    {
        try
        {
            await this.source.RecallSceneAsync(scene).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            this.logger.LogInformation(ex, "Couldn't recall the scene {Scene} from a phone", scene);
        }
    }

    async Task ReadAsync(bool scenes)
    {
        try
        {
            await this.source.ReadAsync(scenes).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            this.logger.LogInformation(ex, "Couldn't read the lights for a phone");
        }
    }

    /// <summary>The lights changed: the page's offer said again if it moved, and the view built again for the phones on it.</summary>
    void OnLightsChanged(object? sender, EventArgs e)
    {
        var shown = this.source.HasSetup;
        if (shown != this.shown)
        {
            this.shown = shown;
            this.Changed?.Invoke(this, EventArgs.Empty);
        }
        this.RefreshSoon();
    }

    /// <summary>Something changed: the view is built once the burst settles, unless a build is already waiting.</summary>
    void RefreshSoon()
    {
        lock (this.gate)
        {
            if (this.connections.IsEmpty || this.refresh != null)
                return;
            this.refresh = this.time.CreateTimer(_ => this.Refresh(), null, Settle, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>The view built again, and sent to every phone if anything a phone shows moved.</summary>
    void Refresh()
    {
        lock (this.gate)
        {
            this.refresh?.Dispose();
            this.refresh = null;
        }
        if (this.connections.IsEmpty)
            return;
        var view = this.Read();
        lock (this.gate)
        {
            if (view.SameAs(this.lastSent))
                return;
            this.lastSent = view;
        }
        foreach (var connection in this.connections.Values)
            connection.Post(view);
    }

    LightsView Read()
    {
        try
        {
            return View(this.source.Lights, this.source.StateOf, this.source.Scenes);
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Couldn't build the lights' view");
            return LightsView.Empty;
        }
    }

    /// <summary>
    /// Everything a phone shows: every light as one group, then each room (by name, ignoring case as the keys do), then
    /// each light, room by room and by name, the ones in no room last; and the scenes.
    /// </summary>
    internal static LightsView View(IReadOnlyList<Light> lights, Func<Light, LightState?> stateOf, IReadOnlyList<LightScene> scenes)
    {
        if (lights.Count == 0)
            return LightsView.Empty with { Scenes = Scenes(scenes) };
        var rooms = lights.Select(l => l.Room).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase).ToList();
        var groups = rooms
            .Select(r => Group(LightsRoutes.RoomPrefix + r, r, r, LightsService.Resolve(lights, LightsRoutes.RoomPrefix + r), stateOf))
            .Prepend(Group(LightsRoutes.All, "", null, lights, stateOf))
            .ToArray();
        var ordered = rooms
            .SelectMany(r => lights.Where(l => String.Equals(l.Room, r, StringComparison.OrdinalIgnoreCase)).OrderBy(l => l.Name, StringComparer.CurrentCultureIgnoreCase))
            .Concat(lights.Where(l => l.Room == null).OrderBy(l => l.Name, StringComparer.CurrentCultureIgnoreCase))
            .Select(l => One(l, stateOf(l)))
            .ToArray();
        return new LightsView(groups, ordered, Scenes(scenes));
    }

    static LightSceneView[] Scenes(IReadOnlyList<LightScene> scenes) => scenes.Select(s => new LightSceneView(s.Key, s.Name, s.Room)).ToArray();

    /// <summary>One light as a phone sees it; a light whose state was never read shows on at full, as a key would set it.</summary>
    static LightView One(Light light, LightState? state)
    {
        var (minimum, maximum) = LightRange.Kelvin(light);
        return new LightView(
            light.Key,
            light.Name,
            light.Room,
            KindOf(light),
            state is { On: true, Reachable: true },
            Math.Round(state?.Brightness ?? 1, 2),
            state?.Color?.ToHex(),
            state?.ColorTemperatureKelvin,
            state != null,
            state?.Reachable ?? true,
            light.ProviderId != LitraLightProvider.ProviderId,
            light.Supports(LightCapabilities.Brightness),
            light.Supports(LightCapabilities.Color),
            LightRange.TakesWhite(light),
            minimum,
            maximum);
    }

    /// <summary>
    /// A room, or every light, as one: on when any of it is; the brightness of what's on, averaged (of everything known when
    /// none is); the colour or white of the first light on that has one (of the first known, when none is on); able to do
    /// what any of its lights can.
    /// </summary>
    static LightView Group(string key, string name, string? room, IReadOnlyList<Light> members, Func<Light, LightState?> stateOf)
    {
        var known = members.Select(l => (Light: l, State: stateOf(l))).Where(s => s.State != null).Select(s => (s.Light, State: s.State!)).ToList();
        var on = known.Where(s => s.State is { On: true, Reachable: true }).ToList();
        var lit = on.Count > 0 ? on : known;
        var tinted = lit.FirstOrDefault(s => s.State.Color != null || s.State.ColorTemperatureKelvin != null).State;
        var (minimum, maximum) = LightRange.Kelvin(members);
        return new LightView(
            key,
            name,
            room,
            null,
            on.Count > 0,
            lit.Count == 0 ? 1 : Math.Round(lit.Average(s => s.State.Brightness), 2),
            tinted?.Color?.ToHex(),
            tinted?.Color == null ? tinted?.ColorTemperatureKelvin : null,
            known.Count > 0,
            known.Count == 0 || known.Any(s => s.State.Reachable),
            members.Any(l => l.ProviderId != LitraLightProvider.ProviderId),
            members.Any(l => l.Supports(LightCapabilities.Brightness)),
            members.Any(l => l.Supports(LightCapabilities.Color)),
            members.Any(LightRange.TakesWhite),
            minimum,
            maximum,
            members.Count);
    }

    /// <summary>Whose light it is, under its name: the maker (and the model, where the light's name isn't it already).</summary>
    internal static string KindOf(Light light) => light.ProviderId switch
    {
        HueLightProvider.ProviderId => "Philips Hue",
        GoveeLightProvider.ProviderId => "Govee",
        ElgatoLightProvider.ProviderId => light.Model is { } model && model != light.Name ? model : "Elgato",
        LitraLightProvider.ProviderId => light.Model is { } model && model != light.Name ? $"Logitech {model}" : "Logitech Litra",
        _ => light.Model ?? light.ProviderId
    };

    /// <summary>
    /// One phone. What's waiting to go to it is one slot, not a queue: the latest view, replacing the one before. Its pump
    /// pushes one at a time, so a phone (or a link) that falls behind skips to now rather than replaying the past.
    /// </summary>
    sealed class Connection(ILightsListener listener)
    {
        /// <summary>Rung when the slot fills; one ring covers any number of fills before the pump wakes.</summary>
        readonly Channel<bool> wake = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });
        LightsView? waiting;

        public void Post(LightsView view)
        {
            lock (this)
                this.waiting = view;
            this.wake.Writer.TryWrite(true);
        }

        public void Start() => _ = Task.Run(this.PumpAsync);

        public void Close() => this.wake.Writer.TryComplete();

        async Task PumpAsync()
        {
            await foreach (var _ in this.wake.Reader.ReadAllAsync())
            {
                LightsView? view;
                lock (this)
                {
                    view = this.waiting;
                    this.waiting = null;
                }
                try
                {
                    if (view != null)
                        await listener.ChangedAsync(view);
                }
                catch (Exception)
                {
                    // The phone's link went mid-push: whatever comes next is the latest anyway, and leaving ends this.
                }
            }
        }
    }
}

/// <summary>One phone on the Lights page, as the module pushes to it: its hub connection (or the tests' memory).</summary>
interface ILightsListener
{
    /// <summary>Its connection id.</summary>
    string Id { get; }

    /// <summary>Done once the push has gone out (or been kept for a phone that dropped and may come back).</summary>
    Task ChangedAsync(LightsView view);
}

/// <summary>
/// The lights hub: a new one for every call, in the hub server's DI (the Deck server's, which checked the phone and its
/// grant before it got here). Everything it does is the module's.
/// </summary>
sealed class LightsHub(LightsModule module, IHubContext<LightsHub> context) : UniversalHub<ILightsHub>
{
    public Task Join()
    {
        module.Join(new Listener(this.Context.ConnectionId, context));
        return Task.CompletedTask;
    }

    public Task Do(LightsCommand command)
    {
        module.Do(command);
        return Task.CompletedTask;
    }

    /// <summary>A strip dragged: its brightness, white or colour, and nothing else whatever else the command says.</summary>
    public void Slide(string strip, LightsCommand command)
    {
        if (command.Action is LightsAction.Brightness or LightsAction.White or LightsAction.Colour)
            module.Do(command);
    }

    public override Task OnDisconnectedAsync(HubConnection connection, HubDisconnect disconnect)
    {
        module.Leave(connection.Id);
        return Task.CompletedTask;
    }

    /// <summary>A phone's connection, pushed to through the hub's context (a hub itself lasts one call).</summary>
    sealed class Listener(string id, IHubContext<LightsHub> context) : ILightsListener
    {
        public string Id => id;

        public Task ChangedAsync(LightsView view) => context.Clients.Client(id).Changed(view);
    }
}
