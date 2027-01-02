using Microsoft.Extensions.AI;
using Notcho.Chips;
using Notcho.Platform;

namespace Notcho.Services;

/// <summary>
/// Rewrites the text picked in the app in front with the Assistant's service (<see cref="IAiChat"/>, so the Assistant
/// isn't known): read through the system's accessibility (<see cref="ISelectedText"/>, never a copy), rewritten, and
/// pasted over the selection through <see cref="ITextInserter"/>, the clipboard put back, only while the same text is
/// still picked; else it's left on the clipboard. Nothing it reads or writes is logged, kept or in <c>Usage</c>.
/// </summary>
[Singleton]
public sealed class RewriteService(
    IEnumerable<ISelectedText> selections,
    IEnumerable<ITextInserter> inserters,
    IEnumerable<IAiChat> chats,
    Notcho.Services.RewriteServiceLocalized l)
{
    readonly ISelectedText? selection = selections.FirstOrDefault(s => s.IsSupported);
    readonly ITextInserter? inserter = inserters.FirstOrDefault();
    int busy;

    /// <summary>The head reads the selection and writes it back, and an AI service is set up.</summary>
    public bool IsAvailable => this.selection != null && this.inserter != null && chats.Any();

    /// <summary>Rewrites the selection; throws with a sentence to show when it can't.</summary>
    public async Task RewriteAsync(RewriteStyle style, CancellationToken ct)
    {
        if (this.selection == null || this.inserter == null)
            throw new InvalidOperationException(l.NotHere);
        if (!this.selection.IsTrusted)
            throw new InvalidOperationException(l.NeedsAccess);
        var chat = chats.FirstOrDefault(c => c.IsReady) ?? throw new InvalidOperationException(l.NoService);
        var picked = await this.selection.ReadAsync(ct);
        if (string.IsNullOrWhiteSpace(picked))
            throw new InvalidOperationException(l.NothingPicked);
        if (picked.Length > RewriteRules.MostText)
            throw new InvalidOperationException(l.TooLong);
        if (Interlocked.Exchange(ref this.busy, 1) == 1)
            return;
        try
        {
            using var timing = Usage.Time("translation.rewrite");
            timing?.SetTag("style", style.ToString());
            var client = await chat.GetChatClientAsync(ct);
            var response = await client.GetResponseAsync(
                [new ChatMessage(ChatRole.System, RewriteRules.Instructions(style)), new ChatMessage(ChatRole.User, picked)],
                new ChatOptions { MaxOutputTokens = RewriteRules.MaxOutputTokens },
                ct);
            var rewritten = RewriteRules.ReadAnswer(response.Text, picked) ?? throw new InvalidOperationException(l.NoAnswer);
            // The person may have moved on while the model wrote: only what they picked is ever replaced.
            if (await this.selection.ReadAsync(ct) == picked)
                await this.inserter.InsertAsync(rewritten, InsertMethod.Paste, restoreClipboard: true);
            else
                this.inserter.Copy(rewritten);
        }
        finally
        {
            Volatile.Write(ref this.busy, 0);
        }
    }
}
