using System.Collections.Concurrent;
using System.Threading.Channels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Notcho.Deck;
using Notcho.Deck.Modules;
using Shiny.UniversalHubs;

namespace Notcho.Services;

/// <summary>
/// The computer's side of a scan, as the module needs it: <see cref="ScanService"/>, or the tests' fake. Its members may
/// be called on any thread.
/// </summary>
interface IScanDesk
{
    /// <summary>The text in a picture going to the tray is read and kept beside it.</summary>
    bool ReadsText { get; }

    /// <summary>Who's waiting for a photo (<see cref="PhotoRequests"/>), or null.</summary>
    string? PhotoFor { get; }

    /// <summary>The features that take a photo unasked, ready now (<see cref="IPhotoTarget"/>).</summary>
    IReadOnlyList<ScanPlace> Places { get; }

    /// <summary>A photo was asked for, or the ask went.</summary>
    event EventHandler? Changed;

    /// <summary>Moves a phone's picture from the upload folder to where scans are kept, as a file of its kind; its new path.</summary>
    Task<string> KeepAsync(string uploaded, string extension);

    /// <summary>Hands the picture to the photo asked for; who asked, or null when nobody is waiting any more.</summary>
    Task<string?> DeliverAsync(string path);

    /// <summary>Sends the picture to the place with this id; false when there's no such place ready.</summary>
    Task<bool> OfferAsync(string placeId, string path);

    /// <summary>Puts the picture in the File Tray, with the text read from it beside it; whether there was text.</summary>
    Task<bool> TrayAsync(string path);

    /// <summary>The photo asked for won't come from the phone: the ask goes.</summary>
    void Decline();
}

/// <summary>
/// The Scan page on the server: a hub (<see cref="IScanHub"/>, at <c>/api/p/scan</c>) telling a paired phone what the
/// computer offers (the tray, a photo it's waiting for, the features that take one), and taking the pictures, each a file
/// on a call that says where it goes (<see cref="IScanHub.Send"/>). Once one is in, it's checked to be a picture by its
/// first bytes, kept with the scans, and sent there in the background, the phone hearing what became of it. Behind the
/// <c>scan</c> grant (<see cref="ScanGrant"/>).
/// </summary>
public sealed class ScanModule : IDeckHubModule
{
    /// <summary>The largest picture a phone may send: a full-size photo is a few megabytes, a phone's raw one far less than this.</summary>
    public const long MaxUpload = 50L * 1024 * 1024;

    /// <summary>Where phones' pictures land before they're kept: under Notcho's app data, never the person's folders.</summary>
    public static readonly string DefaultUploadFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Notcho", "Scan", "Uploads");

    readonly IScanDesk desk;
    readonly string pageName;
    readonly ILogger logger;
    readonly ConcurrentDictionary<string, Connection> connections = new();

    public ScanModule(ScanService desk, ScanModuleLocalized l, ILogger<ScanModule> logger) : this(desk, l.Scan, DefaultUploadFolder, logger)
    {
    }

    /// <summary>Over any <see cref="IScanDesk"/>: the tests' fake, with a folder of their own.</summary>
    internal ScanModule(IScanDesk desk, string pageName, string uploadFolder, ILogger logger)
    {
        this.desk = desk;
        this.pageName = pageName;
        this.logger = logger;
        this.UploadFolder = uploadFolder;
        Directory.CreateDirectory(uploadFolder);
        desk.Changed += (_, _) => this.Refresh();
        // The hub reaches this module through the hub server's DI, and takes pictures up to the largest a phone may send.
        this.Hub = DeckHub.For<ScanHub>(services => services.AddSingleton(this), hub => hub.Files(MaxUpload));
    }

    public string Id => ScanRoutes.Module;

    public DeckPageInfo Info => new(this.pageName, "doc.viewfinder");

    /// <summary>Always: the File Tray is on every head, so there's always somewhere for a scan to go.</summary>
    public bool IsShown => true;

    /// <summary>Whether a phone may use the page: the grant Settings ▸ Paired Devices gives phone by phone.</summary>
    public string? Grant => ScanGrant.GrantId;

    /// <summary>Never raised: the page is always offered.</summary>
    public event EventHandler? Changed
    {
        add { }
        remove { }
    }

    public DeckHub Hub { get; }

    /// <summary>A phone is on the Scan page now: only then is a phone offered as somewhere a photo can come from.</summary>
    public bool HasPhones => !this.connections.IsEmpty;

