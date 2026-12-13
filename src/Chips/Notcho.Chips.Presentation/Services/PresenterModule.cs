using System.Collections.Concurrent;
using System.Threading.Channels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Notcho.Deck;
using Notcho.Deck.Modules;
using Shiny.UniversalHubs;

namespace Notcho.Services;

/// <summary>
/// The Prompter page's Slides mode on the server: a hub (<see cref="IPresenterHub"/>, at <c>/api/p/presenter</c>) for a
/// paired phone following Notcho's own slide show and driving it, with pictures of its slides (<see cref="IDeckFiles"/>),
/// and loading decks onto the computer: a recent one, or one uploaded from the phone (<see cref="IDeckUploads"/>, off
/// until the Presentation tab turns it on). Pictures and uploads stay plain HTTP beside the hub. Each phone gets the stage
/// (the show, or that none runs), the recents and the screen on joining, and again whenever one of them changes. Shown
/// where the head can show a slide show.
/// </summary>
sealed class PresenterModule : IDeckHubModule, IDeckFiles, IDeckUploads
{
    /// <summary>The largest deck a phone may upload: decks with a few clips, at most five of them kept.</summary>
    public const long MaxUpload = 250L * 1024 * 1024;

    readonly IDeckPresenter presenter;
    readonly ILogger logger;
    readonly ConcurrentDictionary<string, Connection> connections = new();

    public PresenterModule(DeckPresenter presenter, ILogger<PresenterModule> logger) : this((IDeckPresenter)presenter, logger)
    {
    }

    /// <summary>Over any <see cref="IDeckPresenter"/>: the tests' fake.</summary>
    internal PresenterModule(IDeckPresenter presenter, ILogger logger)
    {
        this.presenter = presenter;
        this.logger = logger;
        // The hub reaches this module through the hub server's DI.
        this.Hub = DeckHub.For<PresenterHub>(services => services.AddSingleton(this));
        presenter.Changed += (_, _) => this.OnChanged();
    }

    public string Id => PresenterRoutes.Module;

    public DeckPageInfo Info => new(this.presenter.PageName, "play.rectangle.fill");

    /// <summary>Where the head can show a slide show (macOS for now); elsewhere there's nothing for Slides mode to follow.</summary>
    public bool IsShown => this.presenter.CanPresent;

    /// <summary>Never raised: whether the head can present doesn't change while Notcho runs.</summary>
    public event EventHandler? Changed
    {
        add { }
        remove { }
    }

    public DeckHub Hub { get; }

    /// <summary>The phones following the show now.</summary>
    public int Followers => this.connections.Count;

    /// <summary>A phone joined: it gets the stage, the recents and the screen now, then each as it changes.</summary>
    internal void Join(IPresenterFollower follower)
    {
        var connection = new Connection(follower);
        if (this.connections.TryRemove(follower.Id, out var before))
            before.Close();
        this.connections[follower.Id] = connection;
        connection.Post(this.Build(this.presenter.Snapshot()));
        connection.Start();
    }

    /// <summary>A phone's connection ended (it went, was revoked, its page was hidden, or the server stopped).</summary>
    internal void Leave(string id)
    {
        if (this.connections.TryRemove(id, out var connection))
            connection.Close();
    }

    /// <summary>
    /// A command, checked against the computer as it is: a go to kept to the deck (and only during a show), a recent deck
    /// or a display only if it's one the computer listed. Anything else is passed on; the show ignores what doesn't apply.
    /// What comes from the phone is checked for shape first (<see cref="PresenterCommand.Checked"/>).
    /// </summary>
    internal void Do(PresenterCommand phoneCommand)
    {
        if (phoneCommand.Checked() is not { } command)
            return;
        var state = this.presenter.Snapshot();
        var checkedCommand = command.Action switch
        {
            PresenterAction.GoTo => state.Show is { Total: > 0 } show ? command with { Slide = Math.Clamp(command.Slide, 0, show.Total - 1) } : null,
            PresenterAction.OpenRecent => state.Recents.Any(r => r.Id == command.Recent) ? command : null,
            PresenterAction.Display or PresenterAction.Slides => command.Display == "" || state.Screen.Displays.Any(d => d.Id == command.Display) ? command : null,
            PresenterAction.Presenter => command.Display is PresenterScreenChoices.Automatic or PresenterScreenChoices.None || state.Screen.Displays.Any(d => d.Id == command.Display) ? command : null,
            // Closing the deck mid-show would pull it from under the room.
            PresenterAction.Close => state.Show == null ? command : null,
            _ => command
        };
        if (checkedCommand == null)
        {
            this.logger.LogDebug("A phone's {Command} didn't apply and was ignored", command.Action);
            return;
        }
        try
        {
            this.presenter.Do(checkedCommand);
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Couldn't pass a phone's slide show command on");
        }
    }

