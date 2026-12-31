using Microsoft.Extensions.AI;
using Notcho.Platform;
using Notcho.Services;

namespace Notcho.Screen;

/// <summary>
/// The screen's checker: after a batch of steps, a quicker service than the one answering (Settings ▸ Assistant ▸ Screen,
/// <see cref="AssistantSettings.AssistantScreenChecker"/>) is shown the screen and asked only "did these steps do what was
/// meant?". A yes spares the answering service a picture it doesn't need; a no, or no answer at all, and it gets the
/// picture to see for itself. It only ever adds caution: it never lets a step go ahead or stops one.
/// </summary>
/// <remarks>Registered by the chip as itself.</remarks>
public sealed class ScreenChecker(AssistantSettings settings, AiClients clients)
{
    /// <summary>How long the checker has: a slow check is worse than none.</summary>
    public static readonly TimeSpan Budget = TimeSpan.FromSeconds(8);

    const string Instructions =
        "You check whether steps taken in an app on a computer did what was meant, from a picture of the screen after them. " +
        "Answer with one word: yes if the screen shows they did, no if it doesn't or you can't tell.";

    /// <summary>A checker is picked, and it's a service that's set up and takes pictures (not the computer's own model).</summary>
    public bool IsSetUp => this.Provider() is { } provider && clients.Problem(provider) == null;

    /// <summary>
    /// True when the checker says the steps did what was meant; false when it says they didn't; null when it couldn't
    /// say (no checker, a failure, too slow). The picture goes to it from memory and is never kept.
    /// </summary>
    public async Task<bool?> CheckAsync(string? goal, IReadOnlyList<ScreenStep> steps, ScreenFrame frame, CancellationToken cancellationToken)
    {
        if (this.Provider() is not { } provider)
            return null;
        using var timing = Usage.Time("assistant.screen.check");
        using var within = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        within.CancelAfter(Budget);
        try
        {
            var client = await clients.CreateAsync(provider, within.Token).ConfigureAwait(false);
            var asked = $"Meant: {(String.IsNullOrWhiteSpace(goal) ? "what the steps say" : goal)}\nSteps:\n{String.Join("\n", steps.Select(s => s.Line))}\nDid they do it?";
            var response = await client.GetResponseAsync(
                [
                    new ChatMessage(ChatRole.System, Instructions),
                    new ChatMessage(ChatRole.User, [new TextContent(asked), new DataContent(frame.Jpeg, ScreenFrame.MediaType)])
                ],
                new ChatOptions { MaxOutputTokens = 5, Temperature = 0 },
                within.Token).ConfigureAwait(false);
            var answer = Read(response.Text);
            timing?.SetTag("answer", answer switch { true => "yes", false => "no", _ => "unclear" });
            return answer;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            timing?.SetStatus(System.Diagnostics.ActivityStatusCode.Error, ex.GetType().Name);
            return null;
        }
    }

    /// <summary>A yes or a no, however the answer's dressed; null for anything else.</summary>
    public static bool? Read(string? answer)
    {
        var word = new string((answer ?? "").Trim().TakeWhile(Char.IsLetter).ToArray()).ToLowerInvariant();
        return word switch
        {
            "yes" or "oui" or "si" or "sí" => true,
            "no" or "non" => false,
            _ => null
        };
    }

    /// <summary>The checker picked, when it's one of the services set up and can see pictures.</summary>
    AiProvider? Provider()
    {
        var id = settings.AssistantScreenChecker;
        if (id.Length == 0)
            return null;
        var provider = settings.AssistantProviders.FirstOrDefault(p => p.Id == id);
        return provider is { Kind: not AiProviderKind.OnDevice } ? provider : null;
    }
}
