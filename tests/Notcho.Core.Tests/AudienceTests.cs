using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Notcho.Chips;
using Notcho.Services;
using Shiny.Net.HttpServer.Testing;

namespace Notcho.Core.Tests;

/// <summary>
/// The Presentation chip's audience view without a screen: the room's rules (one vote a phone, polls only while open,
/// questions tidied, capped and held to their pace) and the audience server's routes, driven in memory as a phone would.
/// </summary>
public class AudienceTests
{
    const string Phone = "phone-aaaaaaaaaaaaaaaa";
    const string OtherPhone = "phone-bbbbbbbbbbbbbbbb";
    const string Address = "192.168.1.20";

    static (AudienceRoom Room, Clock Clock) Room()
    {
        var clock = new Clock();
        var room = new AudienceRoom(clock);
        room.SetAddress("http://192.168.1.2:47920/");
        return (room, clock);
    }

    static string PhoneNumber(int n) => $"phone-{n:D16}";

    // ---------------------------------------------------------------------------------------------
    // Polls
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void EachPhoneVotesOnceAndTheVotesAreTallied()
    {
        var (room, _) = Room();
        Assert.Equal(PollProblem.None, room.CreatePoll("Tabs or spaces?", ["Tabs", "Spaces", ""]));
        room.OpenPoll();
        var poll = room.Poll!;
        Assert.Equal(["Tabs", "Spaces"], poll.Options);

        Assert.Equal(VoteResult.Counted, room.Vote(Phone, Address, poll.Id, 1));
        Assert.Equal(VoteResult.AlreadyVoted, room.Vote(Phone, Address, poll.Id, 0));
        Assert.Equal(VoteResult.Counted, room.Vote(OtherPhone, "10.0.0.9", poll.Id, 1));
        Assert.Equal(VoteResult.Counted, room.Vote(PhoneNumber(3), "10.0.0.10", poll.Id, 0));

        var tally = room.Poll!;
        Assert.Equal([1, 2], tally.Counts);
        Assert.Equal(3, tally.Total);
        Assert.Equal([1], room.VotedFor(Phone)!);
        Assert.Null(room.VotedFor(PhoneNumber(9)));
    }

    [Fact]
    public void VotesCountOnlyWhileThePollIsOpen()
    {
        var (room, _) = Room();
        room.CreatePoll("Lunch?", ["Tacos", "Nachos"]);
        var id = room.Poll!.Id;
        Assert.Equal(VoteResult.NotOpen, room.Vote(Phone, Address, id, 0));

        room.OpenPoll();
        Assert.Equal(VoteResult.Counted, room.Vote(Phone, Address, id, 0));
        room.ClosePoll();
        Assert.Equal(VoteResult.NotOpen, room.Vote(OtherPhone, Address, id, 0));

        // Opened again, the votes already cast are kept, and still one each.
        room.OpenPoll();
        Assert.Equal(VoteResult.AlreadyVoted, room.Vote(Phone, Address, id, 1));
        Assert.Equal(VoteResult.Counted, room.Vote(OtherPhone, Address, id, 1));
        Assert.Equal([1, 1], room.Poll!.Counts);

        // A vote for an old poll, an option that isn't there, or from a made-up id is never counted.
        Assert.Equal(VoteResult.NotOpen, room.Vote(PhoneNumber(5), Address, "p0", 0));
        Assert.Equal(VoteResult.NoSuchOption, room.Vote(PhoneNumber(5), Address, id, 2));
        Assert.Equal(VoteResult.BadClient, room.Vote("short", Address, id, 0));
        Assert.Equal(VoteResult.BadClient, room.Vote("<script>alert(1)</script>xxxxxxx", Address, id, 0));
    }

    [Fact]
    public void ANewPollTakesThePlaceOfTheOldOneAndItsVotes()
    {
        var (room, _) = Room();
        room.CreatePoll("One?", ["A", "B"]);
        room.OpenPoll();
        room.Vote(Phone, Address, room.Poll!.Id, 0);
        room.TogglePollOnScreen();
        Assert.Equal(AudienceScreen.Poll, room.Screen);

        room.CreatePoll("Two?", ["C", "D"]);
        Assert.Equal(PollState.Ready, room.Poll!.State);
        Assert.Equal(0, room.Poll.Total);
        Assert.Null(room.VotedFor(Phone));
        Assert.Equal(AudienceScreen.None, room.Screen);
    }