    void OnChanged()
    {
        if (this.connections.IsEmpty)
            return;
        var views = this.Build(this.presenter.Snapshot());
        foreach (var connection in this.connections.Values)
            connection.Post(views);
    }

    /// <summary>The three things every phone keeps up to date: the stage (the show, or idle), the recents, the screen.</summary>
    Views Build(PresenterState state)
    {
        var notesOn = this.presenter.NotesOnPhones;
        var stage = state.Show is { } show
            ? new PresenterStage(notesOn ? show : show with { Notes = null }, null, !notesOn, null)
            : new PresenterStage(null, state.Loaded, !notesOn, state.Problem);
        var recents = new PresenterRecents(state.Recents, this.presenter.UploadsFromPhones, MaxUpload);
        return new Views(stage, recents, state.Screen);
    }

    // ---------------------------------------------------------------------------------------------
    // Pictures
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// A slide of the open deck (<c>{deck}-{slide}-{width}.webp</c>) or a recent deck's first slide
    /// (<c>recent-{id}-160.webp</c>), rendered on the computer at one of three widths. None with the notes switch off.
    /// </summary>
    public async ValueTask<DeckFile?> GetAsync(string deviceId, string name, CancellationToken ct)
    {
        if (!this.presenter.CanPresent || !this.presenter.NotesOnPhones)
            return null;
        byte[]? bytes = null;
        if (PresenterFiles.ParseSlide(name) is ({ } deck, var slide, var width))
            bytes = await this.presenter.SlidePictureAsync(deck, slide, Snap(width), ct);
        else if (PresenterFiles.ParseRecent(name) is { } recent)
            bytes = await this.presenter.RecentPictureAsync(recent, ct);
        return bytes == null ? null : new DeckFile(IsWebp(bytes) ? "image/webp" : "image/png", bytes);
    }

    /// <summary>The width asked for, snapped to the nearest of the three at or above it (the widest past them).</summary>
    internal static int Snap(int width) => PresenterFiles.Widths.FirstOrDefault(w => w >= width, PresenterFiles.Widths[^1]);

    /// <summary>A build of Skia without a WebP encoder hands back PNG: the content type says which it is.</summary>
    static bool IsWebp(byte[] bytes)
        => bytes.Length > 12 && bytes[0] == 'R' && bytes[1] == 'I' && bytes[2] == 'F' && bytes[3] == 'F' && bytes[8] == 'W' && bytes[9] == 'E' && bytes[10] == 'B' && bytes[11] == 'P';

    // ---------------------------------------------------------------------------------------------
    // Uploads
    // ---------------------------------------------------------------------------------------------

    public long MaxUploadBytes => MaxUpload;

    public string UploadFolder => this.presenter.UploadFolder;

    /// <summary>Only with the Presentation tab's Decks from paired phones switch on.</summary>
    public bool AcceptsUploads(string deviceId) => this.presenter.CanPresent && this.presenter.UploadsFromPhones;

    /// <summary>
    /// A phone's deck is in: the phone hears it's being checked, then, in the background (the upload's last request
    /// shouldn't wait on a deck being read), that its card opened or why it was refused and deleted.
    /// </summary>
    public Task UploadedAsync(DeckUpload upload, CancellationToken ct)
    {
        this.Tell(upload.DeviceId, new PresenterUploadView(upload.Id, PresenterUploadStates.Checking));
        this.LastUpload = Task.Run(async () =>
        {
            string? reason;
            try
            {
                reason = await this.presenter.OpenUploadAsync(upload.Path);
            }
            catch (Exception ex)
            {
                this.logger.LogWarning(ex, "A phone's deck couldn't be opened");
                reason = PresenterReasons.Damaged;
                TryDelete(upload.Path);
            }
            this.Tell(upload.DeviceId, reason == null
                ? new PresenterUploadView(upload.Id, PresenterUploadStates.Opened)
                : new PresenterUploadView(upload.Id, PresenterUploadStates.Refused, reason));
        }, CancellationToken.None);
        return Task.CompletedTask;
    }

    /// <summary>The last upload's checking and opening, for the tests to wait on.</summary>
    internal Task LastUpload { get; private set; } = Task.CompletedTask;

    /// <summary>What became of an upload, to the phone that sent it (every connection it has open).</summary>
    void Tell(string deviceId, PresenterUploadView upload)
    {
        foreach (var connection in this.connections.Values.Where(c => c.DeviceId == deviceId))
            connection.Send(upload);
    }

