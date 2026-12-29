using System.Globalization;
using System.Text.Json.Nodes;

namespace Notcho.Services;

/// <summary>
/// What a watch checks. Stored by its <see cref="UptimeWatch.KindName"/> (<c>http</c>, <c>certificate</c>, <c>tcp</c>,
/// <c>dns</c>, <c>ping</c>): never renamed, and a watch saved before kinds has none and is read by its target's look.
/// </summary>
public enum UptimeKind
{
    /// <summary>An http or https address, asked for as a browser would; an https one's certificate is checked too.</summary>
    Page,
    /// <summary>A host and port (<c>mail.example.com:993</c>): only the certificate its TLS handshake shows.</summary>
    Certificate,
    /// <summary>A host and port that should take a connection (<c>localhost:3000</c>, <c>db.example.com:5432</c>).</summary>
    Tcp,
    /// <summary>A name that should resolve, to a given address when the watch names one.</summary>
    Dns,
    /// <summary>A host that should answer an ICMP echo.</summary>
    Ping
}

/// <summary>
/// One thing Uptime watches: a site or an API that should answer, a server whose certificate shouldn't run out, a port that
/// should take a connection, a name that should resolve or a host that should answer a ping. Kept in
/// <see cref="UptimeSettings.UptimeWatches"/>, one line each, and synced with the rest of the settings: nothing in it
/// belongs to one computer.
/// </summary>
/// <param name="Id">Never changes: deck keys find the watch by it, whatever it's renamed to.</param>
/// <param name="Name">What it's called on the notch and the deck; its host when empty.</param>
/// <param name="Target">
/// An http(s) address for a page, <c>host:port</c> for a certificate or a port, a host for a name or a ping (see
/// <see cref="Normalise(string, UptimeKind)"/>).
/// </param>
/// <param name="EveryMinutes">How often it's checked: 1, 5 or 15.</param>
/// <param name="Contains">
/// For a page, text it must have in it to count as up; for a name, the address it must resolve to. Empty for any answer.
/// </param>
/// <param name="WarnDays">How many days before its certificate runs out it's shown as expiring.</param>
public sealed record UptimeWatch(string Id, string Name, string Target, int EveryMinutes, string Contains, int WarnDays)
{
    /// <summary>The choices for how often: every minute, five or fifteen.</summary>
    public static readonly IReadOnlyList<int> Intervals = [1, 5, 15];

    /// <summary>Every kind, in the order Settings offers them.</summary>
    public static readonly IReadOnlyList<UptimeKind> Kinds = [UptimeKind.Page, UptimeKind.Tcp, UptimeKind.Dns, UptimeKind.Ping, UptimeKind.Certificate];

    /// <summary>A certificate is shown as expiring this many days before it runs out, unless the watch says otherwise.</summary>
    public const int DefaultWarnDays = 14;

    /// <summary>The kind as stored; null for a watch saved before kinds (or made without one), whose kind is its target's look.</summary>
    readonly UptimeKind? kind;

    /// <summary>
    /// What it checks: the kind it was given, or, for a watch saved before there were kinds, by the look of its target (an
    /// address with <c>://</c> a page, anything else a certificate), so every watch saved then reads as it did.
    /// </summary>
    public UptimeKind Kind
    {
        get => this.kind ?? (this.Target.Contains("://", StringComparison.Ordinal) ? UptimeKind.Page : UptimeKind.Certificate);
        init => this.kind = value;
    }

    /// <summary>A new watch, with an id of its own: of the kind given, or by the look of what's typed without one.</summary>
    public static UptimeWatch New(string target, string name = "", int everyMinutes = 5, UptimeKind? kind = null)
    {
        var kept = (kind is { } k ? Normalise(target, k) : Normalise(target)) ?? target.Trim();
        var watch = new UptimeWatch(Guid.NewGuid().ToString("N")[..12], name.Trim(), kept, Interval(everyMinutes), "", DefaultWarnDays);
        return kind is { } given ? watch with { Kind = given } : watch;
    }

