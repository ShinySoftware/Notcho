using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.AI;
using Notcho.Services;

namespace Notcho.Core.Tests;

/// <summary>
/// Notcho's own Claude client against canned HTTP: the request it writes for each kind of content and option, the
/// replies it reads sent whole and streamed (tool calls split over many pieces, calls side by side, thinking with its
/// signature), the errors it shows, and the retries it makes, as Anthropic's SDK made them. Then a whole tool loop
/// through Microsoft.Extensions.AI's function invoker, which is how the Assistant's sessions use it.
/// </summary>
public sealed class ClaudeChatClientTests
{
    /// <summary>Answers each request with the next reply given, and keeps what was sent.</summary>
    sealed class FakeHandler : HttpMessageHandler
    {
        readonly Queue<Func<HttpRequestMessage, HttpResponseMessage>> replies = new();

        public List<(HttpRequestMessage Request, string Body)> Sent { get; } = [];

        public FakeHandler Reply(Func<HttpRequestMessage, HttpResponseMessage> reply)
        {
            this.replies.Enqueue(reply);
            return this;
        }

        public FakeHandler Json(string json, HttpStatusCode status = HttpStatusCode.OK, params (string Name, string Value)[] headers)
            => this.Reply(_ => Response(status, json, "application/json", headers));

        public FakeHandler Sse(params string[] events)
            => this.Reply(_ => Response(HttpStatusCode.OK, String.Join("", events.Select(e => $"event: {Type(e)}\ndata: {e}\n\n")), "text/event-stream", []));

        public FakeHandler Throw(Exception ex) => this.Reply(_ => throw ex);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var body = request.Content == null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            this.Sent.Add((request, body));
            var response = this.replies.Dequeue()(request);
            response.RequestMessage = request;
            return response;
        }

