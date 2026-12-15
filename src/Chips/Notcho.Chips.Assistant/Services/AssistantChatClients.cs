using Microsoft.Extensions.AI;
using Shiny.AiConversation;

namespace Notcho.Services;

/// <summary>
/// The chat client every Assistant session talks through: the service chosen in the tab or Settings ▸ Assistant, asked
/// for on each turn, so choosing another answers the next message from it. Kept until the service, its model, address
/// or key changes; Copilot's is made each time, as its token runs out within the hour (the token itself is kept).
/// </summary>
/// <remarks>
/// Shiny.AiConversation asks its provider for a client without saying for which session, so the service is the one
/// chosen now, for every conversation, rather than one per conversation.
/// </remarks>
public sealed class AssistantChatClients(AssistantSettings settings, AiClients clients, Secrets secrets, AssistantChatClientsLocalized l) : IChatClientProvider
{
    readonly Lock gate = new();
    (AiProvider Provider, string? Key, IChatClient Client)? cached;

    public async Task<IChatClient> GetChatClient(CancellationToken cancelToken = default)
    {
        var provider = settings.CurrentProvider() ?? throw new InvalidOperationException(l.NoProvider);
        if (provider.Kind == AiProviderKind.GitHubCopilot)
            return await clients.CreateAsync(provider, cancelToken).ConfigureAwait(false);

        var key = secrets.AssistantKey(provider.Id);
        lock (this.gate)
        {
            if (this.cached is { } c && c.Provider == provider && c.Key == key)
                return c.Client;
        }
        var client = await clients.CreateAsync(provider, cancelToken).ConfigureAwait(false);
        lock (this.gate)
            this.cached = (provider, key, client);
        return client;
    }

    public int? ContextWindow => settings.CurrentProvider() is { } provider ? AiProviderInfo.For(provider.Kind).ContextWindow : null;
}
