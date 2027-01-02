using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.AI;
using Notcho.Screen;

namespace Notcho.Services;

/// <summary>
/// Claude through its Messages API, as Microsoft.Extensions.AI's <see cref="IChatClient"/>: Notcho's own client, written
/// over <see cref="HttpClient"/> and the source-generated <see cref="ClaudeJson"/>, because Anthropic's SDK reads and
/// writes its JSON by reflection and so fails every request under NativeAOT.
/// </summary>
/// <remarks>
/// It does what the Assistant, its sessions (Shiny.AiConversation, with tool calls run by
/// <see cref="FunctionInvokingChatClient"/>) and Episode ask of a chat client, as Anthropic's SDK's adapter did:
/// instructions and system messages, text, images, PDFs and text documents, tool calls and their results, thinking
/// blocks carried through a tool loop, stop sequences, tool choice, usage and finish reasons, sent whole or streamed,
/// retried on the errors worth retrying. Left out, as nothing in Notcho asks for them: temperature and top-p (API
/// version 2026-10-21 refuses them, and the SDK's adapter never sent them either), reasoning options, a JSON response
/// format, prompt caching, citations and Anthropic's server tools (web search, code execution).
/// </remarks>
public sealed class ClaudeChatClient : IChatClient
{
    /// <summary>Claude's API.</summary>
    public static readonly Uri DefaultEndpoint = new("https://api.anthropic.com/");

    /// <summary>The API version every request names (<c>anthropic-version</c>), the one Anthropic's SDK sent when Notcho left it.</summary>
    public const string ApiVersion = "2026-10-21";

    /// <summary>A reply's longest when neither the client nor the call says, as the SDK's adapter had it.</summary>
    public const int DefaultMaxOutputTokens = 1024;

    /// <summary>Tries after the first, as Anthropic's SDKs make them.</summary>
    internal const int MaxRetries = 2;

    /// <summary>The longest a <c>retry-after</c> is waited for; a longer one (a spent budget) is a failure to show, not a wait.</summary>
    static readonly TimeSpan LongestRetryAfter = TimeSpan.FromSeconds(60);

    /// <summary>How long one try may take to answer (a whole reply, or a stream's start), as Anthropic's SDKs allow.</summary>
    static readonly TimeSpan RequestTimeout = TimeSpan.FromMinutes(10);

    /// <summary>Marks a reasoning content that came as a <c>redacted_thinking</c> block, so it goes back as one.</summary>
    internal const string RedactedKey = "claude.redacted_thinking";

    /// <summary>One connection pool for every client: each is cheap, made again whenever the key or model changes.</summary>
    static readonly HttpClient SharedHttp = new() { Timeout = Timeout.InfiniteTimeSpan };

    readonly string apiKey;
    readonly string? defaultModelId;
    readonly int defaultMaxOutputTokens;
    readonly HttpClient http;
    readonly Uri endpoint;
    ChatClientMetadata? metadata;

    /// <param name="apiKey">The key from Claude's console, sent as <c>x-api-key</c>.</param>
    /// <param name="defaultModelId">The model when a call's <see cref="ChatOptions.ModelId"/> doesn't name one.</param>
    /// <param name="defaultMaxOutputTokens">A reply's longest when a call's <see cref="ChatOptions.MaxOutputTokens"/> doesn't say.</param>
    /// <param name="httpClient">What sends the requests; the shared one when null. Tests give one over a fake handler.</param>
    /// <param name="endpoint">The API's address; <see cref="DefaultEndpoint"/> when null.</param>
    public ClaudeChatClient(string apiKey, string? defaultModelId = null, int? defaultMaxOutputTokens = null, HttpClient? httpClient = null, Uri? endpoint = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(apiKey);
        this.apiKey = apiKey.Trim();
        this.defaultModelId = String.IsNullOrWhiteSpace(defaultModelId) ? null : defaultModelId.Trim();
        this.defaultMaxOutputTokens = defaultMaxOutputTokens ?? DefaultMaxOutputTokens;
        this.http = httpClient ?? SharedHttp;
        var address = (endpoint ?? DefaultEndpoint).ToString();
        this.endpoint = new Uri(address.EndsWith('/') ? address : address + "/");
    }

    /// <summary>How a retry waits; tests replace it so they don't.</summary>
    internal Func<TimeSpan, CancellationToken, Task> Delay { get; init; } = Task.Delay;