    /// <summary>A phone joined: it hears what's offered now, then whenever it changes. Joining again starts it over.</summary>
    internal void Join(IScanListener listener)
    {
        var connection = new Connection(listener);
        if (this.connections.TryRemove(listener.Id, out var before))
            before.Close();
        this.connections[listener.Id] = connection;
        connection.Post(this.View());
        connection.Start();
    }

    /// <summary>A phone's connection ended (it went, was revoked, its page was hidden, or the server stopped).</summary>
    internal void Leave(string id)
    {
        if (this.connections.TryRemove(id, out var connection))
            connection.Close();
    }

    /// <summary>
    /// A destination as a phone named it, kept to what there is: the tray, the photo asked for, or a place ready now; the
    /// tray for anything else.
    /// </summary>
    internal static string Checked(string? destination, IReadOnlyList<ScanPlace> places)
    {
        if (String.IsNullOrEmpty(destination) || destination.Length > ScanRoutes.MaxDestinationLength)
            return ScanRoutes.Tray;
        if (destination is ScanRoutes.Tray or ScanRoutes.Asked || places.Any(p => p.Id == destination))
            return destination;
        return ScanRoutes.Tray;
    }

    /// <summary>The phone won't take the photo asked for.</summary>
    internal void Decline() => this.desk.Decline();

    /// <summary>What a phone is offered now.</summary>
    internal ScanView View() => new(this.desk.ReadsText, this.desk.PhotoFor, this.desk.Places.ToArray(), MaxUpload);

    /// <summary>A photo was asked for or the ask went: every phone on the page hears it.</summary>
    void Refresh()
    {
        if (this.connections.IsEmpty)
            return;
        var view = this.View();
        foreach (var connection in this.connections.Values)
            connection.Post(view);
    }

    // ---------------------------------------------------------------------------------------------
    // Pictures
    // ---------------------------------------------------------------------------------------------

    /// <summary>Where phones' pictures land as they come in, before they're kept: only Notcho reads it.</summary>
    public string UploadFolder { get; }

    /// <summary>A name a phone may give a picture: short, letters, digits and dashes, so it's only ever a name.</summary>
    internal static bool IsId(string? id)
        => !String.IsNullOrEmpty(id) && id.Length <= ScanRoutes.MaxIdLength && id.All(c => Char.IsAsciiLetterOrDigit(c) || c == '-');

    /// <summary>
    /// A phone's picture coming in, to where it said (checked: the tray for anything that isn't a destination there is).
    /// <paramref name="save"/> writes it to the path it's given, once every byte is in; the phone hears it's being checked
    /// then, and, in the background (the call shouldn't wait on text being read), where it went, or that it wasn't a
    /// picture and was deleted. A picture that doesn't all come is never kept.
    /// </summary>
    internal async Task ReceiveAsync(string deviceId, string id, string? destination, Func<string, Task> save)
    {
        var path = Path.Combine(this.UploadFolder, Guid.NewGuid().ToString("N"));
        try
        {
            await save(path).ConfigureAwait(false);
        }
        catch
        {
            TryDelete(path);
            throw;
        }
        var checkedDestination = Checked(destination, this.desk.Places);
        this.Tell(deviceId, new ScanNews(id, ScanStates.Checking));
        this.LastScan = Task.Run(() => this.TakeAsync(deviceId, id, path, checkedDestination), CancellationToken.None);
    }

    /// <summary>The last picture's keeping and sending, for the tests to wait on.</summary>
    internal Task LastScan { get; private set; } = Task.CompletedTask;

