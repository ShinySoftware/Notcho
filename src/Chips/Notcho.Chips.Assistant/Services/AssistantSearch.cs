using Shiny.AiConversation;

namespace Notcho.Services;

/// <summary>A conversation found by a search: what it's called, the words that matched in it (when a message did), and when.</summary>
/// <param name="Snippet">A few words round the match in a message; null when only its title matched.</param>
/// <param name="When">When it was last added to, for the row.</param>
public sealed record AssistantSearchHit(string SessionId, string? Title, string? Snippet, DateTimeOffset When);

/// <summary>
/// Searching past conversations, by their titles and by what was said in them, over the library's own store: its ranked
/// text search of the messages (<see cref="IAiSessionStore.SearchMessages"/>) and its list of conversations for the
/// titles, matched by the library's own rules for a word (<see cref="SearchText"/>), so a title and a message match the same
/// way. A conversation is found once: titles first, newest first, then the rest by how well a message matched, each with
/// its best message's words. Nothing to show or keep, so it's tested against the library's in-memory store.
/// </summary>
public static class AssistantSearch
{
    /// <summary>The most conversations a search shows.</summary>
    public const int MostFound = 20;

    /// <summary>How many of the newest conversations have their titles looked through.</summary>
    const int TitlesSearched = 500;

    /// <summary>Whether what's typed is worth a search: it has a word in it that isn't too short or too common.</summary>
    public static bool IsQuery(string? text) => SearchText.Terms(text ?? "").Length > 0;

    public static async Task<IReadOnlyList<AssistantSearchHit>> FindAsync(IAiSessionStore store, string text, int limit = MostFound, CancellationToken ct = default)
    {
        var terms = SearchText.Terms(text);
        if (terms.Length == 0)
            return [];

        var sessions = (await store.QuerySessions(new SessionQuery(Take: TitlesSearched), ct))
            .Where(s => !s.Settings.ExcludeFromSearch)
            .ToList();
        var byId = sessions.ToDictionary(s => s.SessionId);
        // The best message of each conversation, best first: a conversation is a row, however many of its messages match.
        var messages = (await store.SearchMessages(new MessageSearchQuery(text, Limit: limit * 3), ct))
            .OrderByDescending(m => m.Score)
            .DistinctBy(m => m.SessionId)
            .ToList();
        var snippets = messages.ToDictionary(m => m.SessionId, m => m.Snippet);

        var titled = sessions
            .Where(s => s.Title is { } title && terms.All(term => SearchText.ContainsTerm(title, term)))
            .OrderByDescending(s => s.LastActivity)
            .Select(s => new AssistantSearchHit(s.SessionId, s.Title, snippets.GetValueOrDefault(s.SessionId), s.LastActivity))
            .ToList();
        var found = titled.Select(h => h.SessionId).ToHashSet();
        var said = messages
            .Where(m => !found.Contains(m.SessionId))
            .Select(m => new AssistantSearchHit(
                m.SessionId,
                byId.TryGetValue(m.SessionId, out var session) ? session.Title : m.SessionTitle,
                m.Snippet,
                session?.LastActivity ?? m.Timestamp));
        return titled.Concat(said).Take(limit).ToList();
    }
}