    [Fact]
    public void OneAddressCastsOnlyItsShareOfAPoll()
    {
        var (room, _) = Room();
        room.CreatePoll("Stuffed?", ["Yes", "No"]);
        room.OpenPoll();
        var id = room.Poll!.Id;
        foreach (var n in Enumerable.Range(0, AudienceRoom.VotesPerAddress))
            Assert.Equal(VoteResult.Counted, room.Vote(PhoneNumber(n), Address, id, 0));
        Assert.Equal(VoteResult.TooMany, room.Vote(PhoneNumber(1000), Address, id, 0));
        Assert.Equal(VoteResult.Counted, room.Vote(PhoneNumber(1001), "10.0.0.1", id, 1));
    }

    [Theory]
    [InlineData("", 2, PollProblem.NoQuestion)]
    [InlineData("Q?", 1, PollProblem.TooFewOptions)]
    [InlineData("Q?", 7, PollProblem.TooManyOptions)]
    [InlineData("Q?", 2, PollProblem.None)]
    [InlineData("Q?", 6, PollProblem.None)]
    public void APollNeedsAQuestionAndTwoToSixOptions(string question, int options, PollProblem expected)
        => Assert.Equal(expected, AudienceRoom.Check(question, Enumerable.Range(1, options).Select(n => $"Option {n}")));

    [Fact]
    public void APollTooLongIsRefused()
    {
        Assert.Equal(PollProblem.TooLong, AudienceRoom.Check(new string('q', AudienceRoom.MaxPollQuestion + 1), ["A", "B"]));
        Assert.Equal(PollProblem.TooLong, AudienceRoom.Check("Q?", ["A", new string('b', AudienceRoom.MaxOption + 1)]));
    }

    // ---------------------------------------------------------------------------------------------
    // Questions
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void AQuestionIsTidiedAndCapped()
    {
        var (room, _) = Room();
        Assert.Equal(AskResult.Sent, room.Ask(Phone, Address, "  Ada\u0000 ", "Why\n\n  <b>nachos</b>?\t"));
        var asked = room.Questions.Single();
        Assert.Equal("Ada", asked.Name);
        // Kept as typed, tags and all: the page and the views write it as text, never as markup.
        Assert.Equal("Why <b>nachos</b>?", asked.Text);
        Assert.Equal(QuestionState.New, asked.State);

        Assert.Equal(AskResult.Empty, room.Ask(OtherPhone, Address, null, " \n\t "));
        Assert.Equal(AskResult.TooLong, room.Ask(OtherPhone, Address, null, new string('x', AudienceRoom.MaxQuestion + 1)));
        Assert.Equal(AskResult.TooLong, room.Ask(OtherPhone, Address, new string('n', AudienceRoom.MaxName + 1), "Hi?"));
        Assert.Equal(AskResult.BadClient, room.Ask(null, Address, null, "Hi?"));
        Assert.Equal(AskResult.Sent, room.Ask(OtherPhone, Address, "", new string('x', AudienceRoom.MaxQuestion)));
        Assert.Null(room.Questions[1].Name);
    }

    [Fact]
    public void QuestionsAreRefusedWhenTurnedOffOrTheViewIsOff()
    {
        var (room, _) = Room();
        room.QuestionsOn = false;
        Assert.Equal(AskResult.Off, room.Ask(Phone, Address, null, "Hello?"));
        room.QuestionsOn = true;
        room.SetAddress(null);
        Assert.Equal(AskResult.Off, room.Ask(Phone, Address, null, "Hello?"));
    }

    [Fact]
    public void APhoneAsksAtItsOwnPace()
    {
        var (room, clock) = Room();
        Assert.Equal(AskResult.Sent, room.Ask(Phone, Address, null, "One?"));
        Assert.Equal(AskResult.TooSoon, room.Ask(Phone, Address, null, "Two?"));
        // Another phone isn't held up by the first.
        Assert.Equal(AskResult.Sent, room.Ask(OtherPhone, Address, null, "Mine?"));

        foreach (var n in Enumerable.Range(2, AudienceRoom.QuestionsPerPhone - 1))
        {
            clock.Advance(AudienceRoom.QuestionGap);
            Assert.Equal(AskResult.Sent, room.Ask(Phone, Address, null, $"Question {n}?"));
        }
        // Five in ten minutes, however spaced.
        clock.Advance(AudienceRoom.QuestionGap);
        Assert.Equal(AskResult.TooSoon, room.Ask(Phone, Address, null, "Six?"));
        clock.Advance(AudienceRoom.QuestionWindow);
        Assert.Equal(AskResult.Sent, room.Ask(Phone, Address, null, "Later?"));
    }

