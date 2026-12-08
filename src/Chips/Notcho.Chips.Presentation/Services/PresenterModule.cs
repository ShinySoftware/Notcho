using System.Collections.Concurrent;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Notcho.Deck;
using Notcho.Deck.Modules;

namespace Notcho.Services;

/// <summary>
/// The Prompter page's Slides mode on the server (<c>/api/p/presenter</c>): a paired phone following Notcho's own slide
/// show and driving it, with pictures of its slides (<see cref="IDeckFiles"/>), and loading decks onto the computer: a
/// recent one, or one uploaded from the phone (<see cref="IDeckUploads"/>, off until the Presentation tab turns it on).
/// Each phone gets the show (or that none runs), the recents and the screen on connecting, and again whenever one of them
/// changes. Shown where the head can show a slide show.
/// </summary>
sealed class PresenterModule : IDeckPageModule, IDeckFiles, IDeckUploads
{
    /// <summary>The largest deck a phone may upload: decks with a few clips, at most five of them kept.</summary>
    public const long MaxUpload = 250L * 1024 * 1024;

    /// <summary>A command is a few dozen bytes; what goes out is kept to the latest of each kind by the module itself.</summary>
    static readonly DeckSocketOptions SocketOptions = new() { MaxFrame = 1024, Outbox = 32 };

    readonly IDeckPresenter presenter;
    readonly ILogger logger;
    readonly ConcurrentDictionary<Connection, byte> connections = new();

    public PresenterModule(DeckPresenter presenter, ILogger<PresenterModule> logger) : this((IDeckPresenter)presenter, logger)
    {
    }

