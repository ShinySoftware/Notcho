using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Shiny.AiConversation;

namespace Notcho.Services;

/// <summary>
/// The tokens each service was used for, month by month, on this computer: a turn's usage as its service reported it
/// (<see cref="AiTurnResult.Usage"/>, every request of the turn and its tool calls summed), added to the month's totals for
/// the service that answered. Kept in a file of its own beside the conversations, never in settings, so it's never synced
/// or backed up: each computer counts what it sent. The arithmetic is <see cref="AssistantCosts"/>.
/// </summary>
[Singleton]
public sealed class AssistantUsageLog
{
    readonly TimeProvider time;
    readonly ILogger<AssistantUsageLog> logger;
    readonly Lock sync = new();
    IReadOnlyList<AssistantUsageEntry>? totals;

    public AssistantUsageLog(TimeProvider time, ILogger<AssistantUsageLog> logger)
    {
        this.time = time;
        this.logger = logger;
    }

    /// <summary>Where the totals are kept; another file for tests.</summary>
    internal string FilePath { get; init; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Notcho", "Assistant", "usage.json");

    /// <summary>A turn was counted.</summary>
    public event EventHandler? Changed;

    /// <summary>The month it is now, as the totals name it.</summary>
    public string ThisMonth => AssistantCosts.MonthOf(this.time.GetLocalNow());

    /// <summary>This month's totals, a line per service, the busiest first.</summary>
    public IReadOnlyList<AssistantUsageEntry> Month(string? month = null)
    {
        lock (this.sync)
            return AssistantCosts.Month(this.Load(), month ?? this.ThisMonth);
    }

    /// <summary>A turn's usage, for the service that answered it.</summary>
    public void Record(string providerId, UsageSnapshot usage)
    {
        lock (this.sync)
        {
            var before = this.Load();
            var after = AssistantCosts.Add(before, this.time.GetLocalNow(), providerId, usage);
            if (ReferenceEquals(before, after))
                return;
            this.totals = after;
            this.Save(after);
        }
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    IReadOnlyList<AssistantUsageEntry> Load()
    {
        if (this.totals != null)
            return this.totals;
        try
        {
            this.totals = File.Exists(this.FilePath)
                ? JsonSerializer.Deserialize(File.ReadAllText(this.FilePath), AssistantUsageJson.Default.ListAssistantUsageEntry) ?? []
                : [];
        }
        catch (Exception ex)
        {
            // A file that can't be read is counted afresh, never in the way of a conversation.
            this.logger.LogWarning(ex, "The Assistant's usage couldn't be read");
            this.totals = [];
        }
        return this.totals;
    }

    void Save(IReadOnlyList<AssistantUsageEntry> list)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(this.FilePath)!);
            File.WriteAllText(this.FilePath, JsonSerializer.Serialize(list.ToList(), AssistantUsageJson.Default.ListAssistantUsageEntry));
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "The Assistant's usage couldn't be saved");
        }
    }
}

/// <summary>
/// Counts each turn for the service that answered it. The service is taken as the turn starts, so one changed in Settings
/// while a reply streams is counted from the next turn, as it answers from then.
/// </summary>
/// <remarks>Registered by Shiny.AiConversation (not [Singleton]), so it runs once per turn.</remarks>
public sealed class AssistantUsageInterceptor(AssistantSettings settings, AssistantUsageLog log) : ISessionInterceptor
{
    readonly ConcurrentDictionary<string, string> answering = new();

    public Task OnBeforeTurn(TurnContext context)
    {
        var provider = settings.CurrentProvider();
        if (provider != null)
            this.answering[context.TurnId] = provider.Id;
        return Task.CompletedTask;
    }

    public Task OnAfterTurn(TurnContext context, AiTurnResult result)
    {
        if (this.answering.TryRemove(context.TurnId, out var providerId) && result.Usage is { } usage)
            log.Record(providerId, usage);
        return Task.CompletedTask;
    }
}

[JsonSerializable(typeof(List<AssistantUsageEntry>))]
sealed partial class AssistantUsageJson : JsonSerializerContext;
