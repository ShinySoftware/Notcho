using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;
using Notcho.Services;
using Shiny.Net.HttpServer;
using Shiny.Net.HttpServer.Mcp;

namespace Notcho.Screen;

/// <summary>
/// The Screen's tools for a coding agent on this computer, over MCP: the same tools the Assistant is given (Claude's
/// computer actions aside), under the same rules. Given only while Let the Assistant see the screen is on and the head
/// can; the acting ones only with Allow changes on for it; each tool's choice applies (Never isn't listed, Ask first
/// asks in the conversation on screen, and with none it's a no). A look goes round the window it sees with the
/// highlight, as a turn's does, and ends once the agent has been quiet for <see cref="Idle"/>; hidden apps are never
/// seen or touched, and everything waits on the gate as the Assistant's steps do. Kept apart from the server so it's
/// tested without a socket.
/// </summary>
sealed class ScreenMcpTools : IDisposable
{
    /// <summary>How long after an agent's last call its look is ended and the highlight goes.</summary>
    public static readonly TimeSpan Idle = TimeSpan.FromSeconds(20);

    readonly ScreenTools screen;
    readonly ScreenTask task;
    readonly AssistantSettings settings;
    readonly Func<AssistantAsk, CancellationToken, Task<AssistantApproval>> ask;
    readonly TimeProvider time;
    readonly object gate = new();
    ITimer? idle;
    string? turnId;

    public ScreenMcpTools(ScreenTools screen, ScreenTask task, AssistantSettings settings, AssistantApprovals? approvals = null, TimeProvider? time = null)
    {
        this.screen = screen;
        this.task = task;
        this.settings = settings;
        this.time = time ?? TimeProvider.System;
        this.ask = approvals == null
            ? (_, _) => Task.FromResult(AssistantApproval.Declined)
            : (a, ct) => approvals.AskAsync(null, a, ct);
    }

    /// <summary>The tools given now: none while Screen is off or can't be had here.</summary>
    public IReadOnlyList<AIFunction> Given()
    {
        if (!this.settings.ToolsOn(this.screen) || !this.screen.IsAvailable)
            return [];
        var write = this.settings.AssistantToolsWrite.Contains(ScreenTools.SourceId);
        var tools = this.screen.ToolsFor(this.TurnId(), write);
        return AssistantInterceptor.Chosen(this.screen, tools, this.settings, this.ask).OfType<AIFunction>().ToList();
    }

    /// <summary>The tools as MCP lists them.</summary>
    public IList<Tool> List() => this.Given()
        .Select(f => new Tool { Name = f.Name, Description = f.Description, InputSchema = f.JsonSchema })
        .ToList();

    /// <summary>
    /// Runs one call, as the Assistant would, and answers in MCP's words: text as text, a look's picture as an image. A
    /// tool that isn't given now (Screen switched off meanwhile, Never, or no writing) is refused by name.
    /// </summary>
    public async Task<CallToolResult> CallAsync(string name, IReadOnlyDictionary<string, JsonElement>? arguments, CancellationToken ct)
    {
        var tool = this.Given().FirstOrDefault(t => t.Name == name);
        if (tool == null)
            return Refused($"{name} isn't available: the person hasn't switched it on in Notcho's Settings ▸ Assistant ▸ Screen, or it's kept from this use.");
        Usage.Action("assistant.screen.mcp", ("tool", name));
        var args = new AIFunctionArguments(arguments?.ToDictionary(a => a.Key, a => (object?)a.Value) ?? []);
        try
        {
            var answer = await tool.InvokeAsync(args, ct).ConfigureAwait(false);
            return Answer(answer);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return Refused($"{name} failed: {ex.Message}");
        }
        finally
        {
            this.Touch();
        }
    }

    /// <summary>A tool's answer as MCP content: a sentence, or text and pictures.</summary>
    internal static CallToolResult Answer(object? answer)
    {
        var content = new List<ContentBlock>();
        IEnumerable<AIContent> parts = answer switch
        {
            AIContent one => [one],
            IEnumerable<AIContent> many => many,
            _ => []
        };
        foreach (var part in parts)
        {
            if (part is TextContent text)
                content.Add(new TextContentBlock { Text = text.Text });
            else if (part is DataContent data && data.HasTopLevelMediaType("image"))
                content.Add(ImageContentBlock.FromBytes(data.Data, data.MediaType));
        }
        if (content.Count == 0)
            content.Add(new TextContentBlock { Text = answer switch { null => "OK", string s => s, JsonElement e => e.GetRawText(), _ => answer.ToString() ?? "OK" } });
        return new CallToolResult { Content = content };
    }

    static CallToolResult Refused(string why) => new() { Content = [new TextContentBlock { Text = why }], IsError = true };

    /// <summary>The look this agent's calls share, until it's been quiet for <see cref="Idle"/>.</summary>
    string TurnId()
    {
        lock (this.gate)
            return this.turnId ??= "mcp-" + Guid.NewGuid().ToString("N");
    }