    /// <summary>Over any <see cref="IDeckPresenter"/>: the tests' fake.</summary>
    internal PresenterModule(IDeckPresenter presenter, ILogger logger)
    {
        this.presenter = presenter;
        this.logger = logger;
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

    public DeckSocketOptions Socket => SocketOptions;

    /// <summary>The phones following the show now.</summary>
    public int Followers => this.connections.Count;

    public async Task RunAsync(IDeckPeer peer, CancellationToken closed)
    {
        var connection = new Connection(peer);
        this.connections[connection] = 0;
        connection.Post(this.Build(this.presenter.Snapshot()));
        var pump = connection.PumpAsync(closed);
        try
        {
            await foreach (var frame in peer.ReceiveAsync(PresenterJson.Default.PresenterDo))
            {
                if (PresenterCommand.From(frame) is { } command)
                    this.Do(command);
            }
        }
        finally
        {
            this.connections.TryRemove(connection, out _);
            connection.Close();
            await pump;
        }
    }

    /// <summary>
    /// A command, checked against the computer as it is: a go to kept to the deck (and only during a show), a recent deck
    /// or a display only if it's one the computer listed. Anything else is passed on; the show ignores what doesn't apply.
    /// </summary>
    void Do(PresenterCommand command)
    {
        var state = this.presenter.Snapshot();
        var checkedCommand = command.Action switch
        {
            PresenterAction.GoTo => state.Show is { Total: > 0 } show ? command with { Slide = Math.Clamp(command.Slide, 0, show.Total - 1) } : null,
            PresenterAction.OpenRecent => state.Recents.Any(r => r.Id == command.Recent) ? command : null,
            PresenterAction.Display => command.Display == "" || state.Screen.Displays.Any(d => d.Id == command.Display) ? command : null,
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
        var frames = this.Build(this.presenter.Snapshot());
        foreach (var connection in this.connections.Keys)
            connection.Post(frames);
    }

    /// <summary>The three frames every phone keeps up to date: the show (or idle), the recents, the screen.</summary>
    FrameSet Build(PresenterState state)
    {
        var notesOn = this.presenter.NotesOnPhones;
        var main = state.Show is { } show
            ? new PresenterFrame(PresenterMessages.Show, Show: notesOn ? show : show with { Notes = null }, NotesOff: !notesOn)
            : new PresenterFrame(PresenterMessages.Idle, Loaded: state.Loaded, NotesOff: !notesOn, Problem: state.Problem);
        var recents = new PresenterFrame(PresenterMessages.Recents, Items: state.Recents, Uploads: this.presenter.UploadsFromPhones, MaxUpload: MaxUpload);
        var screen = new PresenterFrame(PresenterMessages.Screen, Screen: state.Screen);
        return new FrameSet(main, recents, screen);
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

    /// <summary>What became of an upload, to the phone that sent it (every socket it has open).</summary>
    void Tell(string deviceId, PresenterUploadView upload)
    {
        var frame = new PresenterFrame(PresenterMessages.Upload, Upload: upload);
        foreach (var connection in this.connections.Keys.Where(c => c.DeviceId == deviceId))
            connection.Send(frame);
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

    /// <summary>The three kinds of frame a phone keeps the latest of.</summary>
    sealed record FrameSet(PresenterFrame Main, PresenterFrame Recents, PresenterFrame Screen);

    /// <summary>
    /// One phone. What waits to go to it is three slots (the show or idle, the recents, the screen), each replaced by the
    /// next of its kind, so a phone that falls behind skips to now; upload news is queued, since each says something new.
    /// A slot whose frame is what the phone already has isn't sent again.
    /// </summary>
    sealed class Connection(IDeckPeer peer)
    {
        /// <summary>Rung when anything waits; one ring covers any number of changes before the pump wakes.</summary>
        readonly Channel<bool> wake = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });
        readonly Queue<PresenterFrame> news = new();
        PresenterFrame? main;
        PresenterFrame? recents;
        PresenterFrame? screen;
        FrameSet? sent;

        public string DeviceId => peer.DeviceId;

        public void Post(FrameSet frames)
        {
            lock (this)
            {
                this.main = frames.Main;
                this.recents = frames.Recents;
                this.screen = frames.Screen;
            }
            this.wake.Writer.TryWrite(true);
        }

        public void Send(PresenterFrame frame)
        {
            lock (this)
                this.news.Enqueue(frame);
            this.wake.Writer.TryWrite(true);
        }

        public void Close() => this.wake.Writer.TryComplete();

        public async Task PumpAsync(CancellationToken closed)
        {
            try
            {
                await foreach (var _ in this.wake.Reader.ReadAllAsync(closed))
                {
                    foreach (var frame in this.Take())
                        await peer.SendAsync(frame, PresenterJson.Default.PresenterFrame);
                }
            }
            catch (OperationCanceledException)
            {
                // The phone went, was revoked, or the server stopped.
            }
        }

        /// <summary>What's waiting and new to the phone, the show first, emptying the slots.</summary>
        List<PresenterFrame> Take()
        {
            lock (this)
            {
                var last = this.sent;
                var frames = new List<PresenterFrame>();
                if (this.main is { } m && !Same(m, last?.Main))
                    frames.Add(m);
                if (this.recents is { } r && !Same(r, last?.Recents))
                    frames.Add(r);
                if (this.screen is { } s && !Same(s, last?.Screen))
                    frames.Add(s);
                this.sent = new FrameSet(this.main ?? last?.Main!, this.recents ?? last?.Recents!, this.screen ?? last?.Screen!);
                this.main = null;
                this.recents = null;
                this.screen = null;
                while (this.news.TryDequeue(out var frame))
                    frames.Add(frame);
                return frames;
            }
        }

        /// <summary>The same frame as the last of its kind: compared as the phone would get them.</summary>
        static bool Same(PresenterFrame frame, PresenterFrame? last)
            => last != null && System.Text.Json.JsonSerializer.Serialize(frame, PresenterJson.Default.PresenterFrame) == System.Text.Json.JsonSerializer.Serialize(last, PresenterJson.Default.PresenterFrame);
    }
}
