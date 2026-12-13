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
public enum VoteResult { Counted, AlreadyVoted, NotOpen, NoSuchOption, TooMany, BadClient }

/// <summary>What's wrong with a poll the presenter typed, or nothing.</summary>
public enum PollProblem { None, NoQuestion, TooFewOptions, TooManyOptions, TooLong }

/// <summary>A question from someone in the room, as the presenter sees it.</summary>
/// <param name="Name">The name they gave, or null when they gave none.</param>
public sealed record AudienceQuestion(int Id, string? Name, string Text, DateTimeOffset Asked, QuestionState State);

/// <summary>The poll as it stands: its options and the votes for each.</summary>
/// <param name="SavedId">The saved poll it was loaded from (see <see cref="PollLibrary"/>), or null for one made on the spot.</param>
public sealed record AudiencePollView(string Id, string Question, IReadOnlyList<string> Options, IReadOnlyList<int> Counts, PollState State, string? SavedId = null)
{
    public int Total => this.Counts.Sum();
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

    readonly TimeProvider time;
    readonly Lock gate = new();
    readonly List<AudienceQuestion> questions = [];
    readonly Limiter phoneQuestions = new(QuestionsPerPhone, QuestionWindow);
    readonly Limiter phoneGap = new(1, QuestionGap);
    readonly Limiter addressSends = new(SendsPerAddressPerMinute, TimeSpan.FromMinutes(1));
    Ballot? poll;
    string? lastSaved;
    int nextQuestion = 1;
    int nextPoll = 1;
    AudienceScreen screen;
    int? shownQuestion;
    string? address;
    bool questionsOn = true;

    public AudienceRoom(TimeProvider time) => this.time = time;

    /// <summary>A question, a vote, the poll, the screen or the address changed. Any thread.</summary>
    public event EventHandler? Changed;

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
            this.Raise();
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
        this.Raise();
    }

    /// <summary>A fresh room for a new audience: no questions, no poll, the slides on screen.</summary>
    public void Reset()
    {
        lock (this.gate)
        {
            this.questions.Clear();
            this.poll = null;
            this.lastSaved = null;
            this.screen = AudienceScreen.None;
            this.shownQuestion = null;
            this.phoneQuestions.Clear();
            this.phoneGap.Clear();
            this.addressSends.Clear();
        }
        this.Raise();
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
        this.Raise();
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
        this.Raise();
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
        this.Raise();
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
        this.Raise();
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
        this.Raise();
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
        this.Raise();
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
            if (this.screen == AudienceScreen.Question)
                this.screen = AudienceScreen.None;
        }
        this.Raise();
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
        this.Raise();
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
    public PollProblem CreatePoll(string? question, IEnumerable<string?> options, string? savedId = null)
    {
        var list = options.ToList();
        var problem = Check(question, list);
        if (problem != PollProblem.None)
            return problem;
        lock (this.gate)
        {
            this.poll = new Ballot($"p{this.nextPoll++}", Tidy(question), list.Select(Tidy).Where(o => o.Length > 0).ToArray(), savedId);
            if (savedId != null)
                this.lastSaved = savedId;
            if (this.screen == AudienceScreen.Poll)
                this.screen = AudienceScreen.None;
        }
        this.Raise();
        return PollProblem.None;
    }

    /// <summary>Opens the poll for votes (again, if it was closed: the votes cast are kept).</summary>
    public void OpenPoll() => this.SetPoll(PollState.Open);

    /// <summary>Closes the poll: no more votes, and the results stay for the screen and the audience.</summary>
    public void ClosePoll() => this.SetPoll(PollState.Closed);

    /// <summary>The poll gone, and its results off the screen.</summary>
    public void ClearPoll()
    {
        lock (this.gate)
        {
            this.poll = null;
            if (this.screen == AudienceScreen.Poll)
                this.screen = AudienceScreen.None;
        }
        this.Raise();
    }

    void SetPoll(PollState state)
    {
        lock (this.gate)
        {
            if (this.poll == null || this.poll.State == state)
                return;
            this.poll.State = state;
        }
        this.Raise();
    }

    /// <summary>
    /// A vote from the audience page: counted once per phone in a poll, only while it's open, and held to
    /// <see cref="VotesPerAddress"/> per poll and <see cref="SendsPerAddressPerMinute"/> a minute from an address.
    /// </summary>
    public VoteResult Vote(string? client, string sender, string? pollId, int option)
    {
        if (!IsClientId(client))
            return VoteResult.BadClient;
        var now = this.time.GetUtcNow();
        lock (this.gate)
        {
            if (this.poll is not { } open || open.Id != pollId || open.State != PollState.Open)
                return VoteResult.NotOpen;
            if (option < 0 || option >= open.Options.Length)
                return VoteResult.NoSuchOption;
            if (open.ByPhone.ContainsKey(client!))
                return VoteResult.AlreadyVoted;
            var fromAddress = open.ByAddress.GetValueOrDefault(sender);
            if (fromAddress >= VotesPerAddress || !this.addressSends.CanTake(sender, now))
                return VoteResult.TooMany;
            this.addressSends.Take(sender, now);
            open.ByPhone[client!] = option;
            open.ByAddress[sender] = fromAddress + 1;
            open.Counts[option]++;
        }
        this.Raise();
        return VoteResult.Counted;
    }

    /// <summary>The option a phone voted for in the poll there is now, or null.</summary>
    public int? VotedFor(string? client)
    {
        if (!IsClientId(client))
            return null;
        lock (this.gate)
            return this.poll != null && this.poll.ByPhone.TryGetValue(client!, out var option) ? option : null;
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

    void Raise() => this.Changed?.Invoke(this, EventArgs.Empty);

    /// <summary>The poll and who voted in it, kept under the room's lock.</summary>
    sealed class Ballot(string id, string question, string[] options, string? savedId)
    {
        public string Id { get; } = id;

        public string? SavedId { get; } = savedId;

        public string Question { get; } = question;

        public string[] Options { get; } = options;

        public int[] Counts { get; } = new int[options.Length];

        public PollState State { get; set; } = PollState.Ready;

        /// <summary>Each phone's vote, by its id: one each.</summary>
        public Dictionary<string, int> ByPhone { get; } = new(StringComparer.Ordinal);

        /// <summary>How many votes came from each address.</summary>
        public Dictionary<string, int> ByAddress { get; } = new(StringComparer.Ordinal);

        public AudiencePollView View() => new(this.Id, this.Question, this.Options, this.Counts.ToArray(), this.State, this.SavedId);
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
