using System.Text;
using Shiny;

namespace Notcho.Services;

/// <summary>What the audience window shows over the slides: nothing, the code to join, one question, or the poll's results.</summary>
public enum AudienceScreen { None, Code, Question, Poll }

/// <summary>Where a question is: new, answered by the presenter, or dismissed (and no longer listed).</summary>
public enum QuestionState { New, Answered, Dismissed }

/// <summary>A poll made but not open yet, open for votes, or closed with its results kept.</summary>
public enum PollState { Ready, Open, Closed }

/// <summary>What came of a question sent from the audience page.</summary>
public enum AskResult { Sent, Off, Empty, TooLong, TooSoon, Full, BadClient }

/// <summary>What came of a vote sent from the audience page.</summary>
public enum VoteResult { Counted, AlreadyVoted, NotOpen, NoSuchOption, TooManyPicks, TooMany, BadClient }

/// <summary>What came of an upvote (or one taken back) sent from the audience page.</summary>
public enum UpvoteResult { Counted, Off, NoSuchQuestion, Answered, TooMany, BadClient }

/// <summary>
/// What a change to the room touches, so each kind of page hears only of its own: the state every phone follows, the
/// question list the phones vote on, or neither (what's over the slides, which only the presenter's views show).
/// </summary>
[Flags]
public enum RoomChange { None = 0, State = 1, Questions = 2 }

/// <summary>What came of a reaction sent from the audience page.</summary>
public enum ReactResult { Sent, Off, TooMany, BadClient }

/// <summary>What's wrong with a poll the presenter typed, or nothing.</summary>
public enum PollProblem { None, NoQuestion, TooFewOptions, TooManyOptions, TooLong }

/// <summary>A question from someone in the room, as the presenter sees it.</summary>
/// <param name="Name">The name they gave, or null when they gave none.</param>
/// <param name="Votes">How many phones upvoted it, once each.</param>
public sealed record AudienceQuestion(int Id, string? Name, string Text, DateTimeOffset Asked, QuestionState State, int Votes = 0);

/// <summary>
/// How a poll runs, beyond its question and options: kept with a saved poll and carried by the room's.
/// </summary>
/// <param name="TimeLimit">Seconds it stays open before it closes itself; 0 for no limit.</param>
/// <param name="HideResults">Nobody sees the counts (not the phones, not the slides) until it closes; then they go up on the slides.</param>
/// <param name="Correct">The right answer, by its place among the options, for a quiz; null for a poll with none. Never sent to a phone before the poll closes.</param>
/// <param name="MostPicks">How many options a phone may pick: 1, or up to every option. A quiz is always one.</param>
/// <param name="ChangeVote">A phone may change its vote while the poll is open.</param>
public sealed record PollRules(int TimeLimit = 0, bool HideResults = false, int? Correct = null, int MostPicks = 1, bool ChangeVote = false)
{
    /// <summary>The longest a poll may be given: ten minutes.</summary>
    public const int MaxTimeLimit = 600;

    /// <summary>The time limits offered, in seconds; 0 is none.</summary>
    public static readonly IReadOnlyList<int> TimeLimits = [0, 15, 30, 45, 60, 90, 120, 180, 300];

    public static readonly PollRules Plain = new();

    public bool IsQuiz => this.Correct != null;

    /// <summary>
    /// The rules held to a poll with so many options: a right answer that's one of them, picks from one to all of them
    /// (one for a quiz), and a time limit no longer than <see cref="MaxTimeLimit"/>.
    /// </summary>
    public PollRules For(int options)
    {
        var correct = this.Correct is { } c && c >= 0 && c < options ? c : (int?)null;
        return this with
        {
            TimeLimit = Math.Clamp(this.TimeLimit, 0, MaxTimeLimit),
            Correct = correct,
            MostPicks = correct != null ? 1 : Math.Clamp(this.MostPicks, 1, Math.Max(1, options))
        };
    }
}

/// <summary>A poll's time as every view of it writes it, the same in every language: "0:45", "2:00".</summary>
public static class PollClock
{
    /// <summary>Minutes and seconds, the seconds rounded up so it says 0:00 only once the time's up.</summary>
    public static string Format(TimeSpan time)
    {
        var seconds = (int)Math.Ceiling(Math.Max(0, time.TotalSeconds));
        return $"{seconds / 60}:{seconds % 60:D2}";
    }

    public static string Format(int seconds) => Format(TimeSpan.FromSeconds(seconds));
}

