using System.Text.Json;
using System.Text.Json.Nodes;
using Shiny;

namespace Notcho.Services;

/// <summary>
/// A poll made ahead of a talk and kept: its question and options as the person wrote them, in their places (an option
/// left empty stays empty, so the option boxes in Settings keep lining up with what's kept). It never holds results: those
/// belong to the room, and start again each time the poll is loaded.
/// </summary>
/// <param name="Id">Its id, "poll-1" and on: what a deck key that opens it keeps.</param>
/// <param name="Slide">The slide it opens on by itself during a show, or null.</param>
public sealed record SavedPoll(string Id, string Question, IReadOnlyList<string> Options, PollSlide? Slide = null)
{
    /// <summary>
    /// How it runs, plain when nothing's been set. Its right answer is by the option's place as kept here, empty options
    /// and all, so it stays on the option it was given to while the boxes around it are filled in; <see cref="RoomRules"/>
    /// is the room's.
    /// </summary>
    public PollRules Rules { get; init; } = PollRules.Plain;

    /// <summary>
    /// The rules as the room takes them: the right answer moved to its place among the options that aren't empty (gone if
    /// its own box is), and the rest held to how many options there are.
    /// </summary>
    public PollRules RoomRules
    {
        get
        {
            int? correct = this.Rules.Correct is { } c && c < this.Options.Count && AudienceRoom.Tidy(this.Options[c]).Length > 0
                ? this.Options.Take(c).Count(o => AudienceRoom.Tidy(o).Length > 0)
                : null;
            return (this.Rules with { Correct = correct }).For(this.Choices.Count);
        }
    }

    /// <summary>The options people get to pick from: tidied, empty ones left out.</summary>
    public IReadOnlyList<string> Choices => this.Options.Select(AudienceRoom.Tidy).Where(o => o.Length > 0).ToList();

    /// <summary>What stops it being asked, by the room's own rules, or <see cref="PollProblem.None"/>.</summary>
    public PollProblem Problem => AudienceRoom.Check(this.Question, this.Options);

    /// <summary>It can be loaded into the room: a question and two to six options, none too long.</summary>
    public bool IsReady => this.Problem == PollProblem.None;

    /// <summary>Its question as a list shows it, tidied.</summary>
    public string Title => AudienceRoom.Tidy(this.Question);
}

/// <summary>
/// A slide a saved poll opens on, during a show of Notcho's own: the deck by its file's name (the folder isn't kept, as the
/// polls sync to computers where the deck is somewhere else) and the slide by its number in the deck, from 1.
/// </summary>
public sealed record PollSlide(string Deck, int Number)
{
    /// <summary>The longest a deck's name may be kept.</summary>
    public const int MaxDeck = 200;

    /// <summary>A deck's file as a poll names it: its name alone, with its extension.</summary>
    public static string DeckOf(string path) => System.IO.Path.GetFileName(path);

    /// <summary>This is the slide on screen: the same deck's name, whatever its case, and the same number.</summary>
    public bool Is(string deckPath, int slideIndex)
        => String.Equals(this.Deck, DeckOf(deckPath), StringComparison.OrdinalIgnoreCase) && this.Number == slideIndex + 1;
}

/// <summary>
/// How saved polls are kept in <see cref="DesktopSettings.PresentationPolls"/>, apart from the library so it can be
/// tested: one JSON object an entry (<c>{"id":…,"question":…,"options":[…]}</c>, then each of its rules and its slide only
/// when it has one, so a plain poll is kept as an older Notcho kept it), so commas, bars, quotes and new lines in
/// what people write come back as they went in.
/// </summary>
public static class SavedPolls
{
    /// <summary>The most a question or option keeps, well past what the room allows, so a paste can't bloat the settings.</summary>
    public const int MaxStored = 1000;

    /// <summary>The polls in their order. An entry that can't be read, has a bad id, or repeats an id is left out.</summary>
    public static IReadOnlyList<SavedPoll> Parse(IReadOnlyList<string> entries)
        => entries.Select(ParseEntry).OfType<SavedPoll>().DistinctBy(p => p.Id).ToList();

