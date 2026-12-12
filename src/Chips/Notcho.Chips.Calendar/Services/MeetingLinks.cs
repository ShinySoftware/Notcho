using System.Net;
using System.Text.RegularExpressions;

namespace Notcho.Services;

/// <summary>The meeting services a link is recognised for.</summary>
public enum MeetingService
{
    Zoom,
    Teams,
    Meet,
    Webex,
    Whereby,
    Around,
    Slack,
    Jitsi,
    GoTo,
    Chime
}

/// <summary>
/// A meeting's link, to join it with.
/// </summary>
/// <param name="Web">The link in the browser, which every service answers (and most hand on to their app).</param>
/// <param name="App">
/// The service's own app, straight in, where it has a link of its own (Zoom's <c>zoommtg:</c>): tried first, and only when
/// the app is there to open it.
/// </param>
public sealed record MeetingLink(MeetingService Service, Uri Web, Uri? App = null)
{
    /// <summary>The service as people know it: brand names, the same in every language.</summary>
    public string ServiceName => this.Service switch
    {
        MeetingService.Zoom => "Zoom",
        MeetingService.Teams => "Microsoft Teams",
        MeetingService.Meet => "Google Meet",
        MeetingService.Webex => "Webex",
        MeetingService.Whereby => "Whereby",
        MeetingService.Around => "Around",
        MeetingService.Slack => "Slack",
        MeetingService.Jitsi => "Jitsi Meet",
        MeetingService.GoTo => "GoTo Meeting",
        _ => "Amazon Chime"
    };
}

/// <summary>
/// Finds the link to join a meeting by in a calendar event: its URL, where it is and its notes, the way invites carry them.
/// Teams' "Join the meeting now" in angle brackets or behind Outlook's safe links, Zoom's with the passcode in it, Meet's in
/// the description, and the rest. Only links that join a meeting count, not a service's other links (Zoom's "find your
/// local number", Teams' meeting options).
/// </summary>
public static partial class MeetingLinks
{
    /// <summary>Unwrapped this many times at most: a safe link inside a safe link happens; a loop shouldn't.</summary>
    const int MaxUnwraps = 4;

    /// <summary>
    /// The first meeting link in <paramref name="texts"/>, looked through in order (the event's URL, then where it is, then
    /// its notes); null when there's none.
    /// </summary>
    public static MeetingLink? Find(params string?[] texts) => texts
        .OfType<string>()
        .Where(t => t.Length > 0)
        .SelectMany(Candidates)
        .Select(Recognise)
        .OfType<MeetingLink>()
        .FirstOrDefault();

    /// <summary>
    /// Where an event is, as a line under it: a place stays as it is, but a bare meeting link (Zoom puts its link there)
    /// reads as the service's name instead of a long address.
    /// </summary>
    public static string? Tidy(string? location, MeetingLink? link)
    {
        var text = location?.Trim();
        if (String.IsNullOrEmpty(text))
            return null;
        var bare = link != null && !text.Any(Char.IsWhiteSpace) && Find(text) != null;
        return bare ? link!.ServiceName : text;
    }

    /// <summary>The links in a text, in the order they come: with their scheme, or a meeting service's address written without one.</summary>
    static IEnumerable<Uri> Candidates(string text)
    {
        // Descriptions can be HTML: &amp; between a link's query parameters.
        var decoded = WebUtility.HtmlDecode(text);
        return WithScheme().Matches(decoded).Select(m => (m.Index, Text: m.Value))
            .Concat(WithoutScheme().Matches(decoded).Select(m => (m.Index, Text: "https://" + m.Value)))
            .OrderBy(m => m.Index)
            .Select(m => Parse(m.Text))
            .OfType<Uri>()
            .Select(Unwrap);
    }