    [Fact]
    public void OneAddressSendsOnlySoManyAMinute()
    {
        var (room, clock) = Room();
        foreach (var n in Enumerable.Range(0, AudienceRoom.SendsPerAddressPerMinute))
            Assert.Equal(AskResult.Sent, room.Ask(PhoneNumber(n), Address, null, "Q?"));
        Assert.Equal(AskResult.TooSoon, room.Ask(PhoneNumber(999), Address, null, "Q?"));
        Assert.Equal(AskResult.Sent, room.Ask(PhoneNumber(998), "10.0.0.2", null, "Q?"));
        clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(AskResult.Sent, room.Ask(PhoneNumber(999), Address, null, "Q?"));
    }

    [Fact]
    public void ARoomFullOfQuestionsSaysSo()
    {
        var (room, clock) = Room();
        foreach (var n in Enumerable.Range(0, AudienceRoom.MaxQuestions))
        {
            if (n % AudienceRoom.SendsPerAddressPerMinute == 0)
                clock.Advance(TimeSpan.FromMinutes(1));
            Assert.Equal(AskResult.Sent, room.Ask(PhoneNumber(n), Address, null, "Q?"));
        }
        Assert.Equal(AskResult.Full, room.Ask(PhoneNumber(10_000), "10.9.9.9", null, "Q?"));
    }

    [Fact]
    public void QuestionsAreAnsweredShownAndDismissed()
    {
        var (room, _) = Room();
        room.Ask(Phone, Address, null, "First?");
        room.Ask(OtherPhone, Address, null, "Second?");
        var first = room.Questions[0].Id;
        Assert.Equal(2, room.NewQuestions);

        room.Answer(first);
        Assert.Equal(1, room.NewQuestions);
        Assert.Equal(QuestionState.Answered, room.Questions[0].State);

        room.ShowQuestion(first);
        Assert.Equal(AudienceScreen.Question, room.Screen);
        Assert.Equal("First?", room.ShownQuestion!.Text);

        // Dismissed, it leaves the list and the screen.
        room.Dismiss(first);
        Assert.Single(room.Questions);
        Assert.Equal(AudienceScreen.None, room.Screen);
    }

    // ---------------------------------------------------------------------------------------------
    // The screen
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void TheCodeGoesUpOnlyWhileTheViewIsOnAndEscTakesItDown()
    {
        var room = new AudienceRoom(new Clock());
        room.ToggleCode();
        Assert.Equal(AudienceScreen.None, room.Screen);

        room.SetAddress("http://192.168.1.2:47920/");
        room.ToggleCode();
        Assert.Equal(AudienceScreen.Code, room.Screen);
        // Esc is the overlay's first; only the next one reaches the show.
        Assert.True(room.DismissOnKey("Escape"));
        Assert.Equal(AudienceScreen.None, room.Screen);
        Assert.False(room.DismissOnKey("Escape"));

        room.ShowCode();
        Assert.False(room.DismissOnKey("Right"));
        room.SetAddress(null);
        Assert.Equal(AudienceScreen.None, room.Screen);
    }

    // ---------------------------------------------------------------------------------------------
    // The server
    // ---------------------------------------------------------------------------------------------

    sealed class FakeShow : IAudienceShow
    {
        public AudienceSlide? Slide { get; set; }

        public static readonly byte[] Picture = [.. "RIFF"u8, 0, 0, 0, 0, .. "WEBPVP8 "u8];

        public AudienceSlide? Now() => this.Slide;

        public Task<byte[]?> PictureAsync(string deck, int slide, CancellationToken ct) => Task.FromResult<byte[]?>(Picture);

        public event EventHandler? Changed;

        public void Move(AudienceSlide? slide)
        {
            this.Slide = slide;
            this.Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    static (TestHttpServer App, AudienceServer Server, AudienceRoom Room, FakeShow Show) Serve()
    {
        var (room, _) = Room();
        var show = new FakeShow();
        var server = new AudienceServer(room, show, new AudiencePage(new AudiencePageLocalized(Strings.For<AudiencePage>())));
        var app = TestHttpServer.Create(server.Configure);
        return (app, server, room, show);
    }

    static readonly AudienceSlide Third = new("deck1", "Talk", 2, 3, 10, ShowScreen.Slide, false);

    static Task<HttpResponseMessage> Send(HttpClient client, string path, string json, bool header = true)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        if (header)
            request.Headers.Add(AudienceServer.RequestHeader, "1");
        return client.SendAsync(request);
    }

