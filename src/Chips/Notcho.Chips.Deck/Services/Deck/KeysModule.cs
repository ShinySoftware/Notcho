using System.Collections.Concurrent;
using System.Threading.Channels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Notcho.Deck;
using Notcho.Deck.Modules;
using Shiny.UniversalHubs;

namespace Notcho.Services.Deck;

/// <summary>
/// The Deck page on the server: a hub (<see cref="IKeysHub"/>, at <c>/api/p/keys</c>) for a paired phone pressing the
/// deck's keys and turning its dials, as the notch does, with the keys' pictures as its files (<see cref="IDeckFiles"/>).
/// Each phone is given the whole deck as it joins, the deck again when its layout changes, and a key's or a dial's state
/// as it changes.
/// </summary>
/// <remarks>
/// <para>
/// It names no <see cref="IDeckPageModule.Grant"/>: the keys are the person's own, put on the deck by them, and pairing a
/// phone is their say that it may press them. A phone can only press what's on the deck, by id; what a key does and
/// everything it runs with comes from the deck, and the one value a phone sends, a dial's, is held to the dial's range.
/// Keys that run scripts still need scripts allowed on the computer, as on the notch.
/// </para>
/// <para>
/// A drag sends many values and a spin many turns, so one set runs at a time per dial: values arriving meanwhile replace
/// each other and turns add up, and the newest value (or every notch turned since, as one turn) goes when the running one
/// is done. A burst becomes a few sets.
/// </para>
/// <para>
/// A key whose action is held (<see cref="KeyView.Held"/>) is sent as its down and up, numbered by the phone, and put in
/// order and kept alive by <see cref="PhoneHolds"/>: one the phone stops saying is held, or whose connection ends, is
/// called off.
/// </para>
/// </remarks>
public sealed class KeysModule : IDeckHubModule, IDeckFiles
{
    readonly IDeckKeys keys;
    readonly Func<string> pageName;
    readonly ILogger logger;
    readonly ConcurrentDictionary<string, Connection> connections = new();
    readonly ConcurrentDictionary<string, DialSlot> dials = new();
    readonly PhoneHolds holds;

    public KeysModule(DeckService deck, KeysModuleLocalized l, ILogger<KeysModule> logger) : this(deck, () => l.PageName, logger)
    {
    }

    /// <summary>Over any <see cref="IDeckKeys"/>: the tests' fake.</summary>
    internal KeysModule(IDeckKeys keys, Func<string> pageName, ILogger logger, TimeProvider? time = null)
    {
        this.keys = keys;
        this.holds = new PhoneHolds(keys, logger, time);
        this.pageName = pageName;
        this.logger = logger;
        // The hub reaches this module through the hub server's DI.
        this.Hub = DeckHub.For<KeysHub>(services => services.AddSingleton(this));
        keys.Changed += this.OnKeysChanged;
    }

    public string Id => KeysRoutes.Module;

    public DeckPageInfo Info => new(this.pageName(), "square.grid.3x3");

    /// <summary>Always: every head has the deck.</summary>
    public bool IsShown => true;

    /// <summary>Never raised: nothing about the computer stops the deck showing.</summary>
    public event EventHandler? Changed
    {
        add { }
        remove { }
    }

    public DeckHub Hub { get; }

    /// <summary>The phones joined now.</summary>
    public int Listeners => this.connections.Count;

    /// <summary>A phone joined: it's told every change from now, and given the whole deck. Joining again starts it over.</summary>
    internal DeckView Join(IKeysListener listener)
    {
        var connection = new Connection(listener, this.logger);
        if (this.connections.TryRemove(listener.Id, out var before))
            before.Close();
        this.connections[listener.Id] = connection;
        connection.Start();
        return this.keys.Snapshot();
    }

    /// <summary>A phone's connection ended (it went, was revoked, its page was hidden, or the server stopped).</summary>
    internal void Leave(string id)
    {
        if (this.connections.TryRemove(id, out var connection))
            connection.Close();
        this.holds.Lost(id);
    }

    /// <summary>The keys phones hold now.</summary>
    internal int Held => this.holds.Held;