    void Touch()
    {
        lock (this.gate)
        {
            this.idle?.Dispose();
            this.idle = this.time.CreateTimer(_ => this.EndLook(), null, Idle, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>The agent went quiet: its look ends, as a turn's does, and the highlight goes.</summary>
    internal void EndLook()
    {
        string? ended;
        lock (this.gate)
        {
            ended = this.turnId;
            this.turnId = null;
            this.idle?.Dispose();
            this.idle = null;
        }
        if (ended != null)
            this.task.Ended(ended);
    }

    public void Dispose() => this.EndLook();
}

/// <summary>
/// The MCP server over <see cref="ScreenMcpTools"/>: on this computer alone (loopback, <see cref="Port"/>), only while
/// <see cref="AssistantSettings.AssistantScreenMcp"/> is on, each request carrying this computer's token
/// (<see cref="TokenSecret"/>, a <see cref="LocalSecret"/>: never synced or backed up) as a bearer token, and none with
/// an <c>Origin</c>, which every browser sends, so no web page can reach it. Started and stopped as the switch changes.
/// </summary>
sealed class ScreenMcpServer(
    ScreenMcpTools tools,
    AssistantSettings settings,
    Secrets secrets,
    ILogger<ScreenMcpServer> logger) : IChipLifecycle, IAsyncDisposable
{
    /// <summary>The port it listens on, on loopback only.</summary>
    public const int Port = 47960;

    /// <summary>Where the MCP endpoint is.</summary>
    public const string Path = "/mcp";

    /// <summary>The secret its token is kept in: this computer's alone.</summary>
    public const string TokenSecret = "AssistantScreenMcpToken";

    readonly SemaphoreSlim gate = new(1, 1);
    HttpServer? server;

    /// <summary>The address an agent is given.</summary>
    public static string Address => $"http://127.0.0.1:{Port}{Path}";

    /// <summary>Why it isn't serving, when it should be and couldn't start.</summary>
    public string? Problem { get; private set; }

    /// <summary>It's serving now.</summary>
    public bool IsServing => this.server != null;

    /// <summary>It started or stopped.</summary>
    public event EventHandler? Changed;

    /// <summary>This computer's token, made the first time it's asked for.</summary>
    public string Token
    {
        get
        {
            if (secrets.Get(TokenSecret) is { Length: > 0 } token)
                return token;
            var made = NewToken();
            secrets.Set(TokenSecret, made);
            return made;
        }
    }

    /// <summary>A new token: an agent given the old one is turned away from now on.</summary>
    public void RenewToken() => secrets.Set(TokenSecret, NewToken());

    /// <summary>What a coding agent's MCP configuration needs, with this computer's token.</summary>
    public string Configuration() => new System.Text.Json.Nodes.JsonObject
    {
        ["mcpServers"] = new System.Text.Json.Nodes.JsonObject
        {
            ["notcho-screen"] = new System.Text.Json.Nodes.JsonObject
            {
                ["type"] = "http",
                ["url"] = Address,
                ["headers"] = new System.Text.Json.Nodes.JsonObject { ["Authorization"] = "Bearer " + this.Token }
            }
        }
    }.ToJsonString();

    public Task StartAsync(CancellationToken ct)
    {
        settings.Changed += this.OnSettingChanged;
        return this.ApplyAsync();
    }

    public async Task StopAsync(CancellationToken ct)
    {
        settings.Changed -= this.OnSettingChanged;
        await this.StopServerAsync().ConfigureAwait(false);
    }

    void OnSettingChanged(object? sender, string name)
    {
        if (name == nameof(AssistantSettings.AssistantScreenMcp))
            _ = this.ApplyAsync();
    }

    async Task ApplyAsync()
    {
        await this.gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (settings.AssistantScreenMcp && this.server == null)
                await this.StartServerAsync().ConfigureAwait(false);
            else if (!settings.AssistantScreenMcp)
                await this.StopServerAsync().ConfigureAwait(false);
        }
        finally
        {
            this.gate.Release();
        }
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    async Task StartServerAsync()
    {
        this.Problem = null;
        var builder = HttpServer.CreateBuilder();
        builder.Options.Port = Port;
        builder.Options.Address = IPAddress.Loopback;
        builder.Options.HideExceptionDetails = true;
        builder.Services
            .AddMcpServer(o => o.ServerInfo = new Implementation { Name = "notcho-screen", Version = "1.0.0" })
            .WithListToolsHandler((_, _) => ValueTask.FromResult(new ListToolsResult { Tools = tools.List() }))
            .WithCallToolHandler(async (request, ct) => await tools.CallAsync(request.Params?.Name ?? "", request.Params?.Arguments?.AsReadOnly(), ct).ConfigureAwait(false))
            .WithHttpTransport();
        var http = builder.Build();
        http.Use(async (context, next) =>
        {
            if (!Allowed(context.Request.Headers.GetFirst, this.Token))
            {
                context.Response.StatusCode = 401;
                return;
            }
            await next(context).ConfigureAwait(false);
        });
        http.MapMcp(Path);
        try
        {
            await http.StartAsync().ConfigureAwait(false);
            this.server = http;
            logger.LogInformation("The Screen's MCP server is serving on loopback port {Port}", Port);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "The Screen's MCP server couldn't start on port {Port}", Port);
            this.Problem = ex.Message;
            await http.DisposeAsync().ConfigureAwait(false);
        }
    }

    async Task StopServerAsync()
    {
        if (this.server is not { } http)
            return;
        this.server = null;
        tools.EndLook();
        try
        {
            await http.StopAsync().ConfigureAwait(false);
        }
        finally
        {
            await http.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// A request may in: it carries the token (compared in constant time) and no <c>Origin</c>, which only a browser
    /// sends, so a page open in one can never reach it.
    /// </summary>
    internal static bool Allowed(Func<string, string?> header, string token)
    {
        if (header("Origin") != null)
            return false;
        if (header("Authorization") is not { } authorization || !authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            return false;
        var given = System.Text.Encoding.UTF8.GetBytes(authorization["Bearer ".Length..].Trim());
        var wanted = System.Text.Encoding.UTF8.GetBytes(token);
        return CryptographicOperations.FixedTimeEquals(given, wanted);
    }

    static string NewToken() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public async ValueTask DisposeAsync() => await this.StopServerAsync().ConfigureAwait(false);
}