    async Task TakeAsync(string deviceId, string id, string path, string destination)
    {
        ScanNews news;
        try
        {
            if (ScanFiles.ExtensionOf(path) is { } extension)
            {
                var kept = await this.desk.KeepAsync(path, extension).ConfigureAwait(false);
                news = await this.RouteAsync(id, kept, destination).ConfigureAwait(false);
            }
            else
            {
                this.logger.LogInformation("A phone's scan wasn't a picture, and was deleted");
                TryDelete(path);
                news = new ScanNews(id, ScanStates.Refused);
            }
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "A phone's scan couldn't be kept");
            TryDelete(path);
            news = new ScanNews(id, ScanStates.Refused);
        }
        this.Tell(deviceId, news);
    }

    /// <summary>
    /// A kept picture to where the phone said: the photo asked for while it's still asked for, a place while it's ready,
    /// and the File Tray otherwise, so a picture always ends up somewhere.
    /// </summary>
    async Task<ScanNews> RouteAsync(string id, string path, string destination)
    {
        if (destination == ScanRoutes.Asked && await this.desk.DeliverAsync(path).ConfigureAwait(false) is { } asker)
            return new ScanNews(id, ScanStates.Delivered, asker);
        if (destination is not (ScanRoutes.Tray or ScanRoutes.Asked) && await this.desk.OfferAsync(destination, path).ConfigureAwait(false))
            return new ScanNews(id, ScanStates.Sent, destination);
        var text = await this.desk.TrayAsync(path).ConfigureAwait(false);
        return new ScanNews(id, ScanStates.Tray, Text: text);
    }

    /// <summary>What became of a picture, to the phone that sent it (every connection it has open).</summary>
    void Tell(string deviceId, ScanNews news)
    {
        foreach (var connection in this.connections.Values.Where(c => c.DeviceId == deviceId))
            connection.Post(news);
    }

    static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Left in the upload folder, which only Notcho reads.
        }
    }

    /// <summary>
    /// One phone. What goes to it is a queue, in order (a view, then the news of each picture), each pushed once the one
    /// before has gone; there are only ever a few.
    /// </summary>
    sealed class Connection(IScanListener listener)
    {
        readonly Channel<object> outbox = Channel.CreateUnbounded<object>(new UnboundedChannelOptions { SingleReader = true });

        public string DeviceId => listener.DeviceId;

        public void Post(ScanView view) => this.outbox.Writer.TryWrite(view);

        public void Post(ScanNews news) => this.outbox.Writer.TryWrite(news);

        public void Start() => _ = Task.Run(this.PumpAsync);

        public void Close() => this.outbox.Writer.TryComplete();

        async Task PumpAsync()
        {
            await foreach (var message in this.outbox.Reader.ReadAllAsync())
            {
                try
                {
                    if (message is ScanView view)
                        await listener.ChangedAsync(view);
                    else if (message is ScanNews news)
                        await listener.ScannedAsync(news);
                }
                catch (Exception)
                {
                    // The phone's link went mid-push: a view comes again when it joins again.
                }
            }
        }
    }
}

/// <summary>One phone on the Scan page, as the module pushes to it: its hub connection (or the tests' memory).</summary>
interface IScanListener
{
    /// <summary>Its connection id.</summary>
    string Id { get; }

    /// <summary>The paired phone it is: a picture's news goes to the phone that sent it.</summary>
    string DeviceId { get; }

    Task ChangedAsync(ScanView view);

    Task ScannedAsync(ScanNews news);
}

/// <summary>
/// The scan hub: a new one for every call, in the hub server's DI (the Deck server's, which checked the phone and its
/// grant before it got here, and made its device the connection's user). Everything it does is the module's.
/// </summary>
sealed class ScanHub(ScanModule module, IHubContext<ScanHub> context) : UniversalHub<IScanHub>
{
    public Task Join()
    {
        module.Join(new Listener(this.Context.ConnectionId, this.Context.UserId ?? "", context));
        return Task.CompletedTask;
    }

    /// <summary>
    /// A picture: turned away before any of it is sent when its name isn't one (one bigger than
    /// <see cref="ScanModule.MaxUpload"/> the hub refuses before it gets here), else written into the module's folder as
    /// it comes and handed over once it's all in.
    /// </summary>
    public async Task Send(HubFile picture, string id, string destination)
    {
        if (!ScanModule.IsId(id))
            throw new HubException(ScanRoutes.BadId);
        await module.ReceiveAsync(this.Context.UserId ?? "", id, destination, path => picture.SaveTo(path));
    }

    public Task Decline()
    {
        module.Decline();
        return Task.CompletedTask;
    }

    public override Task OnDisconnectedAsync(HubConnection connection, HubDisconnect disconnect)
    {
        module.Leave(connection.Id);
        return Task.CompletedTask;
    }

    /// <summary>A phone's connection, pushed to through the hub's context (a hub itself lasts one call).</summary>
    sealed class Listener(string id, string deviceId, IHubContext<ScanHub> context) : IScanListener
    {
        public string Id => id;

        public string DeviceId => deviceId;

        public Task ChangedAsync(ScanView view) => context.Clients.Client(id).Changed(view);

        public Task ScannedAsync(ScanNews news) => context.Clients.Client(id).Scanned(news);
    }
}