/// <summary>The poll as it stands: its options and the votes for each.</summary>
/// <param name="SavedId">The saved poll it was loaded from (see <see cref="PollLibrary"/>), or null for one made on the spot.</param>
/// <param name="Total">How many phones voted: with several picks each, fewer than the counts add up to.</param>
/// <param name="ClosesAt">When an open poll with a time limit closes itself; null otherwise.</param>
public sealed record AudiencePollView(
    string Id,
    string Question,
    IReadOnlyList<string> Options,
    IReadOnlyList<int> Counts,
    PollState State,
    string? SavedId = null,
    int Total = 0,
    DateTimeOffset? ClosesAt = null)
{
    /// <summary>How it runs: its time limit, hidden results, right answer and picks.</summary>
    public PollRules Rules { get; init; } = PollRules.Plain;

    /// <summary>What's left of an open poll's time limit, never below nothing; null without one.</summary>
    public TimeSpan? Left(DateTimeOffset now) => this.ClosesAt is { } at ? at - now > TimeSpan.Zero ? at - now : TimeSpan.Zero : null;

    /// <summary>The counts may be shown: always, unless the poll hides them and is still open (or not yet).</summary>
    public bool ShowsResults => !this.Rules.HideResults || this.State == PollState.Closed;
}

/// <summary>
/// The room while the audience view is on: the questions people send, the one poll, and what the audience window shows
/// over the slides. Shared by the audience server (votes and questions come in on its threads), the Presentation tab,
/// the presenter window and the overlay on the slides. Every rule the audience page could be made to skip is kept here:
/// the lengths, one vote per phone, and how often a phone or an address may send anything.
/// </summary>
/// <remarks>
/// <para>Safe on any thread. <see cref="Changed"/> is raised on whichever thread made the change.</para>
/// <para>
/// A phone is known by the random id its page keeps in the browser, which anyone can make up, so each address is held to
/// a share of the votes too. People behind one conference network (or one tunnel) can share an address, so that share is
/// generous: it stops a script stuffing a poll, not a room voting.
/// </para>
/// </remarks>
[Singleton(AsSelf = true)]
public sealed class AudienceRoom
{
    /// <summary>The longest question, in characters.</summary>
    public const int MaxQuestion = 280;

    /// <summary>The longest name someone can give with a question.</summary>
    public const int MaxName = 40;

    /// <summary>The longest poll question.</summary>
    public const int MaxPollQuestion = 140;

    /// <summary>The longest poll option.</summary>
    public const int MaxOption = 60;

    public const int MinOptions = 2;

    public const int MaxOptions = 6;

    /// <summary>The questions kept at most; past it, the room says it's full.</summary>
    public const int MaxQuestions = 500;

    /// <summary>How many questions one phone may send in <see cref="QuestionWindow"/>.</summary>
    public const int QuestionsPerPhone = 5;

    /// <summary>The time a phone's questions are counted over.</summary>
    public static readonly TimeSpan QuestionWindow = TimeSpan.FromMinutes(10);

    /// <summary>The least time between two questions from one phone.</summary>
    public static readonly TimeSpan QuestionGap = TimeSpan.FromSeconds(15);

    /// <summary>How many questions and votes one address may send a minute (a shared network counts as one address).</summary>
    public const int SendsPerAddressPerMinute = 60;

    /// <summary>How many votes one address may cast in one poll.</summary>
    public const int VotesPerAddress = 40;

    /// <summary>How many upvotes (and taking them back) one phone may send a minute: plenty for a room's questions, never a script's.</summary>
    public const int UpvotesPerPhonePerMinute = 30;

    /// <summary>How many upvotes one address may send a minute (a room on one network shares it), apart from its questions and votes.</summary>
    public const int UpvotesPerAddressPerMinute = 300;

    /// <summary>How many phones from one address may upvote one question, as <see cref="VotesPerAddress"/> holds a poll.</summary>
    public const int UpvotesPerAddress = 40;

    /// <summary>How many reactions one phone may send a second: a few taps in a row, never a stream.</summary>
    public const int ReactionsPerPhonePerSecond = 3;

    /// <summary>How many reactions one address may send a second (a room on one network shares it), so the screen never floods.</summary>
    public const int ReactionsPerAddressPerSecond = 12;

