using System.Text;
using Microsoft.Extensions.AI;

namespace Notcho.Services;

/// <summary>
/// Turns a streamed reply's events into chat response updates, one per event, as Anthropic's SDK's adapter did, so
/// Microsoft.Extensions.AI puts the reply back together the same way: text as it comes, thinking with its signature, a
/// tool call whole once its block ends (its arguments arrive in pieces), why it stopped, and the usage at the end.
/// </summary>
sealed class ClaudeStreamReader(string requestedModel)
{
    /// <summary>A tool call whose block hasn't ended: its id, its tool and the arguments' JSON so far.</summary>
    sealed record PendingCall(string CallId, string Name, ClaudeReplyBlock Block)
    {
        public StringBuilder Arguments { get; } = new();
    }

    readonly Dictionary<int, PendingCall> calls = [];
    string? messageId;
    string? modelId;
    ChatFinishReason? finishReason;
    UsageDetails? usage;
    long? startInput;
    long? startCacheCreation;
    long? startCacheRead;
    long? startThinking;
    bool afterTextBlock;

    /// <summary>Whether <c>message_stop</c> came: a stream that ends without it was cut off.</summary>
    public bool Ended { get; private set; }

    /// <summary>The update for an event; null for one with nothing to say (a ping, or a kind Notcho doesn't read).</summary>
    /// <exception cref="ClaudeApiException">The stream carried an error (overloaded, say) in place of the rest of the reply.</exception>
    public ChatResponseUpdate? Apply(ClaudeEvent ev)
    {
        var contents = new List<AIContent>();
        switch (ev.Type)
        {
            case "message_start":
                this.Start(ev.Message);
                break;
            case "content_block_start":
                this.BlockStart(ev.Index ?? 0, ev.ContentBlock, contents);
                break;
            case "content_block_delta":
                this.BlockDelta(ev.Index ?? 0, ev.Delta, contents);
                break;
            case "content_block_stop":
                this.BlockStop(ev.Index ?? 0, contents);
                break;
            case "message_delta":
                this.MessageDelta(ev);
                break;
            case "message_stop":
                this.Ended = true;
                break;
            case "error":
                throw Error(ev.Error);
            default:
                // A ping, or an event added since: the API says to pass over what isn't known.
                return null;
        }
        return this.Update(contents, ev);
    }

    /// <summary>The last update: the reply's usage, once it's all counted; null when the stream gave none.</summary>
    public ChatResponseUpdate? Final() => this.usage is { } counted ? this.Update([new UsageContent(counted)], null) : null;

    ChatResponseUpdate Update(List<AIContent> contents, ClaudeEvent? raw) => new(ChatRole.Assistant, contents)
    {
        CreatedAt = DateTimeOffset.UtcNow,
        FinishReason = this.finishReason,
        MessageId = this.messageId,
        ModelId = this.modelId ?? requestedModel,
        RawRepresentation = raw,
        ResponseId = this.messageId
    };

    void Start(ClaudeResponse? message)
    {
        if (message == null)
            return;
        this.messageId ??= message.Id;
        this.modelId ??= message.Model;
        if (message.Usage is not { } start)
            return;
        this.startInput = start.InputTokens;
        this.startCacheCreation = start.CacheCreationInputTokens;
        this.startCacheRead = start.CacheReadInputTokens;
        this.startThinking = start.OutputTokensDetails?.ThinkingTokens;
        var counted = ClaudeChatClient.ToUsage(start.InputTokens, start.OutputTokens, start.OutputTokensDetails?.ThinkingTokens, start.CacheCreationInputTokens, start.CacheReadInputTokens);
        if (this.usage == null)
            this.usage = counted;
        else
            this.usage.Add(counted);
    }

    void BlockStart(int index, ClaudeReplyBlock? block, List<AIContent> contents)
    {
        if (block == null)
            return;
        var text = block.Type == "text";
        // Two text blocks in a row stay two: an empty content between them stops them being joined.
        if (text && this.afterTextBlock)
            contents.Add(new AIContent());
        this.afterTextBlock = text;
        switch (block.Type)
        {
            case "text":
                contents.Add(new TextContent(block.Text ?? "") { RawRepresentation = block });
                break;
            case "thinking":
                contents.Add(new TextReasoningContent(block.Thinking ?? "") { ProtectedData = String.IsNullOrEmpty(block.Signature) ? null : block.Signature, RawRepresentation = block });
                break;
            case "redacted_thinking":
                contents.Add(ClaudeChatClient.Redacted(block));
                break;
            case "tool_use":
                this.calls[index] = new PendingCall(block.Id ?? "", block.Name ?? "", block);
                break;
        }
    }

    void BlockDelta(int index, ClaudeDelta? delta, List<AIContent> contents)
    {
        switch (delta?.Type)
        {
            case "text_delta":
                contents.Add(new TextContent(delta.Text ?? "") { RawRepresentation = delta });
                break;
            case "input_json_delta" when this.calls.TryGetValue(index, out var call):
                call.Arguments.Append(delta.PartialJson);
                break;
            case "thinking_delta":
                contents.Add(new TextReasoningContent(delta.Thinking ?? "") { RawRepresentation = delta });
                break;
            case "signature_delta":
                // The signature closes its thinking block: Microsoft.Extensions.AI joins the block's pieces up to it.
                contents.Add(new TextReasoningContent(null) { ProtectedData = delta.Signature, RawRepresentation = delta });
                break;
        }
    }

    void BlockStop(int index, List<AIContent> contents)
    {
        if (!this.calls.Remove(index, out var call))
            return;
        contents.Add(ClaudeChatClient.ToolCall(call.CallId, call.Name, call.Arguments.ToString(), call.Block, call.Block.ToolsetName, this.messageId));
    }

    /// <summary>Why the reply stopped, and its usage: the delta's counts are the reply's so far, the start's filling what it leaves out.</summary>
    void MessageDelta(ClaudeEvent ev)
    {
        this.finishReason = ClaudeChatClient.FinishReason(ev.Delta?.StopReason);
        if (ev.Usage is not { } delta)
            return;
        this.usage = ClaudeChatClient.ToUsage(
            delta.InputTokens ?? this.startInput,
            delta.OutputTokens,
            delta.OutputTokensDetails?.ThinkingTokens ?? this.startThinking,
            delta.CacheCreationInputTokens ?? this.startCacheCreation,
            delta.CacheReadInputTokens ?? this.startCacheRead);
    }

    static ClaudeApiException Error(ClaudeError? error)
    {
        var message = ClaudeApiException.Describe(null, error?.Message, null, error?.Details?.ErrorCode, null, null, error?.Type);
        return new ClaudeApiException(message, ClaudeApiException.StatusOf(error?.Type), error?.Type, error?.Details?.ErrorCode, null);
    }
}
