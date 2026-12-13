using Notcho.Chips;
using Notcho.Services;

namespace Notcho.Core.Tests;

/// <summary>
/// The audience view's polls made before a talk: how they're kept (anything people type comes back as it went in), made
/// and put in order, loaded into the room (always with no votes, never changing the saved one), Next poll's order and its
/// end, and the deck keys that open them.
/// </summary>
public class SavedPollTests
{
    // ---------------------------------------------------------------------------------------------
    // Keeping them
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void WhatPeopleTypeComesBackAsItWentIn()
    {
        var polls = new[]
        {
            new SavedPoll("poll-1", "Tabs, spaces | or \"both\"?\nSecond line", ["a, b", "c|d", "\"quoted\"", "line\nbreak", "{json: [1]}", "\\back\\slash"]),
            new SavedPoll("poll-2", "Lunch?", ["Tacos", "Nachos"])
        };
        var stored = SavedPolls.Format(polls);
        var back = SavedPolls.Parse(stored);

        Assert.Equal(2, back.Count);
        Assert.Equal(polls[0].Question, back[0].Question);
        Assert.Equal(polls[0].Options, back[0].Options);
        Assert.Equal("poll-2", back[1].Id);
        Assert.Equal(["Tacos", "Nachos"], back[1].Options);
    }

    [Fact]
    public void EmptyOptionsKeepTheirPlace_ButNotAtTheEnd()
    {
        var stored = SavedPolls.Format([new SavedPoll("poll-1", "Q", ["A", "", "C", "", " "])]);
        var poll = Assert.Single(SavedPolls.Parse(stored));
        Assert.Equal(["A", "", "C"], poll.Options);
        Assert.Equal(["A", "C"], poll.Choices);
        Assert.True(poll.IsReady);
    }

    [Fact]
    public void EntriesThatCantBeRead_AreLeftOut()
    {
        var good = SavedPolls.Format([new SavedPoll("poll-1", "Q", ["A", "B"])])[0];
        string[] stored = [good, "not json", "[1,2]", """{"id":"Bad Id","question":"Q","options":["A","B"]}""", """{"question":"no id"}""", good, """{"id":"poll-2","question":"Q2","options":"nope"}"""];
        var polls = SavedPolls.Parse(stored);
        Assert.Equal(["poll-1", "poll-2"], polls.Select(p => p.Id));
        Assert.Empty(polls[1].Options);
        Assert.False(polls[1].IsReady);
    }

    [Fact]
    public void APollIsReadyOnlyByTheRoomsRules()
    {
        Assert.Equal(PollProblem.NoQuestion, new SavedPoll("p", " ", ["A", "B"]).Problem);
        Assert.Equal(PollProblem.TooFewOptions, new SavedPoll("p", "Q", ["A", ""]).Problem);
        Assert.Equal(PollProblem.TooLong, new SavedPoll("p", new string('x', AudienceRoom.MaxPollQuestion + 1), ["A", "B"]).Problem);
        Assert.Equal(PollProblem.None, new SavedPoll("p", "Q", ["A", "B"]).Problem);
    }

    // ---------------------------------------------------------------------------------------------
    // Making them
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void AddEditDuplicateMoveAndDelete()
    {
        var (library, settings, _) = Make();
        var changes = 0;
        library.Changed += (_, _) => changes++;

        var first = library.Add();
        Assert.Equal("poll-1", first);
        Assert.False(library.Find(first)!.IsReady);
        Assert.Empty(library.Ready);

        library.SetQuestion(first, "Coffee or tea?");
        library.SetOption(first, 1, "Tea");
        library.SetOption(first, 0, "Coffee");
        library.SetOption(first, 6, "out of range");
        Assert.Equal(["Coffee", "Tea"], library.Find(first)!.Options);
        Assert.True(library.Find(first)!.IsReady);

        var second = library.Add("Cats or dogs?", ["Cats", "Dogs"]);
        var copy = library.Duplicate(first)!;
        Assert.Equal("poll-3", copy);
        Assert.Equal([first, copy, second], library.Polls.Select(p => p.Id));
        Assert.Equal("Coffee or tea?", library.Find(copy)!.Question);

        // Changing the copy leaves the first as it was.
        library.SetOption(copy, 2, "Water");
        Assert.Equal(["Coffee", "Tea"], library.Find(first)!.Options);
        Assert.Equal(["Coffee", "Tea", "Water"], library.Find(copy)!.Options);

        library.Move(second, -1);
        Assert.Equal([first, second, copy], library.Polls.Select(p => p.Id));
        library.Move(first, -1);
        library.Move(copy, 5);
        Assert.Equal([first, second, copy], library.Polls.Select(p => p.Id));
        library.Move(first, 2);
        Assert.Equal([second, copy, first], library.Polls.Select(p => p.Id));

        library.Delete(copy);
        Assert.Equal([second, first], library.Polls.Select(p => p.Id));
        Assert.Equal("poll-3", library.Add());
        Assert.True(changes > 0);
        Assert.Equal(3, settings.PresentationPolls.Length);
    }

