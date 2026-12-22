using Microsoft.Extensions.Logging;
using Notcho.Platform;
using Notcho.Services;
using Shiny.Glint.Client;
using Shiny.Glint.Protocol;

namespace Notcho.Chips;

/// <summary>
/// The trail Glint keeps for the next error or crash, as Notcho fills it: the SDK's <see cref="Breadcrumbs"/> (what was
/// shown, pressed, turned and picked, and <see cref="Usage"/>'s screens and actions while usage data isn't shared), the
/// notch's own changes, and the logs and requests Glint hears, each kept to what Settings ▸ Feedback promises crash reports
/// carry: never a file, typing or what's on screen. Glint's own log breadcrumbs (the message with its values filled in) are
/// off; <see cref="LogTemplates"/> keeps the message's wording without them. A request keeps its method, host, status and
/// time, never its path (<see cref="Scrub"/>).
/// </summary>
static class GlintBreadcrumbs
{
    /// <summary>Glint's switches and its hook for every breadcrumb, as the feedback library sets the client up.</summary>
    public static void Configure(GlintOptions options)
    {
        options.Breadcrumbs.MinimumLogLevel = LogLevel.None;
        options.BeforeBreadcrumb = Scrub;
    }

    /// <summary>
    /// Every breadcrumb, before Glint keeps it: a request is cut to where it went (a CalDAV, Share or Uptime path can hold a
    /// name), and a log Glint made itself is dropped (its values may be anything); the rest is kept as it is.
    /// </summary>
    internal static Breadcrumb? Scrub(Breadcrumb crumb)
    {
        if (crumb.Type == BreadcrumbType.Log && crumb.Category != LogTemplates.Category)
            return null;
        if (crumb.Type != BreadcrumbType.Http)
            return crumb;
        var url = crumb.Data?.GetValueOrDefault("url");
        var host = Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.GetLeftPart(UriPartial.Authority) : "";
        crumb.Data?.Remove("url");
        if (crumb.Data != null)
            crumb.Data["host"] = host;
        var method = crumb.Data?.GetValueOrDefault("method") ?? "";
        var status = crumb.Data?.GetValueOrDefault("status_code");
        crumb.Message = status == null ? $"{method} {host}" : $"{method} {host} [{status}]";
        return crumb;
    }

    /// <summary>A breadcrumb said through the SDK, as Glint takes it.</summary>
    internal static Breadcrumb From(Crumb crumb) => new()
    {
        Timestamp = DateTimeOffset.UtcNow,
        Type = crumb.Kind switch
        {
            CrumbKind.Navigation => BreadcrumbType.Navigation,
            CrumbKind.Action => BreadcrumbType.UserAction,
            _ => BreadcrumbType.Lifecycle
        },
        Category = crumb.Category,
        Message = crumb.Message,
        Data = crumb.Data is { Count: > 0 } data ? new Dictionary<string, string>(data) : null
    };
}

/// <summary>
/// Logs as breadcrumbs by their wording alone (<c>Couldn't keep {Path}</c>), never the values filled into it, which may be
/// a file's name, a host or anything else: Notcho's own from Information up, everything else's from Warning. An error with
/// an exception is still reported whole by Glint's own logger; this is only the trail. Writes to the client once it has
/// started (<see cref="Target"/>), so a log while the app is being built never asks for it.
/// </summary>
sealed class LogTemplates : ILoggerProvider
{
    /// <summary>The category Glint's own scrubbing (<see cref="GlintBreadcrumbs.Scrub"/>) knows these by.</summary>
    public const string Category = "log";

    /// <summary>The client, from when it has started until it ends.</summary>
    public static volatile GlintClient? Target;

    public ILogger CreateLogger(string categoryName) => new Logger(categoryName);

    public void Dispose()
    {
    }

    sealed class Logger(string category) : ILogger
    {
        // Glint's own logs, and the requests it already has as breadcrumbs of their own.
        readonly bool skipped = category.StartsWith("Shiny.Glint", StringComparison.Ordinal) || category.StartsWith("System.Net.Http", StringComparison.Ordinal);
        readonly LogLevel least = category.StartsWith("Notcho", StringComparison.Ordinal) ? LogLevel.Information : LogLevel.Warning;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => !this.skipped && logLevel != LogLevel.None && logLevel >= this.least && Target != null;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!this.IsEnabled(logLevel) || Target is not { } target)
                return;
            try
            {
                // The message as written in the code, before its values: a log without one says only where it came from.
                var template = state is IReadOnlyList<KeyValuePair<string, object?>> values
                    ? values.FirstOrDefault(v => v.Key == "{OriginalFormat}").Value as string
                    : null;
                var data = new Dictionary<string, string>(2) { ["logger"] = category };
                if (exception != null)
                    data["exception"] = exception.GetType().Name;
                target.AddBreadcrumb(new Breadcrumb
                {
                    Timestamp = DateTimeOffset.UtcNow,
                    Type = BreadcrumbType.Log,
                    Category = Category,
                    Message = template ?? "(a message)",
                    Level = logLevel switch
                    {
                        LogLevel.Critical => EventLevel.Fatal,
                        LogLevel.Error => EventLevel.Error,
                        LogLevel.Warning => EventLevel.Warning,
                        _ => EventLevel.Info
                    },
                    Data = data
                });
            }
            catch (Exception)
            {
                // Logging must never fail because a breadcrumb couldn't be made.
            }
        }
    }
}

/// <summary>
/// Hands the trail to Glint once it has started (the SDK's <see cref="Breadcrumbs"/> and the log templates), and puts on it
/// what changes by itself: presentation mode, and the displays. Let go of at quit.
/// </summary>
sealed class BreadcrumbWatch(GlintClient glint, IEnumerable<IPresentationMode> presentation, IEnumerable<IPlatformShell> shells) : IChipLifecycle
{
    public Task StartAsync(CancellationToken ct)
    {
        Breadcrumbs.Listen(crumb => glint.AddBreadcrumb(GlintBreadcrumbs.From(crumb)));
        LogTemplates.Target = glint;
        foreach (var mode in presentation)
            mode.Changed += OnPresenting;
        foreach (var shell in shells)
            shell.ScreensChanged += OnScreens;
        Breadcrumbs.Add(CrumbKind.Lifecycle, "app", "Started");
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken ct)
    {
        Breadcrumbs.Add(CrumbKind.Lifecycle, "app", "Quitting");
        foreach (var mode in presentation)
            mode.Changed -= OnPresenting;
        foreach (var shell in shells)
            shell.ScreensChanged -= OnScreens;
        Breadcrumbs.Listen(null);
        LogTemplates.Target = null;
        return Task.CompletedTask;
    }

    static void OnPresenting(object? sender, EventArgs e)
    {
        if (sender is IPresentationMode mode)
            Breadcrumbs.Add(CrumbKind.Lifecycle, "presentation", mode.IsOn ? "Presentation mode on" : "Presentation mode off");
    }

    static void OnScreens(object? sender, EventArgs e) => Breadcrumbs.Add(CrumbKind.Lifecycle, "display", "Displays changed");
}
