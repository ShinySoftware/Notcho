using System.Text.Json.Nodes;
using Microsoft.Extensions.AI;
using Notcho.Chips;
using Notcho.Views;
using static Notcho.Chips.AiToolKit;

namespace Notcho.Services;

/// <summary>
/// The Assistant's Ports tools: what's listening on this computer always, as the tab arranges it; stopping a server's
/// process only with writing allowed in Settings ▸ Assistant, through the tab's own stop (asked to finish up, then ended),
/// never Notcho's own. Each call reads the list once, on demand (<see cref="PortsService.ReadNowAsync"/>), so asking never
/// starts the tab's reading. What they answer is JSON built from nodes; the usage actions never have a port, process or path.
/// </summary>
/// <remarks>Registered by <c>chip.AiTools</c> alone: a <c>[Singleton]</c> as well would offer it twice.</remarks>
sealed class PortsAiTools(PortsService ports, IDispatcher dispatcher, PortsAiToolsLocalized l) : IAiToolSource
{
    public string Id => "ports";
    public string Name => l.Name;
    public string Description => l.Description;
    public string Symbol => "server.rack";
    public Color Tint => Ui.Teal;
    public bool IsAvailable => ports.IsSupported;
    public bool HasWriteTools => true;

    public string? Instructions =>
        "ports_list gives what's listening on this computer's localhost, the user's own servers first. Before stopping " +
        "anything with ports_stop, say which process and port and wait for the user to agree; Notcho itself can't be stopped.";

    /// <summary>Its tools as Settings ▸ Assistant ▸ Tools lists them, each with a choice of its own.</summary>
    public IReadOnlyList<AiToolInfo> Describe() =>
    [
        new("ports_list", l.PortsListTool, l.PortsListToolAbout, Writes: false),
        new("ports_stop", l.PortsStopTool, l.PortsStopToolAbout, Writes: true) { Default = AiToolChoice.AskFirst }
    ];

    public IEnumerable<AITool> GetTools(bool write)
    {
        yield return Tool("ports_list",
            "Lists the TCP ports listening on this computer that localhost reaches, each with its process name and pid, the " +
            "project folder it was started in, whether other computers can reach it, and whether it's the user's own server. " +
            "The system's and helpers' ports are counted unless include_others is true.",
            """{"type":"object","properties":{"include_others":{"type":"boolean","description":"List the system's and helper apps' ports too"}}}""",
            (args, _) => this.ListAsync(Flag(args, "include_others")));
        if (!write)
            yield break;

        yield return Tool("ports_stop",
            "Stops the process listening on a port, by its pid or its port from ports_list: asked to finish up, then ended " +
            "if it's still there after a few seconds. Confirm with the user first.",
            """{"type":"object","properties":{"pid":{"type":"integer"},"port":{"type":"integer"}}}""",
            (args, _) => this.StopAsync(Number(args, "pid"), Number(args, "port")));
    }

    internal async Task<string> ListAsync(bool includeOthers)
    {
        if (await ports.ReadNowAsync().ConfigureAwait(false) is not { } rows)
            return "This computer can't list its ports.";
        var shown = rows.Where(r => includeOthers || r.IsDevServer).ToList();
        var answer = new JsonObject { ["ports"] = new JsonArray(shown.Select(Row).ToArray()) };
        if (!includeOthers && rows.Count > shown.Count)
            answer["others"] = rows.Count - shown.Count;
        return answer.ToJsonString();
    }

    internal async Task<string> StopAsync(int? pid, int? port)
    {
        if (pid == null && port == null)
            return "Say the pid or the port to stop.";
        if (await ports.ReadNowAsync().ConfigureAwait(false) is not { } rows)
            return "This computer can't list its ports.";
        var matching = rows.Where(r => (pid == null || r.Pid == pid) && (port == null || r.Port == port)).ToList();
        if (matching.Count == 0)
            return "Nothing is listening with that pid or port now; ports_list has what is.";
        var processes = matching.DistinctBy(r => r.Pid).ToList();
        if (processes.Count > 1)
            return "More than one process listens on that port; say which by its pid: " + String.Join(", ", processes.Select(r => $"{r.ProcessName ?? "?"} ({r.Pid})")) + ".";
        var row = processes[0];
        if (row.IsNotcho)
            return "That's Notcho itself, which can't be stopped from here.";
        if (row.Pid <= 0)
            return "The system doesn't say which process that is, so it can't be stopped from here.";

        var result = await dispatcher.DispatchAsync(() => ports.StopAsync(row)).ConfigureAwait(false);
        var who = $"{row.ProcessName ?? "the process"} (pid {row.Pid}, port {row.Port})";
        return result == PortStop.Stopped ? "Stopped " + who + "." : "The system wouldn't let Notcho stop " + who + ".";
    }

    static JsonNode Row(PortRow row)
    {
        var item = new JsonObject
        {
            ["port"] = row.Port,
            ["pid"] = row.Pid,
            ["process"] = row.ProcessName
        };
        if (row.Project is { } project)
            item["project"] = project;
        else if (row.Folder is { } folder)
            item["folder"] = folder;
        if (row.OnNetwork)
            item["on_network"] = true;
        if (row.IsDevServer)
            item["dev_server"] = true;
        if (!row.IsMine)
            item["system"] = true;
        if (row.IsNotcho)
            item["notcho"] = true;
        return item;
    }
}
