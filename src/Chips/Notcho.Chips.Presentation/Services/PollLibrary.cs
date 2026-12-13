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
public sealed record SavedPoll(string Id, string Question, IReadOnlyList<string> Options)
{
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
/// How saved polls are kept in <see cref="DesktopSettings.PresentationPolls"/>, apart from the library so it can be
/// tested: one JSON object an entry (<c>{"id":…,"question":…,"options":[…]}</c>), so commas, bars, quotes and new lines in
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
        return new SavedPoll(id!, Clip(Read(poll["question"]) ?? ""), CleanOptions(options));
    }

    static string? Read(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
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

    /// <summary>A copy of a poll, just after it. The copy's id, or null when there's no such poll.</summary>
    public string? Duplicate(string id)
    {
        var polls = this.Polls.ToList();
        var at = polls.FindIndex(p => p.Id == id);
        if (at < 0)
            return null;
        var copy = polls[at] with { Id = SavedPolls.NewId(polls) };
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
        if (this.room.CreatePoll(poll.Question, poll.Options, poll.Id) != PollProblem.None)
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
