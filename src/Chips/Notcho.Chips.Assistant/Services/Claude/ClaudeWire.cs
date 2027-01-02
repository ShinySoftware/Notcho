using System.Text.Json;
using System.Text.Json.Serialization;

namespace Notcho.Services;

// What goes over the wire to Claude's Messages API and comes back, as plain classes the source-generated
// ClaudeJson context reads and writes: no reflection, so it works the same under NativeAOT and a full trim.
// Names are the API's own, in snake case through the context's naming policy.

/// <summary>A request to <c>POST /v1/messages</c>: the model, the conversation and what it may do.</summary>
sealed class ClaudeRequest
{
    public string Model { get; set; } = "";

    /// <summary>The reply's longest, in tokens: the API requires it.</summary>
    public int MaxTokens { get; set; }

    public List<ClaudeMessage> Messages { get; set; } = [];

    /// <summary>The instructions ahead of the conversation, as text blocks; null when there are none.</summary>
    public List<ClaudeBlock>? System { get; set; }

    public List<string>? StopSequences { get; set; }

    public List<ClaudeTool>? Tools { get; set; }

    public ClaudeToolChoice? ToolChoice { get; set; }

    /// <summary>True for a reply sent as server-sent events; left out (not false) for one sent whole.</summary>
    public bool? Stream { get; set; }
}

/// <summary>One message of the conversation: <c>user</c>, <c>assistant</c>, or <c>system</c> for instructions given part way through.</summary>
sealed class ClaudeMessage
{
    public string Role { get; set; } = "";

    public List<ClaudeBlock> Content { get; set; } = [];
}

/// <summary>
/// A content block sent to Claude, every kind in one class so the generated serializer needs no polymorphism: only
/// the properties its <see cref="Type"/> takes are set, and the rest are left out of the JSON.
/// </summary>
sealed class ClaudeBlock
{
    /// <summary><c>text</c>, <c>image</c>, <c>document</c>, <c>tool_use</c>, <c>tool_result</c>, <c>thinking</c> or <c>redacted_thinking</c>.</summary>
    public string Type { get; set; } = "";

    public string? Text { get; set; }

    /// <summary>Where an image's or a document's bytes are.</summary>
    public ClaudeSource? Source { get; set; }

    /// <summary>A tool call's id.</summary>
    public string? Id { get; set; }

    /// <summary>A tool call's tool.</summary>
    public string? Name { get; set; }

    /// <summary>A tool call's arguments, a JSON object.</summary>
    public JsonElement? Input { get; set; }

    /// <summary>The toolset a call or its result belongs to (<c>computer</c>), which every result of one has to say again.</summary>
    public string? ToolsetName { get; set; }

    /// <summary>The call a tool result answers.</summary>
    public string? ToolUseId { get; set; }

    /// <summary>A tool result's text, images and documents; left out when the tool gave nothing back.</summary>
    public List<ClaudeBlock>? Content { get; set; }

    public bool? IsError { get; set; }

    /// <summary>A thinking block's text, sent back as it came (empty when the model didn't show it).</summary>
    public string? Thinking { get; set; }

    /// <summary>A thinking block's signature, which lets the API check it's the model's own.</summary>
    public string? Signature { get; set; }

    /// <summary>A redacted thinking block's sealed contents.</summary>
    public string? Data { get; set; }
}

/// <summary>An image's or a document's source: <c>base64</c>, <c>text</c> (a plain text document), <c>url</c> or <c>file</c>.</summary>
sealed class ClaudeSource
{
    public string Type { get; set; } = "";

    public string? MediaType { get; set; }

    public string? Data { get; set; }

    public string? Url { get; set; }

    public string? FileId { get; set; }
}

/// <summary>
/// A tool the model may call: its name, what it's for and the JSON schema of its arguments; or one of Claude's own
/// toolsets, by its <see cref="Type"/> alone (no name or schema), with members switched off in <see cref="Configs"/>.
/// </summary>
sealed class ClaudeTool
{
    /// <summary>A toolset's type, such as <c>computer_toolset_20260801</c>; left out for a function of Notcho's own.</summary>
    public string? Type { get; set; }

    public string? Name { get; set; }

    public string? Description { get; set; }

    public JsonElement? InputSchema { get; set; }

    /// <summary>A toolset's members by name, each on or off; members left out keep the API's default, on.</summary>
    public Dictionary<string, ClaudeToolConfig>? Configs { get; set; }
}

/// <summary>One member of a toolset, switched on or off.</summary>
sealed class ClaudeToolConfig
{
    public bool? Enabled { get; set; }
}

/// <summary>Whether the model must, may or mustn't call a tool: <c>auto</c>, <c>any</c>, <c>tool</c> (the one named) or <c>none</c>.</summary>
sealed class ClaudeToolChoice
{
    public string Type { get; set; } = "";