    readonly TimeProvider time;
    readonly Lock gate = new();
    readonly List<AudienceQuestion> questions = [];
    readonly Limiter phoneQuestions = new(QuestionsPerPhone, QuestionWindow);
    readonly Limiter phoneGap = new(1, QuestionGap);
    readonly Limiter addressSends = new(SendsPerAddressPerMinute, TimeSpan.FromMinutes(1));
    readonly Limiter phoneReactions = new(ReactionsPerPhonePerSecond, TimeSpan.FromSeconds(1));
    readonly Limiter addressReactions = new(ReactionsPerAddressPerSecond, TimeSpan.FromSeconds(1));
    readonly Limiter phoneUpvotes = new(UpvotesPerPhonePerMinute, TimeSpan.FromMinutes(1));
    readonly Limiter addressUpvotes = new(UpvotesPerAddressPerMinute, TimeSpan.FromMinutes(1));
    /// <summary>The questions each phone upvoted, by its id.</summary>
    readonly Dictionary<string, HashSet<int>> upvotedByPhone = new(StringComparer.Ordinal);
    /// <summary>How many phones from each address upvoted each question, by the question's id.</summary>
    readonly Dictionary<int, Dictionary<string, int>> upvotesByAddress = [];
    bool reactionsOn = true;
    bool questionListOn = true;
    Ballot? poll;
    /// <summary>Closes the poll when its time is up; null while no open poll has a limit.</summary>
    ITimer? closer;
    string? lastSaved;
    int nextQuestion = 1;
    int nextPoll = 1;
    AudienceScreen screen;
    int? shownQuestion;
    string? address;
    bool questionsOn = true;

    public AudienceRoom(TimeProvider time) => this.time = time;

    /// <summary>The room's clock: what a poll's time left is counted from.</summary>
    public DateTimeOffset Now => this.time.GetUtcNow();

    /// <summary>A question, a vote, the poll, the screen or the address changed: anything at all. Any thread.</summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Something the state every phone follows shows changed (the poll, whether questions or reactions are taken, the
    /// address): never a question or an upvote, so a room voting on its questions doesn't send every phone the state again.
    /// Any thread.
    /// </summary>
    public event EventHandler? StateChanged;

    /// <summary>The questions as the phones list them changed: one asked, answered, dismissed or upvoted. Any thread.</summary>
    public event EventHandler? QuestionsChanged;

    /// <summary>A reaction was taken, to float up the screen. Any thread. Never changes the room, so pages aren't answered for it.</summary>
    public event EventHandler<AudienceReaction>? Reacted;

    /// <summary>People may send reactions. Off, the page hides its buttons and the room refuses any that come.</summary>
    public bool ReactionsOn
    {
        get
        {
            lock (this.gate)
                return this.reactionsOn;
        }
        set
        {
            lock (this.gate)
            {
                if (this.reactionsOn == value)
                    return;
                this.reactionsOn = value;
            }
            this.Raise(RoomChange.State);
        }
    }

    /// <summary>
    /// A reaction from the audience page: one of <see cref="AudienceReactions.All"/> by its name, so nothing typed reaches the
    /// screen; held to <see cref="ReactionsPerPhonePerSecond"/> from a phone and <see cref="ReactionsPerAddressPerSecond"/>
    /// from an address. Taken only while the room is open and reactions are on.
    /// </summary>
    public ReactResult React(string? client, string sender, AudienceReaction reaction)
    {
        if (!IsClientId(client))
            return ReactResult.BadClient;
        var now = this.time.GetUtcNow();
        lock (this.gate)
        {
            if (!this.reactionsOn || this.address == null)
                return ReactResult.Off;
            if (!this.phoneReactions.CanTake(client!, now) || !this.addressReactions.CanTake(sender, now))
                return ReactResult.TooMany;
            this.phoneReactions.Take(client!, now);
            this.addressReactions.Take(sender, now);
        }
        this.Reacted?.Invoke(this, reaction);
        return ReactResult.Sent;
    }

    /// <summary>The address people join at (the public link while it's open), or null while the audience view is off.</summary>
    public string? Address
    {
        get
        {
            lock (this.gate)
                return this.address;
        }
    }

    /// <summary>The audience view is on: its server is listening.</summary>
    public bool IsOpen => this.Address != null;

    /// <summary>People may send questions. Off, the page hides its question box and the room refuses any that come.</summary>
    public bool QuestionsOn
    {
        get
        {
            lock (this.gate)
                return this.questionsOn;
        }
        set
        {
            lock (this.gate)
            {
                if (this.questionsOn == value)
                    return;
                this.questionsOn = value;
            }
            this.Raise(RoomChange.State | RoomChange.Questions);
        }
    }

    /// <summary>
    /// The phones see the questions others asked (never a dismissed one, and a name only where its asker gave one) and
    /// upvote them, once each. Off, the page lists none and the room refuses upvotes.
    /// </summary>
    public bool QuestionListOn
    {
        get
        {
            lock (this.gate)
                return this.questionListOn;
        }
        set
        {
            lock (this.gate)
            {
                if (this.questionListOn == value)
                    return;
                this.questionListOn = value;
            }
            this.Raise(RoomChange.State | RoomChange.Questions);
        }
    }

    /// <summary>What the audience window shows over the slides.</summary>
    public AudienceScreen Screen
    {
        get
        {
            lock (this.gate)
                return this.screen;
        }
    }

