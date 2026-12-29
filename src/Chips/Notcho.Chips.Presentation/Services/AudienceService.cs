using Microsoft.Extensions.Logging;
using Notcho.Chips;
using Notcho.Deck.Server;
using Shiny;
using Shiny.Net.HttpServer.Ssh;

namespace Notcho.Services;

/// <summary>
/// The audience view: people in the room scan a code and follow the slides on their own phones, send questions and vote
/// in polls. Turned on from the Presentation tab or a deck key, never at launch, and off at quit. It runs its own
/// <see cref="AudienceServer"/> (nothing to do with the Deck's), optionally through a public link for people off this
/// network, and keeps <see cref="AudienceRoom.Address"/> to the address to give out: the public link while it's open.
/// </summary>
/// <remarks>
/// <see cref="Changed"/> is raised on the main thread, and at most a few times a second: a room voting at once would
/// otherwise build the tab again for every vote.
/// </remarks>
[Singleton(AsSelf = true)]
sealed class AudienceService : IAudienceShow, IAudienceSwitch, IAsyncDisposable
{
    /// <summary>The most often the tab hears of a change.</summary>
    static readonly TimeSpan Coalesce = TimeSpan.FromMilliseconds(400);

    /// <summary>How long the tunnel gets to open before it's given up on.</summary>
    static readonly TimeSpan TunnelTimeout = TimeSpan.FromSeconds(45);

    readonly PresenterShowService shows;
    readonly DesktopSettings settings;
    readonly IDispatcher dispatcher;
    readonly ILogger logger;
    readonly AudienceServer server;
    readonly PollLibrary polls;
    /// <summary>The saved polls already opened by their slide in the show running (<see cref="pollsShow"/>): asked once a show.</summary>
    readonly HashSet<string> openedBySlide = new(StringComparer.Ordinal);
    SlideShowSession? pollsShow;
    CancellationTokenSource? tunnelCancel;
    bool busy;
    int pending;

    /// <param name="lowerThirds">On air's lower third, to put a question on; none without it.</param>
    /// <param name="captions">Live captions, which the phones show while they're up.</param>
    /// <param name="phoneCaptions">The captions as the phones read them, each in its own language.</param>
    public AudienceService(PresenterShowService shows, AudienceRoom room, PollLibrary polls, DesktopSettings settings, IDispatcher dispatcher, ILoggerFactory loggers, Notcho.Services.AudiencePageLocalized pageStrings, CaptionsService captions, AudienceCaptions phoneCaptions, IEnumerable<IReactionPlayer>? players = null, IEnumerable<ILowerThird>? lowerThirds = null)
    {
        this.captions = captions;
        this.PhoneCaptions = phoneCaptions;
        // What's said goes to the phones only while they're shown captions (AudienceCaptions takes nothing while off).
        captions.PhraseSaid += (_, phrase) => phoneCaptions.Said(phrase);
        captions.WordsChanged += (_, _) => phoneCaptions.Hear(captions.Partial);
        captions.StatusChanged += (_, _) => this.FollowCaptions();
        this.reactions = players?.FirstOrDefault(p => p.CanPlay);
        this.lowerThird = lowerThirds?.FirstOrDefault();
        // Taken down (from On air, or by anyone): no question is on it any more.
        this.lowerThird?.Changed += (_, _) =>
        {
            if (this.lowerThird is { IsShowing: false })
                this.lowerThirdQuestion = null;
            this.Soon();
        };
        this.polls = polls;
        this.shows = shows;
        this.Room = room;
        this.settings = settings;
        this.dispatcher = dispatcher;
        this.logger = loggers.CreateLogger<AudienceService>();
        room.QuestionsOn = settings.PresentationAudienceQuestions;
        room.QuestionListOn = settings.PresentationAudienceQuestionList;
        room.ReactionsOn = this.ReactionsOn;
        // A reaction floats up the slide show's display, or the main one; the overlay takes it on its own thread.
        room.Reacted += (_, reaction) => this.reactions?.Play(reaction, shows.Screen?.Id);
        shows.Changed += (_, _) =>
        {
            this.ShowChanged?.Invoke(this, EventArgs.Empty);
            this.dispatcher.Dispatch(this.OpenPollOnSlide);
        };
        this.server = new AudienceServer(room, this, new AudiencePage(pageStrings), loggers, phoneCaptions);
        this.server.Changed += (_, _) =>
        {
            this.Room.SetAddress(this.JoinUrl);
            this.FollowCaptions();
            this.Soon();
        };
        room.Changed += (_, _) => this.Soon();
    }

