using Microsoft.Extensions.AI;
using Notcho.Screen;
using Shiny.AiConversation;

namespace Notcho.Services;

/// <summary>
/// The chat client every Assistant session talks through: the service chosen in the tab or Settings ▸ Assistant, asked
/// for on each turn, so choosing another answers the next message from it. Kept until the service, its model, address
/// or key changes; Copilot's is made each time, as its token runs out within the hour (the token itself is kept). Each
/// sends only the newest picture of the screen in a turn (<see cref="NewestScreenOnly"/>).
/// </summary>
/// <remarks>
/// Shiny.AiConversation asks its provider for a client without saying for which session, so the service is the one
/// chosen now, for every conversation, rather than one per conversation.
/// </remarks>
public sealed class AssistantChatClients(AssistantSettings settings, AiClients clients, Secrets secrets, AssistantChatClientsLocalized l) : IChatClientProvider, IComputerUseService
{
    readonly Lock gate = new();
    (AiProvider Provider, string? Key, IChatClient Client)? cached;

    public async Task<IChatClient> GetChatClient(CancellationToken cancelToken = default)
    {
        var provider = settings.CurrentProvider() ?? throw new InvalidOperationException(l.NoProvider);
        if (provider.Kind == AiProviderKind.GitHubCopilot)
            return new NewestScreenOnly(await clients.CreateAsync(provider, cancelToken).ConfigureAwait(false));

        var key = secrets.AssistantKey(provider.Id);
        lock (this.gate)
        {
            if (this.cached is { } c && c.Provider == provider && c.Key == key)
                return c.Client;
        }
        var client = new NewestScreenOnly(await clients.CreateAsync(provider, cancelToken).ConfigureAwait(false));
        lock (this.gate)
            this.cached = (provider, key, client);
        return client;
    }

    /// <summary>
    /// Claude takes a picture in a tool's result (<see cref="ClaudeChatClient"/> sends it as an image block); the OpenAI
    /// client sends a tool's result as text, so every other service has the screen's picture as a message of its own.
    /// </summary>
    public bool SupportsImagesInToolResults => settings.CurrentProvider()?.Kind == AiProviderKind.Anthropic;

    /// <summary>The service answering is Claude, on a model that takes the computer use toolset.</summary>
    public bool TakesComputerUse => settings.CurrentProvider() is { Kind: AiProviderKind.Anthropic } provider && ClaudeToolset.TakesComputer(provider.Model);

    public int? ContextWindow => settings.CurrentProvider() is { } provider ? clients.ContextWindow(provider) : null;
}

/// <summary>
/// Whether the service answering now takes Claude's computer use toolset, so the Screen offers it beside
/// <c>screen_act</c>. Only Claude's do; the conversation's client provider says, as it knows the service.
/// </summary>
public interface IComputerUseService
{
    bool TakesComputerUse { get; }
}
