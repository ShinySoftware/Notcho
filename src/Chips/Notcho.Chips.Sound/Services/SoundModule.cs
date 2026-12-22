using System.Collections.Concurrent;
using System.Threading.Channels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Notcho.Deck;
using Notcho.Deck.Modules;
using Shiny.UniversalHubs;

namespace Notcho.Services;

/// <summary>
/// The Sound page on the server: a hub (<see cref="ISoundHub"/>, at <c>/api/p/sound</c>) for a paired phone showing the
/// computer's sound devices and setting them. Each phone gets the whole view on joining and whenever it changes. The
/// devices are only listened to while a phone is joined, and a burst of changes (a device plugged in says so several times,
/// a dragged slider many) is read once, <see cref="Settle"/> after it starts, and sent only when what a phone shows moved.
/// Shown only where the head can list its devices.
/// </summary>
public sealed class SoundModule : IDeckHubModule
{
    /// <summary>How long a burst of changes is let run before the devices are read again.</summary>
    public static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(150);

    readonly IDeckSound sound;
    readonly TimeProvider time;
    readonly ILogger logger;
    readonly ConcurrentDictionary<string, Connection> connections = new();
    readonly Lock gate = new();
    readonly EventHandler onChanged;
    SoundView? lastSent;
    ITimer? refresh;
    bool listening;

    public SoundModule(DeckSound sound, TimeProvider time, ILogger<SoundModule> logger) : this((IDeckSound)sound, time, logger)
    {
    }

    /// <summary>Over any <see cref="IDeckSound"/>: the tests' fake, with their clock.</summary>
    internal SoundModule(IDeckSound sound, TimeProvider time, ILogger logger)
    {
        this.sound = sound;
        this.time = time;
        this.logger = logger;
        this.onChanged = (_, _) => this.RefreshSoon();
        // The hub reaches this module through the hub server's DI.
        this.Hub = DeckHub.For<SoundHub>(services => services.AddSingleton(this));
    }

    public string Id => SoundRoutes.Module;

    public DeckPageInfo Info => new(this.sound.PageName, "speaker.wave.2.fill");

    /// <summary>Only where the head can list its sound devices: elsewhere there's nothing for the page to show.</summary>
    public bool IsShown => this.sound.IsSupported;

    /// <summary>Never raised: whether the head can list its devices doesn't change while it runs.</summary>
    public event EventHandler? Changed
    {
        add { }
        remove { }
    }

    public DeckHub Hub { get; }

    /// <summary>The phones joined now.</summary>
    public int Listeners => this.connections.Count;

    /// <summary>A phone joined: it gets the whole view now, then every change. Joining again starts it over.</summary>
    internal void Join(ISoundListener listener)
    {
        var connection = new Connection(listener);
        if (this.connections.TryRemove(listener.Id, out var before))
            before.Close();
        this.connections[listener.Id] = connection;
        lock (this.gate)
        {
            // The first phone: the devices are listened to from now until the last one leaves.
            if (!this.listening)
            {
                this.listening = true;
                this.sound.Changed += this.onChanged;
            }
        }
        var view = this.Read();
        lock (this.gate)
            this.lastSent = view;
        connection.Post(view);
        connection.Start();
    }

    /// <summary>A phone's connection ended (it went, was revoked, its page was hidden, or the server stopped).</summary>
    internal void Leave(string id)
    {
        if (this.connections.TryRemove(id, out var connection))
            connection.Close();
        lock (this.gate)
        {
            if (!this.connections.IsEmpty || !this.listening)
                return;
            this.listening = false;
            this.sound.Changed -= this.onChanged;
            this.refresh?.Dispose();
            this.refresh = null;
            this.lastSent = null;
        }
    }

    /// <summary>
    /// A phone's command, as it came: checked here, and run only on a device the phones were shown (a phone can't name one
    /// it made up). The view is read again after it, so the phone sees what it did even where the system doesn't say.
    /// </summary>
    internal void Do(SoundCommand command)
    {
        if (command.Checked() is not { } checkedCommand)
            return;
        SoundView? shown;
        lock (this.gate)
            shown = this.lastSent;
        if (checkedCommand.Action != SoundAction.MuteDefault && !Names(shown ?? this.Read(), checkedCommand))
            return;
        try
        {
            this.sound.Do(checkedCommand);
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Couldn't pass a phone's sound command on");
        }
        this.RefreshSoon();
    }

    /// <summary>The command names a device the view has, the way it goes.</summary>
    internal static bool Names(SoundView view, SoundCommand command) => view.For(command.Direction).Any(d => d.Id == command.Device);

    /// <summary>Something changed: the devices are read once the burst settles, unless a read is already waiting.</summary>
    void RefreshSoon()
    {
        lock (this.gate)
        {
            if (!this.listening || this.refresh != null)
                return;
            this.refresh = this.time.CreateTimer(_ => this.Refresh(), null, Settle, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>The devices read again, and sent to every phone if anything a phone shows moved.</summary>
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

    SoundView Read()
    {
        try
        {
            return this.sound.Snapshot();
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Couldn't read the sound devices");
            return SoundView.Unsupported;
        }
    }

    /// <summary>
    /// One phone. What's waiting to go to it is one slot, not a queue: the latest view, replacing the one before. Its pump
    /// pushes one at a time, so a phone (or a link) that falls behind skips to now rather than replaying the past.
    /// </summary>
    sealed class Connection(ISoundListener listener)
    {
        /// <summary>Rung when the slot fills; one ring covers any number of fills before the pump wakes.</summary>
        readonly Channel<bool> wake = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });
        SoundView? waiting;

        public void Post(SoundView view)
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
                SoundView? view;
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

/// <summary>One phone on the Sound page, as the module pushes to it: its hub connection (or the tests' memory).</summary>
interface ISoundListener
{
    /// <summary>Its connection id.</summary>
    string Id { get; }

    /// <summary>Done once the push has gone out (or been kept for a phone that dropped and may come back).</summary>
    Task ChangedAsync(SoundView view);
}

/// <summary>
/// The sound hub: a new one for every call, in the hub server's DI (the Deck server's, which checked the phone before it got
/// here). Everything it does is the module's.
/// </summary>
sealed class SoundHub(SoundModule module, IHubContext<SoundHub> context) : UniversalHub<ISoundHub>
{
    public Task Join()
    {
        module.Join(new Listener(this.Context.ConnectionId, context));
        return Task.CompletedTask;
    }

    public Task Do(SoundCommand command)
    {
        module.Do(command);
        return Task.CompletedTask;
    }

    /// <summary>A slider dragged: a level and nothing else, whatever else the command says.</summary>
    public void Slide(string slider, SoundCommand command)
    {
        if (command.Action == SoundAction.SetVolume)
            module.Do(command);
    }

    public override Task OnDisconnectedAsync(HubConnection connection, HubDisconnect disconnect)
    {
        module.Leave(connection.Id);
        return Task.CompletedTask;
    }

    /// <summary>A phone's connection, pushed to through the hub's context (a hub itself lasts one call).</summary>
    sealed class Listener(string id, IHubContext<SoundHub> context) : ISoundListener
    {
        public string Id => id;

        public Task ChangedAsync(SoundView view) => context.Clients.Client(id).Changed(view);
    }
}