    /// <summary>The question on screen, while <see cref="Screen"/> is <see cref="AudienceScreen.Question"/>.</summary>
    public AudienceQuestion? ShownQuestion
    {
        get
        {
            lock (this.gate)
                return this.screen == AudienceScreen.Question ? this.questions.FirstOrDefault(q => q.Id == this.shownQuestion) : null;
        }
    }

    /// <summary>Every question that hasn't been dismissed, oldest first.</summary>
    public IReadOnlyList<AudienceQuestion> Questions
    {
        get
        {
            lock (this.gate)
                return this.questions.Where(q => q.State != QuestionState.Dismissed).ToList();
        }
    }

    /// <summary>
    /// Every question that hasn't been dismissed, as the presenter and the phones list them: those waiting before those
    /// answered, the most upvoted first, and the newest first among as many votes, so a new question is seen before it has any.
    /// </summary>
    public IReadOnlyList<AudienceQuestion> Ranked
    {
        get
        {
            lock (this.gate)
                return Rank(this.questions).ToList();
        }
    }

    /// <summary>The order <see cref="Ranked"/> lists questions in, dismissed ones left out.</summary>
    public static IEnumerable<AudienceQuestion> Rank(IEnumerable<AudienceQuestion> questions)
        => questions
            .Where(q => q.State != QuestionState.Dismissed)
            .OrderBy(q => q.State == QuestionState.Answered)
            .ThenByDescending(q => q.Votes)
            .ThenByDescending(q => q.Asked)
            .ThenByDescending(q => q.Id);

    /// <summary>How many questions are waiting: neither answered nor dismissed.</summary>
    public int NewQuestions
    {
        get
        {
            lock (this.gate)
                return this.questions.Count(q => q.State == QuestionState.New);
        }
    }

    /// <summary>The poll and its votes, or null when there's none.</summary>
    public AudiencePollView? Poll
    {
        get
        {
            lock (this.gate)
                return this.poll?.View();
        }
    }

    /// <summary>
    /// The saved poll loaded last for this audience, even once it's been cleared or another made on the spot, so Next poll
    /// carries on from it; null until one is, and again in a fresh room.
    /// </summary>
    public string? LastSavedPoll
    {
        get
        {
            lock (this.gate)
                return this.lastSaved;
        }
    }

    // ---------------------------------------------------------------------------------------------
    // The audience view itself
    // ---------------------------------------------------------------------------------------------

    /// <summary>The audience view started (with its address) or stopped (null): the screen goes back to the slides.</summary>
    public void SetAddress(string? joinAt)
    {
        lock (this.gate)
        {
            if (this.address == joinAt)
                return;
            this.address = joinAt;
            if (joinAt == null)
                this.screen = AudienceScreen.None;
        }
        this.Raise(RoomChange.State | RoomChange.Questions);
    }

    /// <summary>A fresh room for a new audience: no questions, no poll, the slides on screen.</summary>
    public void Reset()
    {
        lock (this.gate)
        {
            this.questions.Clear();
            this.poll = null;
            this.Disarm();
            this.lastSaved = null;
            this.screen = AudienceScreen.None;
            this.shownQuestion = null;
            this.phoneQuestions.Clear();
            this.phoneGap.Clear();
            this.addressSends.Clear();
            this.phoneReactions.Clear();
            this.addressReactions.Clear();
            this.phoneUpvotes.Clear();
            this.addressUpvotes.Clear();
            this.upvotedByPhone.Clear();
            this.upvotesByAddress.Clear();
        }
        this.Raise(RoomChange.State | RoomChange.Questions);
    }

    // ---------------------------------------------------------------------------------------------
    // The screen
    // ---------------------------------------------------------------------------------------------

    /// <summary>The code to join on screen, or the slides again if it's already there. Only while the audience view is on.</summary>
    public void ToggleCode()
    {
        lock (this.gate)
        {
            if (this.address == null && this.screen != AudienceScreen.Code)
                return;
            this.screen = this.screen == AudienceScreen.Code ? AudienceScreen.None : AudienceScreen.Code;
        }
        this.Raise(RoomChange.None);
    }

    /// <summary>The code to join on screen. Only while the audience view is on.</summary>
    public void ShowCode()
    {
        lock (this.gate)
        {
            if (this.address == null)
                return;
            this.screen = AudienceScreen.Code;
        }
        this.Raise(RoomChange.None);
    }

    /// <summary>One question on screen, large, for the room to read while it's answered.</summary>
    public void ShowQuestion(int id)
    {
        lock (this.gate)
        {
            if (this.questions.All(q => q.Id != id))
                return;
            this.screen = AudienceScreen.Question;
            this.shownQuestion = id;
        }
        this.Raise(RoomChange.None);
    }

