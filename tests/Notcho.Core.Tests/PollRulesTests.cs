using Notcho.Services;

namespace Notcho.Core.Tests;

/// <summary>
/// How a poll runs beyond its question and options: a time limit that closes it by itself, several picks, changing a vote,
/// results hidden until it closes, a quiz's right answer kept from the phones until then, and the slide a saved poll opens
/// on; and how all of it is kept with a saved poll.
/// </summary>
public sealed class PollRulesTests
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

    [Fact]
    public void ATimedPollClosesItselfAndRefusesLateVotes()
    {
        var (room, clock) = Room();
        room.CreatePoll("Quick?", ["Yes", "No"], rules: new PollRules(TimeLimit: 30));
        Assert.Null(room.Poll!.ClosesAt);

        room.OpenPoll();
        Assert.Equal(TimeSpan.FromSeconds(30), room.Poll!.Left(clock.GetUtcNow()));
        clock.Advance(TimeSpan.FromSeconds(29));
        Assert.Equal(VoteResult.Counted, room.Vote(Phone, Address, room.Poll!.Id, 0));
        Assert.Equal(PollState.Open, room.Poll!.State);

        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(PollState.Closed, room.Poll!.State);
        Assert.Null(room.Poll.ClosesAt);
        Assert.Equal(VoteResult.NotOpen, room.Vote(OtherPhone, Address, room.Poll.Id, 1));
    }

    [Fact]
    public void MoreTimeMovesTheCloseAndOpeningAgainGivesTheWholeLimit()
    {
        var (room, clock) = Room();
        room.CreatePoll("Quick?", ["Yes", "No"], rules: new PollRules(TimeLimit: 15));
        room.OpenPoll();
        clock.Advance(TimeSpan.FromSeconds(10));
        room.AddTime(TimeSpan.FromSeconds(30));
        clock.Advance(TimeSpan.FromSeconds(20));
        Assert.Equal(PollState.Open, room.Poll!.State);
        Assert.Equal(TimeSpan.FromSeconds(15), room.Poll.Left(clock.GetUtcNow()));
        clock.Advance(TimeSpan.FromSeconds(15));
        Assert.Equal(PollState.Closed, room.Poll!.State);

        room.OpenPoll();
        Assert.Equal(TimeSpan.FromSeconds(15), room.Poll!.Left(clock.GetUtcNow()));
        // Closed by hand: the timer comes to nothing.
        room.ClosePoll();
        room.CreatePoll("Next?", ["A", "B"]);
        clock.Advance(TimeSpan.FromMinutes(5));
        Assert.Equal(PollState.Ready, room.Poll!.State);
    }

    [Fact]
    public void APollWithoutALimitHasNoClockAndMoreTimeDoesNothing()
    {
        var (room, clock) = Room();
        room.CreatePoll("Open-ended?", ["Yes", "No"]);
        room.OpenPoll();
        room.AddTime(TimeSpan.FromSeconds(30));
        Assert.Null(room.Poll!.ClosesAt);
        clock.Advance(TimeSpan.FromHours(1));
        Assert.Equal(PollState.Open, room.Poll!.State);
    }

    [Fact]
    public void SeveralPicksAreCountedEachAndThePhonesOnce()
    {
        var (room, _) = Room();
        room.CreatePoll("Which?", ["A", "B", "C"], rules: new PollRules(MostPicks: 2));
        room.OpenPoll();
        var id = room.Poll!.Id;

        Assert.Equal(VoteResult.TooManyPicks, room.Vote(Phone, Address, id, [0, 1, 2]));
        Assert.Equal(VoteResult.TooManyPicks, room.Vote(Phone, Address, id, [1, 1]));
        Assert.Equal(VoteResult.NoSuchOption, room.Vote(Phone, Address, id, [3]));
        Assert.Equal(VoteResult.NoSuchOption, room.Vote(Phone, Address, id, []));
        Assert.Equal(VoteResult.Counted, room.Vote(Phone, Address, id, [2, 0]));
        Assert.Equal(VoteResult.Counted, room.Vote(OtherPhone, Address, id, [0]));
        Assert.Equal(VoteResult.AlreadyVoted, room.Vote(Phone, Address, id, [1]));

        Assert.Equal([2, 0, 1], room.Poll!.Counts);
        Assert.Equal(2, room.Poll.Total);
        Assert.Equal([0, 2], room.VotedFor(Phone)!);
    }

    [Fact]
    public void AVoteChangesInPlaceWhereThePollAllowsIt()
    {
        var (room, _) = Room();
        room.CreatePoll("Lunch?", ["Tacos", "Nachos"], rules: new PollRules(ChangeVote: true));
        room.OpenPoll();
        var id = room.Poll!.Id;
        Assert.Equal(VoteResult.Counted, room.Vote(Phone, Address, id, 0));
        Assert.Equal(VoteResult.Counted, room.Vote(Phone, Address, id, 1));
        Assert.Equal([0, 1], room.Poll!.Counts);
        Assert.Equal(1, room.Poll.Total);
        Assert.Equal([1], room.VotedFor(Phone)!);

        room.ClosePoll();
        Assert.Equal(VoteResult.NotOpen, room.Vote(Phone, Address, id, 0));
    }

    [Fact]
    public void ChangingAVoteTakesNoMoreOfTheAddressesShare()
    {
        var (room, _) = Room();
        room.CreatePoll("Stuffed?", ["Yes", "No"], rules: new PollRules(ChangeVote: true));
        room.OpenPoll();
        var id = room.Poll!.Id;
        for (var n = 1; n <= AudienceRoom.VotesPerAddress; n++)
            Assert.Equal(VoteResult.Counted, room.Vote($"phone-{n:D16}", $"10.0.{n}.1", id, 0));
        Assert.Equal(VoteResult.Counted, room.Vote(Phone, Address, id, 0));
        Assert.Equal(VoteResult.Counted, room.Vote(Phone, Address, id, 1));
        Assert.Equal(VoteResult.Counted, room.Vote(Phone, Address, id, 0));
    }

    [Fact]
    public void HiddenResultsStayOffThePhonesUntilItClosesThenGoUpOnTheSlides()
    {
        var (room, clock) = Room();
        room.CreatePoll("Guess?", ["A", "B"], rules: new PollRules(HideResults: true));
        room.OpenPoll();
        room.Vote(Phone, Address, room.Poll!.Id, 1);

        var open = AudienceServer.Wire(room.Poll!, room.VotedFor(Phone), clock.GetUtcNow());
        Assert.Null(open.Counts);
        Assert.Equal(1, open.Total);
        Assert.Equal([1], open.Voted!);
        Assert.False(room.Poll!.ShowsResults);
        Assert.Equal(AudienceScreen.None, room.Screen);

        room.ClosePoll();
        var closed = AudienceServer.Wire(room.Poll!, null, clock.GetUtcNow());
        Assert.Equal([0, 1], closed.Counts!);
        Assert.Equal(AudienceScreen.Poll, room.Screen);
    }

    [Fact]
    public void AQuizsAnswerIsSentOnlyOnceItClosesAndTakesOnePick()
    {
        var (room, clock) = Room();
        room.CreatePoll("Capital of France?", ["Lyon", "Paris", "Nice"], rules: new PollRules(Correct: 1, MostPicks: 3, TimeLimit: 20));
        Assert.Equal(1, room.Poll!.Rules.MostPicks);
        room.OpenPoll();

        var open = AudienceServer.Wire(room.Poll!, null, clock.GetUtcNow());
        Assert.True(open.Quiz);
        Assert.Null(open.Correct);
        Assert.Equal(20, open.SecondsLeft);
        Assert.Equal(VoteResult.TooManyPicks, room.Vote(Phone, Address, room.Poll!.Id, [0, 1]));

        clock.Advance(TimeSpan.FromSeconds(20));
        var closed = AudienceServer.Wire(room.Poll!, null, clock.GetUtcNow());
        Assert.Equal(1, closed.Correct);
        Assert.Null(closed.SecondsLeft);
    }

    [Fact]
    public void TheRulesAreHeldToThePoll()
    {
        var rules = new PollRules(TimeLimit: 5000, Correct: 7, MostPicks: 9).For(3);
        Assert.Equal(PollRules.MaxTimeLimit, rules.TimeLimit);
        Assert.Null(rules.Correct);
        Assert.Equal(3, rules.MostPicks);
        Assert.Equal(1, new PollRules(MostPicks: 0).For(4).MostPicks);
    }

    // ---------------------------------------------------------------------------------------------
    // Saved polls
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void ASavedPollKeepsItsRulesAndSlide_AndAPlainOneIsKeptAsBefore()
    {
        var poll = new SavedPoll("poll-1", "Q?", ["A", "B", "C"], new PollSlide("Keynote.pptx", 4))
        {
            Rules = new PollRules(TimeLimit: 45, HideResults: true, Correct: 2, MostPicks: 2, ChangeVote: true)
        };
        var back = Assert.Single(SavedPolls.Parse(SavedPolls.Format([poll])));
        Assert.Equal(poll.Rules, back.Rules);
        Assert.Equal(new PollSlide("Keynote.pptx", 4), back.Slide);

        var plain = SavedPolls.Format([new SavedPoll("poll-2", "Q?", ["A", "B"])]);
        Assert.Equal("""{"id":"poll-2","question":"Q?","options":["A","B"]}""", plain[0]);
        Assert.Equal(PollRules.Plain, Assert.Single(SavedPolls.Parse(plain)).Rules);
    }

    [Fact]
    public void RulesThatCantBeRightAreLeftOutWhenRead()
    {
        var stored = """{"id":"poll-1","question":"Q?","options":["A","B"],"limit":99999,"correct":42,"picks":-3,"hide":"yes","deck":"","slide":2}""";
        var poll = Assert.Single(SavedPolls.Parse([stored]));
        Assert.Equal(PollRules.MaxTimeLimit, poll.Rules.TimeLimit);
        Assert.Null(poll.Rules.Correct);
        Assert.Equal(1, poll.Rules.MostPicks);
        Assert.False(poll.Rules.HideResults);
        Assert.Null(poll.Slide);
    }

    [Fact]
    public void TheRightAnswerFollowsItsOptionPastEmptyBoxes()
    {
        var poll = new SavedPoll("poll-1", "Q?", ["A", "", "C"]) { Rules = new PollRules(Correct: 2) };
        Assert.Equal(1, poll.RoomRules.Correct);
        var gone = new SavedPoll("poll-1", "Q?", ["A", "", "C"]) { Rules = new PollRules(Correct: 1) };
        Assert.Null(gone.RoomRules.Correct);

        var (room, _) = Room();
        var library = Library(room);
        var id = library.Add("Q?", ["A", "", "C"]);
        library.SetRules(id, new PollRules(Correct: 2, TimeLimit: 30));
        Assert.True(library.Use(id));
        Assert.Equal(1, room.Poll!.Rules.Correct);
        Assert.Equal(30, room.Poll.Rules.TimeLimit);
    }

    [Fact]
    public void APollOpensOnItsSlideOnceAShow_ByTheDecksNameAnywhere()
    {
        var polls = new[]
        {
            new SavedPoll("poll-1", "Q?", ["A", "B"], new PollSlide("Talk.pptx", 3)),
            new SavedPoll("poll-2", "", ["A", "B"], new PollSlide("Talk.pptx", 5)),
            new SavedPoll("poll-3", "R?", ["A", "B"], new PollSlide("Talk.pptx", 5))
        };
        var opened = new HashSet<string>();
        Assert.Equal("poll-1", PollLibrary.ForSlide(polls, "/Users/me/Desktop/talk.PPTX", 2, opened)?.Id);
        Assert.Null(PollLibrary.ForSlide(polls, "/Users/me/Desktop/Other.pptx", 2, opened));
        Assert.Null(PollLibrary.ForSlide(polls, "/Users/me/Desktop/Talk.pptx", 3, opened));
        // The first ready one on the slide.
        Assert.Equal("poll-3", PollLibrary.ForSlide(polls, "C:\\Decks\\Talk.pptx".Replace('\\', System.IO.Path.DirectorySeparatorChar), 4, opened)?.Id);
        opened.Add("poll-1");
        Assert.Null(PollLibrary.ForSlide(polls, "/Users/me/Desktop/Talk.pptx", 2, opened));
    }

    [Fact]
    public void ADuplicateIsNotOnTheSlideToo()
    {
        var (room, _) = Room();
        var library = Library(room);
        var id = library.Add("Q?", ["A", "B"]);
        library.SetSlide(id, new PollSlide("Talk.pptx", 2));
        library.SetRules(id, new PollRules(TimeLimit: 60));
        var copy = library.Duplicate(id)!;
        Assert.Null(library.Find(copy)!.Slide);
        Assert.Equal(60, library.Find(copy)!.Rules.TimeLimit);
    }

    static PollLibrary Library(AudienceRoom room)
    {
        var settings = new DesktopSettings();
        settings.Bind(new DrawTests.MemorySettings());
        return new PollLibrary(settings, room);
    }

    [Fact]
    public void TheClockReadsTheSameEverywhere()
    {
        Assert.Equal("0:45", PollClock.Format(45));
        Assert.Equal("2:00", PollClock.Format(120));
        Assert.Equal("0:01", PollClock.Format(TimeSpan.FromMilliseconds(200)));
        Assert.Equal("0:00", PollClock.Format(TimeSpan.FromSeconds(-3)));
    }

    /// <summary>A clock that moves only when told, firing each timer as its time comes.</summary>
    sealed class Clock : TimeProvider
    {
        readonly List<FakeTimer> timers = [];
        DateTimeOffset now = new(2026, 12, 12, 9, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => this.now;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new FakeTimer(this, callback, state);
            timer.Change(dueTime, period);
            this.timers.Add(timer);
            return timer;
        }

        public void Advance(TimeSpan by)
        {
            var until = this.now + by;
            var next = this.Next(until);
            while (next != null)
            {
                this.now = next.DueAt!.Value;
                next.Fire();
                next = this.Next(until);
            }
            this.now = until;
        }

        FakeTimer? Next(DateTimeOffset until) => this.timers.Where(t => t.DueAt is { } at && at <= until).MinBy(t => t.DueAt);

        sealed class FakeTimer(Clock clock, TimerCallback callback, object? state) : ITimer
        {
            public DateTimeOffset? DueAt { get; private set; }

            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                this.DueAt = dueTime == Timeout.InfiniteTimeSpan ? null : clock.now + dueTime;
                return true;
            }

            public void Fire()
            {
                this.DueAt = null;
                callback(state);
            }

            public void Dispose() => this.DueAt = null;

            public ValueTask DisposeAsync()
            {
                this.Dispose();
                return ValueTask.CompletedTask;
            }
        }
    }
}
