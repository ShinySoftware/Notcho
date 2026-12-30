using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.Extensions.AI;
using Notcho.Chips;
using Notcho.Views;
using static Notcho.Chips.AiToolKit;

namespace Notcho.Services;

/// <summary>
/// The Assistant's Uptime tools: how every watch is doing always; checking now and adding a watch only with writing
/// allowed in Settings ▸ Assistant. Both go through <see cref="UptimeService"/>, so a watch added here is read and kept
/// exactly as one typed in Settings, and a check is the same check the tab's button makes. The watches' addresses are in
/// what the model reads, as they're the person's own; the usage actions never have them.
/// </summary>
/// <remarks>Registered by <c>chip.AiTools</c> alone: a <c>[Singleton]</c> as well would offer it twice.</remarks>
sealed class UptimeAiTools(UptimeService uptime, IDispatcher dispatcher, TimeProvider time, UptimeAiToolsLocalized l) : IAiToolSource
{
    /// <summary>How long <c>uptime_check_now</c> waits for its checks: a check's own limit, and a little over.</summary>
    internal static readonly TimeSpan WaitFor = UptimeRules.Timeout + TimeSpan.FromSeconds(3);

    static readonly TimeSpan PollEvery = TimeSpan.FromMilliseconds(200);

    public string Id => "uptime";
    public string Name => l.Name;
    public string Description => l.Description;
    public string Symbol => "waveform.path.ecg";
    public Color Tint => Ui.Green;
    public bool IsAvailable => true;
    public bool HasWriteTools => true;

    public string? Instructions =>
        "uptime_status lists what Uptime watches from this computer (sites, ports, names, pings and certificates) and how " +
        "each is doing. A watch is down only after two failed checks in a row. Times are the user's local time.";

    /// <summary>Its tools as Settings ▸ Assistant ▸ Tools lists them, each with a choice of its own.</summary>
    public IReadOnlyList<AiToolInfo> Describe() =>
    [
        new("uptime_status", l.UptimeStatusTool, l.UptimeStatusToolAbout, Writes: false),
        new("uptime_check_now", l.UptimeCheckNowTool, l.UptimeCheckNowToolAbout, Writes: true),
        new("uptime_add_watch", l.UptimeAddWatchTool, l.UptimeAddWatchToolAbout, Writes: true)
    ];

    public IEnumerable<AITool> GetTools(bool write)
    {
        yield return Tool("uptime_status",
            "Lists every watch with its id, name, kind, target, state (unknown, up, failing, expiring, certificate, down), " +
            "last check, its response time, status and problem, and the days its certificate has left.",
            """{"type":"object","properties":{}}""",
            (_, _) => dispatcher.DispatchAsync(() => this.Status(null)));
        if (!write)
            yield break;

        yield return Tool("uptime_check_now",
            "Checks one watch by its id, or every watch without one, now, and gives how they're doing once checked.",
            """{"type":"object","properties":{"id":{"type":"string","description":"A watch's id from uptime_status; every watch if not given"}}}""",
            (args, ct) => this.CheckNowAsync(Text(args, "id"), ct));
        yield return Tool("uptime_add_watch",
            "Adds a watch to Uptime, checked every five minutes. page: an http(s) address (a bare host is its https page). " +
            "port: host:port that should take a connection. dns: a name that should resolve. ping: a host that should answer. " +
            "certificate: host:port whose certificate shouldn't run out.",
            """{"type":"object","properties":{"kind":{"type":"string","enum":["page","port","dns","ping","certificate"]},"target":{"type":"string"},"name":{"type":"string","description":"What it's called on the notch; its host if not given"}},"required":["kind","target"]}""",
            (args, _) => dispatcher.DispatchAsync(() => this.AddWatch(Text(args, "kind"), Text(args, "target"), Text(args, "name"))));
    }

    /// <summary>Every watch, or the ones named, as they're doing now.</summary>
    internal string Status(IReadOnlyCollection<string>? only)
    {
        var watches = new JsonArray();
        foreach (var watch in uptime.Watches.Where(w => only == null || only.Contains(w.Id)))
            watches.Add(this.Describe(watch));
        return new JsonObject { ["watches"] = watches }.ToJsonString();
    }