    /// <summary>The questions, the poll and what's on screen.</summary>
    public AudienceRoom Room { get; }

    /// <summary>On or off, the address, the tunnel, a question, a vote or the screen changed. On the main thread.</summary>
    public event EventHandler? Changed;

    /// <summary>Notcho's own slide show can run on this head: the audience view follows only that.</summary>
    public bool IsAvailable => this.shows.CanPresent;

    public bool IsRunning => this.server.IsRunning;

    /// <summary>Starting or stopping: the switch waits.</summary>
    public bool IsBusy => this.busy;

    /// <summary>Why it couldn't start, or null.</summary>
    public string? Error => this.server.Error;

    /// <summary>A slide show is running, so the code can go on its screen.</summary>
    public bool ShowRuns => this.shows.Session != null;

    /// <summary>The address on this network, while it's on: this computer's address and the audience port.</summary>
    public string? LocalUrl
    {
        get
        {
            if (this.server.ListeningPort is not { } port)
                return null;
            var address = DeckNetwork.LanAddresses().FirstOrDefault()?.Address.ToString() ?? "localhost";
            return $"http://{address}:{port}/";
        }
    }

    public string? PublicUrl => this.server.TunnelState == QuickTunnelState.Connected ? this.server.PublicUrl : null;

    public QuickTunnelState TunnelState => this.server.TunnelState;

    /// <summary>The tunnel's trouble, in its own words, when it couldn't open or dropped.</summary>
    public string? TunnelError => this.server.TunnelError;

    /// <summary>The address to give out and put in the code: the public link while it's open, else this network's.</summary>
    public string? JoinUrl => this.IsRunning ? InvitePlan.Address(this.PublicUrl, this.LocalUrl) : null;

    /// <summary>What floats reactions up the screen (Draw's overlay); null where there's none, and the page has no buttons.</summary>
    readonly IReactionPlayer? reactions;

    /// <summary>This computer can show reactions.</summary>
    public bool CanShowReactions => this.reactions != null;

    /// <summary>People may send reactions, which float up the screen; the page hides its buttons when they can't.</summary>
    public bool ReactionsOn
    {
        get => this.reactions != null && this.settings.PresentationAudienceReactions;
        set
        {
            this.settings.PresentationAudienceReactions = value;
            this.Room.ReactionsOn = this.ReactionsOn;
        }
    }

    /// <summary>People may send questions; the page hides its box when they can't.</summary>
    public bool QuestionsOn
    {
        get => this.settings.PresentationAudienceQuestions;
        set
        {
            this.settings.PresentationAudienceQuestions = value;
            this.Room.QuestionsOn = value;
        }
    }

