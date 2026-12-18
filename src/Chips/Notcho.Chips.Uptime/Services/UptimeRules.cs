namespace Notcho.Services;

/// <summary>Why a check didn't count as up.</summary>
public enum UptimeProblem
{
    None,
    /// <summary>No answer within <see cref="UptimeRules.Timeout"/>.</summary>
    Timeout,
    /// <summary>The name didn't resolve, the connection was refused, or the handshake failed.</summary>
    Unreachable,
    /// <summary>It answered, with a status that isn't 2xx or 3xx.</summary>
    Status,
    /// <summary>It answered, without the text the watch looks for.</summary>
    MissingText
}

/// <summary>
/// One check's outcome, kept in memory for the tab's line and the rules (see <see cref="UptimeRules.Assess"/>). Never
/// stored or sent: what a page said isn't kept, only whether it was up.
/// </summary>
/// <param name="Up">It answered as the watch wants (a certificate watch: the handshake finished).</param>
/// <param name="Status">The HTTP status, for a page that answered.</param>
/// <param name="Took">From asking to the answer's first line (a certificate watch: the handshake).</param>
/// <param name="CertificateExpires">When the certificate it showed runs out, when one was read.</param>
/// <param name="CertificateTrusted">Whether that certificate's chain and name check out; null when none was read.</param>
public sealed record UptimeResult(
    DateTimeOffset At,
    bool Up,
    UptimeProblem Problem = UptimeProblem.None,
    int? Status = null,
    TimeSpan? Took = null,
    DateTimeOffset? CertificateExpires = null,
    bool? CertificateTrusted = null
);

/// <summary>How a watch is doing, worst last, so the worst of several is the highest.</summary>
public enum UptimeHealth
{
    /// <summary>Not checked yet.</summary>
    Unknown,
    Up,
    /// <summary>The last check failed but the one before didn't: checked again soon before it's called down.</summary>
    Failing,
    /// <summary>Its certificate runs out within the watch's warning window.</summary>
    Expiring,
    /// <summary>Its certificate isn't trusted (a broken chain, the wrong name) or has run out.</summary>
    Certificate,
    /// <summary>Two checks in a row failed.</summary>
    Down
}

/// <summary>A watch's health now, with what the tab and the notch say about it.</summary>
/// <param name="CertificateDays">Whole days until its certificate runs out (negative once it has), when one was read.</param>
/// <param name="Last">The latest check, null before any.</param>
public sealed record UptimeAssessment(UptimeHealth Health, int? CertificateDays, UptimeResult? Last)
{
    /// <summary>Wrong enough to turn the notch red and the deck's key on: down, or its certificate.</summary>
    public bool IsWrong => this.Health >= UptimeHealth.Expiring;
}

/// <summary>
/// Uptime's decisions, with no network, clock or settings of its own, so they're tested with made-up results: what counts
/// as up, how a run of results reads (two failures in a row before down, so a blip never turns the notch red), how many
/// days a certificate has left, and when to check next (jittered, sooner to confirm a failure, backing off while down).
/// </summary>
public static class UptimeRules
{
    /// <summary>How long a check waits for an answer.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    /// <summary>How many results each watch keeps, for its sparkline and its run of failures.</summary>
    public const int HistoryLength = 30;

    /// <summary>How soon a first failure is checked again, to confirm it (never later than the watch's own interval).</summary>
    public static readonly TimeSpan Confirm = TimeSpan.FromSeconds(30);

    /// <summary>The longest a watch that's down waits between checks, however long it's been down.</summary>
    public static readonly TimeSpan LongestBackOff = TimeSpan.FromMinutes(30);

    /// <summary>A page's answer counts as up: any 2xx or 3xx status, with the watch's text in its body when it has some.</summary>
    public static bool IsUp(int status, string? body, string contains)
        => status is >= 200 and < 400 && (contains.Trim().Length == 0 || (body ?? "").Contains(contains.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>Whole days from <paramref name="now"/> until <paramref name="expires"/>, rounded down; negative once it's past.</summary>
    public static int DaysLeft(DateTimeOffset expires, DateTimeOffset now) => (int)Math.Floor((expires - now).TotalDays);

    /// <summary>How the watch is doing, from its results (oldest first) and the time now.</summary>
    public static UptimeAssessment Assess(UptimeWatch watch, IReadOnlyList<UptimeResult> history, DateTimeOffset now)
    {
        if (history.Count == 0)
            return new UptimeAssessment(UptimeHealth.Unknown, null, null);

        var last = history[^1];
        // The certificate from the latest check that read one: a failed check may not have got that far.
        var certificate = history.LastOrDefault(r => r.CertificateExpires != null);
        int? days = certificate?.CertificateExpires is { } expires ? DaysLeft(expires, now) : null;

        var failures = FailuresInRow(history);
        var health = failures >= 2 ? UptimeHealth.Down
            : certificate?.CertificateTrusted == false || days < 0 ? UptimeHealth.Certificate
            : days <= watch.WarnDays ? UptimeHealth.Expiring
            : failures == 1 ? UptimeHealth.Failing
            : UptimeHealth.Up;
        return new UptimeAssessment(health, days, last);
    }

    /// <summary>
    /// How long until a watch is checked again: its interval while all's well; <see cref="Confirm"/> after a first failure,
    /// so a site that's really down shows within a minute or so; and while it's down, its interval doubled for each further
    /// failure up to <see cref="LongestBackOff"/>, so a dead server isn't asked every minute for hours. Spread by up to a
    /// tenth either way (<paramref name="jitter"/>, from 0 to 1) so watches added together don't all go at once.
    /// </summary>
    /// <param name="failures">Failures in a row so far, the latest included.</param>
    public static TimeSpan NextCheck(UptimeWatch watch, int failures, double jitter)
    {
        var every = watch.Every;
        var wait = failures switch
        {
            <= 0 => every,
            1 => every < Confirm ? every : Confirm,
            _ => TimeSpan.FromTicks(Math.Min(LongestBackOff.Ticks, Math.Max(every.Ticks, every.Ticks * (1L << Math.Min(failures - 2, 10)))))
        };
        var spread = 0.9 + 0.2 * Math.Clamp(jitter, 0, 1);
        return TimeSpan.FromTicks((long)(wait.Ticks * spread));
    }

    /// <summary>Failures in a row at the end of a watch's results.</summary>
    public static int FailuresInRow(IReadOnlyList<UptimeResult> history) => Enumerable.Reverse(history).TakeWhile(r => !r.Up).Count();

    /// <summary>
    /// The computer slept or the app was held up: the time since the last tick is far more than the tick's own interval.
    /// Checks due then are put off a little, so a network that's still waking up isn't taken for a site down.
    /// </summary>
    public static bool Slept(TimeSpan sinceLastTick, TimeSpan tick) => sinceLastTick > tick + TimeSpan.FromMinutes(1);
}
