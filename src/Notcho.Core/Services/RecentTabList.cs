using Notcho.Chips;

namespace Notcho.Services;

/// <summary>
/// The arithmetic of All tabs' Recently used, kept apart from the view and the settings so it can be tested: which tabs
/// the list holds after one is opened, and which of them All tabs can show.
/// </summary>
public static class RecentTabList
{
    /// <summary>How many tabs Recently used keeps: a short row to go back to, not a history.</summary>
    public const int Max = 5;

    /// <summary>
    /// The list once <paramref name="tab"/> has been opened: it goes first, out of wherever it was, and the oldest past
    /// <see cref="Max"/> drops off.
    /// </summary>
    public static IReadOnlyList<string> Used(IReadOnlyList<string> recent, string tab)
        => Trim(recent.Prepend(tab));

    /// <summary>
    /// A stored list made safe to keep: each tab once (its most recent place), no blanks and never All tabs itself, at
    /// most <see cref="Max"/> long.
    /// </summary>
    public static IReadOnlyList<string> Trim(IEnumerable<string> recent)
        => recent
            .Where(t => !String.IsNullOrWhiteSpace(t) && t != NotchTabInfo.AllTabsId)
            .Distinct()
            .Take(Max)
            .ToList();

    /// <summary>
    /// The recent tabs All tabs shows, most recent first: only those that can be opened here now, so a tab whose chip
    /// isn't running or isn't available on this computer (a camera unplugged, a permission not given) is left out
    /// rather than shown as a tile that goes nowhere.
    /// </summary>
    public static IReadOnlyList<NotchTabInfo> Showing(IReadOnlyList<string> recent, IReadOnlyList<NotchTabInfo> usable)
        => Trim(recent)
            .Select(id => usable.FirstOrDefault(t => t.Id == id))
            .OfType<NotchTabInfo>()
            .ToList();
}