    /// <summary>The entries to keep, in order: empty options at the end dropped, every text held to <see cref="MaxStored"/>.</summary>
    public static string[] Format(IEnumerable<SavedPoll> polls) => polls.Select(FormatEntry).ToArray();

    /// <summary>An id for a new poll: "poll-1", or the next one free.</summary>
    public static string NewId(IReadOnlyList<SavedPoll> polls)
    {
        var taken = polls.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
        return Enumerable.Range(1, polls.Count + 1).Select(n => $"poll-{n}").First(id => !taken.Contains(id));
    }

    /// <summary>An id as kept: lower case letters, digits and dashes, one to 40 of them.</summary>
    public static bool IsValidId(string? id)
        => id is { Length: > 0 and <= 40 } && id.All(c => Char.IsAsciiLetterLower(c) || Char.IsAsciiDigit(c) || c == '-');

    /// <summary>The options to keep: at most <see cref="AudienceRoom.MaxOptions"/> places, empty ones at the end dropped.</summary>
    public static IReadOnlyList<string> CleanOptions(IEnumerable<string?> options)
    {
        var kept = options.Take(AudienceRoom.MaxOptions).Select(o => Clip(o ?? "")).ToList();
        while (kept.Count > 0 && kept[^1].Trim().Length == 0)
            kept.RemoveAt(kept.Count - 1);
        return kept;
    }

    static string Clip(string text) => text.Length > MaxStored ? text[..MaxStored] : text;

    static string FormatEntry(SavedPoll poll)
    {
        var options = new JsonArray(CleanOptions(poll.Options).Select(o => (JsonNode?)JsonValue.Create(o)).ToArray());
        var entry = new JsonObject
        {
            ["id"] = poll.Id,
            ["question"] = Clip(poll.Question),
            ["options"] = options
        };
        var rules = poll.Rules;
        if (rules.TimeLimit > 0)
            entry["limit"] = Math.Min(rules.TimeLimit, PollRules.MaxTimeLimit);
        if (rules.HideResults)
            entry["hide"] = true;
        if (rules.Correct is { } correct and >= 0 and < AudienceRoom.MaxOptions)
            entry["correct"] = correct;
        if (rules.MostPicks > 1)
            entry["picks"] = Math.Min(rules.MostPicks, AudienceRoom.MaxOptions);
        if (rules.ChangeVote)
            entry["change"] = true;
        if (poll.Slide is { Number: > 0 } slide && slide.Deck.Trim().Length > 0)
        {
            entry["deck"] = slide.Deck.Length > PollSlide.MaxDeck ? slide.Deck[..PollSlide.MaxDeck] : slide.Deck;
            entry["slide"] = slide.Number;
        }
        return entry.ToJsonString();
    }

    static SavedPoll? ParseEntry(string entry)
    {
        JsonNode? node;
        try
        {
            node = JsonNode.Parse(entry);
        }
        catch (JsonException)
        {
            return null;
        }
        if (node is not JsonObject poll)
            return null;
        var id = Read(poll["id"]);
        if (!IsValidId(id))
            return null;
        var options = poll["options"] is JsonArray list ? list.Select(o => Read(o) ?? "") : [];
        var rules = new PollRules(
            Math.Clamp(Number(poll["limit"]) ?? 0, 0, PollRules.MaxTimeLimit),
            Flag(poll["hide"]),
            Number(poll["correct"]) is { } correct and >= 0 and < AudienceRoom.MaxOptions ? correct : null,
            Math.Clamp(Number(poll["picks"]) ?? 1, 1, AudienceRoom.MaxOptions),
            Flag(poll["change"]));
        var deck = Read(poll["deck"]);
        var slide = deck is { Length: > 0 and <= PollSlide.MaxDeck } && Number(poll["slide"]) is { } number and > 0 ? new PollSlide(deck, number) : null;
        return new SavedPoll(id!, Clip(Read(poll["question"]) ?? ""), CleanOptions(options), slide) { Rules = rules };
    }