    /// <summary>The phones list the questions asked and upvote them; the page shows none when they can't.</summary>
    public bool QuestionListOn
    {
        get => this.settings.PresentationAudienceQuestionList;
        set
        {
            this.settings.PresentationAudienceQuestionList = value;
            this.Room.QuestionListOn = value;
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Captions on the phones
    // ---------------------------------------------------------------------------------------------

    readonly CaptionsService captions;

    /// <summary>The captions as the phones read them.</summary>
    public AudienceCaptions PhoneCaptions { get; }

    /// <summary>This computer shows live captions, so the phones can have them too.</summary>
    public bool CanCaption => this.captions.IsSupported;

    /// <summary>The phones show live captions while they're up, each in its own language.</summary>
    public bool CaptionsOn
    {
        get => this.settings.PresentationAudienceCaptions;
        set
        {
            this.settings.PresentationAudienceCaptions = value;
            this.FollowCaptions();
        }
    }

    /// <summary>
    /// The phones have captions while the audience view is on, captions are up and Settings lets them; any of those going,
    /// and every word the phones had goes with it.
    /// </summary>
    void FollowCaptions() => this.PhoneCaptions.SetOn(this.IsRunning && this.captions.IsOn && this.settings.PresentationAudienceCaptions);

    // ---------------------------------------------------------------------------------------------
    // A question as a lower third
    // ---------------------------------------------------------------------------------------------

    /// <summary>On air's lower third, or null where there's none.</summary>
    readonly ILowerThird? lowerThird;

    /// <summary>The question put on the lower third last, while it's still up.</summary>
    int? lowerThirdQuestion;

    /// <summary>A question can go on a lower third here (On air runs, on a head that floats its cards).</summary>
    public bool CanShowLowerThird => this.lowerThird is { IsAvailable: true };

    /// <summary>The question on the lower third now, by id; null when there's none, or it shows something else.</summary>
    public int? LowerThirdQuestion => this.lowerThird is { IsShowing: true } ? this.lowerThirdQuestion : null;

    /// <summary>
    /// Puts a question on the lower third (its words, and its asker's name or <paramref name="anonymous"/> under them), or
    /// takes it down if that question is on it already.
    /// </summary>
    public void ToggleLowerThird(AudienceQuestion question, string anonymous)
    {
        if (this.lowerThird is not { IsAvailable: true } card)
            return;
        if (this.LowerThirdQuestion == question.Id)
        {
            this.lowerThirdQuestion = null;
            card.Hide();
            Usage.Action("presentation.question.lowerthird", ("to", "off"));
        }
        else
        {
            // Set first: putting it up says it changed, and the card's built again knowing which it is.
            this.lowerThirdQuestion = question.Id;
            card.Show(question.Text, question.Name ?? anonymous);
            Usage.Action("presentation.question.lowerthird", ("to", "on"));
        }
        this.Soon();
    }

    // ---------------------------------------------------------------------------------------------

    /// <summary>Turns the audience view on (a fresh room: no questions, no poll) or off.</summary>
    public Task ToggleAsync() => this.IsRunning ? this.StopAsync() : this.StartAsync();

    public async Task StartAsync()
    {
        if (this.IsRunning || this.busy || !this.IsAvailable)
            return;
        this.busy = true;
        this.Soon();
        try
        {
            this.Room.Reset();
            this.Room.QuestionsOn = this.settings.PresentationAudienceQuestions;
            this.Room.QuestionListOn = this.settings.PresentationAudienceQuestionList;
            this.Room.ReactionsOn = this.ReactionsOn;
            await this.server.StartAsync();
        }
        catch (Exception ex)
        {
            this.logger.LogError(ex, "The audience view couldn't start");
        }
        finally
        {
            this.busy = false;
            this.Room.SetAddress(this.JoinUrl);
            this.Soon();
        }
    }

    public async Task StopAsync()
    {
        this.tunnelCancel?.Cancel();
        this.busy = true;
        this.Soon();
        try
        {
            await this.server.StopAsync();
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "The audience view didn't stop cleanly");
        }
        finally
        {
            this.busy = false;
            this.Room.SetAddress(null);
            this.Soon();
        }
    }

    /// <summary>The code on the slides, or the slides again; turning the audience view on first if it's off.</summary>
    public async Task ToggleCodeAsync()
    {
        if (!this.IsRunning)
        {
            await this.StartAsync();
            this.Room.ShowCode();
            return;
        }
        this.Room.ToggleCode();
    }

    /// <summary>Opens the public link, or closes it.</summary>
    public void ToggleTunnel()
    {
        if (this.TunnelState is QuickTunnelState.Stopped or QuickTunnelState.Failed)
            _ = this.OpenTunnelAsync();
        else
            _ = this.CloseTunnelAsync();
    }

    async Task OpenTunnelAsync()
    {
        if (!this.IsRunning)
            return;
        this.tunnelCancel?.Cancel();
        this.tunnelCancel?.Dispose();
        var cancel = new CancellationTokenSource(TunnelTimeout);
        this.tunnelCancel = cancel;
        try
        {
            await this.server.StartTunnelAsync(cancel.Token);
        }
        catch (Exception ex)
        {
            // Started with a discard: anything not caught here would be lost, and the tab left waiting on the link.
            this.logger.LogWarning(ex, "The audience view's public link couldn't open");
            await this.TryCloseTunnelAsync();
        }
        finally
        {
            this.Room.SetAddress(this.JoinUrl);
            this.Soon();
        }
    }

    async Task CloseTunnelAsync()
    {
        this.tunnelCancel?.Cancel();
        await this.TryCloseTunnelAsync();
        this.Room.SetAddress(this.JoinUrl);
        this.Soon();
    }

    async Task TryCloseTunnelAsync()
    {
        try
        {
            await this.server.StopTunnelAsync();
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "The audience view's public link couldn't close");
        }
    }