    /// <summary>The nearest of <see cref="Intervals"/>, so a value from another version or typed by hand still schedules sanely.</summary>
    public static int Interval(int minutes) => Intervals.OrderBy(i => Math.Abs(i - minutes)).First();

    /// <summary>Whether a certificate is read: an https page, or a certificate watch. Never a port, a name or a ping.</summary>
    public bool HasCertificate => this.Kind == UptimeKind.Certificate || (this.Kind == UptimeKind.Page && this.Target.StartsWith("https://", StringComparison.OrdinalIgnoreCase));

    /// <summary>Whether it's reached on a port of its own (a certificate or a port watch), its target <c>host:port</c>.</summary>
    public bool HasPort => this.Kind is UptimeKind.Certificate or UptimeKind.Tcp;

    /// <summary>The host it reaches: the name a person knows it by when it has none of its own.</summary>
    public string Host => this.Kind switch
    {
        UptimeKind.Page => Uri.TryCreate(this.Target, UriKind.Absolute, out var uri) ? uri.Host : this.Target,
        UptimeKind.Certificate or UptimeKind.Tcp => SplitHost(this.Target).Host,
        _ => this.Target
    };

    /// <summary>The port a page, certificate or port watch connects to; 0 for a name or a ping, which have none.</summary>
    public int Port => this.Kind switch
    {
        UptimeKind.Page => Uri.TryCreate(this.Target, UriKind.Absolute, out var uri) ? uri.Port : 443,
        UptimeKind.Certificate or UptimeKind.Tcp => SplitHost(this.Target).Port,
        _ => 0
    };

    /// <summary>The name shown: its own, or its host (with its port, for a port watch, as that's what tells two apart).</summary>
    public string Title => this.Name.Trim().Length > 0 ? this.Name.Trim() : this.Kind == UptimeKind.Tcp ? this.Target : this.Host;

    public TimeSpan Every => TimeSpan.FromMinutes(Interval(this.EveryMinutes));

    /// <summary>How <see cref="Kind"/> is stored: never renamed.</summary>
    public static string KindName(UptimeKind kind) => kind switch
    {
        UptimeKind.Certificate => "certificate",
        UptimeKind.Tcp => "tcp",
        UptimeKind.Dns => "dns",
        UptimeKind.Ping => "ping",
        _ => "http"
    };

    /// <summary>A stored kind's name read back, or null for one this version doesn't know.</summary>
    public static UptimeKind? KindNamed(string name) => name switch
    {
        "http" => UptimeKind.Page,
        "certificate" => UptimeKind.Certificate,
        "tcp" => UptimeKind.Tcp,
        "dns" => UptimeKind.Dns,
        "ping" => UptimeKind.Ping,
        _ => null
    };

    /// <summary>
    /// What's typed, as a watch keeps it, or null when it can't be one: an http(s) address as it is, a <c>host:port</c>
    /// as a certificate watch, and a bare host (<c>example.com</c>, <c>example.com/health</c>) as its https page.
    /// </summary>
    public static string? Normalise(string typed)
    {
        var text = typed.Trim();
        if (text.Length == 0 || text.Any(Char.IsWhiteSpace))
            return null;
        if (text.Contains("://", StringComparison.Ordinal))
        {
            var isWeb = Uri.TryCreate(text, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps) && uri.Host.Length > 0;
            return isWeb ? text : null;
        }
        var colon = text.LastIndexOf(':');
        var portText = colon > 0 && !text.Contains('/') ? text[(colon + 1)..] : null;
        if (portText != null)
            return HostAndPort(text);
        var page = "https://" + text;
        return Uri.TryCreate(page, UriKind.Absolute, out var guessed) && guessed.Host.Contains('.') ? page : null;
    }