    /// <summary>The poll's results on screen, or the slides again if they're already there.</summary>
    public void TogglePollOnScreen()
    {
        lock (this.gate)
        {
            if (this.poll == null && this.screen != AudienceScreen.Poll)
                return;
            this.screen = this.screen == AudienceScreen.Poll ? AudienceScreen.None : AudienceScreen.Poll;
        }
        this.Raise(RoomChange.None);
    }

    /// <summary>The slides again, whatever was over them.</summary>
    public void Hide()
    {
        lock (this.gate)
        {
            if (this.screen == AudienceScreen.None)
                return;
            this.screen = AudienceScreen.None;
        }
        this.Raise(RoomChange.None);
    }

    /// <summary>
    /// A key pressed in a show window, before the show sees it: Esc takes away whatever is over the slides (and only a
    /// second Esc ends the show). True when it was used.
    /// </summary>
    public bool DismissOnKey(string key)
    {
        if (key != "Escape" || this.Screen == AudienceScreen.None)
            return false;
        this.Hide();
        return true;
    }

    // ---------------------------------------------------------------------------------------------
    // Questions
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// A question from the audience page: tidied (control characters out, spaces run together), checked for length, and
    /// held to <see cref="QuestionsPerPhone"/> in ten minutes and one every <see cref="QuestionGap"/> from a phone, and
    /// <see cref="SendsPerAddressPerMinute"/> from an address.
    /// </summary>
    public AskResult Ask(string? client, string sender, string? name, string? text)
    {
        if (!IsClientId(client))
            return AskResult.BadClient;
        var question = Tidy(text);
        var who = Tidy(name);
        if (question.Length == 0)
            return AskResult.Empty;
        if (question.Length > MaxQuestion || who.Length > MaxName)
            return AskResult.TooLong;

        var now = this.time.GetUtcNow();
        lock (this.gate)
        {
            if (!this.questionsOn || this.address == null)
                return AskResult.Off;
            if (this.questions.Count >= MaxQuestions)
                return AskResult.Full;
            if (!this.phoneGap.CanTake(client!, now) || !this.phoneQuestions.CanTake(client!, now) || !this.addressSends.CanTake(sender, now))
                return AskResult.TooSoon;
            this.phoneGap.Take(client!, now);
            this.phoneQuestions.Take(client!, now);
            this.addressSends.Take(sender, now);
            this.questions.Add(new AudienceQuestion(this.nextQuestion++, who.Length == 0 ? null : who, question, now, QuestionState.New));
        }
        this.Raise(RoomChange.Questions);
        return AskResult.Sent;
    }

    /// <summary>Marks a question answered: it stays listed, greyed. Answered again, it's new again.</summary>
    public void Answer(int id) => this.SetState(id, q => q.State == QuestionState.Answered ? QuestionState.New : QuestionState.Answered);

    /// <summary>Takes a question off the list, and off the screen if it's there.</summary>
    public void Dismiss(int id) => this.SetState(id, _ => QuestionState.Dismissed);

    /// <summary>Every question gone.</summary>
    public void ClearQuestions()
    {
        lock (this.gate)
        {
            this.questions.Clear();
            this.upvotedByPhone.Clear();
            this.upvotesByAddress.Clear();
            if (this.screen == AudienceScreen.Question)
                this.screen = AudienceScreen.None;
        }
        this.Raise(RoomChange.Questions);
    }

    void SetState(int id, Func<AudienceQuestion, QuestionState> next)
    {
        lock (this.gate)
        {
            var at = this.questions.FindIndex(q => q.Id == id);
            if (at < 0)
                return;
            var question = this.questions[at];
            var state = next(question);
            this.questions[at] = question with { State = state };
            if (state == QuestionState.Dismissed && this.screen == AudienceScreen.Question && this.shownQuestion == id)
                this.screen = AudienceScreen.None;
        }
        this.Raise(RoomChange.Questions);
    }