    static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Pruned at the next start.
        }
    }

    /// <summary>The three things a phone keeps the latest of.</summary>
    sealed record Views(PresenterStage Stage, PresenterRecents Recents, PresenterScreenView Screen);

    /// <summary>
    /// One phone. What waits to go to it is three slots (the stage, the recents, the screen), each replaced by the next of
    /// its kind, so a phone that falls behind skips to now; upload news is queued, since each says something new. A slot
    /// whose view is what the phone already has isn't pushed again.
    /// </summary>
    sealed class Connection(IPresenterFollower follower)
    {
        /// <summary>Rung when anything waits; one ring covers any number of changes before the pump wakes.</summary>
        readonly Channel<bool> wake = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });
        readonly Queue<PresenterUploadView> news = new();
        Views? waiting;
        Views? sent;

        public string DeviceId => follower.DeviceId;

        public void Post(Views views)
        {
            lock (this)
                this.waiting = views;
            this.wake.Writer.TryWrite(true);
        }

        public void Send(PresenterUploadView upload)
        {
            lock (this)
                this.news.Enqueue(upload);
            this.wake.Writer.TryWrite(true);
        }

        public void Start() => _ = Task.Run(this.PumpAsync);

        public void Close() => this.wake.Writer.TryComplete();

        async Task PumpAsync()
        {
            await foreach (var _ in this.wake.Reader.ReadAllAsync())
            {
                var (views, last, news) = this.Take();
                try
                {
                    if (views != null && !Same(views.Stage, last?.Stage, PresenterJson.Default.PresenterStage))
                        await follower.StageAsync(views.Stage);
                    if (views != null && !Same(views.Recents, last?.Recents, PresenterJson.Default.PresenterRecents))
                        await follower.RecentsAsync(views.Recents);
                    if (views != null && !Same(views.Screen, last?.Screen, PresenterJson.Default.PresenterScreenView))
                        await follower.ScreenAsync(views.Screen);
                    foreach (var upload in news)
                        await follower.UploadAsync(upload);
                }
                catch (Exception)
                {
                    // The phone's link went mid-push: whatever comes next is the latest anyway, and leaving ends this.
                }
            }
        }

        /// <summary>What's waiting, what the phone had before it, and the news, emptying the slots.</summary>
        (Views? Views, Views? Last, List<PresenterUploadView> News) Take()
        {
            lock (this)
            {
                var taken = (this.waiting, this.sent, this.news.ToList());
                this.sent = this.waiting ?? this.sent;
                this.waiting = null;
                this.news.Clear();
                return taken;
            }
        }

        /// <summary>The same as the last of its kind: compared as the phone would get them (the lists in them by value).</summary>
        static bool Same<T>(T view, T? last, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> type) where T : class
            => last != null && System.Text.Json.JsonSerializer.Serialize(view, type) == System.Text.Json.JsonSerializer.Serialize(last, type);
    }
}

/// <summary>One phone following the show, as the module pushes to it: its hub connection (or the tests' memory).</summary>
interface IPresenterFollower
{
    /// <summary>Its connection id.</summary>
    string Id { get; }

    /// <summary>The paired phone it is: upload news goes to the phone that uploaded.</summary>
    string DeviceId { get; }

    /// <summary>Done once the push has gone out (or been kept for a phone that dropped and may come back).</summary>
    Task StageAsync(PresenterStage stage);

    Task RecentsAsync(PresenterRecents recents);

    Task ScreenAsync(PresenterScreenView screen);

    Task UploadAsync(PresenterUploadView upload);
}

/// <summary>
/// The presenter hub: a new one for every call, in the hub server's DI (the Deck server's, which checked the phone before
/// it got here and made its device the connection's user). Everything it does is the module's.
/// </summary>
sealed class PresenterHub(PresenterModule module, IHubContext<PresenterHub> context) : UniversalHub<IPresenterHub>
{
    public Task Join()
    {
        module.Join(new Follower(this.Context.ConnectionId, this.Context.UserId ?? "", context));
        return Task.CompletedTask;
    }

    public Task Do(PresenterCommand command)
    {
        module.Do(command);
        return Task.CompletedTask;
    }

    public override Task OnDisconnectedAsync(HubConnection connection, HubDisconnect disconnect)
    {
        module.Leave(connection.Id);
        return Task.CompletedTask;
    }

    /// <summary>A phone's connection, pushed to through the hub's context (a hub itself lasts one call).</summary>
    sealed class Follower(string id, string deviceId, IHubContext<PresenterHub> context) : IPresenterFollower
    {
        public string Id => id;

        public string DeviceId => deviceId;

        public Task StageAsync(PresenterStage stage) => context.Clients.Client(id).StageChanged(stage);

        public Task RecentsAsync(PresenterRecents recents) => context.Clients.Client(id).RecentsChanged(recents);

        public Task ScreenAsync(PresenterScreenView screen) => context.Clients.Client(id).ScreenChanged(screen);

        public Task UploadAsync(PresenterUploadView upload) => context.Clients.Client(id).UploadChanged(upload);
    }
}
