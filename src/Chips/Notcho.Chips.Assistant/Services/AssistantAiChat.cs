using Microsoft.Extensions.AI;
using Shiny;
using Shiny.AiConversation;

namespace Notcho.Services;

/// <summary>
/// The Assistant's answering service, offered to other chips (<see cref="IAiChat"/>): the one chosen in Settings ▸
/// Assistant, through the same clients its conversations use, so a key or sign-in set up there is all they need.
/// </summary>
[Singleton]
public sealed class AssistantAiChat(AssistantSettings settings, AiClients clients, IChatClientProvider provider) : IAiChat
{
    public bool IsReady => settings.CurrentProvider() is { } current && clients.Problem(current) == null;

    public string? ServiceName => settings.CurrentProvider()?.Name;

    public Task<IChatClient> GetChatClientAsync(CancellationToken cancellationToken = default) => provider.GetChatClient(cancellationToken);
}