    static string? Read(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    static int? Number(JsonNode? node) => node is JsonValue value && value.TryGetValue<int>(out var number) ? number : null;

    static bool Flag(JsonNode? node) => node is JsonValue value && value.TryGetValue<bool>(out var flag) && flag;
}

/// <summary>The audience view's switch, as the poll keys see it: so a key can turn it on before loading a poll.</summary>
public interface IAudienceSwitch
{
    /// <summary>The audience view can run on this head.</summary>
    bool IsAvailable { get; }

    bool IsRunning { get; }

    /// <summary>Turns it on, with a fresh room; nothing when it's on already.</summary>
    Task StartAsync();

    /// <summary>On or off, or anything in the room changed. On the main thread.</summary>
    event EventHandler? Changed;
}

/// <summary>
/// The polls made before a talk (Settings ▸ Polls) and kept in the Presentation chip's settings: added, edited,
/// duplicated, deleted and put in order there, then loaded into the audience view's room one at a time during the talk
/// (the audience card, a deck key, Next poll). Loading one makes a fresh poll in the room from it, so its results start
/// at nothing every time and the saved poll never changes.
/// </summary>
[Singleton(AsSelf = true)]
public sealed class PollLibrary
{
    readonly DesktopSettings settings;
    readonly AudienceRoom room;

    public PollLibrary(DesktopSettings settings, AudienceRoom room)
    {
        this.settings = settings;
        this.room = room;
        settings.Changed += (_, key) =>
        {
            if (key == nameof(DesktopSettings.PresentationPolls))
                this.Changed?.Invoke(this, EventArgs.Empty);
        };
    }

    /// <summary>A poll was added, changed, moved or deleted, here or by a sync or a restore. On the thread that changed it.</summary>
    public event EventHandler? Changed;

    /// <summary>Every saved poll, in order, ready or not.</summary>
    public IReadOnlyList<SavedPoll> Polls => SavedPolls.Parse(this.settings.PresentationPolls);

    /// <summary>The polls that can be loaded, in order: those with a question and enough options.</summary>
    public IReadOnlyList<SavedPoll> Ready => this.Polls.Where(p => p.IsReady).ToList();

    public SavedPoll? Find(string id) => this.Polls.FirstOrDefault(p => p.Id == id);

    /// <summary>A new poll at the end, empty unless given its question and options. Its id.</summary>
    public string Add(string question = "", IEnumerable<string?>? options = null)
    {
        var polls = this.Polls.ToList();
        var id = SavedPolls.NewId(polls);
        polls.Add(new SavedPoll(id, question, SavedPolls.CleanOptions(options ?? [])));
        this.Save(polls);
        return id;
    }

    /// <summary>
    /// Keeps a poll made on the spot for later, tidied as the room keeps it, when the room would take it; else what's
    /// wrong and nothing kept.
    /// </summary>
    public PollProblem Keep(string? question, IEnumerable<string?> options)
    {
        var list = options.ToList();
        var problem = AudienceRoom.Check(question, list);
        if (problem == PollProblem.None)
            this.Add(AudienceRoom.Tidy(question), list.Select(AudienceRoom.Tidy).Where(o => o.Length > 0));
        return problem;
    }

    /// <summary>A poll's question, as typed.</summary>
    public void SetQuestion(string id, string question) => this.Update(id, p => p with { Question = question });

    /// <summary>One of a poll's options, by its place (0 to <see cref="AudienceRoom.MaxOptions"/> - 1), as typed.</summary>
    public void SetOption(string id, int index, string option)
    {
        if (index < 0 || index >= AudienceRoom.MaxOptions)
            return;
        this.Update(id, p =>
        {
            var options = p.Options.ToList();
            while (options.Count <= index)
                options.Add("");
            options[index] = option;
            return p with { Options = SavedPolls.CleanOptions(options) };
        });
    }

    /// <summary>How a poll runs: its time limit, hidden results, right answer, picks and changing votes.</summary>
    public void SetRules(string id, PollRules rules) => this.Update(id, p => p with { Rules = rules });