    static async Task<JsonElement> Json(HttpResponseMessage response) => JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;

    [Fact]
    public async Task ThePageIsServedInTheVisitorsLanguageUnderAStrictPolicy()
    {
        var (app, _, _, _) = Serve();
        await using var _app = app;

        var english = await app.Client.GetAsync("/");
        Assert.Equal(HttpStatusCode.OK, english.StatusCode);
        var html = await english.Content.ReadAsStringAsync();
        Assert.Contains("Follow along", html);
        Assert.Contains("id=\"strings\"", html);
        var policy = english.Headers.GetValues("Content-Security-Policy").Single();
        Assert.Contains("default-src 'none'", policy);
        Assert.Contains("script-src 'self'", policy);
        Assert.Contains("frame-ancestors 'none'", policy);

        var request = new HttpRequestMessage(HttpMethod.Get, "/");
        request.Headers.AcceptLanguage.Add(new StringWithQualityHeaderValue("fr-FR"));
        var french = await (await app.Client.SendAsync(request)).Content.ReadAsStringAsync();
        Assert.Contains("lang=\"fr\"", french);
        Assert.Contains("Suivez la présentation", WebUtility.HtmlDecode(french));

        foreach (var asset in new[] { "/a/audience.js", "/a/audience.css", "/a/lilita.woff2", "/a/hat.svg" })
            Assert.Equal(HttpStatusCode.OK, (await app.Client.GetAsync(asset)).StatusCode);
    }

    [Fact]
    public async Task OnlyTheAudienceRoutesAreThere()
    {
        var (app, _, _, _) = Serve();
        await using var _app = app;
        Assert.Equal(HttpStatusCode.NotFound, (await app.Client.GetAsync("/api/deck")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await app.Client.GetAsync("/api/notes")).StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await app.Client.PutAsync("/api/question", new StringContent("{}"))).StatusCode);
    }

    [Fact]
    public async Task TheStateFollowsTheShowWithoutItsNotes()
    {
        var (app, _, _, show) = Serve();
        await using var _app = app;

        var waiting = await Json(await app.Client.GetAsync("/api/state"));
        Assert.False(waiting.GetProperty("live").GetBoolean());
        Assert.Equal(JsonValueKind.Null, waiting.GetProperty("title").ValueKind);

        show.Move(Third);
        var state = await Json(await app.Client.GetAsync("/api/state"));
        Assert.True(state.GetProperty("live").GetBoolean());
        Assert.Equal("Talk", state.GetProperty("title").GetString());
        Assert.Equal(3, state.GetProperty("position").GetInt32());
        Assert.Equal(10, state.GetProperty("count").GetInt32());
        Assert.Equal("slide", state.GetProperty("screen").GetString());
        var names = state.EnumerateObject().Select(p => p.Name).ToList();
        Assert.DoesNotContain("notes", names);
        Assert.DoesNotContain("next", names);

        show.Move(Third with { Screen = ShowScreen.Black });
        Assert.Equal("black", (await Json(await app.Client.GetAsync("/api/state"))).GetProperty("screen").GetString());
    }