    [Fact]
    public void APollMadeOnTheSpot_IsKeptTidied_OnlyWhenTheRoomWouldTakeIt()
    {
        var (library, _, _) = Make();
        Assert.Equal(PollProblem.TooFewOptions, library.Keep("Q", ["A", ""]));
        Assert.Empty(library.Polls);

        Assert.Equal(PollProblem.None, library.Keep("  Best\nslide? ", ["One", "", "Two  too"]));
        var kept = Assert.Single(library.Polls);
        Assert.Equal("Best slide?", kept.Question);
        Assert.Equal(["One", "Two too"], kept.Options);
    }

    // ---------------------------------------------------------------------------------------------
    // Using them
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void LoadingASavedPoll_StartsWithNoVotes_AndNeverChangesIt()
    {
        var (library, settings, room) = Make();
        var id = library.Add("Lunch?", ["Tacos", "Nachos", "", "Salad"]);
        var before = settings.PresentationPolls.ToArray();

        Assert.True(library.Use(id, open: true));
        var poll = room.Poll!;
        Assert.Equal(PollState.Open, poll.State);
        Assert.Equal(id, poll.SavedId);
        Assert.Equal(["Tacos", "Nachos", "Salad"], poll.Options);
        Assert.Equal(VoteResult.Counted, room.Vote("phone-aaaaaaaaaaaaaaaa", "10.0.0.1", poll.Id, 0));
        Assert.Equal(1, room.Poll!.Total);

        // Again: a new poll in the room, no votes, ready rather than open, and the one kept as it was.
        Assert.True(library.Use(id));
        Assert.NotEqual(poll.Id, room.Poll!.Id);
        Assert.Equal(0, room.Poll.Total);
        Assert.Equal(PollState.Ready, room.Poll.State);
        Assert.Equal(before, settings.PresentationPolls);

        // Not ready, or not there: nothing loaded.
        var empty = library.Add();
        Assert.False(library.Use(empty));
        Assert.False(library.Use("poll-99"));
        Assert.Equal(id, room.Poll.SavedId);
    }

    [Fact]
    public void NextPoll_GoesInOrder_SkipsUnready_AndStopsAtTheEnd()
    {
        var (library, _, room) = Make();
        var one = library.Add("One?", ["A", "B"]);
        library.Add("not ready");
        var three = library.Add("Three?", ["A", "B"]);
        var four = library.Add("Four?", ["A", "B"]);

        Assert.Equal(one, library.Next!.Id);
        Assert.True(library.UseNext());
        Assert.Equal(one, room.Poll!.SavedId);
        Assert.True(library.UseNext(open: true));
        Assert.Equal(three, room.Poll!.SavedId);
        Assert.Equal(PollState.Open, room.Poll.State);

        // A poll made on the spot, or the poll cleared, doesn't lose the place.
        room.CreatePoll("On the spot?", ["Yes", "No"]);
        room.ClearPoll();
        Assert.Equal(four, library.Next!.Id);
        Assert.True(library.UseNext());

        // After the last, nothing: the list doesn't go round again, and the poll in the room stays.
        Assert.Null(library.Next);
        Assert.False(library.UseNext());
        Assert.Equal(four, room.Poll!.SavedId);

        // Picking an earlier one carries on after it.
        library.Use(one);
        Assert.Equal(three, library.Next!.Id);

        // A fresh room starts from the first again.
        room.Reset();
        Assert.Equal(one, library.Next!.Id);
    }