    /// <summary>
    /// An upvote from the audience page (or, with <paramref name="up"/> false, one taken back): counted once per phone a
    /// question, only on a question waiting to be answered, while questions are taken and listed. Held to
    /// <see cref="UpvotesPerPhonePerMinute"/> from a phone, <see cref="UpvotesPerAddressPerMinute"/> from an address (a
    /// share of their own, never the questions', the votes' or the reactions'), and <see cref="UpvotesPerAddress"/>
    /// phones from an address on one question. Asking for what's already so changes nothing.
    /// </summary>
    public UpvoteResult Upvote(string? client, string sender, int id, bool up = true)
    {
        if (!IsClientId(client))
            return UpvoteResult.BadClient;
        var now = this.time.GetUtcNow();
        lock (this.gate)
        {
            if (!this.questionsOn || !this.questionListOn || this.address == null)
                return UpvoteResult.Off;
            var at = this.questions.FindIndex(q => q.Id == id && q.State != QuestionState.Dismissed);
            if (at < 0)
                return UpvoteResult.NoSuchQuestion;
            var question = this.questions[at];
            if (question.State == QuestionState.Answered)
                return UpvoteResult.Answered;
            var mine = this.upvotedByPhone.GetValueOrDefault(client!);
            var had = mine?.Contains(id) == true;
            if (had == up)
                return UpvoteResult.Counted;
            if (!this.upvotesByAddress.TryGetValue(id, out var byAddress))
            {
                byAddress = new Dictionary<string, int>(StringComparer.Ordinal);
                this.upvotesByAddress[id] = byAddress;
            }
            var fromAddress = byAddress.GetValueOrDefault(sender);
            if ((up && fromAddress >= UpvotesPerAddress) || !this.phoneUpvotes.CanTake(client!, now) || !this.addressUpvotes.CanTake(sender, now))
                return UpvoteResult.TooMany;
            this.phoneUpvotes.Take(client!, now);
            this.addressUpvotes.Take(sender, now);
            if (mine == null)
            {
                mine = [];
                this.upvotedByPhone[client!] = mine;
            }
            if (up)
            {
                mine.Add(id);
                byAddress[sender] = fromAddress + 1;
            }
            else
            {
                mine.Remove(id);
                // Taken back from wherever it was given: the address's count never goes below nothing.
                byAddress[sender] = Math.Max(0, fromAddress - 1);
            }
            this.questions[at] = question with { Votes = Math.Max(0, question.Votes + (up ? 1 : -1)) };
        }
        this.Raise(RoomChange.Questions);
        return UpvoteResult.Counted;
    }

    /// <summary>The questions a phone upvoted, by id; empty when it upvoted none.</summary>
    public IReadOnlySet<int> UpvotedBy(string? client)
    {
        if (!IsClientId(client))
            return new HashSet<int>();
        lock (this.gate)
            return this.upvotedByPhone.TryGetValue(client!, out var mine) ? mine.ToHashSet() : new HashSet<int>();
    }

    // ---------------------------------------------------------------------------------------------
    // The poll
    // ---------------------------------------------------------------------------------------------

    /// <summary>What's wrong with a poll before it's made, or <see cref="PollProblem.None"/>. Empty options are left out.</summary>
    public static PollProblem Check(string? question, IEnumerable<string?> options)
    {
        var asked = Tidy(question);
        var choices = options.Select(Tidy).Where(o => o.Length > 0).ToList();
        if (asked.Length == 0)
            return PollProblem.NoQuestion;
        if (choices.Count < MinOptions)
            return PollProblem.TooFewOptions;
        if (choices.Count > MaxOptions)
            return PollProblem.TooManyOptions;
        if (asked.Length > MaxPollQuestion || choices.Any(o => o.Length > MaxOption))
            return PollProblem.TooLong;
        return PollProblem.None;
    }

    /// <summary>
    /// A new poll, ready but not open, in place of any there was (its votes go with it). Empty options are left out. Its
    /// results come off the screen if they were on it.
    /// </summary>
    /// <param name="savedId">The saved poll it's loaded from, which becomes <see cref="LastSavedPoll"/>; null for one made on the spot.</param>
    /// <param name="rules">How it runs, its right answer by its place among the options that aren't empty; plain when not given.</param>
    public PollProblem CreatePoll(string? question, IEnumerable<string?> options, string? savedId = null, PollRules? rules = null)
    {
        var list = options.ToList();
        var problem = Check(question, list);
        if (problem != PollProblem.None)
            return problem;
        var choices = list.Select(Tidy).Where(o => o.Length > 0).ToArray();
        lock (this.gate)
        {
            this.Disarm();
            this.poll = new Ballot($"p{this.nextPoll++}", Tidy(question), choices, savedId, (rules ?? PollRules.Plain).For(choices.Length));
            if (savedId != null)
                this.lastSaved = savedId;
            if (this.screen == AudienceScreen.Poll)
                this.screen = AudienceScreen.None;
        }
        this.Raise(RoomChange.State);
        return PollProblem.None;
    }

    /// <summary>
    /// Opens the poll for votes (again, if it was closed: the votes cast are kept). One with a time limit closes itself
    /// that long from now, the whole limit again when it's opened again.
    /// </summary>
    public void OpenPoll()
    {
        lock (this.gate)
        {
            if (this.poll is not { } open || open.State == PollState.Open)
                return;
            open.State = PollState.Open;
            if (open.Rules.TimeLimit > 0)
                this.Arm(this.time.GetUtcNow() + TimeSpan.FromSeconds(open.Rules.TimeLimit));
        }
        this.Raise(RoomChange.State);
    }

