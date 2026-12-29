using Notcho.Services;
using Shiny.AiConversation;

namespace Notcho.Core.Tests;

/// <summary>
/// Searching the Assistant's past conversations over the library's in-memory store: by title and by what was said, a
/// conversation found once, titles first, the matching words given, and nothing for a search without a word worth it.
/// </summary>
public sealed class AssistantSearchTests
{
    static readonly DateTimeOffset Start = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

    static async Task<InMemoryAiSessionStore> StoreAsync()
    {
        var store = new InMemoryAiSessionStore();
        await AddAsync(store, "trip", "Planning the Lisbon trip", 1, ("user", "Which neighbourhood should we stay in?"), ("assistant", "Alfama is lovely for a first visit."));
        await AddAsync(store, "budget", "Monthly budget", 2, ("user", "Help me plan a budget for groceries and rent."), ("assistant", "Start with rent, then groceries."));
        await AddAsync(store, "cooking", null, 3, ("user", "A recipe with chorizo, like the one I had in Lisbon"), ("assistant", "Try caldo verde."));
        await AddAsync(store, "hidden", "Lisbon secrets", 4, ("user", "Lisbon"), ("assistant", "Shh."));
        return store;
    }

    static async Task AddAsync(InMemoryAiSessionStore store, string id, string? title, int day, params (string Role, string Text)[] messages)
    {
        var when = Start.AddDays(day);
        var settings = new AiSessionSettings { ExcludeFromSearch = id == "hidden" };
        await store.CreateSession(new AiSessionDocument(id, AiSessionDocument.CurrentSchemaVersion, 1, title, when, when, settings, null, [], SessionUsage.Empty, ContextSnapshot.Empty, messages.Length, messages.Length));
        foreach (var (role, text) in messages)
        {
            await store.AppendMessage(new AiMessageDocument(
                Guid.NewGuid().ToString("N"), id, 0, AiMessageDocument.CurrentSchemaVersion, when,
                role == "user" ? MessageRole.User : MessageRole.Assistant, MessageSource.Typed, MessageStatus.Complete,
                [new TextPart(text)], text, null, null, false, null, "run"));
        }
    }

    [Fact]
    public async Task FindsByTitle_AndByWhatWasSaid_EachConversationOnce_TitlesFirst()
    {
        var store = await StoreAsync();

        var found = await AssistantSearch.FindAsync(store, "Lisbon");

        Assert.Equal(["trip", "cooking"], found.Select(h => h.SessionId));
        Assert.Null(found[0].Snippet);
        Assert.Contains("Lisbon", found[1].Snippet);
        Assert.Null(found[1].Title);
        Assert.Equal(Start.AddDays(3), found[1].When);
    }

    [Fact]
    public async Task ATitleMatch_CarriesTheMessagesWords_WhenOneMatchedToo()
    {
        var store = await StoreAsync();

        var found = Assert.Single(await AssistantSearch.FindAsync(store, "budget"));

        Assert.Equal("budget", found.SessionId);
        Assert.Contains("budget for groceries", found.Snippet);
    }

    [Fact]
    public async Task WordsMatch_ByTheirStart_InAnyCase()
    {
        var store = await StoreAsync();

        var found = await AssistantSearch.FindAsync(store, "GROCER");

        Assert.Equal("budget", Assert.Single(found).SessionId);
    }

    [Fact]
    public async Task NothingWorthSearchingFor_FindsNothing()
    {
        var store = await StoreAsync();

        Assert.Empty(await AssistantSearch.FindAsync(store, "the a"));
        Assert.Empty(await AssistantSearch.FindAsync(store, "submarine"));
        Assert.False(AssistantSearch.IsQuery("a"));
        Assert.False(AssistantSearch.IsQuery("  "));
        Assert.True(AssistantSearch.IsQuery("rent"));
    }

    [Fact]
    public async Task Limit_IsKept()
    {
        var store = await StoreAsync();

        Assert.Single(await AssistantSearch.FindAsync(store, "Lisbon", limit: 1));
    }
}