    [Fact]
    public void NextPoll_StartsFromTheFirst_WhenTheLastUsedWasDeleted()
    {
        var (library, _, _) = Make();
        var one = library.Add("One?", ["A", "B"]);
        var two = library.Add("Two?", ["A", "B"]);
        library.Use(two);
        library.Delete(two);
        Assert.Equal(one, library.Next!.Id);
    }

    // ---------------------------------------------------------------------------------------------
    // Deck keys
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public async Task DeckKeys_OpenTheirPoll_TheNext_AndTheResults()
    {
        var (library, _, room) = Make();
        var audience = new FakeAudience(room);
        var one = library.Add("One?", ["A", "B"]);
        var two = library.Add("Two?", ["A", "B"]);
        var deck = new PollDeckActions(library, room, audience, new PresentationDeckActionsLocalized(Strings.For<PresentationDeckActions>()));
        var actions = deck.Actions.ToDictionary(a => a.Id);
        Assert.Equal(["presentation.poll", "presentation.pollnext", "presentation.pollresults"], actions.Keys);
        Assert.Equal("poll", PollDeckActions.PollParameter);

        var open = actions["presentation.poll"];
        Assert.Equal([one, two], open.Parameters.Single().Choices().Select(c => c.Value));
        var twoKey = new Notcho.Deck.DeckKey { Id = "k1", ActionId = "presentation.poll", Parameters = new Dictionary<string, string> { ["poll"] = two } };
        Assert.Equal("Two?", open.Describe(twoKey));

        // The audience view is off: the key turns it on, then opens its poll.
        await open.Run(twoKey, CancellationToken.None);
        Assert.Equal(1, audience.Starts);
        Assert.Equal(two, room.Poll!.SavedId);
        Assert.Equal(PollState.Open, room.Poll.State);
        Assert.True(open.State(twoKey).IsActive);

        // A key with no poll picked opens the first.
        var anyKey = new Notcho.Deck.DeckKey { Id = "k2", ActionId = "presentation.poll" };
        Assert.False(open.State(anyKey).IsActive);
        await open.Run(anyKey, CancellationToken.None);
        Assert.Equal(one, room.Poll!.SavedId);
        Assert.Equal(1, audience.Starts);

        // Results: the poll closes and its results go on the slides; again, the slides.
        var results = actions["presentation.pollresults"];
        var key = new Notcho.Deck.DeckKey { Id = "k3", ActionId = "presentation.pollresults" };
        await results.Run(key, CancellationToken.None);
        Assert.Equal(PollState.Closed, room.Poll!.State);
        Assert.Equal(AudienceScreen.Poll, room.Screen);
        Assert.True(results.State(key).IsActive);
        await results.Run(key, CancellationToken.None);
        Assert.Equal(AudienceScreen.None, room.Screen);

        // Next: after one comes two, then nothing.
        var next = actions["presentation.pollnext"];
        var nextKey = new Notcho.Deck.DeckKey { Id = "k4", ActionId = "presentation.pollnext" };
        Assert.Equal("Two?", next.State(nextKey).Label);
        await next.Run(nextKey, CancellationToken.None);
        Assert.Equal(two, room.Poll!.SavedId);
        Assert.Equal(PollState.Open, room.Poll.State);
        var pollId = room.Poll.Id;
        await next.Run(nextKey, CancellationToken.None);
        Assert.Equal(pollId, room.Poll!.Id);
        Assert.NotEqual("Two?", next.State(nextKey).Label);

        // A key whose poll was deleted does nothing.
        library.Delete(two);
        await open.Run(twoKey, CancellationToken.None);
        Assert.Equal(pollId, room.Poll!.Id);
    }

    // ---------------------------------------------------------------------------------------------

    static (PollLibrary Library, DesktopSettings Settings, AudienceRoom Room) Make()
    {
        var settings = new DesktopSettings();
        settings.Bind(new DrawTests.MemorySettings());
        var room = new AudienceRoom(TimeProvider.System);
        room.SetAddress("http://192.168.1.2:47920/");
        return (new PollLibrary(settings, room), settings, room);
    }

    sealed class FakeAudience(AudienceRoom room) : IAudienceSwitch
    {
        public int Starts { get; private set; }

        public bool IsAvailable => true;

        public bool IsRunning { get; private set; }

        public event EventHandler? Changed { add { } remove { } }

        public Task StartAsync()
        {
            this.Starts++;
            this.IsRunning = true;
            room.Reset();
            return Task.CompletedTask;
        }
    }
}
