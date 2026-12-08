namespace Notcho.Deck.Web;

/// <summary>
/// Every page the phone app was built with, in the bar's order, and which one to open: the one asked for in
/// <c>?page=</c>, else the one saved from last time, else the first one shown. Ids are compared ignoring case, so the
/// names saved before pages had ids (Deck, Remote, Gamepad) still open their page.
/// </summary>
public sealed class DeckPages
{
    /// <summary>Where the page last opened is saved, in localStorage.</summary>
    public const string SavedKey = "notcho.deck.page";

    /// <summary>The address's query parameter that opens a page.</summary>
    public const string QueryKey = "page";

    readonly DeckPageInfo[] all;

    public DeckPages(IEnumerable<DeckPageInfo> registered)
    {
        this.all = registered.OrderBy(p => p.Order).ThenBy(p => p.Id, StringComparer.Ordinal).ToArray();
        // Two pages with one id would share a saved place and a deep link: a mistake in Program.cs, caught at start.
        var twice = this.all.GroupBy(p => p.Id, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1);
        if (twice != null)
            throw new InvalidOperationException($"Two deck pages have the id '{twice.Key}'.");
    }

    public IReadOnlyList<DeckPageInfo> All => this.all;

    /// <summary>The pages phones see, given the modules the computer shows (null: it hasn't said, so all of them).</summary>
    public IReadOnlyList<DeckPageInfo> Shown(IReadOnlyCollection<string>? shownModules)
        => this.all.Where(p => p.IsShown(shownModules)).ToArray();

    /// <summary>The first of the wanted ids that names a page that's shown, else the first page shown; null when none is.</summary>
    public DeckPageInfo? Choose(IReadOnlyCollection<string>? shownModules, params string?[] wanted)
    {
        var shown = this.Shown(shownModules);
        return wanted
            .Where(id => !String.IsNullOrEmpty(id))
            .Select(id => shown.FirstOrDefault(p => String.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase)))
            .FirstOrDefault(p => p != null)
            ?? shown.FirstOrDefault();
    }
}