        static HttpResponseMessage Response(HttpStatusCode status, string body, string mediaType, (string Name, string Value)[] headers)
        {
            var response = new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, mediaType) };
            foreach (var (name, value) in headers)
                response.Headers.TryAddWithoutValidation(name, value);
            return response;
        }

        static string Type(string json) => JsonDocument.Parse(json).RootElement.GetProperty("type").GetString()!;
    }

    readonly FakeHandler handler = new();
    readonly List<TimeSpan> waits = [];

    ClaudeChatClient Client(string? model = "claude-opus-5-5", int? maxTokens = 16_000) => new("sk-test", model, maxTokens, new HttpClient(this.handler))
    {
        Delay = (wait, _) =>
        {
            this.waits.Add(wait);
            return Task.CompletedTask;
        }
    };

    JsonElement SentJson(int index = 0) => JsonDocument.Parse(this.handler.Sent[index].Body).RootElement;

    const string TextReply = """
        {"id":"msg_1","type":"message","role":"assistant","model":"claude-opus-5-5","content":[{"type":"text","text":"Hi there"}],
         "stop_reason":"end_turn","stop_sequence":null,"usage":{"input_tokens":10,"output_tokens":3}}
        """;

    // ---- The request ----

    [Fact]
    public async Task Request_HasTheKeyVersionAndModel()
    {
        this.handler.Json(TextReply);
        await this.Client().GetResponseAsync("Hello");

        var (request, _) = this.handler.Sent[0];
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("https://api.anthropic.com/v1/messages", request.RequestUri!.ToString());
        Assert.Equal("sk-test", request.Headers.GetValues("x-api-key").Single());
        Assert.Equal("2026-10-21", request.Headers.GetValues("anthropic-version").Single());
        Assert.Equal("application/json", request.Content!.Headers.ContentType!.MediaType);

        var json = this.SentJson();
        Assert.Equal("claude-opus-5-5", json.GetProperty("model").GetString());
        Assert.Equal(16_000, json.GetProperty("max_tokens").GetInt32());
        Assert.False(json.TryGetProperty("stream", out _));
        Assert.False(json.TryGetProperty("system", out _));
        Assert.False(json.TryGetProperty("tools", out _));
        Assert.False(json.TryGetProperty("temperature", out _));
        var message = Assert.Single(json.GetProperty("messages").EnumerateArray());
        Assert.Equal("user", message.GetProperty("role").GetString());
        var block = Assert.Single(message.GetProperty("content").EnumerateArray());
        Assert.Equal("text", block.GetProperty("type").GetString());
        Assert.Equal("Hello", block.GetProperty("text").GetString());
    }

    [Fact]
    public async Task Request_DefaultMaxTokensIsTheAdapters_AndOptionsOverrideIt()
    {
        this.handler.Json(TextReply).Json(TextReply);
        await this.Client(maxTokens: null).GetResponseAsync("Hi");
        await this.Client().GetResponseAsync("Hi", new ChatOptions { MaxOutputTokens = 4096, ModelId = "claude-haiku-5-5" });

        Assert.Equal(1024, this.SentJson(0).GetProperty("max_tokens").GetInt32());
        Assert.Equal(4096, this.SentJson(1).GetProperty("max_tokens").GetInt32());
        Assert.Equal("claude-haiku-5-5", this.SentJson(1).GetProperty("model").GetString());
    }

    [Fact]
    public async Task Request_WithoutAModel_Throws()
        => await Assert.ThrowsAsync<InvalidOperationException>(() => this.Client(model: null).GetResponseAsync("Hi"));

    [Fact]
    public async Task Request_LeadingSystemMessagesAndInstructions_AreTheSystemPrompt_LaterOnesAreSystemMessages()
    {
        this.handler.Json(TextReply);
        await this.Client().GetResponseAsync(
            [
                new ChatMessage(ChatRole.System, "You are the Assistant."),
                new ChatMessage(ChatRole.System, "Summary so far."),
                new ChatMessage(ChatRole.User, "Hi"),
                new ChatMessage(ChatRole.Assistant, "Hello"),
                new ChatMessage(ChatRole.System, "Be brief."),
                new ChatMessage(ChatRole.User, "More")
            ],
            new ChatOptions { Instructions = "Answer in French." });

        var json = this.SentJson();
        Assert.Equal(["You are the Assistant.", "Summary so far.", "Answer in French."], json.GetProperty("system").EnumerateArray().Select(b => b.GetProperty("text").GetString()));
        var roles = json.GetProperty("messages").EnumerateArray().Select(m => m.GetProperty("role").GetString()).ToList();
        Assert.Equal(["user", "assistant", "system", "user"], roles);
        Assert.Equal("Be brief.", json.GetProperty("messages")[2].GetProperty("content")[0].GetProperty("text").GetString());
    }

    [Fact]
    public async Task Request_NoMessages_SendsAStandIn()
    {
        this.handler.Json(TextReply);
        await this.Client().GetResponseAsync([new ChatMessage(ChatRole.System, "Only instructions.")]);

        var message = Assert.Single(this.SentJson().GetProperty("messages").EnumerateArray());
        Assert.Equal("​", message.GetProperty("content")[0].GetProperty("text").GetString());
    }

    [Fact]
    public async Task Request_ImagesPdfsAndTextDocuments()
    {
        var png = new byte[] { 0x89, 0x50, 0x4E, 0x47 };
        var pdf = Encoding.ASCII.GetBytes("%PDF-1.7");
        this.handler.Json(TextReply);
        await this.Client().GetResponseAsync([new ChatMessage(ChatRole.User,
        [
            new TextContent("What's in these?"),
            new DataContent(png, "image/png"),
            new DataContent(pdf, "application/pdf"),
            new DataContent(Encoding.UTF8.GetBytes("Notes: été"), "text/plain"),
            new UriContent(new Uri("https://example.com/cat.jpg"), "image/jpeg"),
            new UriContent(new Uri("https://example.com/paper.pdf"), "application/pdf"),
            new DataContent(new byte[] { 1, 2 }, "audio/wav")
        ])]);

        var blocks = this.SentJson().GetProperty("messages")[0].GetProperty("content").EnumerateArray().ToList();
        Assert.Equal(6, blocks.Count);

        Assert.Equal("image", blocks[1].GetProperty("type").GetString());
        Assert.Equal("base64", blocks[1].GetProperty("source").GetProperty("type").GetString());
        Assert.Equal("image/png", blocks[1].GetProperty("source").GetProperty("media_type").GetString());
        Assert.Equal(Convert.ToBase64String(png), blocks[1].GetProperty("source").GetProperty("data").GetString());

        Assert.Equal("document", blocks[2].GetProperty("type").GetString());
        Assert.Equal("application/pdf", blocks[2].GetProperty("source").GetProperty("media_type").GetString());
        Assert.Equal(Convert.ToBase64String(pdf), blocks[2].GetProperty("source").GetProperty("data").GetString());

        Assert.Equal("document", blocks[3].GetProperty("type").GetString());
        Assert.Equal("text", blocks[3].GetProperty("source").GetProperty("type").GetString());
        Assert.Equal("text/plain", blocks[3].GetProperty("source").GetProperty("media_type").GetString());
        Assert.Equal("Notes: été", blocks[3].GetProperty("source").GetProperty("data").GetString());

        Assert.Equal("url", blocks[4].GetProperty("source").GetProperty("type").GetString());
        Assert.Equal("https://example.com/cat.jpg", blocks[4].GetProperty("source").GetProperty("url").GetString());
        Assert.Equal("document", blocks[5].GetProperty("type").GetString());
        Assert.Equal("https://example.com/paper.pdf", blocks[5].GetProperty("source").GetProperty("url").GetString());
    }

    [Fact]
    public async Task Request_AssistantText_TrimsItsEnd_SkipsBlanks_AndDropsFiles()
    {
        this.handler.Json(TextReply);
        await this.Client().GetResponseAsync(
        [
            new ChatMessage(ChatRole.User, "Hi"),
            new ChatMessage(ChatRole.Assistant, [new TextContent("First  "), new TextContent("   "), new TextContent("Last \n"), new DataContent(new byte[] { 1 }, "image/png")]),
            new ChatMessage(ChatRole.User, [new TextContent("  "), new TextContent("Next")])
        ]);

        var messages = this.SentJson().GetProperty("messages");
        Assert.Equal(["First  ", "Last"], messages[1].GetProperty("content").EnumerateArray().Select(b => b.GetProperty("text").GetString()));
        Assert.Equal(["Next"], messages[2].GetProperty("content").EnumerateArray().Select(b => b.GetProperty("text").GetString()));
    }

    [Fact]
    public async Task Request_ToolCallsAndResults()
    {
        var failed = new FunctionResultContent("call_3", "Error: no such event") { Exception = new InvalidOperationException("boom") };
        this.handler.Json(TextReply);
        await this.Client().GetResponseAsync(
        [
            new ChatMessage(ChatRole.User, "What's on today?"),
            new ChatMessage(ChatRole.Assistant,
            [
                new TextContent("Let me look."),
                new FunctionCallContent("call_1", "calendar_today", new Dictionary<string, object?> { ["day"] = "2026-12-17", ["count"] = 3, ["all"] = true, ["tags"] = JsonElement.Parse("""["a","b"]""") }),
                new FunctionCallContent("call_2", "clock", null),
                new FunctionCallContent("call_3", "calendar_delete", new Dictionary<string, object?> { ["id"] = "x" }),
                new FunctionCallContent("call_4", "noop", new Dictionary<string, object?>())
            ]),
            new ChatMessage(ChatRole.Tool,
            [
                new FunctionResultContent("call_1", "Standup at 9"),
                new FunctionResultContent("call_2", JsonElement.Parse("""{"time":"09:00"}""")),
                failed,
                new FunctionResultContent("call_4", null)
            ])
        ]);

        var messages = this.SentJson().GetProperty("messages");
        var calls = messages[1].GetProperty("content").EnumerateArray().ToList();
        Assert.Equal("text", calls[0].GetProperty("type").GetString());
        Assert.Equal("tool_use", calls[1].GetProperty("type").GetString());
        Assert.Equal("call_1", calls[1].GetProperty("id").GetString());
        Assert.Equal("calendar_today", calls[1].GetProperty("name").GetString());
        Assert.Equal("""{"day":"2026-12-17","count":3,"all":true,"tags":["a","b"]}""", calls[1].GetProperty("input").GetRawText());
        Assert.Equal("{}", calls[2].GetProperty("input").GetRawText());

        Assert.Equal("user", messages[2].GetProperty("role").GetString());
        var results = messages[2].GetProperty("content").EnumerateArray().ToList();
        Assert.All(results, r => Assert.Equal("tool_result", r.GetProperty("type").GetString()));
        Assert.Equal("call_1", results[0].GetProperty("tool_use_id").GetString());
        Assert.Equal("Standup at 9", results[0].GetProperty("content")[0].GetProperty("text").GetString());
        Assert.False(results[0].TryGetProperty("is_error", out _));
        Assert.Equal("""{"time":"09:00"}""", results[1].GetProperty("content")[0].GetProperty("text").GetString());
        Assert.True(results[2].GetProperty("is_error").GetBoolean());
        Assert.Equal("Error: no such event", results[2].GetProperty("content")[0].GetProperty("text").GetString());
        Assert.False(results[3].TryGetProperty("content", out _));
    }

    [Fact]
    public async Task Request_ToolResultWithContents_SendsTextAndImages()
    {
        this.handler.Json(TextReply);
        await this.Client().GetResponseAsync(
        [
            new ChatMessage(ChatRole.User, "Look"),
            new ChatMessage(ChatRole.Assistant, [new FunctionCallContent("c", "screenshot")]),
            new ChatMessage(ChatRole.Tool, [new FunctionResultContent("c", new AIContent[] { new TextContent("Here"), new DataContent(new byte[] { 1, 2, 3 }, "image/jpeg") })])
        ]);

        var content = this.SentJson().GetProperty("messages")[2].GetProperty("content")[0].GetProperty("content");
        Assert.Equal("text", content[0].GetProperty("type").GetString());
        Assert.Equal("image", content[1].GetProperty("type").GetString());
        Assert.Equal("image/jpeg", content[1].GetProperty("source").GetProperty("media_type").GetString());
    }

    [Fact]
    public async Task Request_ThinkingGoesBackAsItCame()
    {
        var redacted = new TextReasoningContent("") { ProtectedData = "sealed", AdditionalProperties = new() { [ClaudeChatClient.RedactedKey] = true } };
        this.handler.Json(TextReply);
        await this.Client().GetResponseAsync(
        [
            new ChatMessage(ChatRole.User, "Hi"),
            new ChatMessage(ChatRole.Assistant, [new TextReasoningContent("Thinking it over") { ProtectedData = "sig1" }, new TextReasoningContent("") { ProtectedData = "sig2" }, redacted, new TextReasoningContent(""), new FunctionCallContent("c", "t")]),
            new ChatMessage(ChatRole.User, [new TextReasoningContent("not mine"), new TextContent("ok")])
        ]);

        var messages = this.SentJson().GetProperty("messages");
        var blocks = messages[1].GetProperty("content").EnumerateArray().ToList();
        Assert.Equal(["thinking", "thinking", "redacted_thinking", "tool_use"], blocks.Select(b => b.GetProperty("type").GetString()));
        Assert.Equal("Thinking it over", blocks[0].GetProperty("thinking").GetString());
        Assert.Equal("sig1", blocks[0].GetProperty("signature").GetString());
        Assert.Equal("", blocks[1].GetProperty("thinking").GetString());
        Assert.Equal("sig2", blocks[1].GetProperty("signature").GetString());
        Assert.Equal("sealed", blocks[2].GetProperty("data").GetString());
        Assert.Single(messages[2].GetProperty("content").EnumerateArray());
    }

    [Fact]
    public async Task Request_ToolsStopSequencesAndToolModes()
    {
        var weather = AIFunctionFactory.Create((string city) => $"Sunny in {city}", "get_weather", "The weather in a city.");
        var none = new FakeFunction("ping", "", default);
        for (var i = 0; i < 5; i++)
            this.handler.Json(TextReply);
        var client = this.Client();

        await client.GetResponseAsync("Hi", new ChatOptions { Tools = [weather, none], StopSequences = ["STOP"] });
        await client.GetResponseAsync("Hi", new ChatOptions { Tools = [weather], ToolMode = ChatToolMode.Auto, AllowMultipleToolCalls = false });
        await client.GetResponseAsync("Hi", new ChatOptions { Tools = [weather], ToolMode = ChatToolMode.None });
        await client.GetResponseAsync("Hi", new ChatOptions { Tools = [weather], ToolMode = ChatToolMode.RequireAny });
        await client.GetResponseAsync("Hi", new ChatOptions { Tools = [weather], ToolMode = ChatToolMode.RequireSpecific("get_weather") });

        var first = this.SentJson(0);
        Assert.Equal(["STOP"], first.GetProperty("stop_sequences").EnumerateArray().Select(s => s.GetString()));
        var tools = first.GetProperty("tools").EnumerateArray().ToList();
        Assert.Equal("get_weather", tools[0].GetProperty("name").GetString());
        Assert.Equal("The weather in a city.", tools[0].GetProperty("description").GetString());
        Assert.Equal("object", tools[0].GetProperty("input_schema").GetProperty("type").GetString());
        Assert.True(tools[0].GetProperty("input_schema").GetProperty("properties").TryGetProperty("city", out _));
        Assert.False(tools[1].TryGetProperty("description", out _));
        Assert.Equal("""{"type":"object","properties":{}}""", tools[1].GetProperty("input_schema").GetRawText());
        Assert.False(first.TryGetProperty("tool_choice", out _));

        Assert.Equal("""{"type":"auto","disable_parallel_tool_use":true}""", this.SentJson(1).GetProperty("tool_choice").GetRawText());
        Assert.Equal("""{"type":"none"}""", this.SentJson(2).GetProperty("tool_choice").GetRawText());
        Assert.Equal("""{"type":"any"}""", this.SentJson(3).GetProperty("tool_choice").GetRawText());
        Assert.Equal("""{"type":"tool","name":"get_weather"}""", this.SentJson(4).GetProperty("tool_choice").GetRawText());
    }

    /// <summary>A declared function with a schema of its own (or none).</summary>
    sealed class FakeFunction(string name, string description, JsonElement schema) : AIFunctionDeclaration
    {
        public override string Name => name;

        public override string Description => description;

        public override JsonElement JsonSchema => schema;
    }

    // ---- A reply sent whole ----

    [Fact]
    public async Task Response_TextThinkingToolCallsUsageAndIds()
    {
        this.handler.Json("""
            {"id":"msg_9","type":"message","role":"assistant","model":"claude-opus-5-5-x","content":[
              {"type":"thinking","thinking":"","signature":"sig"},
              {"type":"text","text":"Checking."},
              {"type":"tool_use","id":"toolu_1","name":"get_weather","input":{"city":"Paris","days":2}},
              {"type":"server_tool_use","id":"srv","name":"web_search","input":{"query":"x"}},
              {"type":"web_search_tool_result","tool_use_id":"srv","content":{"type":"web_search_tool_result_error","error_code":"unavailable"}}
            ],"stop_reason":"tool_use","stop_sequence":null,
            "usage":{"input_tokens":100,"output_tokens":20,"cache_creation_input_tokens":30,"cache_read_input_tokens":50,"output_tokens_details":{"thinking_tokens":7}}}
            """);
        var response = await this.Client().GetResponseAsync("Weather?");

        Assert.Equal("msg_9", response.ResponseId);
        Assert.Equal("msg_9", response.Messages[0].MessageId);
        Assert.Equal("claude-opus-5-5-x", response.ModelId);
        Assert.Equal(ChatFinishReason.ToolCalls, response.FinishReason);
        var contents = response.Messages[0].Contents;
        var thinking = Assert.IsType<TextReasoningContent>(contents[0]);
        Assert.Equal("sig", thinking.ProtectedData);
        Assert.Equal("Checking.", Assert.IsType<TextContent>(contents[1]).Text);
        var call = Assert.IsType<FunctionCallContent>(contents[2]);
        Assert.Equal("toolu_1", call.CallId);
        Assert.Equal("get_weather", call.Name);
        Assert.Equal("Paris", ((JsonElement)call.Arguments!["city"]!).GetString());
        Assert.Equal(2, ((JsonElement)call.Arguments!["days"]!).GetInt32());
        Assert.Equal(5, contents.Count);
        Assert.Equal("Checking.", response.Text);

        Assert.Equal(180, response.Usage!.InputTokenCount);
        Assert.Equal(50, response.Usage.CachedInputTokenCount);
        Assert.Equal(20, response.Usage.OutputTokenCount);
        Assert.Equal(7, response.Usage.ReasoningTokenCount);
        Assert.Equal(200, response.Usage.TotalTokenCount);
        Assert.Equal(30, response.Usage.AdditionalCounts!["CacheCreationInputTokens"]);
    }

    [Theory]
    [InlineData("end_turn", "stop")]
    [InlineData("stop_sequence", "stop")]
    [InlineData("max_tokens", "length")]
    [InlineData("model_context_window_exceeded", "length")]
    [InlineData("tool_use", "tool_calls")]
    [InlineData("refusal", "content_filter")]
    [InlineData("pause_turn", "pause_turn")]
    public void FinishReasons(string stopReason, string expected)
        => Assert.Equal(expected, ClaudeChatClient.FinishReason(stopReason)!.Value.Value);

    // ---- A streamed reply ----

    static string Start(string id = "msg_s") => $$$$"""{"type":"message_start","message":{"id":"{{{{id}}}}","type":"message","role":"assistant","content":[],"model":"claude-opus-5-5","stop_reason":null,"stop_sequence":null,"usage":{"input_tokens":25,"output_tokens":1,"cache_read_input_tokens":5}}}""";

    static string TextStart(int index) => $$$"""{"type":"content_block_start","index":{{{index}}},"content_block":{"type":"text","text":""}}""";

    static string Text(int index, string text) => $$$"""{"type":"content_block_delta","index":{{{index}}},"delta":{"type":"text_delta","text":{{{JsonSerializer.Serialize(text)}}}}}""";

    static string Stop(int index) => $$$"""{"type":"content_block_stop","index":{{{index}}}}""";

    static string ToolStart(int index, string id, string name) => $$$$"""{"type":"content_block_start","index":{{{{index}}}},"content_block":{"type":"tool_use","id":"{{{{id}}}}","name":"{{{{name}}}}","input":{}}}""";

    static string Json(int index, string partial) => $$$"""{"type":"content_block_delta","index":{{{index}}},"delta":{"type":"input_json_delta","partial_json":{{{JsonSerializer.Serialize(partial)}}}}}""";

    static string Delta(string stopReason, int output) => $$$"""{"type":"message_delta","delta":{"stop_reason":"{{{stopReason}}}","stop_sequence":null},"usage":{"output_tokens":{{{output}}}}}""";

    const string Ping = """{"type": "ping"}""";
    const string MessageStop = """{"type":"message_stop"}""";

    [Fact]
    public async Task Stream_Text()
    {
        this.handler.Sse(Start(), TextStart(0), Ping, Text(0, "Hello"), Text(0, " world"), Stop(0), Delta("end_turn", 15), MessageStop);
        var updates = await this.Client().GetStreamingResponseAsync("Hi").ToListAsync();

        Assert.True(this.SentJson().GetProperty("stream").GetBoolean());
        Assert.Equal(["", "Hello", " world"], updates.SelectMany(u => u.Contents).OfType<TextContent>().Select(t => t.Text));
        Assert.All(updates, u => Assert.Equal("msg_s", u.ResponseId));

        var response = updates.ToChatResponse();
        Assert.Equal("Hello world", response.Text);
        Assert.Equal(ChatFinishReason.Stop, response.FinishReason);
        Assert.Equal(30, response.Usage!.InputTokenCount);
        Assert.Equal(5, response.Usage.CachedInputTokenCount);
        Assert.Equal(15, response.Usage.OutputTokenCount);
        Assert.Equal("claude-opus-5-5", response.ModelId);
    }

    [Fact]
    public async Task Stream_TwoTextBlocks_StayApart()
    {
        this.handler.Sse(Start(), TextStart(0), Text(0, "One."), Stop(0), TextStart(1), Text(1, "Two."), Stop(1), Delta("end_turn", 4), MessageStop);
        var response = (await this.Client().GetStreamingResponseAsync("Hi").ToListAsync()).ToChatResponse();

        Assert.Equal(["One.", "Two."], response.Messages[0].Contents.OfType<TextContent>().Select(t => t.Text));
    }

    [Fact]
    public async Task Stream_ToolCallSplitOverPieces_AndCallsSideBySide()
    {
        this.handler.Sse(
            Start(), TextStart(0), Text(0, "Checking both."), Stop(0),
            ToolStart(1, "toolu_a", "get_weather"), Json(1, ""), Json(1, "{\"ci"), Json(1, "ty\": \"San"), Json(1, " Francisco\""), Json(1, ", \"days\": 3}"),
            ToolStart(2, "toolu_b", "get_time"),
            Json(2, "{\"zone\":"), Stop(1), Json(2, " \"Europe/Paris\"}"), Stop(2),
            ToolStart(3, "toolu_c", "clock"), Stop(3),
            Delta("tool_use", 80), MessageStop);
        var response = (await this.Client().GetStreamingResponseAsync("Weather and time?").ToListAsync()).ToChatResponse();

        Assert.Equal(ChatFinishReason.ToolCalls, response.FinishReason);
        var calls = response.Messages[0].Contents.OfType<FunctionCallContent>().ToList();
        Assert.Equal(["toolu_a", "toolu_b", "toolu_c"], calls.Select(c => c.CallId));
        Assert.Equal("San Francisco", ((JsonElement)calls[0].Arguments!["city"]!).GetString());
        Assert.Equal(3, ((JsonElement)calls[0].Arguments!["days"]!).GetInt32());
        Assert.Equal("Europe/Paris", ((JsonElement)calls[1].Arguments!["zone"]!).GetString());
        Assert.Null(calls[2].Arguments);
        Assert.All(calls, c => Assert.Null(c.Exception));
    }

    [Fact]
    public async Task Stream_ToolCallCutOff_CarriesTheParseError()
    {
        this.handler.Sse(Start(), ToolStart(0, "toolu_x", "write"), Json(0, "{\"text\": \"unfinish"), Stop(0), Delta("max_tokens", 9), MessageStop);
        var response = (await this.Client().GetStreamingResponseAsync("Write").ToListAsync()).ToChatResponse();

        var call = Assert.Single(response.Messages[0].Contents.OfType<FunctionCallContent>());
        Assert.NotNull(call.Exception);
        Assert.Equal(ChatFinishReason.Length, response.FinishReason);
    }

    [Fact]
    public async Task Stream_ThinkingWithItsSignature_IsOneReasoningContent_AndGoesBack()
    {
        this.handler.Sse(
            Start(),
            """{"type":"content_block_start","index":0,"content_block":{"type":"thinking","thinking":"","signature":""}}""",
            """{"type":"content_block_delta","index":0,"delta":{"type":"thinking_delta","thinking":"First, "}}""",
            """{"type":"content_block_delta","index":0,"delta":{"type":"thinking_delta","thinking":"then."}}""",
            """{"type":"content_block_delta","index":0,"delta":{"type":"signature_delta","signature":"EqQB=="}}""",
            Stop(0),
            """{"type":"content_block_start","index":1,"content_block":{"type":"redacted_thinking","data":"sealed=="}}""",
            Stop(1),
            TextStart(2), Text(2, "Answer"), Stop(2),
            Delta("end_turn", 30), MessageStop);
        this.handler.Json(TextReply);
        var client = this.Client();
        var response = (await client.GetStreamingResponseAsync("Think").ToListAsync()).ToChatResponse();

        var reasoning = response.Messages[0].Contents.OfType<TextReasoningContent>().ToList();
        Assert.Equal(2, reasoning.Count);
        Assert.Equal("First, then.", reasoning[0].Text);
        Assert.Equal("EqQB==", reasoning[0].ProtectedData);
        Assert.Equal("sealed==", reasoning[1].ProtectedData);

        await client.GetResponseAsync([new ChatMessage(ChatRole.User, "Think"), .. response.Messages, new ChatMessage(ChatRole.User, "And?")]);
        var blocks = this.SentJson(1).GetProperty("messages")[1].GetProperty("content").EnumerateArray().ToList();
        Assert.Equal(["thinking", "redacted_thinking", "text"], blocks.Select(b => b.GetProperty("type").GetString()));
        Assert.Equal("First, then.", blocks[0].GetProperty("thinking").GetString());
        Assert.Equal("EqQB==", blocks[0].GetProperty("signature").GetString());
        Assert.Equal("sealed==", blocks[1].GetProperty("data").GetString());
    }

    [Fact]
    public async Task Stream_ErrorEvent_Throws()
    {
        this.handler.Sse(Start(), TextStart(0), Text(0, "Hel"), """{"type": "error", "error": {"type": "overloaded_error", "message": "Overloaded"}}""");
        var updates = new List<ChatResponseUpdate>();
        var error = await Assert.ThrowsAsync<ClaudeApiException>(async () =>
        {
            await foreach (var update in this.Client().GetStreamingResponseAsync("Hi"))
                updates.Add(update);
        });

        Assert.Equal("overloaded_error", error.ErrorType);
        Assert.Equal((HttpStatusCode)529, error.StatusCode);
        Assert.Equal("Overloaded (type: overloaded_error)", error.Message);
        Assert.Contains(updates.SelectMany(u => u.Contents).OfType<TextContent>(), t => t.Text == "Hel");
        Assert.Single(this.handler.Sent);
    }

    [Fact]
    public async Task Stream_CutOff_Throws()
    {
        this.handler.Sse(Start(), TextStart(0), Text(0, "Hel"));
        await Assert.ThrowsAsync<IOException>(async () => await this.Client().GetStreamingResponseAsync("Hi").ToListAsync());
    }

    [Fact]
    public async Task Stream_UnknownEventsAndDataOverLines_AreRead()
    {
        this.handler.Reply(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(
                ": a comment\n" +
                $"event: message_start\ndata: {Start()}\n\n" +
                "event: something_new\ndata: {\"type\":\"something_new\",\"x\":1}\n\n" +
                $"data: {TextStart(0)}\n\n" +
                "event: content_block_delta\ndata: {\"type\":\"content_block_delta\",\n" +
                "data: \"index\":0,\"delta\":{\"type\":\"text_delta\",\"text\":\"Hi\"}}\n\n" +
                $"data:{Stop(0)}\n\n" +
                $"data: {Delta("end_turn", 2)}\n\n" +
                $"data: {MessageStop}",
                Encoding.UTF8, "text/event-stream")
        });
        var response = (await this.Client().GetStreamingResponseAsync("Hi").ToListAsync()).ToChatResponse();

        Assert.Equal("Hi", response.Text);
    }

    // ---- Errors and retries ----

    [Fact]
    public async Task BadKey_IsNotRetried_AndSaysWhatTheApiSaid()
    {
        this.handler.Json("""{"type":"error","error":{"type":"authentication_error","message":"invalid x-api-key"},"request_id":"req_body"}""",
            HttpStatusCode.Unauthorized, ("request-id", "req_1"));
        var error = await Assert.ThrowsAsync<ClaudeApiException>(() => this.Client().GetResponseAsync("Hi"));

        Assert.Equal("401 invalid x-api-key (request_id: req_1, path: /v1/messages, type: authentication_error)", error.Message);
        Assert.Equal(HttpStatusCode.Unauthorized, error.StatusCode);
        Assert.Equal("authentication_error", error.ErrorType);
        Assert.Equal("req_1", error.RequestId);
        Assert.Single(this.handler.Sent);
        Assert.Empty(this.waits);
    }

    [Fact]
    public async Task ErrorCode_AndABodyThatIsntJson()
    {
        this.handler
            .Json("""{"type":"error","error":{"type":"rate_limit_error","message":"You have reached your API usage limits","details":{"error_code":"enforced_spend_limit_reached"}},"request_id":"req_2"}""",
                HttpStatusCode.TooManyRequests, ("x-should-retry", "false"))
            .Reply(_ => new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = new StringContent("<html>Bad gateway</html>") });
        var limit = await Assert.ThrowsAsync<ClaudeApiException>(() => this.Client().GetResponseAsync("Hi"));
        var html = await Assert.ThrowsAsync<ClaudeApiException>(() => this.Client().GetResponseAsync("Hi"));

        Assert.Equal("429 You have reached your API usage limits (error_code: enforced_spend_limit_reached, request_id: req_2, path: /v1/messages, type: rate_limit_error)", limit.Message);
        Assert.Equal("enforced_spend_limit_reached", limit.ErrorCode);
        Assert.Equal("400 <html>Bad gateway</html> (path: /v1/messages)", html.Message);
    }

    [Fact]
    public async Task Overloaded_IsRetried_ThenAnswers()
    {
        const string overloaded = """{"type":"error","error":{"type":"overloaded_error","message":"Overloaded"}}""";
        this.handler.Json(overloaded, (HttpStatusCode)529).Json(overloaded, (HttpStatusCode)529).Json(TextReply);
        var response = await this.Client().GetResponseAsync("Hi");

        Assert.Equal("Hi there", response.Text);
        Assert.Equal(3, this.handler.Sent.Count);
        Assert.Equal(2, this.waits.Count);
        Assert.InRange(this.waits[0].TotalSeconds, 0.375, 0.5);
        Assert.InRange(this.waits[1].TotalSeconds, 0.75, 1.0);
        Assert.Equal(this.handler.Sent[0].Body, this.handler.Sent[2].Body);
    }

    [Fact]
    public async Task RetriesRunOut_TheLastErrorIsThrown()
    {
        for (var i = 0; i < 3; i++)
            this.handler.Json("""{"type":"error","error":{"type":"api_error","message":"Internal server error"}}""", HttpStatusCode.InternalServerError);
        var error = await Assert.ThrowsAsync<ClaudeApiException>(() => this.Client().GetResponseAsync("Hi"));

        Assert.Equal(HttpStatusCode.InternalServerError, error.StatusCode);
        Assert.Equal(3, this.handler.Sent.Count);
    }

    [Fact]
    public async Task RetryAfter_IsWaitedFor_UnlessItsLong()
    {
        this.handler
            .Json("{}", HttpStatusCode.TooManyRequests, ("retry-after", "2"))
            .Json("{}", HttpStatusCode.TooManyRequests, ("retry-after-ms", "1500"))
            .Json(TextReply)
            .Json("{}", HttpStatusCode.TooManyRequests, ("retry-after", "3600"))
            .Json(TextReply);
        await this.Client().GetResponseAsync("Hi");
        await this.Client().GetResponseAsync("Hi");

        Assert.Equal(TimeSpan.FromSeconds(2), this.waits[0]);
        Assert.Equal(TimeSpan.FromMilliseconds(1500), this.waits[1]);
        Assert.InRange(this.waits[2].TotalSeconds, 0.375, 0.5);
    }

    [Fact]
    public async Task ShouldRetryHeader_Wins()
    {
        this.handler
            .Json("{}", HttpStatusCode.InternalServerError, ("x-should-retry", "false"))
            .Json("{}", HttpStatusCode.BadRequest, ("x-should-retry", "true"))
            .Json(TextReply);
        await Assert.ThrowsAsync<ClaudeApiException>(() => this.Client().GetResponseAsync("Hi"));
        await this.Client().GetResponseAsync("Hi");

        Assert.Equal(3, this.handler.Sent.Count);
    }

    [Theory]
    [InlineData(400, false)]
    [InlineData(403, false)]
    [InlineData(404, false)]
    [InlineData(408, true)]
    [InlineData(409, true)]
    [InlineData(413, false)]
    [InlineData(429, true)]
    [InlineData(500, true)]
    [InlineData(504, true)]
    [InlineData(529, true)]
    public void RetriedStatuses(int status, bool retried)
        => Assert.Equal(retried, ClaudeChatClient.ShouldRetry(new HttpResponseMessage((HttpStatusCode)status)));

    [Fact]
    public async Task LostConnection_IsRetried()
    {
        this.handler.Throw(new HttpRequestException("Connection reset")).Json(TextReply);
        var response = await this.Client().GetResponseAsync("Hi");

        Assert.Equal("Hi there", response.Text);
        Assert.Equal(2, this.handler.Sent.Count);
    }

    [Fact]
    public async Task Stream_OverloadedBeforeItStarts_IsRetried()
    {
        this.handler.Json("""{"type":"error","error":{"type":"overloaded_error","message":"Overloaded"}}""", (HttpStatusCode)529)
            .Sse(Start(), TextStart(0), Text(0, "Ok"), Stop(0), Delta("end_turn", 1), MessageStop);
        var response = (await this.Client().GetStreamingResponseAsync("Hi").ToListAsync()).ToChatResponse();

        Assert.Equal("Ok", response.Text);
        Assert.Equal(2, this.handler.Sent.Count);
    }

    [Fact]
    public async Task Cancelled_IsNotRetried()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        this.handler.Json(TextReply);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => this.Client().GetResponseAsync("Hi", cancellationToken: cts.Token));

        Assert.Empty(this.waits);
    }

    // ---- Models ----

    [Fact]
    public async Task Models_AreListedPageByPage()
    {
        this.handler
            .Json("""{"data":[{"type":"model","id":"claude-opus-5-5","display_name":"Claude Opus 5.5"},{"type":"model","id":"claude-sonnet-5-5"}],"has_more":true,"first_id":"claude-opus-5-5","last_id":"claude-sonnet-5-5"}""")
            .Json("""{"data":[{"type":"model","id":"claude-haiku-5-5"}],"has_more":false,"first_id":"claude-haiku-5-5","last_id":"claude-haiku-5-5"}""");
        var ids = await new ClaudeChatClient("sk-test", httpClient: new HttpClient(this.handler)).ListModelsAsync();

        Assert.Equal(["claude-opus-5-5", "claude-sonnet-5-5", "claude-haiku-5-5"], ids);
        Assert.Equal(HttpMethod.Get, this.handler.Sent[0].Request.Method);
        Assert.Equal("https://api.anthropic.com/v1/models?limit=1000", this.handler.Sent[0].Request.RequestUri!.ToString());
        Assert.Equal("https://api.anthropic.com/v1/models?limit=1000&after_id=claude-sonnet-5-5", this.handler.Sent[1].Request.RequestUri!.ToString());
        Assert.Equal("2026-10-21", this.handler.Sent[1].Request.Headers.GetValues("anthropic-version").Single());
    }

    [Fact]
    public void Metadata_NamesTheProviderAndModel()
    {
        var metadata = this.Client().GetService<ChatClientMetadata>()!;
        Assert.Equal("anthropic", metadata.ProviderName);
        Assert.Equal("claude-opus-5-5", metadata.DefaultModelId);
        Assert.Equal(new Uri("https://api.anthropic.com/"), metadata.ProviderUri);
    }

    // ---- As the Assistant uses it ----

    [Fact]
    public async Task ToolLoop_ThroughTheFunctionInvoker_SendsTheCallItsThinkingAndTheResult()
    {
        var asked = new List<string>();
        var weather = AIFunctionFactory.Create((string city) =>
        {
            asked.Add(city);
            return $"Sunny in {city}";
        }, "get_weather", "The weather in a city.");
        this.handler
            .Sse(
                Start("msg_1"),
                """{"type":"content_block_start","index":0,"content_block":{"type":"thinking","thinking":"","signature":""}}""",
                """{"type":"content_block_delta","index":0,"delta":{"type":"signature_delta","signature":"sig=="}}""",
                Stop(0),
                ToolStart(1, "toolu_1", "get_weather"), Json(1, "{\"city\":"), Json(1, "\"Paris\"}"), Stop(1),
                Delta("tool_use", 40), MessageStop)
            .Sse(Start("msg_2"), TextStart(0), Text(0, "It's sunny in Paris."), Stop(0), Delta("end_turn", 8), MessageStop);
        using var client = this.Client().AsBuilder().UseFunctionInvocation().Build();

        var response = (await client.GetStreamingResponseAsync([new ChatMessage(ChatRole.System, "Be brief."), new ChatMessage(ChatRole.User, "Weather in Paris?")], new ChatOptions { Tools = [weather] }).ToListAsync()).ToChatResponse();

        Assert.Equal(["Paris"], asked);
        Assert.EndsWith("It's sunny in Paris.", response.Text);
        var second = this.SentJson(1);
        Assert.Equal("Be brief.", second.GetProperty("system")[0].GetProperty("text").GetString());
        var messages = second.GetProperty("messages");
        Assert.Equal(["user", "assistant", "user"], messages.EnumerateArray().Select(m => m.GetProperty("role").GetString()));
        var assistant = messages[1].GetProperty("content").EnumerateArray().ToList();
        Assert.Equal(["thinking", "tool_use"], assistant.Select(b => b.GetProperty("type").GetString()));
        Assert.Equal("sig==", assistant[0].GetProperty("signature").GetString());
        Assert.Equal("""{"city":"Paris"}""", assistant[1].GetProperty("input").GetRawText());
        var result = messages[2].GetProperty("content")[0];
        Assert.Equal("tool_result", result.GetProperty("type").GetString());
        Assert.Equal("toolu_1", result.GetProperty("tool_use_id").GetString());
        Assert.Equal("Sunny in Paris", result.GetProperty("content")[0].GetProperty("text").GetString());
    }

    // ---- Computer use ----

    /// <summary>The computer use toolset as the Screen offers it: each call written down, a failure in words.</summary>
    sealed class FakeComputer : ClaudeToolset
    {
        public List<string> Actions { get; } = [];
        public override string Name => Notcho.Screen.ComputerUseSteps.ToolName;
        public override string Description => "Computer use.";
        public override JsonElement JsonSchema => JsonDocument.Parse("""{"type":"object","properties":{}}""").RootElement;
        public override string ToolsetType => "computer_toolset_20260801";
        public override string ToolsetName => "computer";
        public override IReadOnlyList<string> Off => Notcho.Screen.ComputerUseSteps.Off;

        protected override ValueTask<object?> InvokeCoreAsync(AIFunctionArguments arguments, CancellationToken cancellationToken)
        {
            var action = arguments[Notcho.Screen.ComputerUseSteps.ActionArgument] switch
            {
                string name => name,
                JsonElement json => json.GetString()!,
                _ => ""
            };
            var batch = arguments[Notcho.Screen.ComputerUseSteps.BatchArgument]?.ToString();
            this.Actions.Add($"{action} {batch} {String.Join(",", arguments.Keys.Order())}");
            return ValueTask.FromResult<object?>(action == "type" ? "Error: that's a password field." : "OK");
        }
    }

    const string ComputerReply = """
        {"id":"msg_c","type":"message","role":"assistant","model":"claude-opus-5-5","content":[
          {"type":"tool_use","id":"toolu_a","name":"left_click","toolset_name":"computer","input":{"coordinate":[500,400]}},
          {"type":"tool_use","id":"toolu_b","name":"type","toolset_name":"computer","input":{"text":"hi"}}],
         "stop_reason":"tool_use","usage":{"input_tokens":10,"output_tokens":30}}
        """;

    [Fact]
    public async Task ComputerUse_IsDeclaredAsTheToolset_AndItsCallsGoBackAsItsOwn()
    {
        var computer = new FakeComputer();
        var weather = AIFunctionFactory.Create((string city) => $"Sunny in {city}", "get_weather", "The weather in a city.");
        this.handler.Json(ComputerReply).Json(TextReply);
        using var client = this.Client().AsBuilder().UseFunctionInvocation().Build();

        await client.GetResponseAsync("Make it bold", new ChatOptions { Tools = [weather, computer] });

        // Each member arrives as the toolset's one function, with the member and its reply named.
        Assert.Equal(["left_click msg_c action,batch,coordinate", "type msg_c action,batch,text"], computer.Actions);
        var first = this.SentJson(0);
        Assert.False(first.TryGetProperty("anthropic-beta", out _));
        var tools = first.GetProperty("tools").EnumerateArray().ToList();
        Assert.Equal("get_weather", tools[0].GetProperty("name").GetString());
        Assert.Equal("""{"type":"computer_toolset_20260801","configs":{"zoom":{"enabled":false},"left_mouse_down":{"enabled":false},"left_mouse_up":{"enabled":false}}}""",
            tools[1].GetRawText());
        Assert.DoesNotContain(this.handler.Sent[0].Request.Headers, h => h.Key == "anthropic-beta");

        var messages = this.SentJson(1).GetProperty("messages");
        var calls = messages[1].GetProperty("content").EnumerateArray().ToList();
        Assert.Equal(["left_click", "type"], calls.Select(c => c.GetProperty("name").GetString()));
        Assert.All(calls, c => Assert.Equal("computer", c.GetProperty("toolset_name").GetString()));
        Assert.Equal("""{"coordinate":[500,400]}""", calls[0].GetProperty("input").GetRawText());
        var results = messages[2].GetProperty("content").EnumerateArray().ToList();
        Assert.All(results, r => Assert.Equal("computer", r.GetProperty("toolset_name").GetString()));
        Assert.Equal("OK", results[0].GetProperty("content")[0].GetProperty("text").GetString());
        Assert.False(results[0].TryGetProperty("is_error", out _));
        Assert.True(results[1].GetProperty("is_error").GetBoolean());
    }

    [Fact]
    public async Task ComputerUse_StreamedCalls_AreTheToolsetsToo()
    {
        var computer = new FakeComputer();
        this.handler
            .Sse(
                Start("msg_s1"),
                """{"type":"content_block_start","index":0,"content_block":{"type":"tool_use","id":"toolu_s","name":"scroll","toolset_name":"computer","input":{}}}""",
                Json(0, "{\"coordinate\":[5,6],\"scroll_direction\":\"down\","), Json(0, "\"scroll_amount\":3}"), Stop(0),
                Delta("tool_use", 20), MessageStop)
            .Sse(Start("msg_s2"), TextStart(0), Text(0, "Scrolled."), Stop(0), Delta("end_turn", 4), MessageStop);
        using var client = this.Client().AsBuilder().UseFunctionInvocation().Build();

        await client.GetStreamingResponseAsync("Scroll", new ChatOptions { Tools = [computer] }).ToListAsync();

        Assert.Equal(["scroll msg_s1 action,batch,coordinate,scroll_amount,scroll_direction"], computer.Actions);
        var call = this.SentJson(1).GetProperty("messages")[1].GetProperty("content")[0];
        Assert.Equal("scroll", call.GetProperty("name").GetString());
        Assert.Equal("""{"coordinate":[5,6],"scroll_direction":"down","scroll_amount":3}""", call.GetProperty("input").GetRawText());
    }

    [Fact]
    public async Task ComputerUse_CallsGoAsText_OnceTheToolsetIsntGiven()
    {
        var computer = new FakeComputer();
        this.handler.Json(ComputerReply).Json(TextReply).Json(TextReply);
        using var client = this.Client().AsBuilder().UseFunctionInvocation().Build();
        var history = new List<ChatMessage> { new(ChatRole.User, "Make it bold") };
        var response = await client.GetResponseAsync(history, new ChatOptions { Tools = [computer] });
        history.AddRange(response.Messages);
        history.Add(new ChatMessage(ChatRole.User, "Thanks"));

        await client.GetResponseAsync(history, new ChatOptions());

        var messages = this.SentJson(2).GetProperty("messages").EnumerateArray().ToList();
        Assert.False(this.SentJson(2).TryGetProperty("tools", out _));
        var blocks = messages.SelectMany(m => m.GetProperty("content").EnumerateArray()).ToList();
        Assert.DoesNotContain(blocks, b => b.GetProperty("type").GetString() is "tool_use" or "tool_result");
        Assert.Contains(blocks, b => b.GetProperty("text").GetString()!.StartsWith("[computer left_click", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("claude-opus-5-5", true)]
    [InlineData("claude-sonnet-5-5", true)]
    [InlineData("claude-fable-5-2", true)]
    [InlineData("claude-haiku-5-5", true)]
    [InlineData("claude-opus-4-8", true)]
    [InlineData("claude-opus-4-7", false)]
    [InlineData("claude-sonnet-4-6", false)]
    [InlineData("claude-haiku-4-5-20251001", false)]
    [InlineData("claude-opus-4-20250514", false)]
    [InlineData("gpt-5", false)]
    public void ComputerUse_IsOfferedOnTheModelsThatTakeTheToolset(string model, bool takes) => Assert.Equal(takes, ClaudeToolset.TakesComputer(model));
}
