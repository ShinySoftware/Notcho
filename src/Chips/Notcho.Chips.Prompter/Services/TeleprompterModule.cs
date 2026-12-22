using System.Collections.Concurrent;
using System.Threading.Channels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Notcho.Deck;
using Notcho.Deck.Modules;
using Shiny.UniversalHubs;

namespace Notcho.Services;

/// <summary>
/// The Prompter page's Script mode on the server: a hub (<see cref="ITeleprompterHub"/>, at <c>/api/p/teleprompter</c>)
/// for a paired phone reading the notch's script in step with it, and driving it. Each phone gets the whole state on
/// joining and on every change, and the place, coalesced to one push per <see cref="PositionEvery"/>, as it moves (and only the newest of either sent to a phone that's behind: the contract's <c>HubDelivery.Latest</c>). Shown
/// whenever the Prompter chip runs: an empty script is the phone's to explain.
/// </summary>
public sealed class TeleprompterModule : IDeckHubModule
{
    /// <summary>
    /// The place goes out at most this often: smooth enough for the phone to glide between (it has the rate), few enough
    /// for a slow phone. The notch moves ~30 times a second.
    /// </summary>
    public static readonly TimeSpan PositionEvery = TimeSpan.FromMilliseconds(66);

    readonly IDeckTeleprompter prompter;
    readonly TimeProvider time;
    readonly ILogger logger;
    readonly ConcurrentDictionary<string, Connection> connections = new();
    readonly Lock gate = new();
    DateTimeOffset lastPosition = DateTimeOffset.MinValue;
    ITimer? flush;

    public TeleprompterModule(DeckTeleprompter prompter, TimeProvider time, ILogger<TeleprompterModule> logger) : this((IDeckTeleprompter)prompter, time, logger)
    {
    }

    /// <summary>Over any <see cref="IDeckTeleprompter"/>: the tests' fake, with their clock.</summary>
    internal TeleprompterModule(IDeckTeleprompter prompter, TimeProvider time, ILogger logger)
    {
        this.prompter = prompter;
        this.time = time;
        this.logger = logger;
        // The hub reaches this module through the hub server's DI.
        this.Hub = DeckHub.For<TeleprompterHub>(services => services.AddSingleton(this));
        prompter.Changed += (_, _) => this.OnChanged();
        prompter.Moved += (_, _) => this.OnMoved();
    }

    public string Id => TeleprompterRoutes.Module;

    public DeckPageInfo Info => new(this.prompter.PageName, "text.alignleft");

    /// <summary>Always: the module only exists while the Prompter chip runs, and every computer can scroll a script.</summary>
    public bool IsShown => true;

    /// <summary>Never raised: nothing about the computer stops it showing while the chip runs.</summary>
    public event EventHandler? Changed
    {
        add { }
        remove { }
    }

    public DeckHub Hub { get; }

    /// <summary>The phones reading along now.</summary>
    public int Readers => this.connections.Count;

    /// <summary>A phone joined: it gets the whole state now, then every change and place. Joining again starts it over.</summary>
    internal void Join(ITeleprompterReader reader)
    {
        var connection = new Connection(reader);
        if (this.connections.TryRemove(reader.Id, out var before))
            before.Close();
        this.connections[reader.Id] = connection;
        connection.Post(this.prompter.Snapshot());
        connection.Start();
    }

    /// <summary>A phone's connection ended (it went, was revoked, its page was hidden, or the server stopped).</summary>
    internal void Leave(string id)
    {
        if (this.connections.TryRemove(id, out var connection))
            connection.Close();
    }

    /// <summary>A phone's command, as it came: checked here (a seek kept to the script), anything else ignored.</summary>
    internal void Do(TeleprompterCommand command)
    {
        if (command.Checked() is not { } checkedCommand)
            return;
        try
        {
            this.prompter.Do(checkedCommand);
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Couldn't pass a phone's teleprompter command on");
        }
    }

    /// <summary>A phone's script, as it came: too long and it's refused here; the teleprompter refuses it while it plays.</summary>
    internal async Task<bool> EditAsync(string script)
    {
        if (TeleprompterScript.Checked(script) is not { } checkedScript)
            return false;
        try
        {
            return await this.prompter.EditAsync(checkedScript);
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Couldn't keep a phone's teleprompter script");
            return false;
        }
    }

    /// <summary>Anything but the place changed: every phone gets the whole state again, the script included.</summary>
    void OnChanged()
    {
        if (this.connections.IsEmpty)
            return;
        var view = this.prompter.Snapshot();
        foreach (var connection in this.connections.Values)
            connection.Post(view);
    }