    /// <summary>A phone's held key went down, or is still down (<paramref name="connection"/> is its connection's id).</summary>
    internal void KeyDown(string connection, string deviceId, string id, int press) => this.holds.Down(connection, deviceId, id, press);

    /// <summary>A phone's held key was let go: what its press came to.</summary>
    internal async Task<KeyAnswer> KeyUpAsync(string connection, string deviceId, string id, int press)
        => Answer(await this.holds.UpAsync(connection, deviceId, id, press));

    /// <summary>Calls off the holds a phone has stopped saying are held: the timer's, and the tests'.</summary>
    internal void SweepHolds() => this.holds.Sweep();

    /// <summary>A phone pressed a key or a dial.</summary>
    internal async Task<KeyAnswer> PressAsync(string id, string deviceId)
        => Answer(await this.keys.PressAsync(id, deviceId, CancellationToken.None));

    /// <summary>A phone turned an absolute dial to a value.</summary>
    internal Task<KeyAnswer> SetDialAsync(string dialId, double value, string deviceId)
        => this.DialAsync(dialId, deviceId, slot => slot.Pending = value);

    /// <summary>A phone turned a relative dial by some notches.</summary>
    internal Task<KeyAnswer> TurnDialAsync(string dialId, int notches, string deviceId)
        => this.DialAsync(dialId, deviceId, slot => slot.Turned = DialSlot.Add(slot.Turned, notches));

    /// <summary>
    /// Puts what a phone sent in the dial's slot and, unless a set is running already (which then takes it), sets the dial
    /// from the slot until it's empty. The answer is the first set's: the one this phone's value started.
    /// </summary>
    async Task<KeyAnswer> DialAsync(string dialId, string deviceId, Action<DialSlot> put)
    {
        var slot = this.dials.GetOrAdd(dialId, _ => new DialSlot());
        lock (slot)
        {
            put(slot);
            slot.DeviceId = deviceId;
            if (slot.Running)
                return KeyAnswer.Ok;
            slot.Running = true;
        }

        KeyAnswer? first = null;
        while (true)
        {
            double? value;
            int turned;
            string from;
            lock (slot)
            {
                if (slot.Pending == null && slot.Turned == 0)
                {
                    slot.Running = false;
                    break;
                }
                value = slot.Pending;
                turned = slot.Turned;
                from = slot.DeviceId!;
                slot.Pending = null;
                slot.Turned = 0;
            }

            PressResult result;
            try
            {
                result = value is { } v
                    ? await this.keys.SetDialAsync(dialId, v, from, CancellationToken.None)
                    : await this.keys.TurnDialAsync(dialId, turned, from, CancellationToken.None);
            }
            catch (Exception ex)
            {
                // Let the next value through: left running, the dial would take every later one and set none.
                lock (slot)
                    slot.Running = false;
                this.logger.LogWarning(ex, "A phone's turn of a deck dial failed");
                return first ?? new KeyAnswer(KeyOutcome.Failed);
            }
            first ??= Answer(result);
        }
        return first ?? KeyAnswer.Ok;
    }

    /// <summary>A key's picture, by the id its face carries.</summary>
    public ValueTask<DeckFile?> GetAsync(string deviceId, string name, CancellationToken ct)
        => ValueTask.FromResult(this.keys.Image(name));

    /// <summary>What the deck said, as the phone is told it: the outcome by value, and only the key's own words.</summary>
    internal static KeyAnswer Answer(PressResult result) => result.Status switch
    {
        PressStatus.Ok => KeyAnswer.Ok,
        PressStatus.NotFound => new KeyAnswer(KeyOutcome.NotFound, result.Message),
        PressStatus.Disabled => new KeyAnswer(KeyOutcome.Disabled, result.Message),
        _ => new KeyAnswer(KeyOutcome.Failed, result.Message)
    };

    void OnKeysChanged(object? sender, DeckHostEvent e)
    {
        if (this.connections.IsEmpty)
            return;
        // Read once for every phone: a layout's view is the whole deck.
        var layout = e is { State: null, Dial: null } ? this.keys.Snapshot() : null;
        foreach (var connection in this.connections.Values)
            connection.Post(e, layout);
    }

