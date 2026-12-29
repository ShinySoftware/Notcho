using System.Text.Json.Serialization;
using Shiny.UniversalHubs;

namespace Notcho.Deck;

// The uptime module's hub: the phone app's Uptime page showing the computer's watches (up, down, expiring), when each was
// last checked and how long it took, with a Check now. Read only apart from that: the watches are added and edited in
// Settings on the computer. What's said about a watch travels as values (its health, why it failed, its certificate's
// days), never as words, so the phone says it in its own language.

/// <summary>
/// The watches as a phone sees them, at <c>/api/p/uptime</c> (<see cref="UptimeRoutes.Module"/>). The phone joins once
/// connected; from then it hears <see cref="Changed"/> with every watch: on joining, and whenever a check starts or ends or
/// the watches change.
/// </summary>
[UniversalHubContract]
public interface IUptimeHub
{
    /// <summary>Start hearing the watches: all of them come at once, as <see cref="Changed"/>.</summary>
    Task Join();

    /// <summary>Checks one watch now, by its id, or every one with an empty id; one being checked already is left to finish.</summary>
    Task CheckNow(string id);

    /// <summary>Everything a phone shows. Only the newest matters: one still waiting for a slow phone is replaced by the next.</summary>
    [HubDelivery(HubDelivery.Latest)]
    event Action<UptimeBoard> Changed;
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(UptimeBoard))]
public sealed partial class UptimeJson : JsonSerializerContext;

/// <summary>Where the uptime module lives.</summary>
public static class UptimeRoutes
{
    /// <summary>The uptime module's id (the Uptime chip's), and its hub's name. Never renamed.</summary>
    public const string Module = "uptime";
}

/// <summary>What a watch checks, as the phone names it. Numbered as sent: never renumbered.</summary>
public enum UptimeCheck
{
    Page = 0,
    Certificate = 1,
    Tcp = 2,
    Dns = 3,
    Ping = 4
}

/// <summary>How a watch is doing, worst last. Numbered as sent: never renumbered.</summary>
public enum UptimeState
{
    Unknown = 0,
    Up = 1,
    Failing = 2,
    Expiring = 3,
    Certificate = 4,
    Down = 5
}

/// <summary>Why the last check didn't count as up. Numbered as sent: never renumbered.</summary>
public enum UptimeWhy
{
    None = 0,
    Timeout = 1,
    Unreachable = 2,
    Status = 3,
    MissingText = 4,
    Refused = 5,
    NoAddress = 6,
    WrongAddress = 7,
    NotAllowed = 8
}

/// <summary>Every watch, in the person's order.</summary>
/// <param name="Wrong">How many are wrong now (down, or their certificate): what the page's pill says.</param>
public sealed record UptimeBoard(IReadOnlyList<UptimeWatchView> Watches, int Wrong)
{
    /// <summary>No watches, or nothing heard yet.</summary>
    public static readonly UptimeBoard Empty = new([], 0);
}

/// <summary>One watch, as a phone shows it.</summary>
/// <param name="Id">Its id, for <see cref="IUptimeHub.CheckNow"/>.</param>
/// <param name="Title">Its name, or its host when it has none.</param>
/// <param name="Why">Why its last check failed; <see cref="UptimeWhy.None"/> when it was up or there's been none.</param>
/// <param name="Status">The HTTP status a page answered with, for <see cref="UptimeWhy.Status"/>.</param>
/// <param name="Milliseconds">How long its last check that got an answer took.</param>
/// <param name="CheckedSecondsAgo">
/// How long before this was sent it was last checked, in seconds; null before any check. The phone counts on from it by its
/// own clock, so a time of day never has to agree between the two.
/// </param>
/// <param name="CertificateDays">Whole days its certificate has left (negative once it's run out), when one was read.</param>
/// <param name="Checking">A check of it is under way.</param>
public sealed record UptimeWatchView(
    string Id,
    string Title,
    UptimeCheck Kind,
    UptimeState State,
    UptimeWhy Why,
    int? Status,
    int? Milliseconds,
    int? CheckedSecondsAgo,
    int? CertificateDays,
    bool Checking);