    public string? Name { get; set; }

    public bool? DisableParallelToolUse { get; set; }
}

/// <summary>A reply: whole from a request sent without streaming, or empty in a stream's <c>message_start</c>.</summary>
sealed class ClaudeResponse
{
    public string? Id { get; set; }

    public string? Model { get; set; }

    public List<ClaudeReplyBlock>? Content { get; set; }

    public string? StopReason { get; set; }

    public string? StopSequence { get; set; }

    public ClaudeUsage? Usage { get; set; }
}

/// <summary>
/// A content block of a reply. Kept apart from <see cref="ClaudeBlock"/> so that a kind Notcho never asks for (a
/// server tool's result, whose <c>content</c> may be an object) still reads, as a block of a type it skips.
/// </summary>
sealed class ClaudeReplyBlock
{
    public string Type { get; set; } = "";

    public string? Text { get; set; }

    public string? Id { get; set; }

    public string? Name { get; set; }

    public JsonElement? Input { get; set; }

    /// <summary>The toolset a call belongs to (<c>computer</c>); null for a call of one of Notcho's own functions.</summary>
    public string? ToolsetName { get; set; }

    public string? Thinking { get; set; }

    public string? Signature { get; set; }

    public string? Data { get; set; }
}

/// <summary>Tokens a request took: what was read (fresh, written to the cache, read from it) and what was written.</summary>
sealed class ClaudeUsage
{
    public long? InputTokens { get; set; }

    public long? OutputTokens { get; set; }

    public long? CacheCreationInputTokens { get; set; }

    public long? CacheReadInputTokens { get; set; }

    public ClaudeOutputTokensDetails? OutputTokensDetails { get; set; }
}

/// <summary>How the output tokens divide: those spent thinking.</summary>
sealed class ClaudeOutputTokensDetails
{
    public long? ThinkingTokens { get; set; }
}

/// <summary>One server-sent event of a streamed reply, every kind in one class; its <see cref="Type"/> says which properties it has.</summary>
sealed class ClaudeEvent
{
    /// <summary><c>message_start</c>, <c>content_block_start</c>, <c>content_block_delta</c>, <c>content_block_stop</c>, <c>message_delta</c>, <c>message_stop</c>, <c>ping</c> or <c>error</c>; others may come and are skipped.</summary>
    public string Type { get; set; } = "";

    public ClaudeResponse? Message { get; set; }

    public int? Index { get; set; }

    public ClaudeReplyBlock? ContentBlock { get; set; }

    public ClaudeDelta? Delta { get; set; }

    public ClaudeUsage? Usage { get; set; }

    public ClaudeError? Error { get; set; }
}

/// <summary>What a <c>content_block_delta</c> adds to a block, or a <c>message_delta</c> to the message.</summary>
sealed class ClaudeDelta
{
    /// <summary><c>text_delta</c>, <c>input_json_delta</c>, <c>thinking_delta</c>, <c>signature_delta</c> or <c>citations_delta</c>; none on a message's delta.</summary>
    public string? Type { get; set; }

    public string? Text { get; set; }

    public string? PartialJson { get; set; }

    public string? Thinking { get; set; }

    public string? Signature { get; set; }

    public string? StopReason { get; set; }

    public string? StopSequence { get; set; }
}

/// <summary>An error's body: <c>{"type": "error", "error": {...}, "request_id": "..."}</c>.</summary>
sealed class ClaudeErrorBody
{
    public ClaudeError? Error { get; set; }

    public string? RequestId { get; set; }
}

/// <summary>What went wrong: a type (<c>authentication_error</c>, <c>overloaded_error</c>…) and a message for people.</summary>
sealed class ClaudeError
{
    public string? Type { get; set; }

    public string? Message { get; set; }

    public ClaudeErrorDetails? Details { get; set; }
}

/// <summary>The one cause of several an error's type covers, when the API names it.</summary>
sealed class ClaudeErrorDetails
{
    public string? ErrorCode { get; set; }
}

/// <summary>A page of <c>GET /v1/models</c>.</summary>
sealed class ClaudeModelPage
{
    public List<ClaudeModel>? Data { get; set; }

    public bool HasMore { get; set; }

    public string? LastId { get; set; }
}

/// <summary>A model the key can use.</summary>
sealed class ClaudeModel
{
    public string? Id { get; set; }

    public string? DisplayName { get; set; }
}

/// <summary>The serializer for everything above, generated at build time so nothing is found by reflection.</summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(ClaudeRequest))]
[JsonSerializable(typeof(ClaudeResponse))]
[JsonSerializable(typeof(ClaudeEvent))]
[JsonSerializable(typeof(ClaudeErrorBody))]
[JsonSerializable(typeof(ClaudeModelPage))]
sealed partial class ClaudeJson : JsonSerializerContext;