    [Fact]
    public async Task AStateRequestWaitsForTheNextChange()
    {
        var (app, server, room, _) = Serve();
        await using var _app = app;
        var version = server.Version;

        var asking = app.Client.GetAsync($"/api/state?since={version}");
        await Task.Delay(200);
        Assert.False(asking.IsCompleted);

        room.QuestionsOn = false;
        var state = await Json(await asking.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.True(state.GetProperty("version").GetInt64() > version);
        Assert.False(state.GetProperty("questions").GetBoolean());
    }

    [Fact]
    public async Task OnlyTheSlideOnScreenHasAPicture()
    {
        var (app, _, _, show) = Serve();
        await using var _app = app;
        Assert.Equal(HttpStatusCode.NotFound, (await app.Client.GetAsync("/api/slide/deck1/2")).StatusCode);

        show.Move(Third);
        var picture = await app.Client.GetAsync("/api/slide/deck1/2");
        Assert.Equal(HttpStatusCode.OK, picture.StatusCode);
        Assert.Equal("image/webp", picture.Content.Headers.ContentType!.MediaType);

        // Never a slide ahead, another deck's, or anything while the screen is black.
        Assert.Equal(HttpStatusCode.NotFound, (await app.Client.GetAsync("/api/slide/deck1/3")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await app.Client.GetAsync("/api/slide/other/2")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await app.Client.GetAsync("/api/slide/deck1/x")).StatusCode);
        show.Move(Third with { Screen = ShowScreen.Black });
        Assert.Equal(HttpStatusCode.NotFound, (await app.Client.GetAsync("/api/slide/deck1/2")).StatusCode);
    }

    [Fact]
    public async Task AQuestionNeedsThePagesHeaderAndASmallBody()
    {
        var (app, _, room, _) = Serve();
        await using var _app = app;

        var body = $"{{\"client\":\"{Phone}\",\"name\":\"Ada\",\"text\":\"Why nachos?\"}}";
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(app.Client, "/api/question", body, header: false)).StatusCode);
        Assert.Empty(room.Questions);

        Assert.Equal(HttpStatusCode.NoContent, (await Send(app.Client, "/api/question", body)).StatusCode);
        Assert.Equal("Why nachos?", room.Questions.Single().Text);

        var again = await Send(app.Client, "/api/question", body);
        Assert.Equal(HttpStatusCode.TooManyRequests, again.StatusCode);
        Assert.Equal("tooSoon", (await Json(again)).GetProperty("error").GetString());

