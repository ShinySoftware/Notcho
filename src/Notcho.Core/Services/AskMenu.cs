using System.Globalization;
using System.Text.RegularExpressions;
using Notcho.Services.Deck;

namespace Notcho.Services;

/// <summary>What a result of the menu's search does.</summary>
public enum AskKind
{
    /// <summary>Opens a tab.</summary>
    Tab,
    /// <summary>Does something at once, as a Deck key would.</summary>
    Action,
    /// <summary>Opens Settings on a page.</summary>
    Settings
}

/// <summary>Something the menu's search found, for <see cref="AskMenu.Find"/>.</summary>
/// <param name="Id">The tab's, the action's or the Settings page's id; empty for Settings as last left.</param>
/// <param name="Title">What its row says; a tab's row says its own name.</param>
/// <param name="Parameters">For an action: what was asked for, by the parameter's name ("minutes": "10").</param>
public sealed record MenuResult(AskKind Kind, string Id, string Title, IReadOnlyDictionary<string, string> Parameters)
{
    public static readonly IReadOnlyDictionary<string, string> None = new Dictionary<string, string>();
}

/// <summary>A tab the search can find.</summary>
/// <param name="SettingsPage">Its chip's page in Settings, or null for one without.</param>
public sealed record AskTab(string Id, string Name, string Keywords, string? SettingsPage);

/// <summary>A page of Settings the search can find.</summary>
public sealed record AskPage(string Id, string Title, string Keywords);

/// <summary>The words the search reads by meaning rather than looks for, in the language Notcho shows.</summary>
/// <param name="Filler">Words that say nothing about what's wanted ("a", "to", "minutes").</param>
/// <param name="Settings">Words that ask for a feature's settings rather than the feature.</param>
/// <param name="Hours">Words after a number that make it hours, for an action that takes minutes.</param>
/// <param name="SettingsName">What Settings is called.</param>
/// <param name="SettingsOf">A page's settings as a result ("Timer settings"), from the page's title.</param>
public sealed record AskWords(IReadOnlySet<string> Filler, IReadOnlySet<string> Settings, IReadOnlySet<string> Hours, string SettingsName, Func<string, string> SettingsOf)
{
    /// <summary>A comma separated list of words, as the strings hold them.</summary>
    public static IReadOnlySet<string> Split(string list)
        => list.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).SelectMany(SettingsSearch.Words).ToHashSet();
}

/// <summary>
/// The menu's search: what's typed ("timer 10", "convert to jpg", "timer settings") turned into the things Notcho can do,
/// the likeliest first, which Return does. It finds tabs by name and keywords, the Deck's actions by name, filling in a
/// number or a choice that was typed, and pages of Settings.
/// </summary>
/// <remarks>
/// A number typed for an action that takes one puts that action first. Otherwise a tab whose own name was typed comes
/// first, so "timer" and Return opens the timer rather than starting one. An action that needs something that wasn't
/// said (an address, a script) isn't offered.
/// </remarks>
public static partial class AskMenu
{
    /// <summary>The most actions, and the most pages of Settings, a search shows.</summary>
    public const int MaxActions = 5;
    public const int MaxPages = 3;

    [GeneratedRegex(@"(\d+(?:[.,]\d+)?)\s*(\p{L}*)")]
    private static partial Regex Number { get; }