    /// <summary>The slide a poll opens on by itself, or none.</summary>
    public void SetSlide(string id, PollSlide? slide) => this.Update(id, p => p with { Slide = slide });

    /// <summary>A poll's question and every option at once, as typed: what the editor's Save keeps.</summary>
    public void SetText(string id, string question, IEnumerable<string?> options)
        => this.Update(id, p => p with { Question = question, Options = SavedPolls.CleanOptions(options) });

    /// <summary>A copy of a poll, just after it, without its slide. The copy's id, or null when there's no such poll.</summary>
    public string? Duplicate(string id)
    {
        var polls = this.Polls.ToList();
        var at = polls.FindIndex(p => p.Id == id);
        if (at < 0)
            return null;
        // Not on its slide too: two polls on one slide would have only the first asked.
        var copy = polls[at] with { Id = SavedPolls.NewId(polls), Slide = null };
        polls.Insert(at + 1, copy);
        this.Save(polls);
        return copy.Id;
    }

    public void Delete(string id)
    {
        var polls = this.Polls.ToList();
        if (polls.RemoveAll(p => p.Id == id) > 0)
            this.Save(polls);
    }

    /// <summary>A poll moved up (negative) or down the order, no further than either end.</summary>
    public void Move(string id, int by)
    {
        var polls = this.Polls.ToList();
        var at = polls.FindIndex(p => p.Id == id);
        if (at < 0)
            return;
        var to = Math.Clamp(at + by, 0, polls.Count - 1);
        if (to == at)
            return;
        var poll = polls[at];
        polls.RemoveAt(at);
        polls.Insert(to, poll);
        this.Save(polls);
    }

    // ---------------------------------------------------------------------------------------------
    // During the talk
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// Loads a saved poll as the room's poll, in place of the one there is, with no votes; opened straight away when asked.
    /// False when there's no such poll or it isn't ready.
    /// </summary>
    public bool Use(string id, bool open = false)
    {
        if (this.Find(id) is not { IsReady: true } poll)
            return false;
        if (this.room.CreatePoll(poll.Question, poll.Options, poll.Id, poll.RoomRules) != PollProblem.None)
            return false;
        if (open)
            this.room.OpenPoll();
        return true;
    }

    /// <summary>
    /// The ready poll after the one loaded last in this room (<see cref="AudienceRoom.LastSavedPoll"/>), or the first when
    /// none has been or it's been deleted since. Null after the last: the list doesn't go round again.
    /// </summary>
    public SavedPoll? Next
    {
        get
        {
            var polls = this.Polls;
            var last = this.room.LastSavedPoll;
            var at = last == null ? -1 : polls.ToList().FindIndex(p => p.Id == last);
            return polls.Skip(at + 1).FirstOrDefault(p => p.IsReady);
        }
    }

    /// <summary>Loads <see cref="Next"/>, opened when asked. False when there's none left.</summary>
    public bool UseNext(bool open = false) => this.Next is { } next && this.Use(next.Id, open);

    /// <summary>
    /// The ready poll that opens on this slide of this deck, first in the order, unless it's been opened by its slide in
    /// this show already (<paramref name="opened"/>): going back over the slide doesn't ask it again.
    /// </summary>
    public static SavedPoll? ForSlide(IReadOnlyList<SavedPoll> polls, string deckPath, int slideIndex, IReadOnlySet<string> opened)
        => polls.FirstOrDefault(p => p.IsReady && p.Slide is { } slide && slide.Is(deckPath, slideIndex) && !opened.Contains(p.Id));

    void Update(string id, Func<SavedPoll, SavedPoll> change)
    {
        var polls = this.Polls.ToList();
        var at = polls.FindIndex(p => p.Id == id);
        if (at < 0)
            return;
        polls[at] = change(polls[at]);
        this.Save(polls);
    }

    void Save(IEnumerable<SavedPoll> polls) => this.settings.PresentationPolls = SavedPolls.Format(polls);
}