    /// <summary>
    /// More time for an open poll with a limit (or less, never past now), up to <see cref="PollRules.MaxTimeLimit"/> from
    /// now. Nothing for a poll without one.
    /// </summary>
    public void AddTime(TimeSpan by)
    {
        lock (this.gate)
        {
            if (this.poll is not { State: PollState.Open, ClosesAt: { } at })
                return;
            var now = this.time.GetUtcNow();
            var until = at + by;
            this.Arm(until < now ? now : until > now.AddSeconds(PollRules.MaxTimeLimit) ? now.AddSeconds(PollRules.MaxTimeLimit) : until);
        }
        this.Raise(RoomChange.State);
    }

    /// <summary>
    /// Closes the poll: no more votes, and the results stay for the screen and the audience. Results that were hidden go up
    /// on the slides.
    /// </summary>
    public void ClosePoll()
    {
        lock (this.gate)
        {
            if (!this.CloseLocked())
                return;
        }
        this.Raise(RoomChange.State);
    }

    /// <summary>The poll gone, and its results off the screen.</summary>
    public void ClearPoll()
    {
        lock (this.gate)
        {
            this.poll = null;
            this.Disarm();
            if (this.screen == AudienceScreen.Poll)
                this.screen = AudienceScreen.None;
        }
        this.Raise(RoomChange.State);
    }

    /// <summary>Under the lock: closes an open or ready poll. False when there's none, or it's closed already.</summary>
    bool CloseLocked()
    {
        if (this.poll is not { } ballot || ballot.State == PollState.Closed)
            return false;
        var wasOpen = ballot.State == PollState.Open;
        ballot.State = PollState.Closed;
        this.Disarm();
        if (wasOpen && ballot.Rules.HideResults)
            this.screen = AudienceScreen.Poll;
        return true;
    }

    /// <summary>Under the lock: the poll closes itself at <paramref name="at"/>.</summary>
    void Arm(DateTimeOffset at)
    {
        this.poll!.ClosesAt = at;
        var due = at - this.time.GetUtcNow();
        var when = due > TimeSpan.Zero ? due : TimeSpan.Zero;
        if (this.closer == null)
            this.closer = this.time.CreateTimer(_ => this.CloseWhenDue(), null, when, Timeout.InfiniteTimeSpan);
        else
            this.closer.Change(when, Timeout.InfiniteTimeSpan);
    }

    /// <summary>Under the lock: no time limit running.</summary>
    void Disarm()
    {
        if (this.poll != null)
            this.poll.ClosesAt = null;
        this.closer?.Dispose();
        this.closer = null;
    }

    /// <summary>The timer: closes the poll if its time is up (it may have been given more since the timer was set).</summary>
    void CloseWhenDue()
    {
        lock (this.gate)
        {
            if (this.poll is not { State: PollState.Open, ClosesAt: { } at })
                return;
            var now = this.time.GetUtcNow();
            if (at > now)
            {
                this.closer?.Change(at - now, Timeout.InfiniteTimeSpan);
                return;
            }
            this.CloseLocked();
        }
        this.Raise(RoomChange.State);
    }

    /// <summary>A vote for one option: see <see cref="Vote(string?, string, string?, IReadOnlyList{int})"/>.</summary>
    public VoteResult Vote(string? client, string sender, string? pollId, int option) => this.Vote(client, sender, pollId, [option]);

    /// <summary>
    /// A vote from the audience page: one to <see cref="PollRules.MostPicks"/> different options, counted once per phone in
    /// a poll (changed in place where the poll lets people change their vote), only while it's open and its time isn't up,
    /// and held to <see cref="VotesPerAddress"/> phones per poll and <see cref="SendsPerAddressPerMinute"/> sends a minute
    /// from an address.
    /// </summary>
    public VoteResult Vote(string? client, string sender, string? pollId, IReadOnlyList<int> picks)
    {
        if (!IsClientId(client))
            return VoteResult.BadClient;
        var now = this.time.GetUtcNow();
        lock (this.gate)
        {
            if (this.poll is not { } open || open.Id != pollId || open.State != PollState.Open || open.ClosesAt <= now)
                return VoteResult.NotOpen;
            if (picks.Count == 0 || picks.Any(p => p < 0 || p >= open.Options.Length))
                return VoteResult.NoSuchOption;
            if (picks.Count > open.Rules.MostPicks || picks.Distinct().Count() != picks.Count)
                return VoteResult.TooManyPicks;
            var before = open.ByPhone.GetValueOrDefault(client!);
            if (before != null && !open.Rules.ChangeVote)
                return VoteResult.AlreadyVoted;
            // A change is the same phone again: it doesn't take another of the address's share.
            var fromAddress = open.ByAddress.GetValueOrDefault(sender);
            if ((before == null && fromAddress >= VotesPerAddress) || !this.addressSends.CanTake(sender, now))
                return VoteResult.TooMany;
            this.addressSends.Take(sender, now);
            foreach (var old in before ?? [])
                open.Counts[old]--;
            foreach (var pick in picks)
                open.Counts[pick]++;
            open.ByPhone[client!] = picks.Order().ToArray();
            if (before == null)
                open.ByAddress[sender] = fromAddress + 1;
        }
        this.Raise(RoomChange.State);
        return VoteResult.Counted;
    }

