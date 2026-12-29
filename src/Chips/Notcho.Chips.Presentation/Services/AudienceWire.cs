using System.Text.Json.Serialization;
using Notcho.Chips;

namespace Notcho.Services;

/// <summary>The slide show as the audience page sees it: never the notes, the next slide or anything of the computer's.</summary>
/// <param name="DeckId">The deck's id, so a picture of one deck is never taken for another's.</param>
/// <param name="Slide">The deck index of the slide on screen, for its picture.</param>
/// <param name="Position">One-based place among the slides the show plays: the 4 of "4 of 12".</param>
public sealed record AudienceSlide(string DeckId, string Title, int Slide, int Position, int Count, ShowScreen Screen, bool AtEnd);

/// <summary>
/// The audience server's seam on the slide show: what's on screen now, and the picture of it. Kept behind an interface so
/// the server is tested with a fake show.
/// </summary>
interface IAudienceShow
{
    /// <summary>The running show, or null when none runs. Any thread.</summary>
    AudienceSlide? Now();

    /// <summary>A picture of one of the open deck's slides, or null for another deck's.</summary>
    Task<byte[]?> PictureAsync(string deck, int slide, CancellationToken ct);

    /// <summary>The show started, ended or moved. Any thread.</summary>
    event EventHandler? Changed;
}

/// <summary>Everything the audience page shows, at one moment.</summary>
/// <param name="Version">Grows with every change: the page asks to wait for the one after it.</param>
/// <param name="Live">A slide show is running.</param>
/// <param name="Screen">"slide", "black", "white" or "end".</param>
/// <param name="Questions">Questions are being taken.</param>
/// <param name="Reactions">Reactions are being taken: the page shows its buttons while the show runs.</param>
/// <param name="QuestionList">The questions asked are listed for the room to upvote: the page follows them at <c>/api/questions</c>.</param>
public sealed record AudienceState(long Version, bool Live, string? Title, string? Deck, int Slide, int Position, int Count, string Screen, bool Questions, AudiencePollWire? Poll, bool Reactions = false, bool QuestionList = false);

/// <summary>
/// The questions as the room sees them, followed on their own (<c>/api/questions</c>) with a version of their own, so a
/// room upvoting never sends every phone the slide's state again.
/// </summary>
/// <param name="Version">Grows with the list's changes, a few times a second at most: the page asks to wait for the one after it.</param>
/// <param name="On">The list is shown at all.</param>
/// <param name="Open">Upvotes are taken (questions are being taken).</param>
/// <param name="Questions">The questions, most upvoted first, at most <see cref="AudienceServer.ListedQuestions"/>.</param>
/// <param name="Upvoted">The ids of those this phone upvoted.</param>
public sealed record AudienceQuestionsWire(long Version, bool On, bool Open, IReadOnlyList<AudienceQuestionWire> Questions, IReadOnlyList<int> Upvoted);

/// <summary>A question as the room sees it: never a dismissed one, and a name only where its asker gave one.</summary>
public sealed record AudienceQuestionWire(int Id, string Text, string? Name, int Votes, bool Answered);

/// <summary>The poll, once it's open (and after it closes), with the votes so far and this phone's own.</summary>
/// <param name="Counts">The votes for each option; null while the poll hides them, so a phone can't read them early.</param>
/// <param name="Total">How many phones have voted: said even while the counts are hidden.</param>
/// <param name="Voted">The options this phone voted for, or null.</param>
/// <param name="Picks">How many options a phone may pick.</param>
/// <param name="CanChange">A phone may change its vote while the poll is open.</param>
/// <param name="SecondsLeft">What's left of an open poll's time limit, counted down on the phone from when it arrives; null without one.</param>
/// <param name="Correct">The right answer, only once the poll has closed; null before, and for a poll with none.</param>
/// <param name="Quiz">The poll has a right answer, to be told once it closes.</param>
public sealed record AudiencePollWire(
    string Id,
    string Question,
    IReadOnlyList<string> Options,
    IReadOnlyList<int>? Counts,
    int Total,
    bool Open,
    IReadOnlyList<int>? Voted,
    int Picks,
    bool CanChange,
    double? SecondsLeft,
    int? Correct,
    bool Quiz);

/// <summary>A question sent from the page.</summary>
/// <param name="Client">The phone's own random id, kept by its browser.</param>
public sealed record AudienceAsk(string? Client, string? Name, string? Text);

/// <summary>A vote sent from the page: the options picked, or one option alone.</summary>
public sealed record AudienceVote(string? Client, string? Poll, int Option, IReadOnlyList<int>? Options = null);

/// <summary>An upvote sent from the page for a question, or (<paramref name="Up"/> false) taken back.</summary>
public sealed record AudienceUpvote(string? Client, int Question, bool Up = true);

/// <summary>A reaction sent from the page, by its name (<c>heart</c>).</summary>
public sealed record AudienceReact(string? Client, string? Reaction);

/// <summary>Why something sent wasn't taken, as a code the page says in its own language.</summary>
public sealed record AudienceRefusal(string Error);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(AudienceState))]
[JsonSerializable(typeof(AudienceAsk))]
[JsonSerializable(typeof(AudienceVote))]
[JsonSerializable(typeof(AudienceReact))]
[JsonSerializable(typeof(AudienceUpvote))]
[JsonSerializable(typeof(AudienceQuestionsWire))]
[JsonSerializable(typeof(AudienceRefusal))]
partial class AudienceJson : JsonSerializerContext;
