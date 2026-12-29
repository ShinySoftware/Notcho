using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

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
    MissingText,
    /// <summary>The host is there but nothing takes connections on the port (a server that isn't running).</summary>
    Refused,
    /// <summary>The name doesn't resolve to any address.</summary>
    NoAddress,
    /// <summary>The name resolves, but not to the address the watch expects.</summary>
    WrongAddress,
    /// <summary>The system won't let Notcho send a ping from here (no permission for ICMP); a port watch can stand in.</summary>
    NotAllowed
}

/// <summary>
/// One check's outcome, kept in memory for the tab's line and the rules (see <see cref="UptimeRules.Assess"/>). Never
/// stored or sent: what a page said isn't kept, only whether it was up.
/// </summary>
/// <param name="Up">
/// It answered as the watch wants: a page as it should, a certificate's handshake finished, a port took the connection, a
/// name resolved (to the address expected), a ping came back.
/// </param>
/// <param name="Status">The HTTP status, for a page that answered.</param>
/// <param name="Took">
/// From asking to the answer's first line (a certificate watch: the handshake; a port: connecting; a name: resolving; a
/// ping: its round trip).
/// </param>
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

    /// <summary>
    /// What a failed connection means, by the socket's error: refused (nothing listening), timed out, a name that doesn't
    /// resolve, or anything else that's unreachable.
    /// </summary>
    public static UptimeProblem SocketProblem(SocketError error) => error switch
    {
        SocketError.ConnectionRefused => UptimeProblem.Refused,
        SocketError.TimedOut => UptimeProblem.Timeout,
        SocketError.HostNotFound or SocketError.NoData or SocketError.TryAgain => UptimeProblem.NoAddress,
        _ => UptimeProblem.Unreachable
    };

    /// <summary>
    /// A name's answer counts as up when it resolved to any address, and to the one the watch expects when it names one
    /// (an IPv4 or IPv6 address, compared as an address, so <c>::ffff:10.0.0.5</c> and <c>10.0.0.5</c> are the same).
    /// </summary>
    public static UptimeProblem Resolved(IReadOnlyList<IPAddress> addresses, string expect)
    {
        if (addresses.Count == 0)
            return UptimeProblem.NoAddress;
        var wanted = expect.Trim();
        if (wanted.Length == 0)
            return UptimeProblem.None;
        if (!IPAddress.TryParse(wanted, out var address))
            return UptimeProblem.WrongAddress;
        var plain = Plain(address);
        return addresses.Any(a => Plain(a).Equals(plain)) ? UptimeProblem.None : UptimeProblem.WrongAddress;
    }

    /// <summary>Whether what's typed as a name's expected address is one: empty (any address), or an IPv4 or IPv6 address.</summary>
    public static bool IsExpectedAddress(string typed) => typed.Trim().Length == 0 || IPAddress.TryParse(typed.Trim(), out _);

    static IPAddress Plain(IPAddress address) => address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;

    /// <summary>What a ping's reply means: back is up; no answer in time a timeout; anything else (unreachable, refused) not reached.</summary>
    public static UptimeProblem PingProblem(IPStatus status) => status switch
    {
        IPStatus.Success => UptimeProblem.None,
        IPStatus.TimedOut or IPStatus.TimeExceeded or IPStatus.TtlExpired => UptimeProblem.Timeout,
        _ => UptimeProblem.Unreachable
    };

    /// <summary>
    /// Whether a ping that threw was refused by the system rather than lost on the way: no permission for ICMP (a sandbox,
    /// a locked-down account), or no ping on this system at all. Said as <see cref="UptimeProblem.NotAllowed"/>, so the
    /// person knows to watch a port instead, never as the host being down.
    /// </summary>
    public static bool PingRefusedBySystem(Exception error) => error switch
    {
        PlatformNotSupportedException or UnauthorizedAccessException => true,
        SocketException socket => socket.SocketErrorCode is SocketError.AccessDenied or SocketError.ProtocolNotSupported or SocketError.SocketNotSupported or SocketError.OperationNotSupported,
        PingException { InnerException: { } inner } => PingRefusedBySystem(inner),
        _ => false
    };

    /// <summary>Whole days from <paramref name="now"/> until <paramref name="expires"/>, rounded down; negative once it's past.</summary>
    public static int DaysLeft(DateTimeOffset expires, DateTimeOffset now) => (int)Math.Floor((expires - now).TotalDays);

    /// <summary>How the watch is doing, from its results (oldest first) and the time now.</summary>
    public static UptimeAssessment Assess(UptimeWatch watch, IReadOnlyList<UptimeResult> history, DateTimeOffset now)
    {
        if (history.Count == 0)
            return new UptimeAssessment(UptimeHealth.Unknown, null, null);

        var last = history[^1];
        // The certificate from the latest check that read one: a failed check may not have got that far. Only a watch that
        // reads certificates has one (an https page, a certificate watch): never a port, a name or a ping.
        var certificate = watch.HasCertificate ? history.LastOrDefault(r => r.CertificateExpires != null) : null;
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
