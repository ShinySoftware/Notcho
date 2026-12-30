using Notcho.Platform;

namespace Notcho.Services;

/// <summary>Which apps the list shows.</summary>
public enum AppFilter
{
    /// <summary>Every app that may be uninstalled.</summary>
    All,
    /// <summary>Not opened in three months.</summary>
    Unused3,
    /// <summary>Not opened in six months.</summary>
    Unused6,
    /// <summary>Not opened in a year.</summary>
    Unused12,
    /// <summary>Intel only, with no Apple silicon code in their main executable.</summary>
    Intel
}

/// <summary>How the list is sorted.</summary>
public enum AppSort
{
    /// <summary>By name, A to Z.</summary>
    Name,
    /// <summary>Biggest first.</summary>
    Size,
    /// <summary>Longest unopened first.</summary>
    LastOpened
}

/// <summary>
/// The rules of the Apps list, with no views or clock: which apps may be offered at all, which a filter and a search keep,
/// and in what order. Notcho itself and the system's own apps are never offered.
/// </summary>
public static class AppList
{
    /// <summary>Notcho's own bundle ids, which it never offers to uninstall.</summary>
    public static readonly string[] OwnIds = ["net.shiny.notch", "net.shiny.notcho"];

    /// <summary>Whether <paramref name="app"/> may be offered: not the system's, not Notcho, and somewhere to take it from (a Mac) or an uninstaller (Windows).</summary>
    public static bool IsOffered(InstalledApp app)
        => !app.IsSystem
            && !(app.BundleId is { } id && OwnIds.Contains(id, StringComparer.OrdinalIgnoreCase))
            && !String.Equals(app.Name, "Notcho", StringComparison.OrdinalIgnoreCase)
            && (app.UninstallCommand != null || app.Path != null);

    /// <summary>The apps to list: offered, kept by the filter and the search, in the sort's order.</summary>
    public static IReadOnlyList<InstalledApp> Arrange(IEnumerable<InstalledApp> apps, AppFilter filter, AppSort sort, string? search, DateTimeOffset now)
    {
        var words = search?.Trim() ?? "";
        var kept = apps
            .Where(IsOffered)
            .Where(a => Keeps(a, filter, now))
            .Where(a => words.Length == 0 || Matches(a, words));
        var sorted = sort switch
        {
            AppSort.Size => kept.OrderByDescending(a => a.Bytes).ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase),
            AppSort.LastOpened => kept.OrderBy(a => a.LastOpened ?? DateTimeOffset.MinValue).ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase),
            _ => kept.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
        };
        return sorted.ToList();
    }

    /// <summary>Whether a filter keeps an app. One whose last opening isn't known is kept by none of the "not opened" filters.</summary>
    public static bool Keeps(InstalledApp app, AppFilter filter, DateTimeOffset now) => filter switch
    {
        AppFilter.Unused3 => UnusedFor(app, now, 3),
        AppFilter.Unused6 => UnusedFor(app, now, 6),
        AppFilter.Unused12 => UnusedFor(app, now, 12),
        AppFilter.Intel => app.Architecture == AppArchitecture.Intel,
        _ => true
    };

    static bool UnusedFor(InstalledApp app, DateTimeOffset now, int months) => app.LastOpened is { } at && at <= now.AddMonths(-months);

    static bool Matches(InstalledApp app, string words)
        => app.Name.Contains(words, StringComparison.CurrentCultureIgnoreCase)
            || (app.Publisher?.Contains(words, StringComparison.CurrentCultureIgnoreCase) ?? false)
            || (app.BundleId?.Contains(words, StringComparison.OrdinalIgnoreCase) ?? false);
}