    /// <summary>What's waiting to be set on one dial while a set runs.</summary>
    internal sealed class DialSlot
    {
        /// <summary>The most notches one turn carries: a phone can't spin further than this between two sets.</summary>
        public const int MaxTurn = 200;

        public double? Pending;
        /// <summary>The notches turned since the last set, added up, positive clockwise.</summary>
        public int Turned;
        public string? DeviceId;
        public bool Running;

        public static int Add(int turned, int more) => Math.Clamp(turned + Math.Clamp(more, -MaxTurn, MaxTurn), -MaxTurn, MaxTurn);
    }

    /// <summary>
    /// One phone: its changes sent in order by a pump of its own, so a slow phone never holds anyone else up. Past this many
    /// waiting the oldest are dropped; the hub keeps only each key's newest anyway, and a layout carries the whole deck.
    /// </summary>
    sealed class Connection(IKeysListener listener, ILogger logger)
    {
        readonly Channel<(DeckHostEvent Change, DeckView? Layout)> waiting = Channel.CreateBounded<(DeckHostEvent, DeckView?)>(
            new BoundedChannelOptions(256) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });

        public void Post(DeckHostEvent change, DeckView? layout) => this.waiting.Writer.TryWrite((change, layout));

        public void Start() => _ = Task.Run(this.PumpAsync);

        public void Close() => this.waiting.Writer.TryComplete();

        async Task PumpAsync()
        {
            await foreach (var (change, layout) in this.waiting.Reader.ReadAllAsync())
            {
                try
                {
                    if (change.State is { } state)
                        await listener.StateAsync(state);
                    else if (change.Dial is { } dial)
                        await listener.DialAsync(dial);
                    else if (layout != null)
                        await listener.LayoutAsync(layout);
                }
                catch (Exception ex)
                {
                    // The phone's link went mid-push: it joins again for the whole deck once it's back.
                    logger.LogDebug(ex, "Couldn't tell a phone of a deck change");
                }
            }
        }
    }
}

/// <summary>One phone on the Deck page, as the module pushes to it: its hub connection (or the tests' memory).</summary>
interface IKeysListener
{
    /// <summary>Its connection id.</summary>
    string Id { get; }

    Task LayoutAsync(DeckView deck);

    Task StateAsync(StateEvent state);

    Task DialAsync(DialEvent dial);
}

/// <summary>
/// The keys hub: a new one for every call, in the hub server's DI (the Deck server's, which checked the phone before it got
/// here, and made its device the connection's user). Everything it does is the module's.
/// </summary>
sealed class KeysHub(KeysModule module, IHubContext<KeysHub> context) : UniversalHub<IKeysHub>
{
    public Task<DeckView> Join() => Task.FromResult(module.Join(new Listener(this.Context.ConnectionId, context)));

    public Task<KeyAnswer> Press(string id) => module.PressAsync(id, this.Context.UserId ?? "");

    public void KeyDown(string id, int press) => module.KeyDown(this.Context.ConnectionId, this.Context.UserId ?? "", id, press);

    public Task<KeyAnswer> KeyUp(string id, int press) => module.KeyUpAsync(this.Context.ConnectionId, this.Context.UserId ?? "", id, press);

    public Task<KeyAnswer> SetDial(string id, double value) => module.SetDialAsync(id, value, this.Context.UserId ?? "");

    public Task<KeyAnswer> TurnDial(string id, int notches) => module.TurnDialAsync(id, notches, this.Context.UserId ?? "");

    public override Task OnDisconnectedAsync(HubConnection connection, HubDisconnect disconnect)
    {
        module.Leave(connection.Id);
        return Task.CompletedTask;
    }

    /// <summary>A phone's connection, pushed to through the hub's context (a hub itself lasts one call).</summary>
    sealed class Listener(string id, IHubContext<KeysHub> context) : IKeysListener
    {
        public string Id => id;

        public Task LayoutAsync(DeckView deck) => context.Clients.Client(id).Layout(deck);

        public Task StateAsync(StateEvent state) => context.Clients.Client(id).State(state.Id, state);

        public Task DialAsync(DialEvent dial) => context.Clients.Client(id).Dial(dial.Id, dial);
    }
}
