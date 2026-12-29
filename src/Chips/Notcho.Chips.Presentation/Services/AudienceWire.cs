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
/// <param name="Captions">Live captions are shown to the phones: the page follows them at <c>/api/captions</c>.</param>
public sealed record AudienceState(long Version, bool Live, string? Title, string? Deck, int Slide, int Position, int Count, string Screen, bool Questions, AudiencePollWire? Poll, bool Reactions = false, bool QuestionList = false, bool Captions = false);

/// <summary>
/// Live captions as one phone reads them, followed on their own (<c>/api/captions</c>) with a version of their own, as
/// they change many times a second: the newest only, and never the state.
/// </summary>
/// <param name="On">Captions are shown to the phones at all.</param>
/// <param name="Language">The language the lines are in, by its code; null for as spoken.</param>
/// <param name="Crowded">The phone asked for a language there wasn't room for: the lines are as spoken.</param>
/// <param name="Lines">The last phrases said, oldest first: translated where <see cref="AudienceCaptionLine.Translated"/> says.</param>
/// <param name="Partial">The phrase being said, as spoken; always empty for a phone reading another language.</param>
/// <param name="Speaking">Words are coming: a phrase being said, or one being translated.</param>
public sealed record AudienceCaptionsWire(long Version, bool On, string? Language, bool Crowded, IReadOnlyList<AudienceCaptionLine> Lines, string Partial, bool Speaking);

/// <summary>A phrase said, by an id that grows with each, in the phone's language or (where it couldn't be) as spoken.</summary>
public sealed record AudienceCaptionLine(long Id, string Text, bool Translated);

/// <summary>The languages a phone may read captions in, each by its own name; empty when they can't be translated.</summary>
public sealed record AudienceLanguagesWire(IReadOnlyList<AudienceLanguageWire> Languages);

/// <summary>A language by its code and its name in itself.</summary>
public sealed record AudienceLanguageWire(string Code, string Name);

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
[JsonSerializable(typeof(AudienceCaptionsWire))]
[JsonSerializable(typeof(AudienceLanguagesWire))]
[JsonSerializable(typeof(AudienceRefusal))]
partial class AudienceJson : JsonSerializerContext;