    /// <summary>
    /// What's typed, as a watch of <paramref name="kind"/> keeps it, or null when it can't be one. A page is as
    /// <see cref="Normalise(string)"/> has it (a <c>host:port</c> as its https page); a certificate or a port is
    /// <c>host:port</c>; a name or a ping a host alone. An address typed where a host is wanted gives its host (and its
    /// port), so a watch's kind can be changed without typing it again.
    /// </summary>
    public static string? Normalise(string typed, UptimeKind kind)
    {
        var text = typed.Trim();
        if (text.Length == 0 || text.Any(Char.IsWhiteSpace))
            return null;
        var isAddress = text.Contains("://", StringComparison.Ordinal);
        Uri? uri = null;
        if (isAddress && !Uri.TryCreate(text, UriKind.Absolute, out uri))
            return null;
        switch (kind)
        {
            case UptimeKind.Page:
                var page = Normalise(text);
                return page != null && !page.Contains("://", StringComparison.Ordinal) ? "https://" + page : page;
            case UptimeKind.Certificate or UptimeKind.Tcp:
                return uri != null ? HostAndPort($"{uri.Host}:{uri.Port}") : HostAndPort(text);
            default:
                return BareHost(uri != null ? uri.Host : text);
        }
    }

    /// <summary><c>host:port</c> lower-cased, or null when either part isn't one.</summary>
    static string? HostAndPort(string text)
    {
        var colon = text.LastIndexOf(':');
        if (colon <= 0 || text.Contains('/'))
            return null;
        var isPort = Int32.TryParse(text[(colon + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var port) && port is > 0 and < 65536;
        var host = text[..colon];
        return isPort && Uri.CheckHostName(host) != UriHostNameType.Unknown ? $"{host.ToLowerInvariant()}:{port}" : null;
    }

    /// <summary>A host name or an address alone, lower-cased, or null when it isn't one (a port or a path with it).</summary>
    static string? BareHost(string text)
    {
        var host = text.TrimEnd('.');
        var isHost = host.Length > 0 && !host.Contains('/') && Uri.CheckHostName(host) is UriHostNameType.Dns or UriHostNameType.IPv4 or UriHostNameType.IPv6;
        return isHost ? host.ToLowerInvariant() : null;
    }

    static (string Host, int Port) SplitHost(string target)
    {
        var colon = target.LastIndexOf(':');
        var hasPort = colon > 0 && Int32.TryParse(target[(colon + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out _);
        return hasPort ? (target[..colon], Int32.Parse(target[(colon + 1)..], CultureInfo.InvariantCulture)) : (target, 443);
    }

    /// <summary>
    /// As stored: a small JSON object, so a name or text with any characters in it survives the trip. Its <c>kind</c> is
    /// written only when it was given one, so a watch saved before kinds is written back as it was.
    /// </summary>
    public string Format()
    {
        var o = new JsonObject
        {
            ["id"] = this.Id,
            ["name"] = this.Name,
            ["target"] = this.Target,
            ["every"] = this.EveryMinutes,
            ["contains"] = this.Contains,
            ["warn"] = this.WarnDays
        };
        if (this.kind is { } given)
            o["kind"] = KindName(given);
        return o.ToJsonString();
    }

    /// <summary>
    /// A stored watch, or null when it can't be read (it's left out rather than breaking the rest), its kind one this
    /// version doesn't know included.
    /// </summary>
    public static UptimeWatch? Parse(string stored)
    {
        try
        {
            var node = JsonNode.Parse(stored);
            if (node is not JsonObject o || o["id"]?.GetValue<string>() is not { Length: > 0 } id || o["target"]?.GetValue<string>() is not { Length: > 0 } target)
                return null;
            var every = o["every"] is JsonValue e && e.TryGetValue<int>(out var minutes) ? minutes : 5;
            var warn = o["warn"] is JsonValue w && w.TryGetValue<int>(out var days) ? days : DefaultWarnDays;
            var watch = new UptimeWatch(id, o["name"]?.GetValue<string>() ?? "", target, Interval(every), o["contains"]?.GetValue<string>() ?? "", Math.Clamp(warn, 0, 365));
            var kindName = o["kind"]?.GetValue<string>();
            if (kindName == null)
                return watch;
            return KindNamed(kindName) is { } kind ? watch with { Kind = kind } : null;
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }
}