    public static IReadOnlyList<MenuResult> Find(string? query, IReadOnlyList<AskTab> tabs, IReadOnlyList<DeckAction> actions, IReadOnlyList<AskPage> pages, AskWords words)
    {
        var typed = SettingsSearch.Words(query ?? "");
        if (typed.Count == 0)
            return [];
        var asksSettings = typed.Any(words.Settings.Contains);
        var wanted = typed.Where(w => !words.Filler.Contains(w) && !words.Settings.Contains(w)).ToList();

        if (asksSettings)
        {
            if (wanted.Count == 0)
                return [new MenuResult(AskKind.Settings, "", words.SettingsName, MenuResult.None)];
            var asked = pages.Where(p => Matches(wanted, p.Title)).Concat(pages.Where(p => Matches(wanted, p.Title, p.Keywords)))
                .Concat(tabs.Where(t => Matches(wanted, t.Name)).SelectMany(t => pages.Where(p => p.Id == t.SettingsPage)))
                .Distinct().Take(MaxPages).Select(Page).ToList();
            if (asked.Count > 0)
                return asked;
            // A word that's also a feature's ("options"): looked for as typed.
            wanted = typed;
        }

        // Only filler was typed ("on"): it's all there is to look for.
        if (wanted.Count == 0)
            wanted = typed;

        var number = NumberIn(query ?? "", words.Hours);
        // What's left without the number and the word it was typed with ("10", "10m", "1 hour").
        var unnumbered = number == null ? wanted : wanted.Where(w => !Char.IsDigit(w[0]) && !words.Hours.Contains(w)).ToList();

        var found = actions.Where(a => a is { NeedsScripts: false, IsAvailable: true }).SelectMany(a => Actions(a, wanted, unnumbered, number)).Take(MaxActions).ToList();
        var numbered = found.Where(a => a.Numbered).Select(a => a.Result);
        var plain = found.Where(a => !a.Numbered).Select(a => a.Result);

        var byName = tabs.Where(t => Matches(wanted, t.Name) || (unnumbered.Count > 0 && Matches(unnumbered, t.Name))).ToList();
        var byKeyword = tabs.Except(byName).Where(t => Matches(wanted, t.Name, t.Keywords) || (unnumbered.Count > 0 && Matches(unnumbered, t.Name, t.Keywords))).ToList();
        // A page is only worth a row of its own when its feature isn't already here with its settings beside it.
        var beside = byName.Concat(byKeyword).Select(t => t.SettingsPage).ToHashSet();
        var others = pages.Where(p => !beside.Contains(p.Id) && Matches(wanted, p.Title, p.Keywords)).Take(MaxPages);

        return [.. numbered, .. byName.Select(Tab), .. plain, .. byKeyword.Select(Tab), .. others.Select(Page)];

        MenuResult Page(AskPage page) => new(AskKind.Settings, page.Id, words.SettingsOf(page.Title), MenuResult.None);

        static MenuResult Tab(AskTab tab) => new(AskKind.Tab, tab.Id, tab.Name, MenuResult.None);
    }

    /// <summary>An action as it was asked for: itself, with a number, or once for each of its choices that was named.</summary>
    static IEnumerable<(MenuResult Result, bool Numbered)> Actions(DeckAction action, IReadOnlyList<string> wanted, IReadOnlyList<string> unnumbered, (double Value, bool Hours)? number)
    {
        // Anything it can't do without, and that a search can't say, leaves it out.
        var needs = action.Parameters.Where(p => p.Kind is not (DeckParameterKind.Number or DeckParameterKind.Choice or DeckParameterKind.Colour));
        if (needs.Any(p => String.IsNullOrEmpty(p.Default)))
            return [];

        var takes = action.Parameters.FirstOrDefault(p => p.Kind == DeckParameterKind.Number);
        if (number is { } n && takes != null && unnumbered.Count > 0 && Matches(unnumbered, action.Name, action.Group))
        {
            var value = n.Hours && takes.Unit == "min" ? n.Value * 60 : n.Value;
            if (takes.Maximum > takes.Minimum)
                value = Math.Clamp(value, takes.Minimum, takes.Maximum);
            var text = value.ToString(CultureInfo.InvariantCulture);
            var title = $"{action.Name}: {value.ToString(CultureInfo.CurrentCulture)} {takes.Unit}".TrimEnd();
            return [(new MenuResult(AskKind.Action, action.Id, title, new Dictionary<string, string> { [takes.Name] = text }), true)];
        }

        var choice = action.Parameters.FirstOrDefault(p => p.Kind is DeckParameterKind.Choice or DeckParameterKind.Colour);
        if (Matches(wanted, action.Name) && (choice == null || !String.IsNullOrEmpty(choice.Default)))
            return [(new MenuResult(AskKind.Action, action.Id, action.Name, MenuResult.None), false)];
        if (choice == null)
            return [];

        // Only choices that were named: "snap" alone isn't every layout there is.
        return choice.Choices()
            .Where(c => Matches(wanted, action.Name + " " + action.Group + " " + c.Title) && wanted.Any(w => Matches([w], c.Title)))
            .Select(c => (new MenuResult(AskKind.Action, action.Id, $"{action.Name}: {c.Title}", new Dictionary<string, string> { [choice.Name] = c.Value }), false));
    }

    /// <summary>The first number typed, and whether the word after it makes it hours.</summary>
    static (double Value, bool Hours)? NumberIn(string query, IReadOnlySet<string> hours)
    {
        var match = Number.Match(query);
        if (!match.Success || !Double.TryParse(match.Groups[1].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
            return null;
        return (value, SettingsSearch.Words(match.Groups[2].Value).Any(hours.Contains));
    }

    /// <summary>Every word wanted starts a word of the texts.</summary>
    static bool Matches(IReadOnlyList<string> wanted, params string[] texts)
    {
        var words = texts.SelectMany(SettingsSearch.Words).ToList();
        return wanted.All(w => words.Any(word => word.StartsWith(w, StringComparison.Ordinal)));
    }
}