    /// <summary>A restored backup: whether questions are taken follows it at once.</summary>
    /// <summary>
    /// A saved poll that opens on the slide now on screen is loaded and opened, once in a show, while the audience view is
    /// on; nothing happens with it off (nobody could vote). The slide's poll takes the place of whatever poll there was.
    /// </summary>
    void OpenPollOnSlide()
    {
        var session = this.shows.Session;
        if (!ReferenceEquals(session, this.pollsShow))
        {
            this.pollsShow = session;
            this.openedBySlide.Clear();
        }
        if (session == null || !this.IsRunning || this.shows.Loaded is not { } deck || this.shows.Current is not { AtEnd: false } now)
            return;
        if (PollLibrary.ForSlide(this.polls.Polls, deck.Path, now.Slide, this.openedBySlide) is not { } poll)
            return;
        this.openedBySlide.Add(poll.Id);
        if (this.polls.Use(poll.Id, open: true))
            Usage.Action("presentation.poll.ask", ("from", "slide"));
    }

    public void ApplySettings()
    {
        this.Room.QuestionsOn = this.settings.PresentationAudienceQuestions;
        this.Room.QuestionListOn = this.settings.PresentationAudienceQuestionList;
        this.Room.ReactionsOn = this.ReactionsOn;
        this.FollowCaptions();
    }

    /// <summary>
    /// <see cref="Changed"/> on the main thread, once for however many changes come in <see cref="Coalesce"/>: a room
    /// voting together builds the tab again a few times, not once a vote.
    /// </summary>
    void Soon()
    {
        if (Interlocked.Exchange(ref this.pending, 1) == 1)
            return;
        this.dispatcher.DispatchDelayed(Coalesce, () =>
        {
            Interlocked.Exchange(ref this.pending, 0);
            this.Changed?.Invoke(this, EventArgs.Empty);
        });
    }

    // ---------------------------------------------------------------------------------------------
    // The show, as the audience server sees it
    // ---------------------------------------------------------------------------------------------

    event EventHandler? ShowChanged;

    event EventHandler? IAudienceShow.Changed
    {
        add => this.ShowChanged += value;
        remove => this.ShowChanged -= value;
    }

    AudienceSlide? IAudienceShow.Now()
        => this.shows.Current is { } show ? new AudienceSlide(show.DeckId, show.Title, show.Slide, show.Position, show.Count, show.Screen, show.AtEnd) : null;

    Task<byte[]?> IAudienceShow.PictureAsync(string deck, int slide, CancellationToken ct)
        => this.shows.Loaded is { } loaded && loaded.DeckId == deck
            ? loaded.Thumbnails.GetAsync(slide, AudienceServer.PictureWidth, ThumbnailFormat.Webp, ct)
            : Task.FromResult<byte[]?>(null);

    public async ValueTask DisposeAsync()
    {
        this.tunnelCancel?.Cancel();
        await this.server.DisposeAsync();
    }
}