        var huge = $"{{\"client\":\"{OtherPhone}\",\"text\":\"{new string('x', AudienceServer.MaxBody)}\"}}";
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await Send(app.Client, "/api/question", huge)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(app.Client, "/api/question", "not json")).StatusCode);
    }

    [Fact]
    public void AReactionIsTakenOnlyWhileTheViewIsOnAndReactionsAre()
    {
        var (room, _) = Room();
        var heard = new List<AudienceReaction>();
        room.Reacted += (_, r) => heard.Add(r);
        Assert.Equal(ReactResult.Sent, room.React(Phone, Address, AudienceReaction.Clap));
        Assert.Equal(ReactResult.BadClient, room.React("nope", Address, AudienceReaction.Clap));
        room.ReactionsOn = false;
        Assert.Equal(ReactResult.Off, room.React(Phone, Address, AudienceReaction.Heart));
        room.ReactionsOn = true;
        room.SetAddress(null);
        Assert.Equal(ReactResult.Off, room.React(Phone, Address, AudienceReaction.Heart));
        Assert.Equal([AudienceReaction.Clap], heard);
    }

    [Fact]
    public void ReactionsAreHeldToAFewASecond_FromAPhoneAndFromAnAddress()
    {
        var (room, clock) = Room();
        var sent = Enumerable.Range(0, 10).Count(_ => room.React(Phone, Address, AudienceReaction.Heart) == ReactResult.Sent);
        Assert.Equal(AudienceRoom.ReactionsPerPhonePerSecond, sent);
        // A crowd on one network shares the address's share.
        var crowd = Enumerable.Range(1, 30).Count(n => room.React(PhoneNumber(n), Address, AudienceReaction.Clap) == ReactResult.Sent);
        Assert.Equal(AudienceRoom.ReactionsPerAddressPerSecond - AudienceRoom.ReactionsPerPhonePerSecond, crowd);
        clock.Advance(TimeSpan.FromSeconds(1.1));
        Assert.Equal(ReactResult.Sent, room.React(Phone, Address, AudienceReaction.Heart));
    }

    [Fact]
    public async Task AReactionGoesByItsNameAlone_AndTheStateSaysWhetherTheyreTaken()
    {
        var (app, server, room, _) = Serve();
        await using var _app = app;
        var heard = new List<AudienceReaction>();
        room.Reacted += (_, r) => heard.Add(r);

        Assert.Equal(HttpStatusCode.Forbidden, (await Send(app.Client, "/api/react", $"{{\"client\":\"{Phone}\",\"reaction\":\"wow\"}}", header: false)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Send(app.Client, "/api/react", $"{{\"client\":\"{Phone}\",\"reaction\":\"wow\"}}")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(app.Client, "/api/react", $"{{\"client\":\"{Phone}\",\"reaction\":\"<b>hi</b>\"}}")).StatusCode);
        Assert.Equal([AudienceReaction.Wow], heard);
        Assert.True(server.State(Phone).Reactions);
        room.ReactionsOn = false;
        Assert.False(server.State(Phone).Reactions);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(app.Client, "/api/react", $"{{\"client\":\"{Phone}\",\"reaction\":\"wow\"}}")).StatusCode);
    }

    [Fact]
    public async Task AVoteIsCountedOnceAndShownToTheAudience()
    {
        var (app, _, room, _) = Serve();
        await using var _app = app;
        room.CreatePoll("Lunch?", ["Tacos", "Nachos"]);

        // Ready but not open: not shown, and not voted in.
        var before = await Json(await app.Client.GetAsync($"/api/state?client={Phone}"));
        Assert.Equal(JsonValueKind.Null, before.GetProperty("poll").ValueKind);
        var id = room.Poll!.Id;
        var vote = $"{{\"client\":\"{Phone}\",\"poll\":\"{id}\",\"option\":1}}";
        Assert.Equal(HttpStatusCode.Conflict, (await Send(app.Client, "/api/vote", vote)).StatusCode);

        room.OpenPoll();
        Assert.Equal(HttpStatusCode.NoContent, (await Send(app.Client, "/api/vote", vote)).StatusCode);
        var twice = await Send(app.Client, "/api/vote", vote);
        Assert.Equal(HttpStatusCode.Conflict, twice.StatusCode);
        Assert.Equal("already", (await Json(twice)).GetProperty("error").GetString());

        var poll = (await Json(await app.Client.GetAsync($"/api/state?client={Phone}"))).GetProperty("poll");
        Assert.True(poll.GetProperty("open").GetBoolean());
        Assert.Equal([1], poll.GetProperty("voted").EnumerateArray().Select(v => v.GetInt32()));
        Assert.Equal([0, 1], poll.GetProperty("counts").EnumerateArray().Select(c => c.GetInt32()));
        var someoneElse = (await Json(await app.Client.GetAsync($"/api/state?client={OtherPhone}"))).GetProperty("poll");
        Assert.Equal(JsonValueKind.Null, someoneElse.GetProperty("voted").ValueKind);
    }

    // ---------------------------------------------------------------------------------------------
    // The room's questions, upvoted
    // ---------------------------------------------------------------------------------------------

    static int AskOne(AudienceRoom room, Clock clock, string phone, string text, string? name = null)
    {
        Assert.Equal(AskResult.Sent, room.Ask(phone, $"10.1.{phone.Length}.{text.Length}", name, text));
        clock.Advance(TimeSpan.FromSeconds(1));
        return room.Questions.Last().Id;
    }

    [Fact]
    public void EachPhoneUpvotesAQuestionOnce_AndMayTakeItBack()
    {
        var (room, clock) = Room();
        var id = AskOne(room, clock, Phone, "Why nachos?");

        Assert.Equal(UpvoteResult.Counted, room.Upvote(OtherPhone, Address, id));
        Assert.Equal(UpvoteResult.Counted, room.Upvote(OtherPhone, Address, id));
        Assert.Equal(1, room.Questions.Single().Votes);
        Assert.Contains(id, room.UpvotedBy(OtherPhone));
        Assert.Empty(room.UpvotedBy(Phone));

        Assert.Equal(UpvoteResult.Counted, room.Upvote(OtherPhone, Address, id, up: false));
        Assert.Equal(0, room.Questions.Single().Votes);
        Assert.Empty(room.UpvotedBy(OtherPhone));
        // Taking back what was never given changes nothing.
        Assert.Equal(UpvoteResult.Counted, room.Upvote(Phone, Address, id, up: false));
        Assert.Equal(0, room.Questions.Single().Votes);

        Assert.Equal(UpvoteResult.BadClient, room.Upvote("short", Address, id));
        Assert.Equal(UpvoteResult.NoSuchQuestion, room.Upvote(Phone, Address, 999));
    }

    [Fact]
    public void UpvotesAreTakenOnlyOnWaitingQuestions_WhileTheyreListedAndTaken()
    {
        var (room, clock) = Room();
        var id = AskOne(room, clock, Phone, "First?");
        var other = AskOne(room, clock, OtherPhone, "Second?");

        room.Answer(id);
        Assert.Equal(UpvoteResult.Answered, room.Upvote(PhoneNumber(1), Address, id));
        room.Dismiss(other);
        Assert.Equal(UpvoteResult.NoSuchQuestion, room.Upvote(PhoneNumber(1), Address, other));

        var third = AskOne(room, clock, PhoneNumber(2), "Third?");
        room.QuestionListOn = false;
        Assert.Equal(UpvoteResult.Off, room.Upvote(PhoneNumber(1), Address, third));
        room.QuestionListOn = true;
        room.QuestionsOn = false;
        Assert.Equal(UpvoteResult.Off, room.Upvote(PhoneNumber(1), Address, third));
        room.QuestionsOn = true;
        room.SetAddress(null);
        Assert.Equal(UpvoteResult.Off, room.Upvote(PhoneNumber(1), Address, third));
    }

    [Fact]
    public void UpvotesHaveAShareOfTheirOwn_FromAPhoneAndFromAnAddress()
    {
        var (room, clock) = Room();
        var ids = Enumerable.Range(0, 3).Select(n => AskOne(room, clock, PhoneNumber(100 + n), $"Question {n}?")).ToList();

        // One address shares its phones' upvotes of a question, as it shares a poll's votes.
        var crowd = Enumerable.Range(1, AudienceRoom.UpvotesPerAddress + 10).Count(n => room.Upvote(PhoneNumber(n), Address, ids[0]) == UpvoteResult.Counted);
        Assert.Equal(AudienceRoom.UpvotesPerAddress, crowd);
        Assert.Equal(UpvoteResult.Counted, room.Upvote(PhoneNumber(500), "10.9.9.9", ids[0]));

        // A phone toggling over and over is held to its own pace.
        var toggles = Enumerable.Range(0, AudienceRoom.UpvotesPerPhonePerMinute + 10).Select(n => room.Upvote(OtherPhone, "10.8.8.8", ids[1], up: n % 2 == 0)).ToList();
        Assert.Equal(AudienceRoom.UpvotesPerPhonePerMinute, toggles.TakeWhile(r => r == UpvoteResult.Counted).Count());
        Assert.Equal(UpvoteResult.TooMany, toggles[AudienceRoom.UpvotesPerPhonePerMinute]);

        // None of it took from the questions' or the reactions' share.
        clock.Advance(AudienceRoom.QuestionGap);
        Assert.Equal(AskResult.Sent, room.Ask(OtherPhone, "10.8.8.8", null, "Still asking?"));
        Assert.Equal(ReactResult.Sent, room.React(PhoneNumber(1), Address, AudienceReaction.Clap));
        clock.Advance(TimeSpan.FromMinutes(1.1));
        Assert.Equal(UpvoteResult.Counted, room.Upvote(OtherPhone, "10.8.8.8", ids[2]));
    }

    [Fact]
    public void TheListGoesByUpvotes_ThenTheNewest_WithAnsweredOnesLast()
    {
        var (room, clock) = Room();
        var old = AskOne(room, clock, PhoneNumber(1), "Old?");
        var popular = AskOne(room, clock, PhoneNumber(2), "Popular?");
        var answered = AskOne(room, clock, PhoneNumber(3), "Answered?");
        var fresh = AskOne(room, clock, PhoneNumber(4), "Fresh?");
        foreach (var n in Enumerable.Range(10, 3))
            room.Upvote(PhoneNumber(n), $"10.0.0.{n}", popular);
        room.Upvote(PhoneNumber(20), "10.0.0.20", answered);
        room.Upvote(PhoneNumber(21), "10.0.0.21", answered);
        room.Answer(answered);

        Assert.Equal([popular, fresh, old, answered], room.Ranked.Select(q => q.Id));
        Assert.Equal(3, room.Ranked[0].Votes);
    }

    [Fact]
    public void AnUpvoteNeverSaysTheStateChanged()
    {
        var (room, clock) = Room();
        var id = AskOne(room, clock, Phone, "Why?");
        var state = 0;
        var list = 0;
        room.StateChanged += (_, _) => state++;
        room.QuestionsChanged += (_, _) => list++;

        room.Upvote(OtherPhone, Address, id);
        AskOne(room, clock, PhoneNumber(7), "And?");
        room.Answer(id);
        Assert.Equal(0, state);
        Assert.Equal(3, list);

        room.QuestionListOn = false;
        Assert.Equal(1, state);
        Assert.Equal(4, list);
    }

    [Fact]
    public async Task ThePhonesFollowTheQuestionsOnTheirOwn_AndUpvoteThem()
    {
        var (app, server, room, _) = Serve();
        await using var _app = app;
        server.QuestionsEvery = TimeSpan.FromMilliseconds(100);
        Assert.Equal(HttpStatusCode.NoContent, (await Send(app.Client, "/api/question", $"{{\"client\":\"{Phone}\",\"name\":\"Ada\",\"text\":\"Why nachos?\"}}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Send(app.Client, "/api/question", $"{{\"client\":\"{OtherPhone}\",\"text\":\"And salsa?\"}}")).StatusCode);
        var stateVersion = server.Version;
        // The second question's change, gathered up behind the first, is said before the list is read.
        await Task.Delay(250);

        var list = await Json(await app.Client.GetAsync($"/api/questions?client={OtherPhone}"));
        Assert.True(list.GetProperty("on").GetBoolean());
        Assert.True(list.GetProperty("open").GetBoolean());
        var questions = list.GetProperty("questions").EnumerateArray().ToList();
        Assert.Equal(2, questions.Count);
        var nachos = questions.Single(q => q.GetProperty("text").GetString() == "Why nachos?");
        Assert.Equal("Ada", nachos.GetProperty("name").GetString());
        Assert.Equal(JsonValueKind.Null, questions.Single(q => q.GetProperty("text").GetString() == "And salsa?").GetProperty("name").ValueKind);
        var id = nachos.GetProperty("id").GetInt32();

        var version = list.GetProperty("version").GetInt64();
        var waiting = app.Client.GetAsync($"/api/questions?since={version}&client={OtherPhone}");
        await Task.Delay(150);
        Assert.False(waiting.IsCompleted);

        var upvote = $"{{\"client\":\"{OtherPhone}\",\"question\":{id},\"up\":true}}";
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(app.Client, "/api/upvote", upvote, header: false)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Send(app.Client, "/api/upvote", upvote)).StatusCode);
        var after = await Json(await waiting.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.True(after.GetProperty("version").GetInt64() > version);
        Assert.Equal([id], after.GetProperty("upvoted").EnumerateArray().Select(v => v.GetInt32()));
        var first = after.GetProperty("questions").EnumerateArray().First();
        Assert.Equal(id, first.GetProperty("id").GetInt32());
        Assert.Equal(1, first.GetProperty("votes").GetInt32());
        // The state every phone follows never moved for any of it.
        Assert.Equal(stateVersion, server.Version);

        Assert.Equal(HttpStatusCode.NotFound, (await Send(app.Client, "/api/upvote", $"{{\"client\":\"{OtherPhone}\",\"question\":999}}")).StatusCode);
        room.QuestionListOn = false;
        Assert.False(server.State(Phone).QuestionList);
        var off = await Json(await app.Client.GetAsync($"/api/questions?client={OtherPhone}"));
        Assert.False(off.GetProperty("on").GetBoolean());
        Assert.Empty(off.GetProperty("questions").EnumerateArray());
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(app.Client, "/api/upvote", upvote)).StatusCode);
    }

    [Fact]
    public async Task AStormOfUpvotesAnswersTheWaitingPhonesOnce_WithTheLatest()
    {
        var (app, server, room, _) = Serve();
        await using var _app = app;
        server.QuestionsEvery = TimeSpan.FromMilliseconds(400);
        room.Ask(Phone, Address, null, "Why?");
        var id = room.Questions.Single().Id;
        // Past any change said moments ago, so the next is gathered up with the rest.
        await Task.Delay(450);
        var before = server.QuestionsVersion;

        room.Upvote(PhoneNumber(1), "10.0.0.1", id);
        var first = server.QuestionsVersion;
        foreach (var n in Enumerable.Range(2, 20))
            room.Upvote(PhoneNumber(n), $"10.0.0.{n}", id);
        Assert.Equal(before + 1, first);
        Assert.Equal(first, server.QuestionsVersion);

        var list = await Json(await app.Client.GetAsync($"/api/questions?since={first}").WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(first + 1, list.GetProperty("version").GetInt64());
        Assert.Equal(21, list.GetProperty("questions")[0].GetProperty("votes").GetInt32());
    }

    /// <summary>A clock that stands still until told.</summary>
    sealed class Clock : TimeProvider
    {
        DateTimeOffset now = new(2026, 12, 12, 9, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => this.now;

        public void Advance(TimeSpan by) => this.now += by;
    }
}