    static Uri? Parse(string text)
    {
        // A sentence's full stop, or the colon of "…/abc-defg-hij:", isn't part of the link.
        var trimmed = text.TrimEnd('.', ',', ';', ':', '!', '?', '\'', '"', '*');
        return Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp) ? uri : null;
    }

    /// <summary>
    /// The link a redirect carries: Outlook's safe links (and Teams' own), Google's <c>/url?q=</c>. Anything else is itself.
    /// </summary>
    public static Uri Unwrap(Uri uri)
    {
        var current = uri;
        for (var i = 0; i < MaxUnwraps; i++)
        {
            var inner = Inner(current);
            if (inner == null)
                return current;
            current = inner;
        }
        return current;
    }

    static Uri? Inner(Uri uri)
    {
        var host = uri.Host.ToLowerInvariant();
        string? parameter = null;
        if (host.Contains("safelinks", StringComparison.Ordinal))
            parameter = "url";
        else if ((host == "www.google.com" || host == "google.com") && uri.AbsolutePath == "/url")
            parameter = "q";
        var value = parameter == null ? null : Query(uri, parameter);
        return value == null ? null : Parse(Uri.UnescapeDataString(value));
    }

    /// <summary>A query parameter's value as written (still escaped); null when it isn't there.</summary>
    static string? Query(Uri uri, string name) => uri.Query.TrimStart('?')
        .Split('&', StringSplitOptions.RemoveEmptyEntries)
        .Select(p => p.Split('=', 2))
        .Where(p => p.Length == 2 && String.Equals(p[0], name, StringComparison.OrdinalIgnoreCase))
        .Select(p => p[1])
        .FirstOrDefault();

    /// <summary>The meeting a link joins, or null when it isn't one.</summary>
    public static MeetingLink? Recognise(Uri uri)
    {
        var host = uri.Host.ToLowerInvariant();
        var path = uri.AbsolutePath;
        var service = Service(host, path);
        if (service == null)
            return null;
        var web = uri.Scheme == Uri.UriSchemeHttp ? new UriBuilder(uri) { Scheme = Uri.UriSchemeHttps, Port = -1 }.Uri : uri;
        return new MeetingLink(service.Value, web, service == MeetingService.Zoom ? ZoomApp(web) : null);
    }

    static MeetingService? Service(string host, string path)
    {
        if (Is(host, "zoom.us") || Is(host, "zoomgov.com"))
            return ZoomPath().IsMatch(path) ? MeetingService.Zoom : null;
        if (Is(host, "teams.microsoft.com") || Is(host, "teams.live.com") || Is(host, "teams.microsoft.us"))
            return TeamsPath().IsMatch(path) ? MeetingService.Teams : null;
        if (host == "meet.google.com")
            return MeetPath().IsMatch(path) ? MeetingService.Meet : null;
        if (host.EndsWith(".webex.com", StringComparison.Ordinal))
            return WebexPath().IsMatch(path) ? MeetingService.Webex : null;
        if (Is(host, "whereby.com"))
            return RoomPath().IsMatch(path) ? MeetingService.Whereby : null;
        if (Is(host, "around.co"))
            return path.StartsWith("/r/", StringComparison.Ordinal) ? MeetingService.Around : null;
        if (host == "app.slack.com")
            return path.StartsWith("/huddle/", StringComparison.Ordinal) ? MeetingService.Slack : null;
        if (host == "meet.jit.si")
            return RoomPath().IsMatch(path) ? MeetingService.Jitsi : null;
        if (host == "meet.goto.com" || host.EndsWith(".gotomeeting.com", StringComparison.Ordinal))
            return GoToPath().IsMatch(path) ? MeetingService.GoTo : null;
        if (host == "chime.aws")
            return ChimePath().IsMatch(path) ? MeetingService.Chime : null;
        return null;
    }

    /// <summary>The domain itself, or one under it (us02web.zoom.us).</summary>
    static bool Is(string host, string domain) => host == domain || host.EndsWith("." + domain, StringComparison.Ordinal);

    /// <summary>
    /// Zoom's app link for a meeting joined by number (<c>/j/123…</c>), its passcode carried over, so the app opens straight
    /// into it rather than through a browser tab; null for any other Zoom link, and for Zoom for Government's.
    /// </summary>
    static Uri? ZoomApp(Uri web)
    {
        var match = ZoomMeeting().Match(web.AbsolutePath);
        if (!match.Success || !Is(web.Host.ToLowerInvariant(), "zoom.us"))
            return null;
        var app = $"zoommtg://{web.Host.ToLowerInvariant()}/join?action=join&confno={match.Groups[1].Value}";
        var password = Query(web, "pwd");
        if (!String.IsNullOrEmpty(password))
            app += "&pwd=" + password;
        return new Uri(app);
    }

    /// <summary>A link with its scheme, up to a space, a bracket or a quote (Outlook wraps Teams' in angle brackets).</summary>
    [GeneratedRegex(@"https?://[^\s<>""'()\[\]{}]+", RegexOptions.IgnoreCase)]
    private static partial Regex WithScheme();

    /// <summary>
    /// A meeting service's address written without a scheme ("meet.google.com/abc-defg-hij" in where it is), not inside a
    /// longer address or an email.
    /// </summary>
    [GeneratedRegex(@"(?<![\w./@:-])(?:[a-z0-9-]+\.)*(?:zoom\.us|meet\.google\.com|teams\.microsoft\.com|teams\.live\.com|whereby\.com|meet\.jit\.si|around\.co|chime\.aws|meet\.goto\.com)/[^\s<>""'()\[\]{}]+", RegexOptions.IgnoreCase)]
    private static partial Regex WithoutScheme();

    /// <summary>Joining a meeting (<c>/j/</c>), a webinar (<c>/w/</c>), a personal room (<c>/my/</c>) or the web client's join.</summary>
    [GeneratedRegex(@"^/(?:j|w|s|my)/[^/]+|^/wc/(?:join/)?\d+", RegexOptions.IgnoreCase)]
    private static partial Regex ZoomPath();

    [GeneratedRegex(@"^/j/(\d{9,11})(?:/|$)")]
    private static partial Regex ZoomMeeting();

    /// <summary>A meeting's join link (<c>/l/meetup-join/…</c>) or the short one (<c>/meet/123…</c>); not meeting options or chats.</summary>
    [GeneratedRegex(@"^/(?:l/meetup-join/|meet/|_#/meetup-join/)", RegexOptions.IgnoreCase)]
    private static partial Regex TeamsPath();

    /// <summary>A meeting code (abc-defg-hij), or a nickname looked up.</summary>
    [GeneratedRegex(@"^/(?:[a-z]{3}-[a-z]{4}-[a-z]{3}|lookup/[^/]+)", RegexOptions.IgnoreCase)]
    private static partial Regex MeetPath();

    /// <summary>A site's meeting (<c>j.php?MTID=…</c>), a personal room (<c>/meet/</c>) or a join (<c>/join/</c>, <c>/wbxmjs/</c>).</summary>
    [GeneratedRegex(@"(?:/j\.php|/meet/[^/]+|/join/[^/]+|/wbxmjs/)", RegexOptions.IgnoreCase)]
    private static partial Regex WebexPath();

    /// <summary>A room: one name after the host, not one of the site's own pages.</summary>
    [GeneratedRegex(@"^/(?!(?:information|user|login|signup|pricing|blog|about)(?:/|$))[\w.-]+/?$", RegexOptions.IgnoreCase)]
    private static partial Regex RoomPath();

    [GeneratedRegex(@"^/(?:join/)?\d{9,}", RegexOptions.IgnoreCase)]
    private static partial Regex GoToPath();

    [GeneratedRegex(@"^/\d{10}")]
    private static partial Regex ChimePath();
}