    /// <summary>
    /// The ids of every model the key can use, newest first as the API lists them. Settings asks for them to fill its
    /// list, and to check a key before it's kept.
    /// </summary>
    public async Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default)
    {
        var ids = new List<string>();
        string? after = null;
        var more = true;
        while (more)
        {
            var query = "v1/models?limit=1000" + (after == null ? "" : "&after_id=" + Uri.EscapeDataString(after));
            using var response = await this.SendAsync(() => this.Request(HttpMethod.Get, query, null), stream: false, cancellationToken).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            var page = JsonSerializer.Deserialize(body, ClaudeJson.Default.ClaudeModelPage) ?? new ClaudeModelPage();
            ids.AddRange((page.Data ?? []).Select(m => m.Id).OfType<string>());
            // A page that says there's more but gives nowhere to go on from ends the list rather than looping.
            more = page.HasMore && !String.IsNullOrEmpty(page.LastId) && page.LastId != after;
            after = page.LastId;
        }
        return ids;
    }

    public async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messages);
        var request = this.CreateRequest(messages, options, stream: false);
        var body = JsonSerializer.SerializeToUtf8Bytes(request, ClaudeJson.Default.ClaudeRequest);
        using var response = await this.SendAsync(() => this.Request(HttpMethod.Post, "v1/messages", body), stream: false, cancellationToken).ConfigureAwait(false);
        var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        var reply = JsonSerializer.Deserialize(text, ClaudeJson.Default.ClaudeResponse)
            ?? throw new InvalidDataException("Claude's reply was empty.");
        return ToChatResponse(reply, request.Model);
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messages);
        var request = this.CreateRequest(messages, options, stream: true);
        var body = JsonSerializer.SerializeToUtf8Bytes(request, ClaudeJson.Default.ClaudeRequest);
        using var response = await this.SendAsync(() => this.Request(HttpMethod.Post, "v1/messages", body), stream: true, cancellationToken).ConfigureAwait(false);
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);

        var reading = new ClaudeStreamReader(request.Model);
        await foreach (var ev in ReadEventsAsync(stream, cancellationToken).ConfigureAwait(false))
        {
            var update = reading.Apply(ev);
            if (update != null)
                yield return update;
        }
        if (!reading.Ended)
            throw new IOException("Claude's reply stopped before it ended.");
        if (reading.Final() is { } usage)
            yield return usage;
    }

    public object? GetService(Type serviceType, object? serviceKey = null)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        if (serviceKey != null)
            return null;
        if (serviceType == typeof(ChatClientMetadata))
            return this.metadata ??= new ChatClientMetadata("anthropic", this.endpoint, this.defaultModelId);
        return serviceType.IsInstanceOfType(this) ? this : null;
    }

    public void Dispose()
    {
        // The HttpClient is shared, or the caller's.
    }

    // ---- The request ----------------------------------------------------------------------------------------------

    /// <summary>The Messages API request for a conversation and its options.</summary>
    internal ClaudeRequest CreateRequest(IEnumerable<ChatMessage> messages, ChatOptions? options, bool stream)
    {
        var request = new ClaudeRequest
        {
            Model = options?.ModelId is { Length: > 0 } model ? model
                : this.defaultModelId ?? throw new InvalidOperationException("No model: name one in ChatOptions.ModelId or give the client a default."),
            MaxTokens = options?.MaxOutputTokens ?? this.defaultMaxOutputTokens,
            Stream = stream ? true : null
        };

        // A toolset's calls go back as the toolset's only while it's declared: the API refuses a toolset's call it wasn't
        // given, so once it's gone (Drive switched off) they're sent as text.
        // A toolset may come wrapped (asked first by the person): it's found through the wrapper.
        var toolsets = (options?.Tools ?? []).Select(ToolsetOf).OfType<ClaudeToolset>().ToList();
        var joined = JoinSystemMessages(messages);
        var calls = new ToolsetCalls(toolsets.Select(t => t.Name).ToHashSet(StringComparer.Ordinal), joined);

        List<ClaudeBlock>? system = null;
        foreach (var message in joined)
        {
            if (message.Role == ChatRole.System)
            {
                var blocks = message.Contents.OfType<TextContent>().Where(t => !String.IsNullOrWhiteSpace(t.Text)).Select(t => TextBlock(t.Text)).ToList();
                // Instructions ahead of the conversation are its system prompt; later ones are system messages in it.
                if (blocks.Count > 0 && request.Messages.Count == 0)
                    (system ??= []).AddRange(blocks);
                else if (blocks.Count > 0)
                    request.Messages.Add(new ClaudeMessage { Role = "system", Content = blocks });
            }
            else
            {
                var blocks = Blocks(message, calls);
                if (blocks.Count > 0)
                    request.Messages.Add(new ClaudeMessage { Role = message.Role == ChatRole.Assistant ? "assistant" : "user", Content = blocks });
            }
        }
        // The API won't take a conversation with no messages: a zero-width space stands in, as the SDK's adapter sent.
        if (request.Messages.Count == 0)
            request.Messages.Add(new ClaudeMessage { Role = "user", Content = [TextBlock("​")] });

        if (!String.IsNullOrWhiteSpace(options?.Instructions))
            (system ??= []).Add(TextBlock(options.Instructions));
        request.System = system;

        if (options?.StopSequences is { Count: > 0 } stops)
            request.StopSequences = stops.ToList();

        var tools = (options?.Tools ?? []).OfType<AIFunctionDeclaration>().Where(t => ToolsetOf(t) == null).Select(Tool)
            .Concat(toolsets.Select(Toolset))
            .ToList();
        if (tools.Count > 0)
            request.Tools = tools;
        request.ToolChoice = ToolChoice(options);
        return request;
    }

    /// <summary>Runs of system messages joined into one, so each run is one system prompt or one system message.</summary>
    static List<ChatMessage> JoinSystemMessages(IEnumerable<ChatMessage> messages)
    {
        var joined = new List<ChatMessage>();
        foreach (var message in messages.Where(m => m != null))
        {
            if (message.Role == ChatRole.System && joined.Count > 0 && joined[^1].Role == ChatRole.System)
                joined[^1] = new ChatMessage(ChatRole.System, [.. joined[^1].Contents, .. message.Contents]);
            else
                joined.Add(message);
        }
        return joined;
    }

    /// <summary>
    /// The calls in a conversation that are a toolset's (by their function's name), and whether that toolset is declared
    /// in this request: a declared toolset's calls and results go as its own; an undeclared one's as text.
    /// </summary>
    sealed class ToolsetCalls(HashSet<string> declared, IEnumerable<ChatMessage> messages)
    {
        readonly Dictionary<string, (string Toolset, bool Declared)> byId = messages
            .SelectMany(m => m.Contents.OfType<FunctionCallContent>())
            .Where(c => ClaudeToolset.ToolsetOf(c.Name) != null)
            .GroupBy(c => c.CallId)
            .ToDictionary(g => g.Key, g => (ClaudeToolset.ToolsetOf(g.First().Name)!, declared.Contains(g.First().Name)));

        public (string Toolset, bool Declared)? Of(string callId) => this.byId.TryGetValue(callId, out var found) ? found : null;
    }

    /// <summary>A user's, a tool's or the assistant's message as content blocks; what Claude can't take is left out.</summary>
    static List<ClaudeBlock> Blocks(ChatMessage message, ToolsetCalls calls)
    {
        var assistant = message.Role == ChatRole.Assistant;
        // The API refuses an assistant message that ends in white space, so its last text is trimmed.
        var lastText = assistant
            ? message.Contents.OfType<TextContent>().LastOrDefault(t => !String.IsNullOrWhiteSpace(t.Text))
            : null;
        var blocks = new List<ClaudeBlock>();
        foreach (var content in message.Contents.Where(c => c != null))
        {
            var block = content switch
            {
                TextContent text when !String.IsNullOrWhiteSpace(text.Text) => TextBlock(ReferenceEquals(text, lastText) ? text.Text.TrimEnd() : text.Text),
                TextReasoningContent reasoning when assistant => ThinkingBlock(reasoning),
                FunctionCallContent call when calls.Of(call.CallId) is { } toolset => ToolsetCall(call, toolset.Toolset, toolset.Declared),
                FunctionCallContent call => new ClaudeBlock { Type = "tool_use", Id = call.CallId, Name = call.Name, Input = ArgumentsJson(call.Arguments) },
                FunctionResultContent result when calls.Of(result.CallId) is { } toolset => ToolsetResult(result, toolset.Toolset, toolset.Declared),
                FunctionResultContent result => ToolResult(result),
                // An image or document in an assistant message is refused by the API: only people send them.
                _ when assistant => null,
                _ => FileBlock(content)
            };
            if (block != null)
                blocks.Add(block);
        }
        return blocks;
    }

    static ClaudeBlock TextBlock(string text) => new() { Type = "text", Text = text };

    /// <summary>A thinking block back as it came, so the model can go on from it after a tool call; nothing when it has neither text nor signature.</summary>
    static ClaudeBlock? ThinkingBlock(TextReasoningContent reasoning)
    {
        if (reasoning.AdditionalProperties?.ContainsKey(RedactedKey) == true && !String.IsNullOrEmpty(reasoning.ProtectedData))
            return new ClaudeBlock { Type = "redacted_thinking", Data = reasoning.ProtectedData };
        if (String.IsNullOrEmpty(reasoning.Text) && String.IsNullOrEmpty(reasoning.ProtectedData))
            return null;
        return new ClaudeBlock { Type = "thinking", Thinking = reasoning.Text ?? "", Signature = reasoning.ProtectedData ?? "" };
    }

    /// <summary>An image, a PDF or a text document from a person (or a tool): its bytes, or where it is; null for what Claude can't read.</summary>
    static ClaudeBlock? FileBlock(AIContent content) => content switch
    {
        DataContent data when data.HasTopLevelMediaType("image") => new ClaudeBlock
        {
            Type = "image",
            Source = new ClaudeSource { Type = "base64", MediaType = data.MediaType, Data = data.Base64Data.ToString() }
        },
        DataContent data when IsPdf(data.MediaType) => new ClaudeBlock
        {
            Type = "document",
            Source = new ClaudeSource { Type = "base64", MediaType = "application/pdf", Data = data.Base64Data.ToString() }
        },
        DataContent data when data.HasTopLevelMediaType("text") => new ClaudeBlock
        {
            Type = "document",
            Source = new ClaudeSource { Type = "text", MediaType = "text/plain", Data = Encoding.UTF8.GetString(data.Data.Span) }
        },
        UriContent uri when uri.HasTopLevelMediaType("image") => new ClaudeBlock
        {
            Type = "image",
            Source = new ClaudeSource { Type = "url", Url = uri.Uri.AbsoluteUri }
        },
        UriContent uri when IsPdf(uri.MediaType) => new ClaudeBlock
        {
            Type = "document",
            Source = new ClaudeSource { Type = "url", Url = uri.Uri.AbsoluteUri }
        },
        HostedFileContent file when file.HasTopLevelMediaType("image") => new ClaudeBlock
        {
            Type = "image",
            Source = new ClaudeSource { Type = "file", FileId = file.FileId }
        },
        HostedFileContent file => new ClaudeBlock
        {
            Type = "document",
            Source = new ClaudeSource { Type = "file", FileId = file.FileId }
        },
        _ => null
    };

    static bool IsPdf(string? mediaType) => String.Equals(mediaType, "application/pdf", StringComparison.OrdinalIgnoreCase);

    /// <summary>A tool's result, answering its call: its text (or images and documents), marked as an error when the tool failed.</summary>
    static ClaudeBlock ToolResult(FunctionResultContent result)
    {
        var content = result.Result switch
        {
            null => [],
            string text => TextBlocks(text),
            JsonElement { ValueKind: JsonValueKind.String } json => TextBlocks(json.GetString()),
            JsonElement { ValueKind: JsonValueKind.Null or JsonValueKind.Undefined } => [],
            JsonElement json => TextBlocks(json.GetRawText()),
            AIContent single => ResultBlocks([single]),
            IEnumerable<AIContent> many => ResultBlocks(many),
            var other => TextBlocks(Serialize(other))
        };
        return new ClaudeBlock
        {
            Type = "tool_result",
            ToolUseId = result.CallId,
            // A text block can't be empty, so a tool that gave nothing back sends no content at all.
            Content = content.Count > 0 ? content : null,
            IsError = result.Exception != null ? true : null
        };
    }

    /// <summary>
    /// A toolset's call as the model made it: the member it called by its name, the toolset's name, and its input without
    /// what Notcho added (the member's name and the reply it came in). Once the toolset isn't declared, a line of text.
    /// </summary>
    static ClaudeBlock ToolsetCall(FunctionCallContent call, string toolset, bool declared)
    {
        var arguments = call.Arguments ?? new Dictionary<string, object?>();
        var member = arguments.TryGetValue(ComputerUseSteps.ActionArgument, out var action) ? action switch
        {
            JsonElement { ValueKind: JsonValueKind.String } json => json.GetString() ?? "",
            string text => text,
            _ => ""
        } : "";
        var input = arguments.Where(a => a.Key is not (ComputerUseSteps.ActionArgument or ComputerUseSteps.BatchArgument)).ToDictionary(a => a.Key, a => a.Value);
        if (!declared)
            return TextBlock($"[{toolset} {member} {ArgumentsJson(input).GetRawText()}]");
        return new ClaudeBlock { Type = "tool_use", Id = call.CallId, Name = member, ToolsetName = toolset, Input = ArgumentsJson(input) };
    }

    /// <summary>
    /// A toolset call's result, saying the toolset's name again as the API asks; an error where its text says one (the
    /// screen tools answer a failure in words, which is all a stored result keeps). Once undeclared, its text.
    /// </summary>
    static ClaudeBlock ToolsetResult(FunctionResultContent result, string toolset, bool declared)
    {
        var block = ToolResult(result);
        if (!declared)
            return TextBlock($"[{toolset} result] " + String.Join(" ", (block.Content ?? []).Select(b => b.Text ?? "(picture)")));
        block.ToolsetName = toolset;
        var first = block.Content?.FirstOrDefault(b => b.Type == "text")?.Text ?? "";
        if (first.StartsWith("Error:", StringComparison.Ordinal) || first.StartsWith(ComputerUseSteps.NotExecuted, StringComparison.Ordinal))
            block.IsError = true;
        // The API wants every result of a toolset to say something: an action that answered nothing is "OK".
        block.Content ??= [TextBlock("OK")];
        return block;
    }

    static List<ClaudeBlock> TextBlocks(string? text) => String.IsNullOrEmpty(text) ? [] : [TextBlock(text)];

    /// <summary>A tool's result given as contents: text as text, images and documents as themselves, anything else as its JSON.</summary>
    static List<ClaudeBlock> ResultBlocks(IEnumerable<AIContent> contents)
    {
        var blocks = new List<ClaudeBlock>();
        foreach (var content in contents.Where(c => c != null))
        {
            var block = content is TextContent text
                ? String.IsNullOrEmpty(text.Text) ? null : TextBlock(text.Text)
                : FileBlock(content) ?? TextBlock(Serialize(content));
            if (block != null)
                blocks.Add(block);
        }
        return blocks;
    }

    /// <summary>
    /// A value as JSON through Microsoft.Extensions.AI's own options, which know its content and primitive types without
    /// reflection; a type they don't know (which needs reflection, gone under NativeAOT) is sent as its text instead.
    /// </summary>
    static string Serialize(object value)
    {
        try
        {
            return JsonSerializer.Serialize(value, AIJsonUtilities.DefaultOptions.GetTypeInfo(value.GetType()));
        }
        catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException)
        {
            return value.ToString() ?? "";
        }
    }

    /// <summary>A call's arguments as the JSON object the API wants; an empty object when it had none.</summary>
    static JsonElement ArgumentsJson(IDictionary<string, object?>? arguments)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            foreach (var (name, value) in arguments ?? new Dictionary<string, object?>())
            {
                writer.WritePropertyName(name);
                WriteValue(writer, value);
            }
            writer.WriteEndObject();
        }
        return JsonElement.Parse(buffer.ToArray());
    }

    static void WriteValue(Utf8JsonWriter writer, object? value)
    {
        switch (value)
        {
            case null:
                writer.WriteNullValue();
                break;
            case JsonElement json:
                json.WriteTo(writer);
                break;
            case string text:
                writer.WriteStringValue(text);
                break;
            case bool flag:
                writer.WriteBooleanValue(flag);
                break;
            case int or long or short or byte or uint or ulong or ushort or sbyte:
                writer.WriteNumberValue(Convert.ToInt64(value, CultureInfo.InvariantCulture));
                break;
            case float or double or decimal:
                writer.WriteNumberValue(Convert.ToDouble(value, CultureInfo.InvariantCulture));
                break;
            default:
                var serialized = Serialize(value);
                if (LooksLikeJson(serialized))
                    writer.WriteRawValue(serialized);
                else
                    writer.WriteStringValue(serialized);
                break;
        }
    }

    /// <summary>Whether <see cref="Serialize"/> gave JSON rather than falling back to a value's text.</summary>
    static bool LooksLikeJson(string text)
    {
        try
        {
            using var _ = JsonDocument.Parse(text);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>A tool the model may call, with its arguments' schema as the function gives it.</summary>
    static ClaudeTool Tool(AIFunctionDeclaration function) => new()
    {
        Name = function.Name,
        Description = String.IsNullOrWhiteSpace(function.Description) ? null : function.Description,
        // The API wants an object's schema; a function without one takes no arguments.
        InputSchema = function.JsonSchema.ValueKind == JsonValueKind.Object ? function.JsonSchema : EmptySchema
    };

    static ClaudeToolset? ToolsetOf(AITool tool) => tool as ClaudeToolset ?? tool.GetService(typeof(ClaudeToolset)) as ClaudeToolset;

    /// <summary>One of Claude's own toolsets, by its type, with the members Notcho doesn't offer switched off.</summary>
    static ClaudeTool Toolset(ClaudeToolset toolset) => new()
    {
        Type = toolset.ToolsetType,
        Configs = toolset.Off.Count == 0 ? null : toolset.Off.ToDictionary(m => m, _ => new ClaudeToolConfig { Enabled = false })
    };

    static readonly JsonElement EmptySchema = JsonElement.Parse("""{"type":"object","properties":{}}""");

    /// <summary>The options' tool mode as the API's tool choice: auto, none, any tool, or the one named.</summary>
    static ClaudeToolChoice? ToolChoice(ChatOptions? options)
    {
        // As the SDK's adapter: parallel calls are turned off only when the options say so.
        var disableParallel = options?.AllowMultipleToolCalls is { } allow ? !allow : (bool?)null;
        return options?.ToolMode switch
        {
            AutoChatToolMode => new ClaudeToolChoice { Type = "auto", DisableParallelToolUse = disableParallel },
            NoneChatToolMode => new ClaudeToolChoice { Type = "none" },
            RequiredChatToolMode { RequiredFunctionName: { } name } => new ClaudeToolChoice { Type = "tool", Name = name, DisableParallelToolUse = disableParallel },
            RequiredChatToolMode => new ClaudeToolChoice { Type = "any", DisableParallelToolUse = disableParallel },
            _ => null
        };
    }

    // ---- The reply ------------------------------------------------------------------------------------------------

    /// <summary>A whole reply as a chat response: one assistant message, with its usage and why it stopped.</summary>
    internal static ChatResponse ToChatResponse(ClaudeResponse reply, string requestedModel)
    {
        var message = new ChatMessage(ChatRole.Assistant, (reply.Content ?? []).Select(b => ToContent(b, reply.Id)).ToList())
        {
            CreatedAt = DateTimeOffset.UtcNow,
            MessageId = reply.Id
        };
        return new ChatResponse(message)
        {
            CreatedAt = message.CreatedAt,
            FinishReason = FinishReason(reply.StopReason),
            ModelId = reply.Model ?? requestedModel,
            RawRepresentation = reply,
            ResponseId = reply.Id,
            Usage = reply.Usage is { } usage ? ToUsage(usage.InputTokens, usage.OutputTokens, usage.OutputTokensDetails?.ThinkingTokens, usage.CacheCreationInputTokens, usage.CacheReadInputTokens) : null
        };
    }

    /// <summary>A content block of a whole reply as Microsoft.Extensions.AI's content; one it doesn't know is kept as is.</summary>
    static AIContent ToContent(ClaudeReplyBlock block, string? replyId) => block.Type switch
    {
        "text" => new TextContent(block.Text ?? "") { RawRepresentation = block },
        "thinking" => new TextReasoningContent(block.Thinking ?? "") { ProtectedData = NullIfEmpty(block.Signature), RawRepresentation = block },
        "redacted_thinking" => Redacted(block),
        "tool_use" => ToolCall(block.Id ?? "", block.Name ?? "", block.Input is { } input ? input.GetRawText() : "", block, block.ToolsetName, replyId),
        _ => new AIContent { RawRepresentation = block }
    };

    static string? NullIfEmpty(string? text) => String.IsNullOrEmpty(text) ? null : text;

    /// <summary>A redacted thinking block: nothing to read, its sealed data kept to send back.</summary>
    internal static TextReasoningContent Redacted(ClaudeReplyBlock block) => new("")
    {
        ProtectedData = block.Data,
        RawRepresentation = block,
        AdditionalProperties = new() { [RedactedKey] = true }
    };

    /// <summary>
    /// A tool call from its arguments' JSON. Arguments that don't parse (a reply cut off mid-call) make a call whose
    /// <see cref="FunctionCallContent.Exception"/> says so, which the function invoker reports back to the model.
    /// </summary>
    /// <remarks>
    /// A toolset's call (<paramref name="toolset"/>, such as <c>computer</c>) is a call of the toolset's one function, with
    /// the member the model called in <see cref="ComputerUseSteps.ActionArgument"/> and the reply it came in
    /// (<paramref name="replyId"/>) in <see cref="ComputerUseSteps.BatchArgument"/>, so one failing can stop the rest of
    /// its batch. A toolset Notcho has no function for is left as the call the model made.
    /// </remarks>
    internal static FunctionCallContent ToolCall(string callId, string name, string argumentsJson, object? raw, string? toolset = null, string? replyId = null)
    {
        if (toolset != null && ClaudeToolset.Functions.TryGetValue(toolset, out var function))
        {
            var member = FunctionCallContent.CreateFromParsedArguments(argumentsJson, callId, function, json =>
            {
                var arguments = ParseArguments(json) ?? [];
                arguments[ComputerUseSteps.ActionArgument] = name;
                arguments[ComputerUseSteps.BatchArgument] = replyId ?? "";
                return arguments;
            });
            member.RawRepresentation = raw;
            return member;
        }
        var call = FunctionCallContent.CreateFromParsedArguments(argumentsJson, callId, name, ParseArguments);
        call.RawRepresentation = raw;
        return call;
    }

    /// <summary>Arguments' JSON as a dictionary of <see cref="JsonElement"/> values, which functions bind to without reflection.</summary>
    static Dictionary<string, object?>? ParseArguments(string json)
    {
        if (String.IsNullOrWhiteSpace(json))
            return null;
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
            throw new JsonException("A tool call's arguments must be a JSON object.");
        return document.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => (object?)p.Value.Clone());
    }

    /// <summary>Why a reply stopped, as Microsoft.Extensions.AI's finish reasons; one it has no name for is kept by its own.</summary>
    internal static ChatFinishReason? FinishReason(string? stopReason) => stopReason switch
    {
        null => null,
        "end_turn" or "stop_sequence" => ChatFinishReason.Stop,
        "max_tokens" or "model_context_window_exceeded" => ChatFinishReason.Length,
        "tool_use" => ChatFinishReason.ToolCalls,
        "refusal" => ChatFinishReason.ContentFilter,
        "" => ChatFinishReason.Stop,
        var other => new ChatFinishReason(other)
    };

    /// <summary>
    /// Usage as Microsoft.Extensions.AI counts it: input is every token read, fresh or from the cache or written to it,
    /// and the tokens written to the cache are an additional count, as the SDK's adapter reported them.
    /// </summary>
    internal static UsageDetails ToUsage(long? input, long? output, long? thinking, long? cacheCreation, long? cacheRead)
    {
        var usage = new UsageDetails
        {
            InputTokenCount = Sum(Sum(cacheRead, cacheCreation), input),
            CachedInputTokenCount = cacheRead,
            OutputTokenCount = output,
            ReasoningTokenCount = thinking
        };
        usage.TotalTokenCount = Sum(usage.InputTokenCount, usage.OutputTokenCount);
        if (cacheCreation is > 0)
            (usage.AdditionalCounts ??= [])["CacheCreationInputTokens"] = cacheCreation.Value;
        return usage;
    }

    static long? Sum(long? a, long? b) => a == null && b == null ? null : a.GetValueOrDefault() + b.GetValueOrDefault();

    // ---- The wire -------------------------------------------------------------------------------------------------

    HttpRequestMessage Request(HttpMethod method, string path, byte[]? body)
    {
        var request = new HttpRequestMessage(method, new Uri(this.endpoint, path));
        request.Headers.TryAddWithoutValidation("x-api-key", this.apiKey);
        request.Headers.TryAddWithoutValidation("anthropic-version", ApiVersion);
        if (body != null)
        {
            request.Content = new ByteArrayContent(body);
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        }
        return request;
    }

    /// <summary>
    /// Sends a request until it succeeds or there's no point trying again, as Anthropic's SDKs do: what the
    /// <c>x-should-retry</c> header says, else a lost connection, a timeout, 408, 409, 429 and every 5xx (529,
    /// overloaded, among them), up to <see cref="MaxRetries"/> more times, waiting as <c>retry-after</c> asks or backing
    /// off from half a second to eight. A reply sent whole is read within the try, so a connection that drops while it
    /// comes is tried again; a stream is handed over once it starts, and an error in it is not retried.
    /// </summary>
    async Task<HttpResponseMessage> SendAsync(Func<HttpRequestMessage> build, bool stream, CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            HttpResponseMessage? response = null;
            Exception? failure = null;
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                timeout.CancelAfter(RequestTimeout);
                try
                {
                    using var request = build();
                    response = await this.http.SendAsync(request, stream ? HttpCompletionOption.ResponseHeadersRead : HttpCompletionOption.ResponseContentRead, timeout.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (OperationCanceledException ex)
                {
                    failure = new TimeoutException($"Claude didn't answer within {RequestTimeout.TotalMinutes:0} minutes.", ex);
                }
                catch (Exception ex) when (ex is HttpRequestException or IOException)
                {
                    failure = ex;
                }
            }

            if (response is { IsSuccessStatusCode: true })
                return response;

            var retry = attempt < MaxRetries && (response == null || ShouldRetry(response));
            if (!retry && response == null)
                ExceptionDispatchInfo.Throw(failure!);
            if (!retry)
            {
                var error = await ErrorAsync(response!, cancellationToken).ConfigureAwait(false);
                response!.Dispose();
                throw error;
            }

            var wait = RetryDelay(attempt + 1, response);
            response?.Dispose();
            await this.Delay(wait, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Whether a failed reply is worth trying again: the server's <c>x-should-retry</c> when it says, else its status.</summary>
    internal static bool ShouldRetry(HttpResponseMessage response)
    {
        if (response.Headers.TryGetValues("x-should-retry", out var values) && Boolean.TryParse(values.FirstOrDefault(), out var allowed))
            return allowed;
        var status = (int)response.StatusCode;
        return status is 408 or 409 or 429 or >= 500;
    }

    /// <summary>
    /// How long to wait before a retry: the reply's <c>retry-after-ms</c> or <c>retry-after</c> (seconds or a date) when
    /// it's under a minute, else half a second doubling with each try, at most eight, less up to a quarter at random.
    /// </summary>
    internal static TimeSpan RetryDelay(int retry, HttpResponseMessage? response)
    {
        if (RetryAfter(response) is { } asked && asked > TimeSpan.Zero && asked <= LongestRetryAfter)
            return asked;
        var seconds = Math.Min(0.5 * Math.Pow(2, retry - 1), 8);
        return TimeSpan.FromSeconds(seconds * (1 - 0.25 * Random.Shared.NextDouble()));
    }

    static TimeSpan? RetryAfter(HttpResponseMessage? response)
    {
        if (response == null)
            return null;
        if (response.Headers.TryGetValues("retry-after-ms", out var ms)
            && Double.TryParse(ms.FirstOrDefault(), NumberStyles.Float, CultureInfo.InvariantCulture, out var milliseconds)
            && Double.IsFinite(milliseconds))
            return TimeSpan.FromMilliseconds(milliseconds);
        if (!response.Headers.TryGetValues("retry-after", out var after))
            return null;
        var value = after.FirstOrDefault();
        if (Double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) && Double.IsFinite(seconds))
            return TimeSpan.FromSeconds(seconds);
        if (DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var when))
            return when - DateTimeOffset.UtcNow;
        return null;
    }

    /// <summary>A failed reply as the exception the Assistant shows: the API's message, type and request id.</summary>
    static async Task<ClaudeApiException> ErrorAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var body = "";
        try
        {
            body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or HttpRequestException)
        {
            // The status still says what went wrong.
        }
        var parsed = ParseError(body);
        var requestId = response.Headers.TryGetValues("request-id", out var ids) ? ids.FirstOrDefault() : null;
        requestId ??= parsed?.RequestId;
        var error = parsed?.Error;
        var message = ClaudeApiException.Describe((int)response.StatusCode, error?.Message, body, error?.Details?.ErrorCode, requestId, response.RequestMessage?.RequestUri?.AbsolutePath, error?.Type);
        return new ClaudeApiException(message, response.StatusCode, error?.Type, error?.Details?.ErrorCode, requestId);
    }

    static ClaudeErrorBody? ParseError(string body)
    {
        if (String.IsNullOrWhiteSpace(body))
            return null;
        try
        {
            return JsonSerializer.Deserialize(body, ClaudeJson.Default.ClaudeErrorBody);
        }
        catch (JsonException)
        {
            // Not JSON (a proxy's page): the body itself is the message.
            return null;
        }
    }

    /// <summary>
    /// A stream's server-sent events, each one's <c>data</c> read as an event (its <c>type</c> says which); the
    /// <c>event:</c> lines only repeat it, and comments and ids are skipped.
    /// </summary>
    internal static async IAsyncEnumerable<ClaudeEvent> ReadEventsAsync(Stream stream, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var data = new StringBuilder();
        while (await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
        {
            if (line.Length == 0 && data.Length > 0)
            {
                yield return ParseEvent(data.ToString());
                data.Clear();
            }
            else if (line.StartsWith("data:", StringComparison.Ordinal))
            {
                var value = line.AsSpan(5);
                if (value.StartsWith(" "))
                    value = value[1..];
                if (data.Length > 0)
                    data.Append('\n');
                data.Append(value);
            }
        }
        if (data.Length > 0)
            yield return ParseEvent(data.ToString());
    }

    static ClaudeEvent ParseEvent(string data)
        => JsonSerializer.Deserialize(data, ClaudeJson.Default.ClaudeEvent) ?? new ClaudeEvent();
}
