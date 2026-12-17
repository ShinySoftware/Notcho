using Microsoft.Extensions.AI;

namespace Notcho.Chips;

/// <summary>
/// The AI service the Assistant answers with, for a chip that wants a model to write something for it (the Episode tab's
/// titles, descriptions and chapters) without referencing the Assistant: registered by it, and absent when it isn't
/// running, so a chip takes <c>IEnumerable&lt;IAiChat&gt;</c> and goes without where there's none.
/// </summary>
public interface IAiChat
{
    /// <summary>A service is set up and has what it needs (its key, a sign-in) to be asked now.</summary>
    bool IsReady { get; }

    /// <summary>The service's name as Settings ▸ Assistant shows it; null when none is set up.</summary>
    string? ServiceName { get; }

    /// <summary>The chat client of the service answering now. Throws, with a sentence to show, when none is ready.</summary>
    Task<IChatClient> GetChatClientAsync(CancellationToken cancellationToken = default);
}