    /// <summary>
    /// The place moved: out now when the last went long enough ago, else once that time is up, with wherever it is by
    /// then. However often it moves, a phone gets at most one place per interval, and never a queue of old ones.
    /// </summary>
    void OnMoved()
    {
        if (this.connections.IsEmpty)
            return;
        lock (this.gate)
        {
            // One already waiting will send the latest.
            if (this.flush != null)
                return;
            var wait = this.lastPosition + PositionEvery - this.time.GetUtcNow();
            if (wait > TimeSpan.Zero)
            {
                this.flush = this.time.CreateTimer(_ => this.FlushPosition(), null, wait, Timeout.InfiniteTimeSpan);
                return;
            }
        }
        this.FlushPosition();
    }

    void FlushPosition()
    {
        lock (this.gate)
        {
            this.flush?.Dispose();
            this.flush = null;
            this.lastPosition = this.time.GetUtcNow();
        }
        var place = this.prompter.Snapshot().Place;
        foreach (var connection in this.connections.Values)
            connection.Move(place);
    }

    /// <summary>
    /// One phone. What's waiting to go to it is two slots, not a queue: the latest state and the latest place, each
    /// replacing the one before. Its pump pushes them one at a time, each once the one before has gone, so a phone (or a
    /// link) that falls behind skips to now rather than replaying the past.
    /// </summary>
    sealed class Connection(ITeleprompterReader reader)
    {
        /// <summary>Rung when a slot fills; one ring covers any number of fills before the pump wakes.</summary>
        readonly Channel<bool> wake = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });
        TeleprompterView? state;
        TeleprompterPlace? position;

        /// <summary>The whole state. It carries the place too, so a place waiting to go is stale now.</summary>
        public void Post(TeleprompterView view)
        {
            lock (this)
            {
                this.state = view;
                this.position = null;
            }
            this.wake.Writer.TryWrite(true);
        }

        public void Move(TeleprompterPlace place)
        {
            lock (this)
                this.position = place;
            this.wake.Writer.TryWrite(true);
        }

        public void Start() => _ = Task.Run(this.PumpAsync);

        public void Close() => this.wake.Writer.TryComplete();

        async Task PumpAsync()
        {
            await foreach (var _ in this.wake.Reader.ReadAllAsync())
            {
                var (state, position) = this.Take();
                try
                {
                    if (state != null)
                        await reader.ChangedAsync(state);
                    if (position != null)
                        await reader.MovedAsync(position);
                }
                catch (Exception)
                {
                    // The phone's link went mid-push: whatever comes next is the latest anyway, and leaving ends this.
                }
            }
        }

        /// <summary>What's waiting, emptying the slots.</summary>
        (TeleprompterView? State, TeleprompterPlace? Position) Take()
        {
            lock (this)
            {
                var taken = (this.state, this.position);
                this.state = null;
                this.position = null;
                return taken;
            }
        }
    }
}

/// <summary>One phone reading along, as the module pushes to it: its hub connection (or the tests' memory).</summary>
interface ITeleprompterReader
{
    /// <summary>Its connection id.</summary>
    string Id { get; }

    /// <summary>Done once the push has gone out (or been kept for a phone that dropped and may come back).</summary>
    Task ChangedAsync(TeleprompterView view);

    Task MovedAsync(TeleprompterPlace place);
}

/// <summary>
/// The teleprompter hub: a new one for every call, in the hub server's DI (the Deck server's, which checked the phone
/// before it got here). Everything it does is the module's.
/// </summary>
sealed class TeleprompterHub(TeleprompterModule module, IHubContext<TeleprompterHub> context) : UniversalHub<ITeleprompterHub>
{
    public Task Join()
    {
        module.Join(new Reader(this.Context.ConnectionId, context));
        return Task.CompletedTask;
    }

    public Task Do(TeleprompterCommand command)
    {
        module.Do(command);
        return Task.CompletedTask;
    }

    public Task<bool> Edit(string script) => module.EditAsync(script);

    public override Task OnDisconnectedAsync(HubConnection connection, HubDisconnect disconnect)
    {
        module.Leave(connection.Id);
        return Task.CompletedTask;
    }

    /// <summary>A phone's connection, pushed to through the hub's context (a hub itself lasts one call).</summary>
    sealed class Reader(string id, IHubContext<TeleprompterHub> context) : ITeleprompterReader
    {
        public string Id => id;

        public Task ChangedAsync(TeleprompterView view) => context.Clients.Client(id).Changed(view);

        public Task MovedAsync(TeleprompterPlace place) => context.Clients.Client(id).Moved(place);
    }
}