    /// <summary>The options a phone voted for in the poll there is now, in order, or null when it hasn't.</summary>
    public IReadOnlyList<int>? VotedFor(string? client)
    {
        if (!IsClientId(client))
            return null;
        lock (this.gate)
            return this.poll != null && this.poll.ByPhone.TryGetValue(client!, out var picks) ? picks : null;
    }

    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// A phone's id as its page makes it: 16 to 64 letters, digits, dashes and underscores. Anything else is refused
    /// before it's kept anywhere.
    /// </summary>
    public static bool IsClientId(string? client)
        => client is { Length: >= 16 and <= 64 } && client.All(c => Char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    /// <summary>
    /// Text as people typed it, made safe to keep and show: control characters (new lines among them) become spaces,
    /// runs of spaces become one, and the ends are trimmed. Escaping is the page's and the view's job, never this.
    /// </summary>
    public static string Tidy(string? text)
    {
        if (String.IsNullOrEmpty(text))
            return "";
        var tidy = new StringBuilder(text.Length);
        var space = false;
        foreach (var c in text.Select(c => Char.IsControl(c) || Char.IsWhiteSpace(c) ? ' ' : c))
        {
            if (c != ' ' || !space)
                tidy.Append(c);
            space = c == ' ';
        }
        return tidy.ToString().Trim();
    }

    /// <summary>Says what changed: always <see cref="Changed"/>, and the phones' events for what they show.</summary>
    void Raise(RoomChange change)
    {
        this.Changed?.Invoke(this, EventArgs.Empty);
        if (change.HasFlag(RoomChange.State))
            this.StateChanged?.Invoke(this, EventArgs.Empty);
        if (change.HasFlag(RoomChange.Questions))
            this.QuestionsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The poll and who voted in it, kept under the room's lock.</summary>
    sealed class Ballot(string id, string question, string[] options, string? savedId, PollRules rules)
    {
        public string Id { get; } = id;

        public string? SavedId { get; } = savedId;

        public string Question { get; } = question;

        public string[] Options { get; } = options;

        public int[] Counts { get; } = new int[options.Length];

        public PollState State { get; set; } = PollState.Ready;

        public PollRules Rules { get; } = rules;

        /// <summary>When an open poll with a time limit closes itself.</summary>
        public DateTimeOffset? ClosesAt { get; set; }

        /// <summary>Each phone's vote, by its id: one each, of one or more options.</summary>
        public Dictionary<string, int[]> ByPhone { get; } = new(StringComparer.Ordinal);

        /// <summary>How many votes came from each address.</summary>
        public Dictionary<string, int> ByAddress { get; } = new(StringComparer.Ordinal);

        public AudiencePollView View() => new(this.Id, this.Question, this.Options, this.Counts.ToArray(), this.State, this.SavedId, this.ByPhone.Count, this.ClosesAt) { Rules = this.Rules };
    }

    /// <summary>
    /// So many sends per key in a sliding window of time. Keys with nothing in the window are forgotten as it moves, so a
    /// crowd that came and went leaves nothing behind.
    /// </summary>
    sealed class Limiter(int count, TimeSpan per)
    {
        readonly Dictionary<string, Queue<DateTimeOffset>> sent = new(StringComparer.Ordinal);

        public bool CanTake(string key, DateTimeOffset now)
        {
            this.Forget(now);
            return !this.sent.TryGetValue(key, out var times) || times.Count < count;
        }

        public void Take(string key, DateTimeOffset now)
        {
            if (!this.sent.TryGetValue(key, out var times))
            {
                times = new Queue<DateTimeOffset>();
                this.sent[key] = times;
            }
            times.Enqueue(now);
        }

        public void Clear() => this.sent.Clear();

        void Forget(DateTimeOffset now)
        {
            var since = now - per;
            foreach (var times in this.sent.Values)
            {
                while (times.Count > 0 && times.Peek() <= since)
                    times.Dequeue();
            }
            foreach (var key in this.sent.Where(s => s.Value.Count == 0).Select(s => s.Key).ToList())
                this.sent.Remove(key);
        }
    }
}
