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
public sealed record AudienceState(long Version, bool Live, string? Title, string? Deck, int Slide, int Position, int Count, string Screen, bool Questions, AudiencePollWire? Poll);

/// <summary>The poll, once it's open (and after it closes), with the votes so far and this phone's own.</summary>
/// <param name="Voted">The option this phone voted for, or null.</param>
public sealed record AudiencePollWire(string Id, string Question, IReadOnlyList<string> Options, IReadOnlyList<int> Counts, int Total, bool Open, int? Voted);

/// <summary>A question sent from the page.</summary>
/// <param name="Client">The phone's own random id, kept by its browser.</param>
public sealed record AudienceAsk(string? Client, string? Name, string? Text);

/// <summary>A vote sent from the page.</summary>
public sealed record AudienceVote(string? Client, string? Poll, int Option);

/// <summary>Why something sent wasn't taken, as a code the page says in its own language.</summary>
public sealed record AudienceRefusal(string Error);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(AudienceState))]
[JsonSerializable(typeof(AudienceAsk))]
[JsonSerializable(typeof(AudienceVote))]
[JsonSerializable(typeof(AudienceRefusal))]
partial class AudienceJson : JsonSerializerContext;
