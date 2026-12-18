using System.Globalization;
using System.Text.Json.Nodes;

namespace Notcho.Services;

/// <summary>What a watch checks: a page answering, or only the certificate a server shows.</summary>
public enum UptimeKind
{
    /// <summary>An http or https address, asked for as a browser would; an https one's certificate is checked too.</summary>
    Page,
    /// <summary>A host and port (<c>mail.example.com:993</c>): only the certificate its TLS handshake shows.</summary>
    Certificate
}

/// <summary>
/// One thing Uptime watches: a site or an API that should answer, or a server whose certificate shouldn't run out. Kept in
/// <see cref="UptimeSettings.UptimeWatches"/>, one line each, and synced with the rest of the settings: nothing in it
/// belongs to one computer.
/// </summary>
/// <param name="Id">Never changes: deck keys find the watch by it, whatever it's renamed to.</param>
/// <param name="Name">What it's called on the notch and the deck; its host when empty.</param>
/// <param name="Target">An http(s) address, or <c>host:port</c> for a certificate alone (see <see cref="Normalise"/>).</param>
/// <param name="EveryMinutes">How often it's checked: 1, 5 or 15.</param>
/// <param name="Contains">Text the page must have in it to count as up; empty for any 2xx or 3xx answer.</param>
/// <param name="WarnDays">How many days before its certificate runs out it's shown as expiring.</param>
public sealed record UptimeWatch(string Id, string Name, string Target, int EveryMinutes, string Contains, int WarnDays)
{
    /// <summary>The choices for how often: every minute, five or fifteen.</summary>
    public static readonly IReadOnlyList<int> Intervals = [1, 5, 15];

    /// <summary>A certificate is shown as expiring this many days before it runs out, unless the watch says otherwise.</summary>
    public const int DefaultWarnDays = 14;

    /// <summary>A new watch, with an id of its own.</summary>
    public static UptimeWatch New(string target, string name = "", int everyMinutes = 5)
        => new(Guid.NewGuid().ToString("N")[..12], name.Trim(), Normalise(target) ?? target.Trim(), Interval(everyMinutes), "", DefaultWarnDays);

    /// <summary>The nearest of <see cref="Intervals"/>, so a value from another version or typed by hand still schedules sanely.</summary>
    public static int Interval(int minutes) => Intervals.OrderBy(i => Math.Abs(i - minutes)).First();

    /// <summary>What it checks, by the look of its target.</summary>
    public UptimeKind Kind => this.Target.Contains("://", StringComparison.Ordinal) ? UptimeKind.Page : UptimeKind.Certificate;

    /// <summary>Whether a certificate is read: an https page, or a certificate watch.</summary>
    public bool HasCertificate => this.Kind == UptimeKind.Certificate || this.Target.StartsWith("https://", StringComparison.OrdinalIgnoreCase);

    /// <summary>The host it reaches: the name a person knows it by when it has none of its own.</summary>
    public string Host => this.Kind == UptimeKind.Page
        ? (Uri.TryCreate(this.Target, UriKind.Absolute, out var uri) ? uri.Host : this.Target)
        : SplitHost(this.Target).Host;

    /// <summary>The port a certificate watch connects to.</summary>
    public int Port => this.Kind == UptimeKind.Page
        ? (Uri.TryCreate(this.Target, UriKind.Absolute, out var uri) ? uri.Port : 443)
        : SplitHost(this.Target).Port;

    /// <summary>The name shown: its own, or its host.</summary>
    public string Title => this.Name.Trim().Length > 0 ? this.Name.Trim() : this.Host;

    public TimeSpan Every => TimeSpan.FromMinutes(Interval(this.EveryMinutes));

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
        {
            var isPort = Int32.TryParse(portText, NumberStyles.None, CultureInfo.InvariantCulture, out var port) && port is > 0 and < 65536;
            return isPort && Uri.CheckHostName(text[..colon]) != UriHostNameType.Unknown ? $"{text[..colon].ToLowerInvariant()}:{port}" : null;
        }
        var page = "https://" + text;
        return Uri.TryCreate(page, UriKind.Absolute, out var guessed) && guessed.Host.Contains('.') ? page : null;
    }

    static (string Host, int Port) SplitHost(string target)
    {
        var colon = target.LastIndexOf(':');
        var hasPort = colon > 0 && Int32.TryParse(target[(colon + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out _);
        return hasPort ? (target[..colon], Int32.Parse(target[(colon + 1)..], CultureInfo.InvariantCulture)) : (target, 443);
    }

    /// <summary>As stored: a small JSON object, so a name or text with any characters in it survives the trip.</summary>
    public string Format() => new JsonObject
    {
        ["id"] = this.Id,
        ["name"] = this.Name,
        ["target"] = this.Target,
        ["every"] = this.EveryMinutes,
        ["contains"] = this.Contains,
        ["warn"] = this.WarnDays
    }.ToJsonString();

    /// <summary>A stored watch, or null when it can't be read (it's left out rather than breaking the rest).</summary>
    public static UptimeWatch? Parse(string stored)
    {
        try
        {
            var node = JsonNode.Parse(stored);
            if (node is not JsonObject o || o["id"]?.GetValue<string>() is not { Length: > 0 } id || o["target"]?.GetValue<string>() is not { Length: > 0 } target)
                return null;
            var every = o["every"] is JsonValue e && e.TryGetValue<int>(out var minutes) ? minutes : 5;
            var warn = o["warn"] is JsonValue w && w.TryGetValue<int>(out var days) ? days : DefaultWarnDays;
            return new UptimeWatch(id, o["name"]?.GetValue<string>() ?? "", target, Interval(every), o["contains"]?.GetValue<string>() ?? "", Math.Clamp(warn, 0, 365));
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }
}