    JsonNode Describe(UptimeWatch watch)
    {
        var assessment = uptime.Assess(watch);
        var item = new JsonObject
        {
            ["id"] = watch.Id,
            ["name"] = watch.Title,
            ["kind"] = KindOf(watch.Kind),
            ["target"] = watch.Target,
            ["every_minutes"] = UptimeWatch.Interval(watch.EveryMinutes),
            ["state"] = assessment.Health.ToString().ToLowerInvariant()
        };
        if (uptime.IsChecking(watch.Id))
            item["checking"] = true;
        if (assessment.Last is { } last)
        {
            item["last_check"] = TimeZoneInfo.ConvertTime(last.At, time.LocalTimeZone).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            item["up"] = last.Up;
            if (last.Took is { } took)
                item["ms"] = (int)Math.Round(took.TotalMilliseconds);
            if (last.Status is { } status)
                item["status"] = status;
            if (last.Problem != UptimeProblem.None)
                item["problem"] = last.Problem.ToString();
            if (last.CertificateTrusted is { } trusted)
                item["certificate_trusted"] = trusted;
        }
        if (assessment.CertificateDays is { } days)
            item["certificate_days"] = days;
        return item;
    }

    /// <summary>Checks as the tab's button does, then waits for those checks to come back before saying how they went.</summary>
    internal async Task<string> CheckNowAsync(string? id, CancellationToken ct)
    {
        // What each had last, taken before the check starts, tells a check that came back from none made.
        var before = await dispatcher.DispatchAsync(() =>
        {
            var named = uptime.Watches.Where(w => id == null || w.Id == id).ToDictionary(w => w.Id, w => uptime.History(w.Id).LastOrDefault());
            if (named.Count > 0)
                uptime.CheckNow(id, "assistant");
            return named;
        }).ConfigureAwait(false);
        if (before.Count == 0)
            return id == null ? "Uptime watches nothing yet." : "No watch has that id; uptime_status lists them.";

        var ids = before.Keys.ToList();
        var until = DateTime.UtcNow + WaitFor;
        while (ids.Any(uptime.IsChecking) && DateTime.UtcNow < until)
            await Task.Delay(PollEvery, ct).ConfigureAwait(false);

        var status = await dispatcher.DispatchAsync(() => this.Status(ids)).ConfigureAwait(false);
        var checkedAny = ids.Any(w => !ReferenceEquals(uptime.History(w).LastOrDefault(), before[w]));
        return checkedAny ? status : "Nothing could be checked just now (there may be no network). " + status;
    }

    internal string AddWatch(string? kindName, string? target, string? name)
    {
        if (KindNamed(kindName) is not { } kind)
            return "The kind is page, port, dns, ping or certificate.";
        if (target == null)
            return "A watch needs its target.";
        var had = uptime.Watches.Select(w => w.Id).ToHashSet();
        if (!uptime.Add(target, name ?? "", 5, kind))
            return kind switch
            {
                UptimeKind.Page => "That isn't an http or https address (or a host for its https page).",
                UptimeKind.Tcp or UptimeKind.Certificate => "That isn't host:port.",
                _ => "That isn't a host name or address."
            };
        var added = uptime.Watches.FirstOrDefault(w => !had.Contains(w.Id));
        return added == null ? "Added." : "Added, with id " + added.Id + ", watching " + added.Target + ". It's checked in a few seconds.";
    }

    /// <summary>The kinds as the tools name them, by what they watch rather than how they're stored.</summary>
    static string KindOf(UptimeKind kind) => kind switch
    {
        UptimeKind.Tcp => "port",
        UptimeKind.Certificate => "certificate",
        UptimeKind.Dns => "dns",
        UptimeKind.Ping => "ping",
        _ => "page"
    };

    static UptimeKind? KindNamed(string? name) => name?.ToLowerInvariant() switch
    {
        "page" or "http" or "https" => UptimeKind.Page,
        "port" or "tcp" => UptimeKind.Tcp,
        "dns" or "name" => UptimeKind.Dns,
        "ping" => UptimeKind.Ping,
        "certificate" or "cert" => UptimeKind.Certificate,
        _ => null
    };
}
